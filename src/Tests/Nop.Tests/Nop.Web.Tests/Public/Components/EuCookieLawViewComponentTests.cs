using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Moq;
using Nop.Core;
using Nop.Core.Domain;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Stores;
using Nop.Services.Common;
using Nop.Web.Components;
using NUnit.Framework;

namespace Nop.Tests.Nop.Web.Tests.Public.Components;

[TestFixture]
public class EuCookieLawViewComponentTests
{
    private EuCookieLawViewComponent CreateComponent(
        string controller,
        string action,
        bool displayWarning = true,
        object routeCheckoutAsGuest = null,
        string queryString = null)
    {
        var genericAttributeService = new Mock<IGenericAttributeService>();
        genericAttributeService
            .Setup(s => s.GetAttributeAsync<bool>(It.IsAny<Customer>(), NopCustomerDefaults.EuCookieLawAcceptedAttribute, It.IsAny<int>(), It.IsAny<bool>()))
            .ReturnsAsync(false);

        var storeContext = new Mock<IStoreContext>();
        storeContext.Setup(s => s.GetCurrentStoreAsync()).ReturnsAsync(new Store { Id = 1 });

        var workContext = new Mock<IWorkContext>();
        workContext.Setup(w => w.GetCurrentCustomerAsync()).ReturnsAsync(new Customer { Id = 1 });

        var settings = new StoreInformationSettings { DisplayEuCookieLawWarning = displayWarning };

        var component = new EuCookieLawViewComponent(
            genericAttributeService.Object,
            storeContext.Object,
            workContext.Object,
            settings);

        var httpContext = new DefaultHttpContext();
        if (!string.IsNullOrEmpty(queryString))
            httpContext.Request.QueryString = new QueryString(queryString);

        var routeData = new RouteData();
        if (controller != null)
            routeData.Values["controller"] = controller;
        if (action != null)
            routeData.Values["action"] = action;
        if (routeCheckoutAsGuest != null)
            routeData.Values["checkoutAsGuest"] = routeCheckoutAsGuest;

        var tempData = new TempDataDictionary(httpContext, Mock.Of<ITempDataProvider>());
        var viewContext = new ViewContext
        {
            HttpContext = httpContext,
            RouteData = routeData,
            TempData = tempData
        };

        component.ViewComponentContext = new ViewComponentContext
        {
            ViewContext = viewContext
        };

        return component;
    }

    [TestCase("ShoppingCart", "Cart")]
    [TestCase("ShoppingCart", "CustomerCart")]
    [TestCase("Checkout", "Index")]
    [TestCase("Checkout", "OnePageCheckout")]
    [TestCase("Checkout", "BillingAddress")]
    [TestCase("Checkout", "ShippingAddress")]
    [TestCase("Checkout", "ShippingMethod")]
    [TestCase("Checkout", "PaymentMethod")]
    [TestCase("Checkout", "PaymentInfo")]
    [TestCase("Checkout", "Confirm")]
    [TestCase("Checkout", "Completed")]
    [TestCase("PayPalCommercePublic", "PluginPaymentInfo")]
    [TestCase("PayPalCommercePublic", "ConfirmOrder")]
    [TestCase("PayPalCommercePublic", "ConfirmOrderPost")]
    [TestCase("ShopifyCheckout", "Completed")]
    public async Task InvokeAsync_SuppressesCookieBarOnCartAndCheckoutPages(string controller, string action)
    {
        var component = CreateComponent(controller, action);

        var result = await component.InvokeAsync();

        var contentResult = result.Should().BeOfType<ContentViewComponentResult>().Subject;
        contentResult.Content.Should().BeEmpty();
    }

    [Test]
    public async Task InvokeAsync_SuppressesCookieBarOnGuestCheckoutLoginRoute()
    {
        var component = CreateComponent("Customer", "Login", routeCheckoutAsGuest: true);

        var result = await component.InvokeAsync();

        var contentResult = result.Should().BeOfType<ContentViewComponentResult>().Subject;
        contentResult.Content.Should().BeEmpty();
    }

    [Test]
    public async Task InvokeAsync_SuppressesCookieBarOnGuestCheckoutLoginQuery()
    {
        var component = CreateComponent("Customer", "Login", queryString: "?checkoutAsGuest=true");

        var result = await component.InvokeAsync();

        var contentResult = result.Should().BeOfType<ContentViewComponentResult>().Subject;
        contentResult.Content.Should().BeEmpty();
    }

    [TestCase("Home", "Index")]
    [TestCase("Catalog", "Category")]
    [TestCase("Product", "ProductDetails")]
    [TestCase("ShoppingCart", "Wishlist")]
    [TestCase("ShoppingCart", "EmailWishlist")]
    [TestCase("Customer", "Login")]
    [TestCase("PayPalCommercePublic", "PaymentTokens")]
    public async Task InvokeAsync_DisplaysCookieBarOnNonCartAndNonCheckoutPages(string controller, string action)
    {
        var component = CreateComponent(controller, action);

        var result = await component.InvokeAsync();

        result.Should().BeOfType<ViewViewComponentResult>();
    }
}
