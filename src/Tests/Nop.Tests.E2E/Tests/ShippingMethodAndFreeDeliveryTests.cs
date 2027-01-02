using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Nop.Tests.E2E.Configuration;
using Nop.Tests.E2E.Fixtures;
using Nop.Tests.E2E.Flows;
using NUnit.Framework;

namespace Nop.Tests.E2E.Tests;

[TestFixture]
[Category("CheckoutE2E")]
[Category("Shipping")]
public class ShippingMethodAndFreeDeliveryTests : CheckoutTestBase
{
    private sealed class ShippingNavigator : BaseCheckoutFlow
    {
        public ShippingNavigator(CheckoutTestSettings settings) : base(settings) { }
        public override string RouteName => "shipping-navigator";
        public override Task<CheckoutResult> RunAsync(IPage page, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CheckoutResult(RouteName, true, null, TimeSpan.Zero, null));

        public Task AddProductToCartAsync(IPage page) => AddTestProductToCartAsync(page);

        public async Task AddProductSlugToCartAsync(IPage page, string slug)
        {
            var productUrl = $"{Settings.BaseUrl.TrimEnd('/')}/{slug.TrimStart('/')}";
            await page.GotoAsync(productUrl, new() { WaitUntil = WaitUntilState.Load });
            await DismissCookieNotificationAsync(page);

            var addToCartButton = page.Locator(".add-to-cart-button, button[id^='add-to-cart-button']").First;
            await addToCartButton.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });
            await addToCartButton.ClickAsync(new() { Force = true });
            await Task.Delay(2500);
        }

        public async Task GoToShippingMethodFromCartAsync(IPage page)
        {
            await ProceedToCartAndAcceptTermsAsync(page);
            await HandleGuestCheckoutIfPromptedAsync(page);
            await FillBillingAddressIfRequiredAsync(page);
            await FillShippingAddressIfRequiredAsync(page);
            await page.WaitForURLAsync(
                url => url.Contains("/checkout/shippingmethod", StringComparison.OrdinalIgnoreCase),
                new() { Timeout = 15000, WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
        }

        public Task DismissCookieBarAsync(IPage page) => DismissCookieNotificationAsync(page);
    }

    private static async Task SelectShippingCardAndWaitForSummaryAsync(IPage page, ILocator card, string expectedMethodName)
    {
        await card.ClickAsync();
        await page.WaitForFunctionAsync(
            @"([expectedName]) => {
                const label = document.querySelector('.order-summary .total-info .selected-shipping-method');
                return !!label && !!label.textContent && label.textContent.toLowerCase().includes(expectedName.toLowerCase());
            }",
            new[] { expectedMethodName },
            new() { Timeout = 5000 });
        await Task.Delay(200);
    }

    private static decimal ParsePrice(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0m;

        var cleaned = Regex.Replace(text, @"[^\d.\-]", "");
        return decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0m;
    }

    private async Task UpdateFirstCartItemQuantityAsync(IPage page, int quantity)
    {
        var qtyInput = page.Locator("input.qty-input").First;
        await qtyInput.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });

        await qtyInput.FillAsync(quantity.ToString(CultureInfo.InvariantCulture));
        await qtyInput.DispatchEventAsync("change");

        // Some themes submit via #updatecart on change; click explicitly if still needed
        var updateBtn = page.Locator("#updatecart, button[name='updatecart']").First;
        try
        {
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new() { Timeout = 8000 });
        }
        catch
        {
            if (await updateBtn.CountAsync() > 0 && await updateBtn.IsVisibleAsync())
            {
                await updateBtn.ClickAsync(new() { Force = true });
                await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
            }
        }

        await Task.Delay(800);
    }

    [Test]
    [Description("Verifies that on arrival at 'Select Shipping Method' (before touching any radio), the order summary shows the pre-selected shipping rate and shipping-inclusive total, and updates live when switching methods")]
    public async Task ShippingMethod_Shows_Selected_Shipping_And_Total_On_Arrival_And_Updates_Live()
    {
        var navigator = new ShippingNavigator(Settings);

        await navigator.AddProductToCartAsync(Page);
        await navigator.GoToShippingMethodFromCartAsync(Page);

        var cards = Page.Locator(".method-grid-modern .method-card-modern");
        await cards.First.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15000 });

        var totalInfo = Page.Locator(".order-summary .total-info").First;
        await totalInfo.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });

        var checkedRadio = Page.Locator(".method-grid-modern input[name='shippingoption']:checked").First;
        await checkedRadio.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 5000 });

        var totalExclShippingRaw = await totalInfo.GetAttributeAsync("data-total-excl-shipping");
        var initialRateRaw = await checkedRadio.GetAttributeAsync("data-shipping-rate");
        var initialMethodName = (await checkedRadio.GetAttributeAsync("data-shipping-name")) ?? string.Empty;

        Assert.That(decimal.TryParse(totalExclShippingRaw, NumberStyles.Any, CultureInfo.InvariantCulture, out var totalExclShipping), Is.True,
            $"Expected numeric data-total-excl-shipping attribute on .total-info, got '{totalExclShippingRaw}'.");
        Assert.That(decimal.TryParse(initialRateRaw, NumberStyles.Any, CultureInfo.InvariantCulture, out var initialRate), Is.True,
            $"Expected numeric data-shipping-rate attribute on pre-selected radio, got '{initialRateRaw}'.");

        var initialShippingCellText = (await totalInfo.Locator("tr.shipping-cost .cart-total-right").First.InnerTextAsync()).Trim();
        var initialOrderTotalText = (await totalInfo.Locator("tr.order-total .cart-total-right").First.InnerTextAsync()).Trim();
        var expectedInitialTotal = Math.Round(totalExclShipping + initialRate, 2);

        TestContext.WriteLine($"[Arrival] ExclShipping=£{totalExclShipping:F2}, PreSelected='{initialMethodName}' (£{initialRate:F2}), SummaryShipping='{initialShippingCellText}', SummaryTotal='{initialOrderTotalText}'");

        Assert.Multiple(() =>
        {
            Assert.That(initialShippingCellText, Does.Not.Contain("Calculated during checkout").IgnoreCase,
                "Shipping row on Select Shipping Method should show the pre-selected rate on arrival instead of 'Calculated during checkout'.");
            Assert.That(initialOrderTotalText, Does.Not.Contain("Calculated during checkout").IgnoreCase,
                "Order total row on Select Shipping Method should show the shipping-inclusive total on arrival.");
            if (initialRate <= 0m)
            {
                Assert.That(initialShippingCellText, Does.Contain("Free").IgnoreCase,
                    "Zero-rate pre-selected shipping option should display 'Free'.");
            }
            else
            {
                Assert.That(ParsePrice(initialShippingCellText), Is.EqualTo(initialRate),
                    $"Expected summary shipping cost on arrival to equal £{initialRate:F2}.");
            }
            Assert.That(ParsePrice(initialOrderTotalText), Is.EqualTo(expectedInitialTotal),
                $"Expected summary order total on arrival to equal subtotal-excl-shipping (£{totalExclShipping:F2}) + pre-selected shipping (£{initialRate:F2}) = £{expectedInitialTotal:F2}.");
        });

        var cardCount = await cards.CountAsync();
        if (cardCount >= 2)
        {
            var initialUrl = Page.Url;
            var firstCard = cards.Nth(0);
            var secondCard = cards.Nth(1);
            var secondRadio = secondCard.Locator("input[name='shippingoption']").First;
            var secondMethodName = (await secondRadio.GetAttributeAsync("data-shipping-name")) ?? (await secondCard.Locator(".method-name").InnerTextAsync()).Trim();
            var secondRateRaw = await secondRadio.GetAttributeAsync("data-shipping-rate");
            Assert.That(decimal.TryParse(secondRateRaw, NumberStyles.Any, CultureInfo.InvariantCulture, out var secondRate), Is.True,
                $"Expected numeric data-shipping-rate on second option, got '{secondRateRaw}'.");

            await SelectShippingCardAndWaitForSummaryAsync(Page, secondCard, secondMethodName);

            var updatedTotalText = (await totalInfo.Locator("tr.order-total .cart-total-right").First.InnerTextAsync()).Trim();
            var expectedSecondTotal = Math.Round(totalExclShipping + secondRate, 2);
            Assert.Multiple(() =>
            {
                Assert.That(Page.Url, Is.EqualTo(initialUrl), "Switching shipping method should update summary live without page navigation.");
                Assert.That(ParsePrice(updatedTotalText), Is.EqualTo(expectedSecondTotal),
                    $"Expected summary total to update immediately to £{expectedSecondTotal:F2} when selecting '{secondMethodName}'.");
            });

            var firstRadio = firstCard.Locator("input[name='shippingoption']").First;
            var firstMethodName = (await firstRadio.GetAttributeAsync("data-shipping-name")) ?? (await firstCard.Locator(".method-name").InnerTextAsync()).Trim();
            var firstRateRaw = await firstRadio.GetAttributeAsync("data-shipping-rate");
            Assert.That(decimal.TryParse(firstRateRaw, NumberStyles.Any, CultureInfo.InvariantCulture, out var firstRate), Is.True,
                $"Expected numeric data-shipping-rate on first option, got '{firstRateRaw}'.");

            await SelectShippingCardAndWaitForSummaryAsync(Page, firstCard, firstMethodName);

            var restoredTotalText = (await totalInfo.Locator("tr.order-total .cart-total-right").First.InnerTextAsync()).Trim();
            var expectedFirstTotal = Math.Round(totalExclShipping + firstRate, 2);
            Assert.That(ParsePrice(restoredTotalText), Is.EqualTo(expectedFirstTotal),
                $"Expected summary total to restore to £{expectedFirstTotal:F2} when switching back to '{firstMethodName}'.");
        }
    }

    [Test]
    [Description("Verifies that when a customer has a stored shipping option (shown on Cart), re-entering checkout pre-selects that stored option on 'Select Shipping Method'")]
    public async Task ShippingMethod_Stored_Option_Remains_Selected_When_Reentering_Checkout()
    {
        var navigator = new ShippingNavigator(Settings);

        // 1. Add product and navigate to Step 3 (Select Shipping Method)
        await navigator.AddProductToCartAsync(Page);
        await navigator.GoToShippingMethodFromCartAsync(Page);

        var cards = Page.Locator(".method-grid-modern .method-card-modern");
        await cards.First.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15000 });

        var cardCount = await cards.CountAsync();
        if (cardCount < 2)
        {
            Assert.Ignore($"Skipping stored-shipping-option persistence check: only {cardCount} shipping option(s) available on {Settings.BaseUrl}.");
        }

        // 2. Select the second shipping option (e.g. Royal Mail Tracked 24) and verify Order Summary totals update live
        var secondCard = cards.Nth(1);
        var secondMethodName = (await secondCard.Locator(".method-name").InnerTextAsync()).Trim();
        var secondMethodFee = ParsePrice(await secondCard.Locator(".method-price").InnerTextAsync());
        var secondRadio = secondCard.Locator("input[type='radio']");
        TestContext.WriteLine($"Selecting second shipping method: '{secondMethodName}' (£{secondMethodFee:F2})");

        await SelectShippingCardAndWaitForSummaryAsync(Page, secondCard, secondMethodName);

        Assert.That(await secondRadio.IsCheckedAsync(), Is.True, $"Clicking card for '{secondMethodName}' should check its radio button.");

        var liveSelectedMethodText = (await Page.Locator(".order-summary .total-info .selected-shipping-method").First.InnerTextAsync()).Trim();
        var liveShippingFee = ParsePrice(await Page.Locator(".order-summary .total-info .shipping-cost .value-summary").First.InnerTextAsync());
        Assert.Multiple(() =>
        {
            Assert.That(liveSelectedMethodText, Does.Contain(secondMethodName).IgnoreCase,
                $"Selecting '{secondMethodName}' should immediately update the Order Summary shipping method label.");
            Assert.That(liveShippingFee, Is.EqualTo(secondMethodFee),
                $"Selecting '{secondMethodName}' should immediately update the Order Summary shipping cost to £{secondMethodFee:F2}.");
        });

        var nextBtn = Page.Locator(".shipping-method-page button[name='nextstep']").First;
        await nextBtn.ClickAsync();
        await Page.WaitForURLAsync(
            url => url.Contains("/checkout/paymentmethod", StringComparison.OrdinalIgnoreCase),
            new() { Timeout = 15000, WaitUntil = WaitUntilState.DOMContentLoaded });

        // 3. Return to Cart and confirm the stored shipping option is shown in Order Totals
        var cartUrl = $"{Settings.BaseUrl.TrimEnd('/')}/cart";
        await Page.GotoAsync(cartUrl, new() { WaitUntil = WaitUntilState.Load });
        await navigator.DismissCookieBarAsync(Page);

        var selectedMethodLabel = Page.Locator(".total-info .selected-shipping-method").First;
        await selectedMethodLabel.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });
        var cartMethodText = (await selectedMethodLabel.InnerTextAsync()).Trim();
        TestContext.WriteLine($"Cart displays stored shipping method: '{cartMethodText}'");
        Assert.That(cartMethodText, Does.Contain(secondMethodName).IgnoreCase,
            "Expected cart totals to display the stored shipping option before re-entering checkout.");

        // 4. Re-enter checkout through Billing Address ('Ship to same address') -> Select Shipping Method
        await navigator.GoToShippingMethodFromCartAsync(Page);
        await cards.First.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15000 });

        var firstCardAfter = cards.Nth(0);
        var secondCardAfter = cards.Nth(1);
        var firstCheckedAfter = await firstCardAfter.Locator("input[type='radio']").IsCheckedAsync();
        var secondCheckedAfter = await secondCardAfter.Locator("input[type='radio']").IsCheckedAsync();
        var secondClassAfter = await secondCardAfter.GetAttributeAsync("class") ?? string.Empty;

        Assert.Multiple(() =>
        {
            Assert.That(secondCheckedAfter, Is.True,
                $"Stored shipping option '{secondMethodName}' should remain checked when returning to 'Select Shipping Method'.");
            Assert.That(secondClassAfter, Does.Contain("selected"),
                $"Stored shipping option '{secondMethodName}' card should have the 'selected' CSS class.");
            Assert.That(firstCheckedAfter, Is.False,
                "The default first shipping option should not override the stored shipping option.");
        });
    }

    [Test]
    [Description("Verifies that over the 'Free shipping over X' threshold, eligible shipping methods are £0.00 while ineligible shipping methods (e.g. Tracked 24) still charge their full rate")]
    public async Task FreeShippingOverX_Applies_Only_To_Eligible_Shipping_Methods_Over_Threshold()
    {
        var navigator = new ShippingNavigator(Settings);

        // Use a normally priced product if available so we don't need huge quantities to cross £40
        var productSlug = !string.IsNullOrWhiteSpace(Settings.PayPal.PayLaterProductSlug)
            ? Settings.PayPal.PayLaterProductSlug
            : Settings.TestProductSlug;

        await navigator.AddProductSlugToCartAsync(Page, productSlug);

        var cartUrl = $"{Settings.BaseUrl.TrimEnd('/')}/cart";
        await Page.GotoAsync(cartUrl, new() { WaitUntil = WaitUntilState.Load });
        await navigator.DismissCookieBarAsync(Page);

        var totalInfo = Page.Locator(".total-info").First;
        await totalInfo.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });

        var freeShippingEnabled = (await totalInfo.GetAttributeAsync("data-free-shipping-enabled")) ?? "";
        var thresholdRaw = (await totalInfo.GetAttributeAsync("data-free-shipping-value")) ?? "";
        var eligibleMethodsRaw = ((await totalInfo.GetAttributeAsync("data-free-shipping-methods")) ?? "").Trim();

        if (!string.Equals(freeShippingEnabled, "true", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(eligibleMethodsRaw))
        {
            Assert.Ignore("Skipping per-method free shipping check: configure 'Free shipping over X' and select at least one 'Eligible shipping method' in Admin -> Configuration -> Settings -> Shipping settings.");
        }

        var threshold = ParsePrice(thresholdRaw);
        Assert.That(threshold, Is.GreaterThan(0m), "Expected positive FreeShippingOverXValue threshold.");

        var eligibleMethodNames = eligibleMethodsRaw
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        // Calculate quantity needed so subtotal exceeds the free shipping threshold
        var subtotalText = await Page.Locator(".order-subtotal .value-summary").First.InnerTextAsync();
        var unitPrice = ParsePrice(subtotalText);
        Assert.That(unitPrice, Is.GreaterThan(0m), $"Could not determine product price from cart subtotal '{subtotalText}'.");

        var requiredQty = (int)Math.Ceiling((threshold + 5m) / unitPrice);
        if (requiredQty > 1)
        {
            TestContext.WriteLine($"Updating cart quantity to {requiredQty} (unit price £{unitPrice:F2}) to exceed £{threshold:F2} threshold.");
            await UpdateFirstCartItemQuantityAsync(Page, requiredQty);
        }

        var updatedSubtotal = ParsePrice(await Page.Locator(".order-subtotal .value-summary").First.InnerTextAsync());
        Assert.That(updatedSubtotal, Is.GreaterThan(threshold),
            $"Expected cart subtotal (£{updatedSubtotal:F2}) to exceed free shipping threshold (£{threshold:F2}).");

        // Proceed to Select Shipping Method
        await navigator.GoToShippingMethodFromCartAsync(Page);

        var cards = Page.Locator(".method-grid-modern .method-card-modern");
        await cards.First.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15000 });

        var cardCount = await cards.CountAsync();
        if (cardCount < 2)
        {
            Assert.Ignore($"Skipping per-method free shipping comparison: only {cardCount} shipping option(s) available.");
        }

        var foundEligible = false;
        var foundIneligible = false;
        var eligibleIndex = -1;
        string? eligibleName = null;
        var ineligibleIndex = -1;
        string? ineligibleName = null;
        decimal ineligibleFee = 0m;

        for (var i = 0; i < cardCount; i++)
        {
            var card = cards.Nth(i);
            var name = (await card.Locator(".method-name").InnerTextAsync()).Trim();
            var priceText = (await card.Locator(".method-price").InnerTextAsync()).Trim();
            var fee = ParsePrice(priceText);
            var isEligible = eligibleMethodNames.Any(m => string.Equals(m, name, StringComparison.OrdinalIgnoreCase));

            TestContext.WriteLine($"Shipping option [{i}]: '{name}' -> {priceText} (parsed={fee:F2}, eligible={isEligible})");

            if (isEligible)
            {
                foundEligible = true;
                if (eligibleIndex < 0)
                {
                    eligibleIndex = i;
                    eligibleName = name;
                }
                Assert.That(fee, Is.EqualTo(0m),
                    $"Eligible shipping method '{name}' should be free (£0.00) when subtotal (£{updatedSubtotal:F2}) exceeds £{threshold:F2}.");
            }
            else
            {
                foundIneligible = true;
                if (ineligibleIndex < 0)
                {
                    ineligibleIndex = i;
                    ineligibleName = name;
                    ineligibleFee = fee;
                }
                Assert.That(fee, Is.GreaterThan(0m),
                    $"Ineligible shipping method '{name}' should still charge its shipping rate when subtotal exceeds £{threshold:F2}.");
            }
        }

        Assert.That(foundEligible, Is.True, $"Expected at least one eligible shipping method ({eligibleMethodsRaw}) on Select Shipping Method.");
        Assert.That(foundIneligible, Is.True, "Expected at least one ineligible shipping method (e.g. Royal Mail Tracked 24) on Select Shipping Method.");

        // Switch to ineligible shipping method: totals update client-side and free delivery message hides
        await SelectShippingCardAndWaitForSummaryAsync(Page, cards.Nth(ineligibleIndex), ineligibleName!);

        Assert.That(await Page.Locator(".order-summary .spend-more-row").CountAsync(), Is.EqualTo(0),
            $"Free delivery message should be hidden while ineligible shipping method '{ineligibleName}' is selected.");

        // Switch back to eligible shipping method: free delivery message reappears
        await SelectShippingCardAndWaitForSummaryAsync(Page, cards.Nth(eligibleIndex), eligibleName!);

        var reappearedMsg = (await Page.Locator(".order-summary .spend-more-row").First.InnerTextAsync()).Trim();
        Assert.That(reappearedMsg, Does.Contain(eligibleMethodNames[0]).IgnoreCase,
            "Free delivery message should reappear when switching back to an eligible shipping method.");

        // Select the ineligible shipping method again, persist it via Next, and verify cart totals + hidden banner
        await SelectShippingCardAndWaitForSummaryAsync(Page, cards.Nth(ineligibleIndex), ineligibleName!);
        await Page.Locator(".shipping-method-page button[name='nextstep']").First.ClickAsync();
        await Page.WaitForURLAsync(
            url => url.Contains("/checkout/paymentmethod", StringComparison.OrdinalIgnoreCase),
            new() { Timeout = 15000, WaitUntil = WaitUntilState.DOMContentLoaded });

        await Page.GotoAsync(cartUrl, new() { WaitUntil = WaitUntilState.Load });
        await navigator.DismissCookieBarAsync(Page);
        await Task.Delay(500);

        var cartShippingText = (await Page.Locator(".shipping-cost .value-summary").First.InnerTextAsync()).Trim();
        var cartShippingAmount = ParsePrice(cartShippingText);
        var spendMoreCount = await Page.Locator(".spend-more-row").CountAsync();
        TestContext.WriteLine($"Over threshold with ineligible '{ineligibleName}': Cart shipping='{cartShippingText}', spendMoreCount={spendMoreCount}");

        Assert.Multiple(() =>
        {
            Assert.That(cartShippingAmount, Is.EqualTo(ineligibleFee),
                $"Cart shipping total should remain £{ineligibleFee:F2} for ineligible method '{ineligibleName}' even over £{threshold:F2}.");
            Assert.That(spendMoreCount, Is.EqualTo(0),
                "Free delivery message should not be shown on Cart when an ineligible shipping option is selected.");
        });
    }

    [Test]
    [Description("Verifies the cart spend-more message names the eligible shipping method when subtotal is below the free-delivery threshold")]
    public async Task Cart_SpendMore_Message_Reflects_Eligible_Shipping_Method_Below_Threshold()
    {
        var navigator = new ShippingNavigator(Settings);
        await navigator.AddProductToCartAsync(Page);

        var cartUrl = $"{Settings.BaseUrl.TrimEnd('/')}/cart";
        await Page.GotoAsync(cartUrl, new() { WaitUntil = WaitUntilState.Load });
        await navigator.DismissCookieBarAsync(Page);
        await Task.Delay(500);

        var totalInfo = Page.Locator(".total-info").First;
        await totalInfo.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });

        var freeShippingEnabled = (await totalInfo.GetAttributeAsync("data-free-shipping-enabled")) ?? "";
        var threshold = ParsePrice(await totalInfo.GetAttributeAsync("data-free-shipping-value"));
        var eligibleMethodsRaw = ((await totalInfo.GetAttributeAsync("data-free-shipping-methods")) ?? "").Trim();

        if (!string.Equals(freeShippingEnabled, "true", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(eligibleMethodsRaw))
        {
            Assert.Ignore("Skipping spend-more messaging check: configure 'Free shipping over X' with eligible shipping methods in Admin.");
        }

        var subtotal = ParsePrice(await Page.Locator(".order-subtotal .value-summary").First.InnerTextAsync());
        if (subtotal >= threshold)
        {
            Assert.Ignore($"Test product subtotal (£{subtotal:F2}) is already at or above threshold (£{threshold:F2}).");
        }

        var spendMoreRow = Page.Locator(".spend-more-row").First;
        await spendMoreRow.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 5000 });
        var message = (await spendMoreRow.InnerTextAsync()).Trim();
        TestContext.WriteLine($"Cart spend-more message below threshold: '{message}'");

        Assert.That(message, Does.Contain(eligibleMethodsRaw).IgnoreCase,
            "Spend-more message should explicitly indicate which shipping method qualifies for free delivery.");
    }
}
