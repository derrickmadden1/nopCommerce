using Microsoft.Playwright;
using Nop.Tests.E2E.Configuration;
using Nop.Tests.E2E.Fixtures;
using Nop.Tests.E2E.Flows;
using NUnit.Framework;

namespace Nop.Tests.E2E.Tests;

[TestFixture]
[Category("CheckoutE2E")]
[Category("CheckoutUX")]
public class CheckoutUxImprovementsTests : CheckoutTestBase
{
    private sealed class CheckoutUxNavigator : BaseCheckoutFlow
    {
        public CheckoutUxNavigator(CheckoutTestSettings settings) : base(settings) { }
        public override string RouteName => "checkout-ux-navigator";
        public override Task<CheckoutResult> RunAsync(IPage page, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CheckoutResult(RouteName, true, null, TimeSpan.Zero, null));

        public async Task GoToBillingAddressAsGuestAsync(IPage page)
        {
            await AddTestProductToCartAsync(page);
            await ProceedToCartAndAcceptTermsAsync(page);
            await HandleGuestCheckoutIfPromptedAsync(page);
            await page.WaitForURLAsync(
                url => url.Contains("/checkout/billingaddress", StringComparison.OrdinalIgnoreCase),
                new() { Timeout = 15000 });
            await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
        }

        public async Task GoToPaymentMethodAsGuestAsync(IPage page)
        {
            await GoToBillingAddressAsGuestAsync(page);
            await FillBillingAddressIfRequiredAsync(page);
            await FillShippingAddressIfRequiredAsync(page);
            await SelectShippingMethodAsync(page);
            await page.WaitForURLAsync(
                url => url.Contains("/checkout/paymentmethod", StringComparison.OrdinalIgnoreCase),
                new() { Timeout = 15000 });
            await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
        }
    }

    [Test]
    [Description("Verifies the entire payment-method card (including its logo) acts as a native radio label with an unmistakable selected state")]
    public async Task PaymentMethod_Clicking_Logo_Selects_Card_With_Clear_Selected_State()
    {
        var navigator = new CheckoutUxNavigator(Settings);
        await navigator.GoToPaymentMethodAsGuestAsync(Page);

        var cards = Page.Locator("#payment-method-grid-modern .method-card-modern.payment-card");
        await cards.First.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15000 });

        var cardCount = await cards.CountAsync();
        Assert.That(cardCount, Is.GreaterThan(0), "Expected at least one payment method card on /checkout/paymentmethod.");

        // Confirm every payment card is a native <label> element wrapping its radio input
        for (var i = 0; i < cardCount; i++)
        {
            var tagName = await cards.Nth(i).EvaluateAsync<string>("el => el.tagName");
            Assert.That(tagName, Is.EqualTo("LABEL"), $"Payment method card {i} should be a native <label> so the entire card is clickable.");
        }

        // Choose an unselected card when multiple methods exist (otherwise verify the single card's logo click)
        var targetIndex = 0;
        for (var i = 0; i < cardCount; i++)
        {
            var radio = cards.Nth(i).Locator("input[type='radio']");
            if (!await radio.IsCheckedAsync())
            {
                targetIndex = i;
                break;
            }
        }

        var targetCard = cards.Nth(targetIndex);
        var targetRadio = targetCard.Locator("input[type='radio']");
        var targetLogo = targetCard.Locator(".payment-logo-modern").First;

        // Perform a natural (non-forced) click directly on the logo area when present
        if (await targetLogo.CountAsync() > 0 && await targetLogo.IsVisibleAsync())
        {
            await targetLogo.ClickAsync();
        }
        else
        {
            await targetCard.ClickAsync();
        }

        await Task.Delay(250);

        var targetChecked = await targetRadio.IsCheckedAsync();
        var targetClass = await targetCard.GetAttributeAsync("class") ?? string.Empty;
        var targetBadgeVisible = await targetCard.Locator(".method-selected-badge").IsVisibleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(targetChecked, Is.True, "Clicking the payment-method logo should check its radio button.");
            Assert.That(targetClass, Does.Contain("selected"), "Selected payment-method card should have the 'selected' class.");
            Assert.That(targetBadgeVisible, Is.True, "Selected payment-method card should display the visible 'Selected' badge.");
        });

        // Verify all other cards are unselected and their badges are hidden
        for (var i = 0; i < cardCount; i++)
        {
            if (i == targetIndex) continue;
            var otherCard = cards.Nth(i);
            var otherChecked = await otherCard.Locator("input[type='radio']").IsCheckedAsync();
            var otherClass = await otherCard.GetAttributeAsync("class") ?? string.Empty;
            var otherBadgeVisible = await otherCard.Locator(".method-selected-badge").IsVisibleAsync();

            Assert.Multiple(() =>
            {
                Assert.That(otherChecked, Is.False, $"Non-selected card {i} radio should be unchecked.");
                Assert.That(otherClass, Does.Not.Contain("selected"), $"Non-selected card {i} should not have 'selected' class.");
                Assert.That(otherBadgeVisible, Is.False, $"Non-selected card {i} should hide the 'Selected' badge.");
            });
        }
    }

    [Test]
    [Description("Verifies a failed billing address submit shows a top error summary with clickable field links, scrolls to the first invalid field, and clears once fixed")]
    public async Task BillingAddress_Failed_Submit_Shows_Error_Summary_And_Scrolls_To_First_Invalid_Field()
    {
        var navigator = new CheckoutUxNavigator(Settings);
        await navigator.GoToBillingAddressAsGuestAsync(Page);

        // Clear required fields to ensure validation fails
        await Page.Locator("#BillingNewAddress_FirstName").FillAsync("");
        await Page.Locator("#BillingNewAddress_LastName").FillAsync("");
        await Page.Locator("#BillingNewAddress_Email").FillAsync("not-an-email");

        // Scroll to the bottom where the Next button sits before submitting
        var nextButton = Page.Locator("#billingaddress-next-button");
        await nextButton.ScrollIntoViewIfNeededAsync();
        await nextButton.ClickAsync();

        // Remain on billing address step
        Assert.That(Page.Url, Does.Contain("/checkout/billingaddress").IgnoreCase,
            "Invalid billing submission should stay on /checkout/billingaddress.");

        var errorSummary = Page.Locator("#billing-error-summary");
        await errorSummary.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 5000 });

        var summaryLinks = errorSummary.Locator("a");
        var linkCount = await summaryLinks.CountAsync();
        Assert.That(linkCount, Is.GreaterThanOrEqualTo(3), "Expected top error summary to list clickable links for invalid billing fields.");

        // Allow smooth scroll animation (350ms) to complete
        await Task.Delay(500);

        var firstNameInput = Page.Locator("#BillingNewAddress_FirstName");
        var firstNameClass = await firstNameInput.GetAttributeAsync("class") ?? string.Empty;
        var firstNameInViewport = await firstNameInput.EvaluateAsync<bool>(@"el => {
            const rect = el.getBoundingClientRect();
            return rect.top >= 0 && rect.bottom <= window.innerHeight;
        }");

        Assert.Multiple(() =>
        {
            Assert.That(firstNameClass, Does.Contain("input-validation-error"), "First invalid field should have red validation error styling.");
            Assert.That(firstNameInViewport, Is.True, "First invalid billing field should be scrolled into the visible viewport.");
        });

        // Clicking an error link in the summary should focus the referenced input
        var emailLink = errorSummary.Locator("a[href='#BillingNewAddress_Email']").First;
        if (await emailLink.CountAsync() > 0)
        {
            await emailLink.ClickAsync();
            await Task.Delay(450);
            var activeId = await Page.EvaluateAsync<string>("() => document.activeElement ? document.activeElement.id : ''");
            Assert.That(activeId, Is.EqualTo("BillingNewAddress_Email"), "Clicking an error summary link should focus that field.");
        }

        // Fill all required fields and confirm the error summary clears cleanly
        var customer = Settings.Customer;
        await Page.Locator("#BillingNewAddress_FirstName").FillAsync(customer.FirstName);
        await Page.Locator("#BillingNewAddress_LastName").FillAsync(customer.LastName);
        await Page.Locator("#BillingNewAddress_Email").FillAsync(customer.Email);

        var countryDropdown = Page.Locator("#BillingNewAddress_CountryId");
        if (await countryDropdown.IsVisibleAsync())
        {
            await countryDropdown.SelectOptionAsync(new[] { new SelectOptionValue { Label = customer.Country } });
            await Task.Delay(1200);
        }

        var stateDropdown = Page.Locator("#BillingNewAddress_StateProvinceId");
        if (await stateDropdown.IsVisibleAsync() && await stateDropdown.Locator("option").CountAsync() > 1)
        {
            await stateDropdown.SelectOptionAsync(new[] { new SelectOptionValue { Index = 1 } });
        }

        await Page.Locator("#BillingNewAddress_City").FillAsync(customer.City);
        await Page.Locator("#BillingNewAddress_Address1").FillAsync(customer.Address1);
        await Page.Locator("#BillingNewAddress_ZipPostalCode").FillAsync(customer.ZipPostalCode);
        await Page.Locator("#BillingNewAddress_PhoneNumber").FillAsync(customer.PhoneNumber);
        await Page.Locator("#BillingNewAddress_PhoneNumber").BlurAsync();

        await Task.Delay(300);
        Assert.That(await errorSummary.IsVisibleAsync(), Is.False,
            "Billing error summary should hide automatically once all validation errors are resolved.");
    }

    [Test]
    [Description("Verifies failed billing address submit shows error summary and scrolls to the first invalid field on mobile viewports")]
    public async Task BillingAddress_Failed_Submit_Shows_Error_Summary_And_Scrolls_On_Mobile()
    {
        var (mobileContext, mobilePage) = await CreateMobileContextAsync(390, 844);
        try
        {
            var navigator = new CheckoutUxNavigator(Settings);
            await navigator.GoToBillingAddressAsGuestAsync(mobilePage);

            await mobilePage.Locator("#BillingNewAddress_FirstName").FillAsync("");
            await mobilePage.Locator("#BillingNewAddress_Email").FillAsync("");

            // Scroll all the way to the bottom Next button on mobile
            var nextButton = mobilePage.Locator("#billingaddress-next-button");
            await nextButton.ScrollIntoViewIfNeededAsync();
            var scrollBefore = await mobilePage.EvaluateAsync<double>("() => window.scrollY");

            await nextButton.ClickAsync();

            var errorSummary = mobilePage.Locator("#billing-error-summary");
            await errorSummary.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 5000 });

            await Task.Delay(500);
            var scrollAfter = await mobilePage.EvaluateAsync<double>("() => window.scrollY");
            var firstInvalidVisible = await mobilePage.Locator("#BillingNewAddress_FirstName").EvaluateAsync<bool>(@"el => {
                const rect = el.getBoundingClientRect();
                return rect.top >= 0 && rect.bottom <= window.innerHeight;
            }");

            Assert.Multiple(() =>
            {
                Assert.That(scrollAfter, Is.LessThan(scrollBefore), "Mobile page should scroll back up from the bottom Next button on validation failure.");
                Assert.That(firstInvalidVisible, Is.True, "First invalid billing field should be visible in the mobile viewport after scroll.");
            });
        }
        finally
        {
            await mobileContext.CloseAsync();
        }
    }
}
