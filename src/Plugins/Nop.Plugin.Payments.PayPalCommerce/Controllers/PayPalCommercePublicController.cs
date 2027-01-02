using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Nop.Core;
using Nop.Core.Http;
using Nop.Plugin.Payments.PayPalCommerce.Domain;
using Nop.Plugin.Payments.PayPalCommerce.Factories;
using Nop.Plugin.Payments.PayPalCommerce.Models.Public;
using Nop.Services.Helpers;
using Nop.Services.Localization;
using Nop.Services.Logging;
using Nop.Services.Messages;
using Nop.Web.Controllers;
using Nop.Web.Framework.Mvc.Filters;

namespace Nop.Plugin.Payments.PayPalCommerce.Controllers;

[AutoValidateAntiforgeryToken]
public class PayPalCommercePublicController : BasePublicController
{
    #region Fields

    private sealed class KeyedLockEntry
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);
        public int RefCount;
    }

    private static readonly object _lockRegistrySync = new();
    private static readonly Dictionary<string, KeyedLockEntry> _keyedLocks = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<int, int> _activeCustomerFinalizations = new();

    private readonly ILocalizationService _localizationService;
    private readonly ILogger _logger;
    private readonly IMemoryCache _memoryCache;
    private readonly INotificationService _notificationService;
    private readonly IWebHelper _webHelper;
    private readonly IWorkContext _workContext;
    private readonly PayPalCommerceModelFactory _modelFactory;

    #endregion

    #region Ctor

    public PayPalCommercePublicController(ILocalizationService localizationService,
        ILogger logger,
        IMemoryCache memoryCache,
        INotificationService notificationService,
        IWebHelper webHelper,
        IWorkContext workContext,
        PayPalCommerceModelFactory modelFactory)
    {
        _localizationService = localizationService;
        _logger = logger;
        _memoryCache = memoryCache;
        _notificationService = notificationService;
        _webHelper = webHelper;
        _workContext = workContext;
        _modelFactory = modelFactory;
    }

    #endregion

    #region Utilities

    private static KeyedLockEntry RentKeyedLock(string key)
    {
        lock (_lockRegistrySync)
        {
            if (!_keyedLocks.TryGetValue(key, out var entry))
            {
                entry = new KeyedLockEntry();
                _keyedLocks[key] = entry;
            }
            entry.RefCount++;
            return entry;
        }
    }

    private static void ReturnKeyedLock(string key, KeyedLockEntry entry, bool releaseSemaphore)
    {
        if (releaseSemaphore)
            entry.Semaphore.Release();

        lock (_lockRegistrySync)
        {
            entry.RefCount--;
            if (entry.RefCount <= 0)
            {
                _keyedLocks.Remove(key);
                entry.Semaphore.Dispose();
            }
        }
    }

    private static string GetCompletedOrderCacheKey(string paypalOrderId) =>
        $"paypalcommerce:completed-order:{paypalOrderId.Trim().ToUpperInvariant()}";

    private bool TryGetCompletedOrderId(string paypalOrderId, out string completedOrderId)
    {
        completedOrderId = null;
        if (string.IsNullOrWhiteSpace(paypalOrderId))
            return false;

        return _memoryCache.TryGetValue(GetCompletedOrderCacheKey(paypalOrderId), out completedOrderId) &&
               !string.IsNullOrEmpty(completedOrderId);
    }

    private void CacheCompletedOrderId(string paypalOrderId, string completedOrderId)
    {
        if (string.IsNullOrWhiteSpace(paypalOrderId) || string.IsNullOrWhiteSpace(completedOrderId))
            return;

        _memoryCache.Set(GetCompletedOrderCacheKey(paypalOrderId), completedOrderId, TimeSpan.FromMinutes(15));
    }

    #endregion

    #region Methods

    #region Checkout

    public async Task<IActionResult> PluginPaymentInfo()
    {
        var (isEnabled, loginIsRequired, cart) = await _modelFactory.CheckoutIsEnabledAsync();
        if (loginIsRequired)
            return Challenge();

        if (!isEnabled || cart == null || !cart.Any())
            return RedirectToRoute(NopRouteNames.General.CART);

        var model = await _modelFactory.PrepareCheckoutPaymentInfoModelAsync();

        return View("~/Plugins/Payments.PayPalCommerce/Views/Public/PluginPaymentInfo.cshtml", model);
    }

    [CheckLanguageSeoCode(ignore: true)]
    public async Task<IActionResult> ValidateShoppingCart()
    {
        var warnings = await _modelFactory.GetShoppingCartWarningsAsync();
        if (warnings?.Any() ?? false)
            return ErrorJson(warnings.ToArray());

        return Json(new { success = true });
    }

    [HttpPost]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> CaptureFastlaneCustomer([FromBody] FastlaneCustomerModel model)
    {
        var (success, message) = await _modelFactory.CaptureFastlaneCustomerAsync(model);
        if (!success)
            return Json(new { success = false, message });

        return Json(new { success = true });
    }
    [HttpPost]
    public async Task<IActionResult> CreateOrder(int placement, string paymentSource, int cardId, bool saveCard)
    {
        var customer = await _workContext.GetCurrentCustomerAsync();
        var attemptTimestampUtc = DateTime.UtcNow.ToString("O");
        await _logger.InformationAsync(
            $"{PayPalCommerceDefaults.SystemName} CreateOrder attempt at {attemptTimestampUtc}: customerId={customer?.Id ?? 0}, placement={(ButtonPlacement)placement}, paymentSource={paymentSource ?? "unknown"}, cardId={cardId}.",
            customer: customer);

        if (customer is not null && _activeCustomerFinalizations.TryGetValue(customer.Id, out var activeCount) && activeCount > 0)
        {
            await _logger.WarningAsync(
                $"{PayPalCommerceDefaults.SystemName} CreateOrder blocked (finalization already in flight) at {attemptTimestampUtc}: customerId={customer.Id}, paymentSource={paymentSource ?? "unknown"}.",
                customer: customer);
            return ErrorJson("Your payment is already being processed. Please wait and do not submit again.");
        }

        var lockKey = $"create-order:{customer?.Id ?? 0}";
        var lockEntry = RentKeyedLock(lockKey);
        var acquired = false;
        try
        {
            acquired = await lockEntry.Semaphore.WaitAsync(0);
            if (!acquired)
            {
                await _logger.WarningAsync(
                    $"{PayPalCommerceDefaults.SystemName} CreateOrder blocked (duplicate concurrent CreateOrder) at {attemptTimestampUtc}: customerId={customer?.Id ?? 0}, paymentSource={paymentSource ?? "unknown"}.",
                    customer: customer);
                return ErrorJson("Your payment is already being processed. Please wait and do not submit again.");
            }

            var model = await _modelFactory.PrepareOrderModelAsync((ButtonPlacement)placement, null, paymentSource, cardId, saveCard);

            if (!string.IsNullOrEmpty(model.Error))
                await _logger.ErrorAsync($"{PayPalCommerceDefaults.SystemName} error in CreateOrder: {model.Error}");
            else if (string.IsNullOrEmpty(model.OrderId))
                await _logger.ErrorAsync($"{PayPalCommerceDefaults.SystemName} error in CreateOrder: OrderId is empty, but no error message was provided.");
            else
                await _logger.InformationAsync(
                    $"{PayPalCommerceDefaults.SystemName} CreateOrder succeeded at {DateTime.UtcNow:O}: customerId={customer?.Id ?? 0}, paypalOrderId={model.OrderId}, status={model.Status}, paymentSource={paymentSource ?? "unknown"}.",
                    customer: customer);

            if (model.LoginIsRequired)
                return Json(new { redirect = Url.RouteUrl(NopRouteNames.General.LOGIN, new { returnUrl = Url.RouteUrl(NopRouteNames.General.CART) }) });

            if (!model.CheckoutIsEnabled)
                return Json(new { redirect = Url.RouteUrl(NopRouteNames.General.CART) });

            if (!string.IsNullOrEmpty(model.Error))
                return ErrorJson(model.Error);

            //customer can complete 3D Secure if prompted
            if (cardId > 0 && !string.IsNullOrEmpty(model.PayerActionUrl))
                return Json(new { redirect = model.PayerActionUrl });

            return Json(new { orderId = model.OrderId, status = model.Status });
        }
        finally
        {
            ReturnKeyedLock(lockKey, lockEntry, acquired);
        }
    }

    [HttpPost]
    public async Task<IActionResult> GetOrderStatus(int placement, string orderId)
    {
        var model = await _modelFactory.PrepareOrderModelAsync((ButtonPlacement)placement, orderId, null, null, false);
        if (!string.IsNullOrEmpty(model.Error))
            return ErrorJson(model.Error);

        return Json(new { status = model.Status, payerAction = model.PayerActionUrl });
    }

    [HttpPost]
    public async Task<IActionResult> UpdateOrderShipping(OrderShippingModel model)
    {
        model = await _modelFactory.PrepareOrderShippingModelAsync(model);
        if (!string.IsNullOrEmpty(model.Error))
            return ErrorJson(model.Error);

        return Json(new { success = true });
    }

    [HttpPost]
    public async Task<IActionResult> ApproveOrder(string orderId, string liabilityShift)
    {
        var customer = await _workContext.GetCurrentCustomerAsync();
        var attemptTimestampUtc = DateTime.UtcNow.ToString("O");

        if (TryGetCompletedOrderId(orderId, out var existingCompletedOrderId))
        {
            await _logger.InformationAsync(
                $"{PayPalCommerceDefaults.SystemName} ApproveOrder idempotent replay at {attemptTimestampUtc}: paypalOrderId={orderId}, existingNopOrderId={existingCompletedOrderId}, customerId={customer?.Id ?? 0}.",
                customer: customer);
            return Json(new { redirect = Url.RouteUrl(NopRouteNames.Standard.CHECKOUT_COMPLETED, new { orderId = existingCompletedOrderId }) });
        }

        await _logger.InformationAsync(
            $"{PayPalCommerceDefaults.SystemName} ApproveOrder attempt at {attemptTimestampUtc}: paypalOrderId={orderId}, liabilityShift={liabilityShift ?? "none"}, customerId={customer?.Id ?? 0}.",
            customer: customer);

        var lockKey = !string.IsNullOrWhiteSpace(orderId)
            ? $"finalize-order:{orderId.Trim().ToUpperInvariant()}"
            : $"finalize-customer:{customer?.Id ?? 0}";

        var lockEntry = RentKeyedLock(lockKey);
        var acquired = false;
        var incrementedCustomer = false;
        try
        {
            acquired = await lockEntry.Semaphore.WaitAsync(0);
            if (!acquired)
            {
                await _logger.WarningAsync(
                    $"{PayPalCommerceDefaults.SystemName} ApproveOrder duplicate in-flight submission intercepted at {attemptTimestampUtc}: paypalOrderId={orderId}, customerId={customer?.Id ?? 0}.",
                    customer: customer);

                // A request for this exact PayPal order is already in progress.
                // Wait briefly for it to complete so we can redirect cleanly to the same confirmation page without double-charging.
                var waited = await lockEntry.Semaphore.WaitAsync(TimeSpan.FromSeconds(60));
                if (waited)
                {
                    acquired = true;
                    if (TryGetCompletedOrderId(orderId, out var completedAfterWait))
                        return Json(new { redirect = Url.RouteUrl(NopRouteNames.Standard.CHECKOUT_COMPLETED, new { orderId = completedAfterWait }) });
                }

                return Json(new
                {
                    inProgress = true,
                    message = "Your payment is already being finalized — please keep waiting and don't close this page."
                });
            }

            if (TryGetCompletedOrderId(orderId, out var cachedOrderId))
                return Json(new { redirect = Url.RouteUrl(NopRouteNames.Standard.CHECKOUT_COMPLETED, new { orderId = cachedOrderId }) });

            if (customer is not null)
            {
                _activeCustomerFinalizations.AddOrUpdate(customer.Id, 1, (_, count) => count + 1);
                incrementedCustomer = true;
            }

            var model = await _modelFactory.PrepareOrderApprovedModelAsync(orderId, liabilityShift);
            if (model.LoginIsRequired)
                return Json(new { redirect = Url.RouteUrl(NopRouteNames.General.LOGIN, new { returnUrl = Url.RouteUrl(NopRouteNames.General.CART) }) });

            if (!model.CheckoutIsEnabled)
                return Json(new { redirect = Url.RouteUrl(NopRouteNames.General.CART) });

            if (!string.IsNullOrEmpty(model.Error))
            {
                await _logger.WarningAsync(
                    $"{PayPalCommerceDefaults.SystemName} ApproveOrder failed during approval at {DateTime.UtcNow:O}: paypalOrderId={orderId}, customerId={customer?.Id ?? 0}, error={model.Error}",
                    customer: customer);
                return ErrorJson(model.Error);
            }

            //order is approved but the customer must confirm it before (if not yet completed)
            if (!model.PayNow)
            {
                return Json(new
                {
                    redirect = Url.RouteUrl(PayPalCommerceDefaults.Route.ConfirmOrder, new { orderId = model.OrderId, liabilityShift = liabilityShift })
                });
            }

            //or pay it right now
            var completedModel = await _modelFactory.PrepareOrderCompletedModelAsync(orderId, liabilityShift);
            if (!string.IsNullOrEmpty(completedModel.Error))
            {
                await _logger.WarningAsync(
                    $"{PayPalCommerceDefaults.SystemName} ApproveOrder failed during completion at {DateTime.UtcNow:O}: paypalOrderId={orderId}, customerId={customer?.Id ?? 0}, error={completedModel.Error}",
                    customer: customer);
                return ErrorJson(completedModel.Error);
            }

            if (!string.IsNullOrEmpty(completedModel.OrderId))
                CacheCompletedOrderId(orderId, completedModel.OrderId);

            await _logger.InformationAsync(
                $"{PayPalCommerceDefaults.SystemName} ApproveOrder completed at {DateTime.UtcNow:O}: paypalOrderId={orderId}, nopOrderId={completedModel.OrderId}, customerId={customer?.Id ?? 0}.",
                customer: customer);

            if (!string.IsNullOrEmpty(completedModel.Warning))
                _notificationService.ErrorNotification(completedModel.Warning);

            return Json(new { redirect = Url.RouteUrl(NopRouteNames.Standard.CHECKOUT_COMPLETED, new { orderId = completedModel.OrderId }) });
        }
        finally
        {
            if (incrementedCustomer && customer is not null)
                _activeCustomerFinalizations.AddOrUpdate(customer.Id, 0, (_, count) => Math.Max(0, count - 1));

            ReturnKeyedLock(lockKey, lockEntry, acquired);
        }
    }

    [HttpPost]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> LogWalletRenderFailure(string reason, string detail, string placement)
    {
        var customer = await _workContext.GetCurrentCustomerAsync();
        var safeReason = string.IsNullOrWhiteSpace(reason) ? "unknown" : reason.Trim();
        var safeDetail = string.IsNullOrWhiteSpace(detail) ? string.Empty : detail.Trim();
        if (safeReason.Length > 100) safeReason = safeReason[..100];
        if (safeDetail.Length > 500) safeDetail = safeDetail[..500];

        await _logger.WarningAsync(
            $"{PayPalCommerceDefaults.SystemName} PayPal wallet button render failure at {DateTime.UtcNow:O}: reason={safeReason}, placement={placement ?? "unknown"}, detail={safeDetail}",
            customer: customer);

        return Json(new { logged = true });
    }

    public async Task<IActionResult> ConfirmOrder(string orderId, string token, string liabilityShift, bool approve)
    {
        if (string.IsNullOrEmpty(liabilityShift))
            liabilityShift = _webHelper.QueryString<string>("liability_shift");

        var model = await _modelFactory.PrepareOrderConfirmModelAsync(orderId, token, liabilityShift, approve);
        if (model.LoginIsRequired)
            return RedirectToRoute(NopRouteNames.General.LOGIN, new { returnUrl = Url.RouteUrl(NopRouteNames.General.CART) });

        if (!model.CheckoutIsEnabled)
            return RedirectToRoute(NopRouteNames.General.CART);

        if (!string.IsNullOrEmpty(model.Error))
            _notificationService.ErrorNotification(model.Error);

        return View("~/Plugins/Payments.PayPalCommerce/Views/Public/ConfirmOrder.cshtml", model);
    }

    [ValidateCaptcha]
    [HttpPost]
    public async Task<IActionResult> ConfirmOrderPost(string orderId, string orderGuid, string liabilityShift, bool captchaValid)
    {
        var customer = await _workContext.GetCurrentCustomerAsync();
        var attemptTimestampUtc = DateTime.UtcNow.ToString("O");

        if (TryGetCompletedOrderId(orderId, out var existingCompletedOrderId))
        {
            await _logger.InformationAsync(
                $"{PayPalCommerceDefaults.SystemName} ConfirmOrderPost idempotent replay at {attemptTimestampUtc}: paypalOrderId={orderId}, existingNopOrderId={existingCompletedOrderId}, customerId={customer?.Id ?? 0}.",
                customer: customer);
            return RedirectToRoute(NopRouteNames.Standard.CHECKOUT_COMPLETED, new { orderId = existingCompletedOrderId });
        }

        await _logger.InformationAsync(
            $"{PayPalCommerceDefaults.SystemName} ConfirmOrderPost attempt at {attemptTimestampUtc}: paypalOrderId={orderId}, liabilityShift={liabilityShift ?? "none"}, customerId={customer?.Id ?? 0}.",
            customer: customer);

        var lockKey = !string.IsNullOrWhiteSpace(orderId)
            ? $"finalize-order:{orderId.Trim().ToUpperInvariant()}"
            : $"finalize-customer:{customer?.Id ?? 0}";

        var lockEntry = RentKeyedLock(lockKey);
        var acquired = false;
        var incrementedCustomer = false;
        try
        {
            acquired = await lockEntry.Semaphore.WaitAsync(0);
            if (!acquired)
            {
                await _logger.WarningAsync(
                    $"{PayPalCommerceDefaults.SystemName} ConfirmOrderPost duplicate in-flight submission intercepted at {attemptTimestampUtc}: paypalOrderId={orderId}, customerId={customer?.Id ?? 0}.",
                    customer: customer);

                var waited = await lockEntry.Semaphore.WaitAsync(TimeSpan.FromSeconds(60));
                if (waited)
                {
                    acquired = true;
                    if (TryGetCompletedOrderId(orderId, out var completedAfterWait))
                        return RedirectToRoute(NopRouteNames.Standard.CHECKOUT_COMPLETED, new { orderId = completedAfterWait });
                }

                _notificationService.WarningNotification("Your payment is already being processed. Please check your email for order confirmation before trying again.");
                return RedirectToRoute(NopRouteNames.General.CART);
            }

            if (TryGetCompletedOrderId(orderId, out var cachedOrderId))
                return RedirectToRoute(NopRouteNames.Standard.CHECKOUT_COMPLETED, new { orderId = cachedOrderId });

            if (customer is not null)
            {
                _activeCustomerFinalizations.AddOrUpdate(customer.Id, 1, (_, count) => count + 1);
                incrementedCustomer = true;
            }

            var model = await _modelFactory.PrepareOrderConfirmModelAsync(orderId, orderGuid, null, false);
            if (model.LoginIsRequired)
                return RedirectToRoute(NopRouteNames.General.LOGIN, new { returnUrl = Url.RouteUrl(NopRouteNames.General.CART) });

            if (!model.CheckoutIsEnabled)
                return RedirectToRoute(NopRouteNames.General.CART);

            if (!string.IsNullOrEmpty(model.Error))
                _notificationService.ErrorNotification(model.Error);

            if (model.DisplayCaptcha && !captchaValid)
            {
                model.Warnings.Add(await _localizationService.GetResourceAsync("Common.WrongCaptchaMessage"));
                return View("~/Plugins/Payments.PayPalCommerce/Views/Public/ConfirmOrder.cshtml", model);
            }

            var completedModel = await _modelFactory.PrepareOrderCompletedModelAsync(orderId, liabilityShift);

            if (!string.IsNullOrEmpty(completedModel.Error))
            {
                await _logger.WarningAsync(
                    $"{PayPalCommerceDefaults.SystemName} ConfirmOrderPost failed during completion at {DateTime.UtcNow:O}: paypalOrderId={orderId}, customerId={customer?.Id ?? 0}, error={completedModel.Error}",
                    customer: customer);
                _notificationService.ErrorNotification(completedModel.Error);
                return View("~/Plugins/Payments.PayPalCommerce/Views/Public/ConfirmOrder.cshtml", model);
            }

            if (!string.IsNullOrEmpty(completedModel.OrderId))
                CacheCompletedOrderId(orderId, completedModel.OrderId);

            await _logger.InformationAsync(
                $"{PayPalCommerceDefaults.SystemName} ConfirmOrderPost completed at {DateTime.UtcNow:O}: paypalOrderId={orderId}, nopOrderId={completedModel.OrderId}, customerId={customer?.Id ?? 0}.",
                customer: customer);

            if (!string.IsNullOrEmpty(completedModel.Warning))
                _notificationService.ErrorNotification(completedModel.Warning);

            return RedirectToRoute(NopRouteNames.Standard.CHECKOUT_COMPLETED, new { orderId = completedModel.OrderId });
        }
        finally
        {
            if (incrementedCustomer && customer is not null)
                _activeCustomerFinalizations.AddOrUpdate(customer.Id, 0, (_, count) => Math.Max(0, count - 1));

            ReturnKeyedLock(lockKey, lockEntry, acquired);
        }
    }

    [HttpPost]
    public async Task<IActionResult> AppleTransactionInfo(int placement)
    {
        var model = await _modelFactory.PrepareApplePayModelAsync((ButtonPlacement)placement);
        if (model.LoginIsRequired)
            return Json(new { redirect = Url.RouteUrl(NopRouteNames.General.LOGIN, new { returnUrl = Url.RouteUrl(NopRouteNames.General.CART) }) });

        if (!model.CheckoutIsEnabled)
            return Json(new { redirect = Url.RouteUrl(NopRouteNames.General.CART) });

        if (!string.IsNullOrEmpty(model.Error))
            return ErrorJson(model.Error);

        var totalItem = model.Items.FirstOrDefault(item => item.Type == "TOTAL");
        var items = model.Items.Where(item => item.Type != "TOTAL");

        var transactionInfo = new
        {
            currencyCode = model.CurrencyCode,
            billingContact = model.BillingAddress is null ? null : new
            {
                emailAddress = model.BillingAddress.Email,
                givenName = model.BillingAddress.FirstName,
                familyName = model.BillingAddress.LastName,
                addressLines = model.BillingAddress.AddressLines?.Where(line => !string.IsNullOrEmpty(line)).ToArray(),
                locality = model.BillingAddress.City,
                subAdministrativeArea = model.BillingAddress.County,
                administrativeArea = model.BillingAddress.State,
                countryCode = model.BillingAddress.Country,
                postalCode = model.BillingAddress.PostalCode
            },
            shippingContact = model.ShippingAddress is null ? null : new
            {
                emailAddress = model.ShippingAddress.Email,
                givenName = model.ShippingAddress.FirstName,
                familyName = model.ShippingAddress.LastName,
                addressLines = model.ShippingAddress.AddressLines?.Where(line => !string.IsNullOrEmpty(line)).ToArray(),
                locality = model.ShippingAddress.City,
                administrativeArea = model.ShippingAddress.State,
                countryCode = model.ShippingAddress.Country,
                postalCode = model.ShippingAddress.PostalCode
            },
            //shippingType = model.ShippingAddress is null ? null : (model.ShippingAddress.PickupInStore ? "storePickup" : "shipping"),
            //shippingContactEditingMode = model.ShippingAddress is null ? null : "storePickup",
            shippingMethods = model.ShippingOptions
                ?.Select(option => new { identifier = option.Id, amount = option.Price, label = option.Label, detail = option.Description })
                .ToArray(),
            total = new { label = totalItem.Label, type = totalItem.Status, amount = totalItem.Price },
            lineItems = items
                .Select(item => new { label = item.Label, type = item.Status, amount = item.Price })
                .ToArray()
        };

        return Json(new { transactionInfo = transactionInfo });
    }

    [HttpPost]
    public async Task<IActionResult> UpdateAppleShipping(ApplePayShippingModel model)
    {
        model = await _modelFactory.PrepareApplePayShippingModelAsync(model);
        if (!string.IsNullOrEmpty(model.Error))
            return ErrorJson(model.Error);

        var totalItem = model.Items.FirstOrDefault(item => item.Type == "TOTAL");
        var items = model.Items.Where(item => item.Type != "TOTAL");

        //update total, items and shipping methods
        var shippingMethods = model.ShippingOptions
            ?.Select(option => new { identifier = option.Id, amount = option.Price, label = option.Label, detail = option.Description })
            .ToArray();
        var total = new { label = totalItem.Label, type = totalItem.Status, amount = totalItem.Price };
        var lineItems = items
            .Select(item => new { label = item.Label, type = item.Status, amount = item.Price })
            .ToArray();

        return Json(new { shippingMethods = shippingMethods, total = total, lineItems = lineItems });
    }

    [HttpPost]
    public async Task<IActionResult> GoogleTransactionInfo(int placement)
    {
        var model = await _modelFactory.PrepareGooglePayModelAsync((ButtonPlacement)placement);
        if (model.LoginIsRequired)
            return Json(new { redirect = Url.RouteUrl(NopRouteNames.General.LOGIN, new { returnUrl = Url.RouteUrl(NopRouteNames.General.CART) }) });

        if (!model.CheckoutIsEnabled)
            return Json(new { redirect = Url.RouteUrl(NopRouteNames.General.CART) });

        if (!string.IsNullOrEmpty(model.Error))
            return ErrorJson(model.Error);

        var totalItem = model.Items.FirstOrDefault(item => item.Type == "TOTAL");
        var items = model.Items.Where(item => item.Type != "TOTAL");

        var transactionInfo = new
        {
            currencyCode = model.CurrencyCode,
            countryCode = model.Country,
            checkoutOption = "DEFAULT",
            totalPriceStatus = totalItem.Status,
            totalPrice = totalItem.Price,
            totalPriceLabel = totalItem.Label,
            displayItems = items.Select(item => new
            {
                type = item.Type,
                label = item.Label,
                price = item.Price,
                status = item.Status
            }).ToArray()
        };

        var callbacks = new List<string> { "PAYMENT_AUTHORIZATION" };
        if (model.ShippingIsRequired)
            callbacks.AddRange(new List<string> { "SHIPPING_ADDRESS", "SHIPPING_OPTION" });

        return Json(new { transactionInfo = transactionInfo, shipping = model.ShippingIsRequired, callbacks = callbacks.ToArray() });
    }

    [HttpPost]
    public async Task<IActionResult> CheckGoogleShipping(int placement, int? productId)
    {
        var (shippingIsRequired, error) = await _modelFactory.CheckShippingIsRequiredAsync(productId);
        if (!string.IsNullOrEmpty(error))
            return ErrorJson(error);

        return Json(new { shippingIsRequired = shippingIsRequired && placement != (int)ButtonPlacement.PaymentMethod });
    }

    [HttpPost]
    public async Task<IActionResult> UpdateGoogleShipping(GooglePayShippingModel model)
    {
        model = await _modelFactory.PrepareGooglePayShippingModelAsync(model);
        if (!string.IsNullOrEmpty(model.Error))
            return ErrorJson(model.Error);

        var totalItem = model.Items.FirstOrDefault(item => item.Type == "TOTAL");
        var items = model.Items.Where(item => item.Type != "TOTAL");

        var transactionInfo = new
        {
            currencyCode = model.CurrencyCode,
            countryCode = model.Country,
            checkoutOption = "DEFAULT",
            totalPriceStatus = totalItem.Status,
            totalPrice = totalItem.Price,
            totalPriceLabel = totalItem.Label,
            displayItems = items.Select(item => new
            {
                type = item.Type,
                label = item.Label,
                price = item.Price,
                status = item.Status
            }).ToArray()
        };

        var options = model.Options?.Select(option => new
        {
            id = option.Id,
            label = option.Label,
            description = option.Description
        }).ToArray();

        return Json(new { transactionInfo = transactionInfo, options = new { shippingOptions = options, defaultSelectedOptionId = model.OptionId } });
    }

    #endregion

    [HttpPost]
    public async Task<IActionResult> CreateSetupToken()
    {
        var model = await _modelFactory.PrepareSetupTokenModelAsync();
        if (model.LoginIsRequired)
            return Json(new { redirect = Url.RouteUrl(NopRouteNames.General.LOGIN, new { returnUrl = Url.RouteUrl(NopRouteNames.General.CART) }) });

        if (!model.CheckoutIsEnabled)
            return Json(new { redirect = Url.RouteUrl(NopRouteNames.General.CART) });

        if (!string.IsNullOrEmpty(model.Error))
            return ErrorJson(model.Error);

        return Json(new { status = model.Status, redirect = model.PayerActionUrl });
    }

    public async Task<IActionResult> ApproveToken(string approvalTokenId)
    {
        if (string.IsNullOrEmpty(approvalTokenId))
            approvalTokenId = _webHelper.QueryString<string>("approval_token_id");

        //create new recurring order
        var orderModel = await _modelFactory.PrepareRecurringOrderModelAsync(approvalTokenId);
        if (orderModel.LoginIsRequired)
            return RedirectToRoute(NopRouteNames.General.LOGIN, new { returnUrl = Url.RouteUrl(NopRouteNames.General.CART) });

        if (!orderModel.CheckoutIsEnabled)
            return RedirectToRoute(NopRouteNames.General.CART);

        if (!string.IsNullOrEmpty(orderModel.Error))
        {
            _notificationService.ErrorNotification(orderModel.Error);
            return RedirectToRoute(NopRouteNames.General.CART);
        }

        //order is created, let's approve it
        var liabilityShift = string.Empty;
        var approvedModel = await _modelFactory.PrepareOrderApprovedModelAsync(orderModel.OrderId, liabilityShift);

        if (!string.IsNullOrEmpty(approvedModel.Error))
        {
            _notificationService.ErrorNotification(approvedModel.Error);
            return RedirectToRoute(NopRouteNames.General.CART);
        }

        //order is approved but the customer must confirm it before (if not yet completed)
        if (!approvedModel.PayNow)
            return RedirectToRoute(PayPalCommerceDefaults.Route.ConfirmOrder, new { orderId = approvedModel.OrderId, liabilityShift = liabilityShift });

        //or pay it right now
        var completedModel = await _modelFactory.PrepareOrderCompletedModelAsync(orderModel.OrderId, liabilityShift);
        if (!string.IsNullOrEmpty(completedModel.Error))
        {
            _notificationService.ErrorNotification(completedModel.Error);
            return RedirectToRoute(NopRouteNames.General.CART);
        }

        return RedirectToRoute(NopRouteNames.Standard.CHECKOUT_COMPLETED, new { orderId = completedModel.OrderId });
    }

    #region Payment tokens

    public async Task<IActionResult> PaymentTokens()
    {
        var model = await _modelFactory.PreparePaymentTokenListModelAsync();
        if (!model.VaultIsEnabled)
            return RedirectToRoute(NopRouteNames.General.CUSTOMER_INFO);

        if (!string.IsNullOrEmpty(model.Error))
            _notificationService.ErrorNotification(model.Error);

        return View("~/Plugins/Payments.PayPalCommerce/Views/Public/PaymentTokens.cshtml", model);

    }

    [HttpPost]
    public async Task<IActionResult> PaymentTokensDelete(int tokenId)
    {
        var model = await _modelFactory.PreparePaymentTokenListModelAsync(deleteTokenId: tokenId);
        if (!model.VaultIsEnabled)
            return Json(new { redirect = Url.RouteUrl(NopRouteNames.General.CUSTOMER_INFO) });

        if (!string.IsNullOrEmpty(model.Error))
            return ErrorJson(model.Error);

        return Json(new { redirect = Url.RouteUrl(PayPalCommerceDefaults.Route.PaymentTokens) });
    }

    [HttpPost]
    public async Task<IActionResult> PaymentTokensMarkDefault(int tokenId)
    {
        var model = await _modelFactory.PreparePaymentTokenListModelAsync(defaultTokenId: tokenId);
        if (!model.VaultIsEnabled)
            return Json(new { redirect = Url.RouteUrl(NopRouteNames.General.CUSTOMER_INFO) });

        if (!string.IsNullOrEmpty(model.Error))
            return ErrorJson(model.Error);

        return Json(new { redirect = Url.RouteUrl(PayPalCommerceDefaults.Route.PaymentTokens) });
    }

    [HttpPost]
    public async Task<IActionResult> GetSavedCards(int placement)
    {
        var model = await _modelFactory.PrepareSavedCardListModelAsync((ButtonPlacement)placement);
        if (!string.IsNullOrEmpty(model.Error))
            return ErrorJson(model.Error);

        if (model.PaymentTokens?.Any() != true)
            return Json(new { });

        var cards = model.PaymentTokens.Select(token => new { id = token.Id, label = token.Title }).ToArray();

        return Json(new { cards = cards, defaultId = model.PaymentTokens.FirstOrDefault().Id });
    }

    #endregion

    #endregion
}
