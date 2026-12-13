using Microsoft.AspNetCore.Mvc;
using Nop.Core;
using Nop.Core.Domain;
using Nop.Core.Domain.Customers;
using Nop.Core.Http;
using Nop.Services.Common;
using Nop.Web.Framework.Components;

namespace Nop.Web.Components;

public partial class EuCookieLawViewComponent : NopViewComponent
{
    protected readonly IGenericAttributeService _genericAttributeService;
    protected readonly IStoreContext _storeContext;
    protected readonly IWorkContext _workContext;
    protected readonly StoreInformationSettings _storeInformationSettings;

    public EuCookieLawViewComponent(IGenericAttributeService genericAttributeService,
        IStoreContext storeContext,
        IWorkContext workContext,
        StoreInformationSettings storeInformationSettings)
    {
        _genericAttributeService = genericAttributeService;
        _storeContext = storeContext;
        _workContext = workContext;
        _storeInformationSettings = storeInformationSettings;
    }

    protected virtual bool IsCartOrCheckoutPage()
    {
        var routeValues = ViewContext?.RouteData?.Values;
        if (routeValues == null)
            return false;

        var controller = routeValues["controller"]?.ToString();
        var action = routeValues["action"]?.ToString();

        // Standard checkout pages (Index, OnePageCheckout, BillingAddress, ShippingAddress, ShippingMethod, PaymentMethod, PaymentInfo, Confirm, Completed, etc.)
        if (string.Equals(controller, "Checkout", StringComparison.OrdinalIgnoreCase))
            return true;

        // Shopping cart pages (Cart, CustomerCart) — keep Wishlist / EmailWishlist unaffected
        if (string.Equals(controller, "ShoppingCart", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(action, "Cart", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(action, "CustomerCart", StringComparison.OrdinalIgnoreCase)))
            return true;

        // Guest checkout login step (/login/checkoutasguest or /login?checkoutAsGuest=true)
        if (string.Equals(controller, "Customer", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(action, "Login", StringComparison.OrdinalIgnoreCase))
        {
            if (routeValues.TryGetValue("checkoutAsGuest", out var routeCheckoutAsGuest) &&
                bool.TryParse(routeCheckoutAsGuest?.ToString(), out var isRouteCheckoutAsGuest) &&
                isRouteCheckoutAsGuest)
                return true;

            var queryCheckoutAsGuest = HttpContext?.Request?.Query["checkoutAsGuest"].ToString();
            if (bool.TryParse(queryCheckoutAsGuest, out var isQueryCheckoutAsGuest) && isQueryCheckoutAsGuest)
                return true;
        }

        // PayPal Commerce checkout pages (/paypal/payment-info, /paypal/confirm-order)
        if (string.Equals(controller, "PayPalCommercePublic", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(action, "PluginPaymentInfo", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(action, "ConfirmOrder", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(action, "ConfirmOrderPost", StringComparison.OrdinalIgnoreCase)))
            return true;

        // Shopify Checkout pages
        if (string.Equals(controller, "ShopifyCheckout", StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (!_storeInformationSettings.DisplayEuCookieLawWarning)
            //disabled
            return Content("");

        //suppress on cart and checkout pages to keep the purchase flow unobstructed
        if (IsCartOrCheckoutPage())
            return Content("");

        //ignore search engines because some pages could be indexed with the EU cookie as description
        var customer = await _workContext.GetCurrentCustomerAsync();
        if (customer.IsSearchEngineAccount())
            return Content("");

        var store = await _storeContext.GetCurrentStoreAsync();

        if (await _genericAttributeService.GetAttributeAsync<bool>(customer, NopCustomerDefaults.EuCookieLawAcceptedAttribute, store.Id))
            //already accepted
            return Content("");

        //ignore notification?
        //right now it's used during logout so popup window is not displayed twice
        if (TempData[$"{NopCookieDefaults.Prefix}{NopCookieDefaults.IgnoreEuCookieLawWarning}"] != null && Convert.ToBoolean(TempData[$"{NopCookieDefaults.Prefix}{NopCookieDefaults.IgnoreEuCookieLawWarning}"]))
            return Content("");

        return await ViewAsync();
    }
}