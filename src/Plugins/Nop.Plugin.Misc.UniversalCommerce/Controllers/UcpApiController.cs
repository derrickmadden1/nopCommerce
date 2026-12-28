using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Newtonsoft.Json;
using Nop.Core;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Directory;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Seo;
using Nop.Core.Domain.Stores;
using Nop.Plugin.Misc.UniversalCommerce.Domain;
using Nop.Plugin.Misc.UniversalCommerce.Extensions;
using Nop.Plugin.Misc.UniversalCommerce.Infrastructure;
using Nop.Plugin.Misc.UniversalCommerce.Models;
using Nop.Services.Catalog;
using Nop.Services.Common;
using Nop.Services.Customers;
using Nop.Services.Directory;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Security;
using Nop.Services.Tax;
using Nop.Web.Framework.Controllers;

namespace Nop.Plugin.Misc.UniversalCommerce.Controllers
{
    [EnableRateLimiting("UcpAgentPolicy")]
    [IgnoreAntiforgeryToken]
    public class UcpApiController : BasePluginController
    {
        public const string ShoppingServiceName = "dev.ucp.shopping";
        public const string CartCapabilityName = "dev.ucp.shopping.cart";
        public const string LegacyCartProtocolVersion = "2026-04-08";

        private const string CartIdPrefix = "cart_";
        private const string UcpCartStatusAttributeKey = "UcpCart.Status";
        private const string UcpCartExpiresAtAttributeKey = "UcpCart.ExpiresAtUtc";
        private const string CartStatusActive = "active";
        private const string CartStatusCanceled = "canceled";

        private readonly IProductService _productService;
        private readonly IProductAttributeService _productAttributeService;
        private readonly IProductAttributeParser _productAttributeParser;
        private readonly ICustomerService _customerService;
        private readonly IShoppingCartService _shoppingCartService;
        private readonly IOrderTotalCalculationService _orderTotalCalculationService;
        private readonly ITaxService _taxService;
        private readonly ICurrencyService _currencyService;
        private readonly CurrencySettings _currencySettings;
        private readonly IGenericAttributeService _genericAttributeService;
        private readonly IStoreContext _storeContext;
        private readonly IWorkContext _workContext;
        private readonly SeoSettings _seoSettings;
        private readonly IUcpPlatformVersionResolver _platformVersionResolver;
        private readonly IEncryptionService _encryptionService;
        private readonly ILogger _logger;
        private readonly UcpSettings _ucpSettings;

        public UcpApiController(
            IProductService productService,
            IProductAttributeService productAttributeService,
            IProductAttributeParser productAttributeParser,
            ICustomerService customerService,
            IShoppingCartService shoppingCartService,
            IOrderTotalCalculationService orderTotalCalculationService,
            ITaxService taxService,
            ICurrencyService currencyService,
            CurrencySettings currencySettings,
            IGenericAttributeService genericAttributeService,
            IStoreContext storeContext,
            IWorkContext workContext,
            SeoSettings seoSettings,
            IUcpPlatformVersionResolver platformVersionResolver,
            IEncryptionService encryptionService,
            ILogger logger,
            UcpSettings ucpSettings)
        {
            _productService = productService;
            _productAttributeService = productAttributeService;
            _productAttributeParser = productAttributeParser;
            _customerService = customerService;
            _shoppingCartService = shoppingCartService;
            _orderTotalCalculationService = orderTotalCalculationService;
            _taxService = taxService;
            _currencyService = currencyService;
            _currencySettings = currencySettings;
            _genericAttributeService = genericAttributeService;
            _storeContext = storeContext;
            _workContext = workContext;
            _seoSettings = seoSettings;
            _platformVersionResolver = platformVersionResolver;
            _encryptionService = encryptionService;
            _logger = logger;
            _ucpSettings = ucpSettings;
        }

        #region Discovery Profile (/.well-known/ucp)

        [HttpGet]
        [HttpHead]
        public async Task<IActionResult> GetManifest()
        {
            var primaryVersion = _ucpSettings.GetEffectiveProtocolVersion();
            return await BuildManifestResultAsync(primaryVersion, isRootProfile: true);
        }

        [HttpGet]
        [HttpHead]
        public async Task<IActionResult> GetVersionedManifest(string version)
        {
            var primaryVersion = _ucpSettings.GetEffectiveProtocolVersion();
            var origin = await GetCanonicalOriginAsync();

            if (!_ucpSettings.Enabled)
            {
                return BuildUcpErrorResult(
                    StatusCodes.Status404NotFound,
                    primaryVersion,
                    code: "not_found",
                    content: "Universal Commerce Protocol endpoints are currently disabled.",
                    severity: "unrecoverable",
                    continueUrl: origin);
            }

            var requested = version?.Trim() ?? string.Empty;
            var supportedVersions = GetSupportedProtocolVersions();
            if (!supportedVersions.Contains(requested, StringComparer.Ordinal))
            {
                return BuildUcpErrorResult(
                    StatusCodes.Status404NotFound,
                    primaryVersion,
                    code: "version_unsupported",
                    content: $"UCP profile version '{requested}' is not supported. Supported versions: {string.Join(", ", supportedVersions)}.",
                    severity: "unrecoverable",
                    continueUrl: origin);
            }

            return await BuildManifestResultAsync(requested, isRootProfile: false);
        }

        private async Task<IActionResult> BuildManifestResultAsync(string manifestVersion, bool isRootProfile)
        {
            var primaryVersion = _ucpSettings.GetEffectiveProtocolVersion();
            var origin = await GetCanonicalOriginAsync();

            if (!_ucpSettings.Enabled)
            {
                return BuildUcpErrorResult(
                    StatusCodes.Status404NotFound,
                    manifestVersion,
                    code: "not_found",
                    content: "Universal Commerce Protocol endpoints are currently disabled.",
                    severity: "unrecoverable",
                    continueUrl: origin);
            }

            var endpointBase = string.Equals(manifestVersion, primaryVersion, StringComparison.Ordinal)
                ? $"{origin}/api/ucp/v1"
                : $"{origin}/api/ucp/{manifestVersion}";

            var ucpSection = new Dictionary<string, object>
            {
                ["version"] = manifestVersion
            };

            if (isRootProfile)
            {
                var olderVersions = GetSupportedProtocolVersions()
                    .Where(v => !string.Equals(v, manifestVersion, StringComparison.Ordinal))
                    .ToList();

                if (olderVersions.Count > 0)
                {
                    var supportedMap = new Dictionary<string, string>();
                    foreach (var v in olderVersions)
                    {
                        supportedMap[v] = $"{origin}/.well-known/ucp/{v}";
                    }
                    ucpSection["supported_versions"] = supportedMap;
                }
            }

            ucpSection["services"] = new Dictionary<string, object>
            {
                [ShoppingServiceName] = new[]
                {
                    new Dictionary<string, object>
                    {
                        ["version"] = manifestVersion,
                        ["spec"] = $"https://ucp.dev/{manifestVersion}/specification/overview",
                        ["transport"] = "rest",
                        ["schema"] = $"https://ucp.dev/{manifestVersion}/services/shopping/rest.openapi.json",
                        ["endpoint"] = endpointBase
                    }
                }
            };

            // 2026-08-25 introduced domain subdirectories under specification/ (specification/shopping/cart);
            // 2026-04-08 serves the cart specification at specification/cart (without shopping/).
            var isLegacyVersion = string.CompareOrdinal(manifestVersion, UcpSettings.DefaultProtocolVersion) < 0;
            var cartSpecUrl = isLegacyVersion
                ? $"https://ucp.dev/{manifestVersion}/specification/cart"
                : $"https://ucp.dev/{manifestVersion}/specification/shopping/cart";

            ucpSection["capabilities"] = new Dictionary<string, object>
            {
                [CartCapabilityName] = new[]
                {
                    new Dictionary<string, object>
                    {
                        ["version"] = manifestVersion,
                        ["spec"] = cartSpecUrl,
                        ["schema"] = $"https://ucp.dev/{manifestVersion}/schemas/shopping/cart.json"
                    }
                }
            };

            ucpSection["payment_handlers"] = new Dictionary<string, object>();

            var manifest = new Dictionary<string, object>
            {
                ["ucp"] = ucpSection
            };

            var publicKeys = TryParsePublicKeys(_ucpSettings.PublicSigningKeysJson);
            if (publicKeys != null && publicKeys.Count > 0)
            {
                // UCP 2026-08-25 uses top-level "keys"; UCP 2026-04-08 uses top-level "signing_keys"
                var keysPropertyName = isLegacyVersion
                    ? "signing_keys"
                    : "keys";
                manifest[keysPropertyName] = publicKeys;
            }

            var manifestJson = JsonConvert.SerializeObject(manifest);
            var etag = ComputeStrongETag(manifestJson);
            var lastModifiedUtc = GetManifestLastModifiedUtc();

            Response.Headers["Access-Control-Allow-Origin"] = "*";
            Response.Headers["Cache-Control"] = "public, max-age=3600";
            Response.Headers["ETag"] = etag;
            Response.Headers["Last-Modified"] = lastModifiedUtc.ToString("R", CultureInfo.InvariantCulture);

            if (IsNotModified(etag, lastModifiedUtc))
            {
                return StatusCode(StatusCodes.Status304NotModified);
            }

            return Content(manifestJson, "application/json; charset=utf-8");
        }

        #endregion

        #region Cart Capability REST Endpoints (dev.ucp.shopping.cart)

        [HttpPost]
        [Route("api/ucp/v1/carts")]
        [Route("api/ucp/2026-04-08/carts")]
        public async Task<IActionResult> CreateCart([FromBody] UcpCartRequest? request)
        {
            EchoUcpHeaders();
            var origin = await GetCanonicalOriginAsync();

            if (!_ucpSettings.Enabled)
            {
                return BuildUcpErrorResult(
                    StatusCodes.Status404NotFound,
                    _ucpSettings.GetEffectiveProtocolVersion(),
                    code: "not_found",
                    content: "Universal Commerce Protocol endpoints are currently disabled.",
                    severity: "unrecoverable",
                    continueUrl: origin);
            }

            var (version, apiBasePath, versionError) = await NegotiateProtocolVersionAsync(origin);
            if (versionError != null)
                return versionError;

            var authError = ValidateApiKeyIfRequired(version, origin);
            if (authError != null)
                return authError;

            var validationError = ValidateCartRequest(request, version, origin);
            if (validationError != null)
                return validationError;

            var store = await _storeContext.GetCurrentStoreAsync();
            var storeId = store?.Id ?? 0;

            var (resolvedItems, messages) = await ResolveRequestedLineItemsAsync(request!.LineItems!);

            // Per UCP: if no requested items can be fulfilled (e.g. out_of_stock / not_found),
            // return HTTP 200 OK with ucp.status = "error", canonical messages, and fallback continue_url.
            if (resolvedItems.Count == 0)
            {
                return Ok(new UcpErrorResponse
                {
                    Ucp = BuildUcpEnvelope(version, status: "error"),
                    Messages = messages,
                    ContinueUrl = $"{origin}/"
                });
            }

            var cartCustomer = await _customerService.InsertGuestCustomerAsync();
            if (!string.IsNullOrWhiteSpace(request.Buyer?.Email))
            {
                cartCustomer.Email = request.Buyer.Email.Trim();
                await _customerService.UpdateCustomerAsync(cartCustomer);
            }

            var addWarnings = await PopulateCustomerCartAsync(cartCustomer, storeId, resolvedItems);
            messages.AddRange(addWarnings);

            var expiresAtUtc = DateTime.UtcNow.AddHours(_ucpSettings.CartExpirationHours > 0 ? _ucpSettings.CartExpirationHours : 24);
            await _genericAttributeService.SaveAttributeAsync(cartCustomer, UcpCartStatusAttributeKey, CartStatusActive, storeId);
            await _genericAttributeService.SaveAttributeAsync(cartCustomer, UcpCartExpiresAtAttributeKey, expiresAtUtc.ToString("O"), storeId);

            var cartId = FormatCartId(cartCustomer.CustomerGuid);
            var response = await BuildCartResponseAsync(cartCustomer, cartId, storeId, version, origin, expiresAtUtc, messages);

            await _logger.LogAgentActivityAsync(
                activityType: "CartCreated",
                sku: string.Join(",", resolvedItems.Select(x => x.Sku)),
                message: $"Created UCP cart {cartId} (version {version}) with {resolvedItems.Count} line item(s).",
                customer: cartCustomer);

            Response.Headers["Location"] = $"{origin}{apiBasePath}/carts/{cartId}";
            return StatusCode(StatusCodes.Status201Created, response);
        }

        [HttpGet]
        [Route("api/ucp/v1/carts/{id}")]
        [Route("api/ucp/2026-04-08/carts/{id}")]
        public async Task<IActionResult> GetCart(string id)
        {
            EchoUcpHeaders();
            var origin = await GetCanonicalOriginAsync();

            if (!_ucpSettings.Enabled)
            {
                return BuildUcpErrorResult(
                    StatusCodes.Status404NotFound,
                    _ucpSettings.GetEffectiveProtocolVersion(),
                    code: "not_found",
                    content: "Universal Commerce Protocol endpoints are currently disabled.",
                    severity: "unrecoverable",
                    continueUrl: origin);
            }

            var (version, _, versionError) = await NegotiateProtocolVersionAsync(origin);
            if (versionError != null)
                return versionError;

            var authError = ValidateApiKeyIfRequired(version, origin);
            if (authError != null)
                return authError;

            var store = await _storeContext.GetCurrentStoreAsync();
            var storeId = store?.Id ?? 0;

            var (cartCustomer, expiresAtUtc, lookupError) = await LoadActiveUcpCartAsync(id, storeId, version, origin);
            if (lookupError != null)
                return lookupError;

            var response = await BuildCartResponseAsync(cartCustomer!, id, storeId, version, origin, expiresAtUtc, messages: null);
            return Ok(response);
        }

        [HttpPut]
        [Route("api/ucp/v1/carts/{id}")]
        [Route("api/ucp/2026-04-08/carts/{id}")]
        public async Task<IActionResult> UpdateCart(string id, [FromBody] UcpCartRequest? request)
        {
            EchoUcpHeaders();
            var origin = await GetCanonicalOriginAsync();

            if (!_ucpSettings.Enabled)
            {
                return BuildUcpErrorResult(
                    StatusCodes.Status404NotFound,
                    _ucpSettings.GetEffectiveProtocolVersion(),
                    code: "not_found",
                    content: "Universal Commerce Protocol endpoints are currently disabled.",
                    severity: "unrecoverable",
                    continueUrl: origin);
            }

            var (version, _, versionError) = await NegotiateProtocolVersionAsync(origin);
            if (versionError != null)
                return versionError;

            var authError = ValidateApiKeyIfRequired(version, origin);
            if (authError != null)
                return authError;

            var validationError = ValidateCartRequest(request, version, origin);
            if (validationError != null)
                return validationError;

            var store = await _storeContext.GetCurrentStoreAsync();
            var storeId = store?.Id ?? 0;

            var (cartCustomer, _, lookupError) = await LoadActiveUcpCartAsync(id, storeId, version, origin);
            if (lookupError != null)
                return lookupError;

            var (resolvedItems, messages) = await ResolveRequestedLineItemsAsync(request!.LineItems!);
            if (resolvedItems.Count == 0)
            {
                return Ok(new UcpErrorResponse
                {
                    Ucp = BuildUcpEnvelope(version, status: "error"),
                    Messages = messages,
                    ContinueUrl = $"{origin}/ucp/cart/{id}"
                });
            }

            // Full replacement of cart line items per UCP PUT /carts/{id}
            var existingItems = await _shoppingCartService.GetShoppingCartAsync(cartCustomer!, ShoppingCartType.ShoppingCart, storeId);
            foreach (var existing in existingItems)
            {
                await _shoppingCartService.DeleteShoppingCartItemAsync(existing, resetCheckoutData: false);
            }

            var addWarnings = await PopulateCustomerCartAsync(cartCustomer!, storeId, resolvedItems);
            messages.AddRange(addWarnings);

            var expiresAtUtc = DateTime.UtcNow.AddHours(_ucpSettings.CartExpirationHours > 0 ? _ucpSettings.CartExpirationHours : 24);
            await _genericAttributeService.SaveAttributeAsync(cartCustomer!, UcpCartExpiresAtAttributeKey, expiresAtUtc.ToString("O"), storeId);

            var response = await BuildCartResponseAsync(cartCustomer!, id, storeId, version, origin, expiresAtUtc, messages);

            await _logger.LogAgentActivityAsync(
                activityType: "CartUpdated",
                sku: string.Join(",", resolvedItems.Select(x => x.Sku)),
                message: $"Updated UCP cart {id} (version {version}) with {resolvedItems.Count} line item(s).",
                customer: cartCustomer);

            return Ok(response);
        }

        [HttpPost]
        [Route("api/ucp/v1/carts/{id}/cancel")]
        [Route("api/ucp/2026-04-08/carts/{id}/cancel")]
        public async Task<IActionResult> CancelCart(string id)
        {
            EchoUcpHeaders();
            var origin = await GetCanonicalOriginAsync();

            if (!_ucpSettings.Enabled)
            {
                return BuildUcpErrorResult(
                    StatusCodes.Status404NotFound,
                    _ucpSettings.GetEffectiveProtocolVersion(),
                    code: "not_found",
                    content: "Universal Commerce Protocol endpoints are currently disabled.",
                    severity: "unrecoverable",
                    continueUrl: origin);
            }

            var (version, _, versionError) = await NegotiateProtocolVersionAsync(origin);
            if (versionError != null)
                return versionError;

            var authError = ValidateApiKeyIfRequired(version, origin);
            if (authError != null)
                return authError;

            var store = await _storeContext.GetCurrentStoreAsync();
            var storeId = store?.Id ?? 0;

            var (cartCustomer, _, lookupError) = await LoadActiveUcpCartAsync(id, storeId, version, origin);
            if (lookupError != null)
                return lookupError;

            var existingItems = await _shoppingCartService.GetShoppingCartAsync(cartCustomer!, ShoppingCartType.ShoppingCart, storeId);
            foreach (var existing in existingItems)
            {
                await _shoppingCartService.DeleteShoppingCartItemAsync(existing, resetCheckoutData: false);
            }

            await _genericAttributeService.SaveAttributeAsync(cartCustomer!, UcpCartStatusAttributeKey, CartStatusCanceled, storeId);

            await _logger.LogAgentActivityAsync(
                activityType: "CartCanceled",
                sku: "N/A",
                message: $"Canceled UCP cart {id}.",
                customer: cartCustomer);

            var currency = await GetStoreCurrencyCodeAsync();
            return Ok(new UcpCartResponse
            {
                Ucp = BuildUcpEnvelope(version),
                Id = id,
                Status = CartStatusCanceled,
                LineItems = new List<UcpCartLineItem>(),
                Currency = currency,
                Totals = new List<UcpTotal>
                {
                    new() { Type = "subtotal", Amount = 0 },
                    new() { Type = "total", Amount = 0 }
                }
            });
        }

        #endregion

        #region Storefront Cart Handoff (continue_url)

        [HttpGet]
        [DisableRateLimiting]
        public async Task<IActionResult> ContinueCart(string id)
        {
            var origin = await GetCanonicalOriginAsync();

            if (!_ucpSettings.Enabled || !TryParseCartId(id, out var customerGuid))
                return Redirect($"{origin}/cart");

            var store = await _storeContext.GetCurrentStoreAsync();
            var storeId = store?.Id ?? 0;

            var ucpCustomer = await _customerService.GetCustomerByGuidAsync(customerGuid);
            if (ucpCustomer == null)
                return Redirect($"{origin}/cart");

            var status = await _genericAttributeService.GetAttributeAsync<string>(ucpCustomer, UcpCartStatusAttributeKey, storeId);
            var expiresRaw = await _genericAttributeService.GetAttributeAsync<string>(ucpCustomer, UcpCartExpiresAtAttributeKey, storeId);

            if (!string.Equals(status, CartStatusActive, StringComparison.OrdinalIgnoreCase) || IsExpired(expiresRaw))
                return Redirect($"{origin}/cart");

            var ucpItems = await _shoppingCartService.GetShoppingCartAsync(ucpCustomer, ShoppingCartType.ShoppingCart, storeId);
            if (ucpItems.Count == 0)
                return Redirect($"{origin}/cart");

            var visitor = await _workContext.GetCurrentCustomerAsync();
            if (visitor != null && visitor.Id != ucpCustomer.Id)
            {
                var visitorCart = await _shoppingCartService.GetShoppingCartAsync(visitor, ShoppingCartType.ShoppingCart, storeId);

                foreach (var item in ucpItems)
                {
                    var product = await _productService.GetProductByIdAsync(item.ProductId);
                    if (product == null || product.Deleted || !product.Published)
                        continue;

                    // Keep handoff idempotent across double-clicks / browser refreshes
                    var alreadyInCart = await _shoppingCartService.FindShoppingCartItemInTheCartAsync(
                        visitorCart,
                        ShoppingCartType.ShoppingCart,
                        product,
                        item.AttributesXml ?? string.Empty);

                    if (alreadyInCart == null)
                    {
                        await _shoppingCartService.AddToCartAsync(
                            customer: visitor,
                            product: product,
                            shoppingCartType: ShoppingCartType.ShoppingCart,
                            storeId: storeId,
                            attributesXml: item.AttributesXml,
                            quantity: item.Quantity,
                            addRequiredProducts: true);
                    }
                }
            }

            return Redirect($"{origin}/cart");
        }

        #endregion

        #region Catch-All UCP 404 Handler

        /// <summary>
        /// Ensures any unmatched request under /api/ucp/* returns a structured UCP 404 JSON error
        /// instead of falling through to nopCommerce's UsePageNotFound / CommonController antiforgery check (bare 400).
        /// </summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")]
        [Route("api/ucp/{**slug}", Order = int.MaxValue)]
        public async Task<IActionResult> HandleNotFound(string? slug)
        {
            EchoUcpHeaders();
            var version = _ucpSettings.GetEffectiveProtocolVersion();
            var origin = await GetCanonicalOriginAsync();

            return BuildUcpErrorResult(
                StatusCodes.Status404NotFound,
                version,
                code: "not_found",
                content: $"UCP endpoint '/api/ucp/{slug}' does not exist.",
                severity: "unrecoverable",
                continueUrl: $"{origin}/");
        }

        #endregion

        #region Helpers

        private IActionResult? ValidateApiKeyIfRequired(string version, string origin)
        {
            if (!_ucpSettings.RequireApiKey)
                return null;

            var expectedKey = string.IsNullOrWhiteSpace(_ucpSettings.EncryptedApiKey)
                ? string.Empty
                : _encryptionService.DecryptText(_ucpSettings.EncryptedApiKey)?.Trim() ?? string.Empty;

            var providedKey = Request != null && Request.Headers.TryGetValue("X-API-Key", out var headerVal)
                ? headerVal.ToString().Trim()
                : string.Empty;

            var isValid = !string.IsNullOrEmpty(expectedKey) &&
                          !string.IsNullOrEmpty(providedKey) &&
                          ConstantTimeEquals(providedKey, expectedKey);

            if (isValid)
                return null;

            if (Response != null)
            {
                Response.Headers["WWW-Authenticate"] = "ApiKey realm=\"ucp\"";
            }

            return BuildUcpErrorResult(
                StatusCodes.Status401Unauthorized,
                version,
                code: "unauthorized",
                content: "A valid 'X-API-Key' header is required.",
                severity: "unrecoverable",
                continueUrl: $"{origin}/");
        }

        private static bool ConstantTimeEquals(string a, string b)
        {
            var bytesA = Encoding.UTF8.GetBytes(a);
            var bytesB = Encoding.UTF8.GetBytes(b);
            return CryptographicOperations.FixedTimeEquals(bytesA, bytesB);
        }

        private IActionResult? ValidateCartRequest(UcpCartRequest? request, string version, string origin)
        {
            if (!ModelState.IsValid || request == null)
            {
                return BuildUcpErrorResult(
                    StatusCodes.Status400BadRequest,
                    version,
                    code: "invalid_request",
                    content: "Request body must be valid JSON conforming to the UCP cart schema.",
                    severity: "recoverable",
                    path: "$",
                    continueUrl: $"{origin}/cart");
            }

            if (request.LineItems == null || request.LineItems.Count == 0)
            {
                return BuildUcpErrorResult(
                    StatusCodes.Status400BadRequest,
                    version,
                    code: "invalid_request",
                    content: "At least one line item is required in 'line_items'.",
                    severity: "recoverable",
                    path: "$.line_items",
                    continueUrl: $"{origin}/cart");
            }

            for (var i = 0; i < request.LineItems.Count; i++)
            {
                var li = request.LineItems[i];
                if (li == null || li.Item == null || string.IsNullOrWhiteSpace(li.Item.Id))
                {
                    return BuildUcpErrorResult(
                        StatusCodes.Status400BadRequest,
                        version,
                        code: "invalid_request",
                        content: $"Line item at index {i} is missing a valid 'item.id'.",
                        severity: "recoverable",
                        path: $"$.line_items[{i}].item.id",
                        continueUrl: $"{origin}/cart");
                }

                if (li.Quantity <= 0)
                {
                    return BuildUcpErrorResult(
                        StatusCodes.Status400BadRequest,
                        version,
                        code: "invalid_request",
                        content: $"Line item at index {i} must have a quantity greater than zero.",
                        severity: "recoverable",
                        path: $"$.line_items[{i}].quantity",
                        continueUrl: $"{origin}/cart");
                }
            }

            return null;
        }

        private async Task<(List<ResolvedCartLine> Resolved, List<UcpMessage> Messages)> ResolveRequestedLineItemsAsync(
            IList<UcpCartLineItemInput> requestedItems)
        {
            var resolved = new List<ResolvedCartLine>();
            var messages = new List<UcpMessage>();

            for (var i = 0; i < requestedItems.Count; i++)
            {
                var input = requestedItems[i];
                var itemId = input.Item!.Id!.Trim();
                var path = $"$.line_items[{i}]";

                Product? product = await _productService.GetProductBySkuAsync(itemId);
                ProductAttributeCombination? combination = null;

                if (product == null)
                {
                    combination = await _productAttributeService.GetProductAttributeCombinationBySkuAsync(itemId);
                    if (combination != null)
                        product = await _productService.GetProductByIdAsync(combination.ProductId);
                }

                if (product == null || product.Deleted || !product.Published || product.DisableBuyButton)
                {
                    messages.Add(new UcpMessage
                    {
                        Type = "error",
                        Code = "not_found",
                        Path = path,
                        Content = $"Item '{itemId}' is not available.",
                        Severity = "unrecoverable"
                    });
                    continue;
                }

                if (!IsStockAvailable(product, combination, input.Quantity))
                {
                    messages.Add(new UcpMessage
                    {
                        Type = "error",
                        Code = "out_of_stock",
                        Path = path,
                        Content = $"Item '{product.Name}' ({itemId}) does not have sufficient stock for quantity {input.Quantity}.",
                        Severity = "unrecoverable"
                    });
                    continue;
                }

                if (product.OrderMinimumQuantity > 1 && input.Quantity < product.OrderMinimumQuantity)
                {
                    messages.Add(new UcpMessage
                    {
                        Type = "error",
                        Code = "quantity_below_minimum",
                        Path = path,
                        Content = $"Minimum order quantity for '{product.Name}' is {product.OrderMinimumQuantity}.",
                        Severity = "recoverable"
                    });
                    continue;
                }

                if (product.OrderMaximumQuantity > 0 && input.Quantity > product.OrderMaximumQuantity)
                {
                    messages.Add(new UcpMessage
                    {
                        Type = "error",
                        Code = "quantity_exceeds_maximum",
                        Path = path,
                        Content = $"Maximum order quantity for '{product.Name}' is {product.OrderMaximumQuantity}.",
                        Severity = "recoverable"
                    });
                    continue;
                }

                resolved.Add(new ResolvedCartLine(
                    RequestedLineId: input.Id,
                    Sku: itemId,
                    Product: product,
                    Combination: combination,
                    Quantity: input.Quantity));
            }

            return (resolved, messages);
        }

        private async Task<List<UcpMessage>> PopulateCustomerCartAsync(
            Customer cartCustomer,
            int storeId,
            List<ResolvedCartLine> resolvedItems)
        {
            var warnings = new List<UcpMessage>();

            for (var i = 0; i < resolvedItems.Count; i++)
            {
                var line = resolvedItems[i];
                var nopWarnings = await _shoppingCartService.AddToCartAsync(
                    customer: cartCustomer,
                    product: line.Product,
                    shoppingCartType: ShoppingCartType.ShoppingCart,
                    storeId: storeId,
                    attributesXml: line.Combination?.AttributesXml,
                    quantity: line.Quantity,
                    addRequiredProducts: true);

                if (nopWarnings != null && nopWarnings.Count > 0)
                {
                    foreach (var warning in nopWarnings)
                    {
                        warnings.Add(new UcpMessage
                        {
                            Type = "warning",
                            Code = "item_warning",
                            Path = $"$.line_items[{i}]",
                            Content = warning
                        });
                    }
                }
            }

            return warnings;
        }

        private async Task<(Customer? Customer, DateTime? ExpiresAtUtc, IActionResult? ErrorResult)> LoadActiveUcpCartAsync(
            string cartId,
            int storeId,
            string version,
            string origin)
        {
            if (!TryParseCartId(cartId, out var customerGuid))
            {
                return (null, null, BuildUcpErrorResult(
                    StatusCodes.Status404NotFound,
                    version,
                    code: "not_found",
                    content: $"Cart '{cartId}' was not found.",
                    severity: "unrecoverable",
                    continueUrl: $"{origin}/cart"));
            }

            var cartCustomer = await _customerService.GetCustomerByGuidAsync(customerGuid);
            if (cartCustomer == null)
            {
                return (null, null, BuildUcpErrorResult(
                    StatusCodes.Status404NotFound,
                    version,
                    code: "not_found",
                    content: $"Cart '{cartId}' was not found.",
                    severity: "unrecoverable",
                    continueUrl: $"{origin}/cart"));
            }

            var status = await _genericAttributeService.GetAttributeAsync<string>(cartCustomer, UcpCartStatusAttributeKey, storeId);
            if (!string.Equals(status, CartStatusActive, StringComparison.OrdinalIgnoreCase))
            {
                return (null, null, BuildUcpErrorResult(
                    StatusCodes.Status404NotFound,
                    version,
                    code: "not_found",
                    content: $"Cart '{cartId}' is no longer active.",
                    severity: "unrecoverable",
                    continueUrl: $"{origin}/cart"));
            }

            var expiresRaw = await _genericAttributeService.GetAttributeAsync<string>(cartCustomer, UcpCartExpiresAtAttributeKey, storeId);
            if (IsExpired(expiresRaw, out var parsedExpiry))
            {
                return (null, null, BuildUcpErrorResult(
                    StatusCodes.Status404NotFound,
                    version,
                    code: "not_found",
                    content: $"Cart '{cartId}' has expired.",
                    severity: "unrecoverable",
                    continueUrl: $"{origin}/cart"));
            }

            return (cartCustomer, parsedExpiry, null);
        }

        private async Task<UcpCartResponse> BuildCartResponseAsync(
            Customer cartCustomer,
            string cartId,
            int storeId,
            string version,
            string origin,
            DateTime? expiresAtUtc,
            List<UcpMessage>? messages)
        {
            var cartItems = await _shoppingCartService.GetShoppingCartAsync(cartCustomer, ShoppingCartType.ShoppingCart, storeId)
                            ?? new List<ShoppingCartItem>();

            var responseItems = new List<UcpCartLineItem>();
            long computedSubtotalMinor = 0;

            for (var i = 0; i < cartItems.Count; i++)
            {
                var sci = cartItems[i];
                var product = await _productService.GetProductByIdAsync(sci.ProductId);
                if (product == null)
                    continue;

                var unitBasePrice = product.Price;
                var sku = !string.IsNullOrWhiteSpace(product.Sku) ? product.Sku : product.Id.ToString(CultureInfo.InvariantCulture);

                if (!string.IsNullOrWhiteSpace(sci.AttributesXml))
                {
                    var combo = await _productAttributeParser.FindProductAttributeCombinationAsync(product, sci.AttributesXml);
                    if (combo != null)
                    {
                        if (!string.IsNullOrWhiteSpace(combo.Sku))
                            sku = combo.Sku;
                        if (combo.OverriddenPrice.HasValue)
                            unitBasePrice = combo.OverriddenPrice.Value;
                    }
                }

                var (unitPriceInclTax, _) = await _taxService.GetProductPriceAsync(
                    product,
                    unitBasePrice,
                    includingTax: true,
                    customer: cartCustomer);

                var effectiveUnitPrice = unitPriceInclTax > 0m || unitBasePrice == 0m
                    ? unitPriceInclTax
                    : unitBasePrice;

                var unitPriceMinor = ToMinorUnits(effectiveUnitPrice);
                var lineTotalMinor = unitPriceMinor * sci.Quantity;
                computedSubtotalMinor += lineTotalMinor;

                responseItems.Add(new UcpCartLineItem
                {
                    Id = $"li_{i + 1}",
                    Item = new UcpCartItem
                    {
                        Id = sku,
                        Title = product.Name ?? sku,
                        Price = unitPriceMinor
                    },
                    Quantity = sci.Quantity,
                    Totals = new List<UcpTotal>
                    {
                        new() { Type = "subtotal", Amount = lineTotalMinor },
                        new() { Type = "total", Amount = lineTotalMinor }
                    }
                });
            }

            long subtotalMinor = computedSubtotalMinor;
            long discountMinor = 0;

            if (cartItems.Count > 0)
            {
                var (discountAmount, _, subTotalWithoutDiscount, _, _) =
                    await _orderTotalCalculationService.GetShoppingCartSubTotalAsync(cartItems, includingTax: true);

                if (subTotalWithoutDiscount > 0m)
                    subtotalMinor = ToMinorUnits(subTotalWithoutDiscount);

                if (discountAmount > 0m)
                    discountMinor = ToMinorUnits(discountAmount);
            }

            var totalMinor = Math.Max(0, subtotalMinor - discountMinor);
            var totals = new List<UcpTotal>
            {
                new() { Type = "subtotal", Amount = subtotalMinor }
            };

            if (discountMinor > 0)
            {
                totals.Add(new UcpTotal { Type = "discount", Amount = -discountMinor });
            }

            totals.Add(new UcpTotal { Type = "total", Amount = totalMinor });

            var currency = await GetStoreCurrencyCodeAsync();

            return new UcpCartResponse
            {
                Ucp = BuildUcpEnvelope(version),
                Id = cartId,
                LineItems = responseItems,
                Currency = currency,
                Totals = totals,
                Messages = messages != null && messages.Count > 0 ? messages : null,
                ContinueUrl = $"{origin}/ucp/cart/{cartId}",
                ExpiresAt = expiresAtUtc?.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
            };
        }

        private static bool IsStockAvailable(Product product, ProductAttributeCombination? combination, int requestedQuantity)
        {
            if (product.ManageInventoryMethod == ManageInventoryMethod.DontManageStock)
                return true;

            if (product.ManageInventoryMethod == ManageInventoryMethod.ManageStockByAttributes && combination != null)
                return combination.AllowOutOfStockOrders || combination.StockQuantity >= requestedQuantity;

            return product.BackorderMode != BackorderMode.NoBackorders || product.StockQuantity >= requestedQuantity;
        }

        private async Task<string> GetCanonicalOriginAsync()
        {
            string scheme;
            string host;
            int? port = null;

            var store = await _storeContext.GetCurrentStoreAsync();
            if (!string.IsNullOrWhiteSpace(store?.Url) &&
                Uri.TryCreate(store.Url.Trim(), UriKind.Absolute, out var storeUri))
            {
                scheme = store.SslEnabled ? Uri.UriSchemeHttps : storeUri.Scheme;
                host = storeUri.Host;
                if (!storeUri.IsDefaultPort)
                    port = storeUri.Port;
            }
            else if (Request != null && Request.Host.HasValue)
            {
                scheme = string.IsNullOrWhiteSpace(Request.Scheme) ? Uri.UriSchemeHttps : Request.Scheme;
                host = Request.Host.Host;
                port = Request.Host.Port;
            }
            else
            {
                return "https://www.rosecottagecroft.co.uk";
            }

            // Apply nopCommerce WWW canonicalization rule (skip localhost and Azure default hostnames)
            var isLocalOrAzure = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                                 host.EndsWith(".azurewebsites.net", StringComparison.OrdinalIgnoreCase) ||
                                 System.Net.IPAddress.TryParse(host, out _);

            if (!isLocalOrAzure)
            {
                if (_seoSettings.WwwRequirement == WwwRequirement.WithWww &&
                    !host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
                {
                    host = $"www.{host}";
                }
                else if (_seoSettings.WwwRequirement == WwwRequirement.WithoutWww &&
                         host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
                {
                    host = host[4..];
                }
            }

            var isDefaultPort = !port.HasValue ||
                                (scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) && port == 443) ||
                                (scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && port == 80);

            return isDefaultPort ? $"{scheme}://{host}" : $"{scheme}://{host}:{port}";
        }

        private async Task<string> GetStoreCurrencyCodeAsync()
        {
            if (_currencySettings.PrimaryStoreCurrencyId > 0)
            {
                var currency = await _currencyService.GetCurrencyByIdAsync(_currencySettings.PrimaryStoreCurrencyId);
                if (!string.IsNullOrWhiteSpace(currency?.CurrencyCode))
                    return currency.CurrencyCode.ToUpperInvariant();
            }

            return "GBP";
        }

        private void EchoUcpHeaders()
        {
            if (Request == null || Response == null)
                return;

            if (Request.Headers.TryGetValue("Request-Id", out var requestId) && !string.IsNullOrWhiteSpace(requestId))
                Response.Headers["Request-Id"] = requestId.ToString();

            if (Request.Headers.TryGetValue("Idempotency-Key", out var idempotencyKey) && !string.IsNullOrWhiteSpace(idempotencyKey))
                Response.Headers["Idempotency-Key"] = idempotencyKey.ToString();
        }

        private static UcpEnvelope BuildUcpEnvelope(string version, string? status = null)
        {
            return new UcpEnvelope
            {
                Version = version,
                Status = status,
                Capabilities = new Dictionary<string, List<UcpCapabilityRef>>
                {
                    [CartCapabilityName] = new List<UcpCapabilityRef>
                    {
                        new() { Version = version }
                    }
                }
            };
        }

        private IActionResult BuildUcpErrorResult(
            int statusCode,
            string version,
            string code,
            string content,
            string severity,
            string? path = null,
            string? continueUrl = null)
        {
            var payload = new UcpErrorResponse
            {
                Ucp = BuildUcpEnvelope(version, status: "error"),
                Messages = new List<UcpMessage>
                {
                    new()
                    {
                        Type = "error",
                        Code = code,
                        Content = content,
                        Severity = severity,
                        Path = path
                    }
                },
                ContinueUrl = continueUrl
            };

            return StatusCode(statusCode, payload);
        }

        private static string FormatCartId(Guid customerGuid) => $"{CartIdPrefix}{customerGuid:N}";

        private static bool TryParseCartId(string? cartId, out Guid customerGuid)
        {
            customerGuid = Guid.Empty;
            if (string.IsNullOrWhiteSpace(cartId) || !cartId.StartsWith(CartIdPrefix, StringComparison.OrdinalIgnoreCase))
                return false;

            return Guid.TryParseExact(cartId[CartIdPrefix.Length..], "N", out customerGuid);
        }

        private static bool IsExpired(string? expiresAtIso) => IsExpired(expiresAtIso, out _);

        private static bool IsExpired(string? expiresAtIso, out DateTime? parsedUtc)
        {
            parsedUtc = null;
            if (string.IsNullOrWhiteSpace(expiresAtIso))
                return false;

            if (!DateTime.TryParse(expiresAtIso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt))
                return false;

            parsedUtc = dt;
            return dt <= DateTime.UtcNow;
        }

        private List<string> GetSupportedProtocolVersions()
        {
            var primary = _ucpSettings.GetEffectiveProtocolVersion();
            var versions = new List<string> { primary };
            if (!versions.Contains(LegacyCartProtocolVersion, StringComparer.Ordinal) &&
                string.CompareOrdinal(primary, LegacyCartProtocolVersion) > 0)
            {
                versions.Add(LegacyCartProtocolVersion);
            }

            // Descending order (newest first) for highest-common-version negotiation
            versions.Sort((a, b) => string.CompareOrdinal(b, a));
            return versions;
        }

        private async Task<(string Version, string ApiBasePath, IActionResult? ErrorResult)> NegotiateProtocolVersionAsync(string origin)
        {
            var primaryVersion = _ucpSettings.GetEffectiveProtocolVersion();
            var supportedVersions = GetSupportedProtocolVersions();

            // 1. Version-pinned route (e.g. /api/ucp/2026-04-08/carts) advertised by the supported_versions leaf
            var path = Request?.Path.Value ?? string.Empty;
            if (path.StartsWith($"/api/ucp/{LegacyCartProtocolVersion}/", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(path, $"/api/ucp/{LegacyCartProtocolVersion}", StringComparison.OrdinalIgnoreCase))
            {
                return (LegacyCartProtocolVersion, $"/api/ucp/{LegacyCartProtocolVersion}", null);
            }

            // 2. UCP-Agent header profile version negotiation (e.g. UCP-Agent: profile="https://...")
            string? platformVersion = null;
            if (Request != null &&
                Request.Headers.TryGetValue("UCP-Agent", out var ucpAgentHeader) &&
                !string.IsNullOrWhiteSpace(ucpAgentHeader))
            {
                platformVersion = await _platformVersionResolver.ResolvePlatformVersionAsync(
                    ucpAgentHeader.ToString(),
                    HttpContext?.RequestAborted ?? default);
            }

            if (string.IsNullOrWhiteSpace(platformVersion))
            {
                return (primaryVersion, "/api/ucp/v1", null);
            }

            // Pick the highest supported version <= platformVersion
            var negotiated = supportedVersions.FirstOrDefault(v => string.CompareOrdinal(v, platformVersion) <= 0);
            if (negotiated == null)
            {
                var error = BuildUcpErrorResult(
                    StatusCodes.Status422UnprocessableEntity,
                    primaryVersion,
                    code: "version_unsupported",
                    content: $"Protocol version '{platformVersion}' is not supported. Supported versions: {string.Join(", ", supportedVersions)}.",
                    severity: "unrecoverable",
                    continueUrl: $"{origin}/");
                return (primaryVersion, "/api/ucp/v1", error);
            }

            return (negotiated, "/api/ucp/v1", null);
        }

        private DateTime GetManifestLastModifiedUtc()
        {
            DateTime raw;
            if (_ucpSettings.ManifestLastModifiedUtc.HasValue)
            {
                raw = DateTime.SpecifyKind(_ucpSettings.ManifestLastModifiedUtc.Value, DateTimeKind.Utc);
            }
            else
            {
                var assemblyLocation = typeof(UcpApiController).Assembly.Location;
                raw = !string.IsNullOrEmpty(assemblyLocation) && System.IO.File.Exists(assemblyLocation)
                    ? System.IO.File.GetLastWriteTimeUtc(assemblyLocation)
                    : new DateTime(2026, 8, 25, 0, 0, 0, DateTimeKind.Utc);
            }

            // Truncate to whole seconds to match RFC 1123 HTTP-date precision
            return new DateTime(raw.Year, raw.Month, raw.Day, raw.Hour, raw.Minute, raw.Second, DateTimeKind.Utc);
        }

        private static string ComputeStrongETag(string content)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(content));
            return $"\"{Convert.ToHexString(hash).ToLowerInvariant()}\"";
        }

        private bool IsNotModified(string currentETag, DateTime lastModifiedUtc)
        {
            if (Request == null)
                return false;

            if (Request.Headers.TryGetValue("If-None-Match", out var ifNoneMatchValues) &&
                !string.IsNullOrWhiteSpace(ifNoneMatchValues))
            {
                var currentUnquoted = StripWeakPrefix(currentETag);
                foreach (var rawHeader in ifNoneMatchValues)
                {
                    if (string.IsNullOrWhiteSpace(rawHeader))
                        continue;

                    foreach (var candidate in rawHeader.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var trimmed = candidate.Trim();
                        if (trimmed == "*" || string.Equals(StripWeakPrefix(trimmed), currentUnquoted, StringComparison.Ordinal))
                            return true;
                    }
                }

                // RFC 9110 §13.1.3: ignore If-Modified-Since when If-None-Match is present
                return false;
            }

            if (Request.Headers.TryGetValue("If-Modified-Since", out var ifModifiedSinceRaw) &&
                DateTimeOffset.TryParse(ifModifiedSinceRaw.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var ifModifiedSince))
            {
                return lastModifiedUtc <= ifModifiedSince.UtcDateTime;
            }

            return false;
        }

        private static string StripWeakPrefix(string etag)
        {
            var trimmed = etag.Trim();
            return trimmed.StartsWith("W/", StringComparison.OrdinalIgnoreCase) ? trimmed[2..].Trim() : trimmed;
        }

        [NonAction]
        public static List<Dictionary<string, object>>? TryParsePublicKeys(string? rawJson)
        {
            if (string.IsNullOrWhiteSpace(rawJson))
                return null;

            try
            {
                var keys = Newtonsoft.Json.JsonConvert.DeserializeObject<List<Dictionary<string, object>>>(rawJson);
                if (keys == null || keys.Count == 0)
                    return null;

                foreach (var key in keys)
                {
                    if (key == null)
                        return null;

                    // Reject private key material ("d") and require basic JWK metadata ("kty", "kid")
                    var hasKty = key.TryGetValue("kty", out var kty) && !string.IsNullOrWhiteSpace(kty?.ToString());
                    var hasKid = key.TryGetValue("kid", out var kid) && !string.IsNullOrWhiteSpace(kid?.ToString());
                    var hasPrivateParam = key.Keys.Any(k => string.Equals(k, "d", StringComparison.OrdinalIgnoreCase));
                    if (!hasKty || !hasKid || hasPrivateParam)
                        return null;
                }

                return keys;
            }
            catch
            {
                return null;
            }
        }

        private static long ToMinorUnits(decimal amount) =>
            (long)Math.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);

        private sealed record ResolvedCartLine(
            string? RequestedLineId,
            string Sku,
            Product Product,
            ProductAttributeCombination? Combination,
            int Quantity);

        #endregion
    }
}
