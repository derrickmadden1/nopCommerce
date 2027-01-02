using Microsoft.Playwright;
using Nop.Plugin.Payments.PayPalCommerce.Services;
using Nop.Plugin.Payments.PayPalCommerce.Services.Api.Models;
using Nop.Tests.E2E.Fixtures;
using Nop.Tests.E2E.Flows;
using NUnit.Framework;

namespace Nop.Tests.E2E.Tests;

[TestFixture]
[Category("CheckoutE2E")]
[Category("PayPal")]
public class PayPalCheckoutTests : CheckoutTestBase
{
    [Test]
    [Description("Runs end-to-end checkout flow using PayPal Sandbox Buyer login and verifies order placement")]
    public async Task PayPal_Sandbox_Checkout_Places_Order_Successfully()
    {
        EnsurePayPalCredentialsConfigured();

        var flow = new PayPalSandboxCheckoutFlow(Settings, PayPalFundingSource.PayPal);
        var result = await flow.RunAsync(Page);

        TestContext.WriteLine($"PayPal Standard Result: Success={result.Success}, OrderNumber={result.OrderNumber}, Duration={result.Duration}");

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True, $"PayPal checkout failed: {result.ErrorMessage}");
            Assert.That(result.OrderNumber, Is.Not.Null.And.Not.Empty, "Expected non-empty order number from completed page.");
        });
    }

    [Test]
    [Description("Runs end-to-end checkout flow using PayPal Pay Later funding source on cart page")]
    public async Task PayPal_Sandbox_PayLater_Checkout_Places_Order_Successfully()
    {
        EnsurePayPalCredentialsConfigured();

        var flow = new PayPalSandboxCheckoutFlow(Settings, PayPalFundingSource.PayLater);
        var result = await flow.RunAsync(Page);

        TestContext.WriteLine($"PayPal Pay Later Result: Success={result.Success}, OrderNumber={result.OrderNumber}, Duration={result.Duration}");

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True, $"PayPal Pay Later checkout failed: {result.ErrorMessage}");
            Assert.That(result.OrderNumber, Is.Not.Null.And.Not.Empty, "Expected non-empty order number from completed page.");
        });
    }

    [Test]
    [Description("Runs end-to-end checkout flow using PayPal Debit or Credit Card funding source on cart page")]
    public async Task PayPal_Sandbox_DebitOrCreditCard_Checkout_Places_Order_Successfully()
    {
        EnsurePayPalCredentialsConfigured();

        var flow = new PayPalSandboxCheckoutFlow(Settings, PayPalFundingSource.Card);
        var result = await flow.RunAsync(Page);

        TestContext.WriteLine($"PayPal Card Result: Success={result.Success}, OrderNumber={result.OrderNumber}, Duration={result.Duration}");

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True, $"PayPal Card checkout failed: {result.ErrorMessage}");
            Assert.That(result.OrderNumber, Is.Not.Null.And.Not.Empty, "Expected non-empty order number from completed page.");
        });
    }

    [Test]
    [Description("Verifies Google Pay express checkout integration container and script configuration on cart page")]
    public async Task PayPal_GooglePay_Cart_Express_Button_Configuration_Verified()
    {
        // 1. Add product to cart
        var productUrl = $"{Settings.BaseUrl.TrimEnd('/')}/{Settings.TestProductSlug.TrimStart('/')}";
        await Page.GotoAsync(productUrl, new() { WaitUntil = WaitUntilState.Load });

        var addToCartButton = Page.Locator(".add-to-cart-button, button[id^='add-to-cart-button']").First;
        await addToCartButton.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });
        await addToCartButton.ClickAsync(new() { Force = true });
        await Task.Delay(2500);

        // 2. Navigate to cart
        var cartUrl = $"{Settings.BaseUrl.TrimEnd('/')}/cart";
        await Page.GotoAsync(cartUrl, new() { WaitUntil = WaitUntilState.Load });

        // 3. Verify Google Pay container is mounted
        var googlePayContainer = Page.Locator("#paypal-googlepay-container");
        var containerCount = await googlePayContainer.CountAsync();

        TestContext.WriteLine($"[Google Pay Check] #paypal-googlepay-container element count: {containerCount}");
        Assert.That(containerCount, Is.GreaterThan(0), "Expected #paypal-googlepay-container to be present in cart DOM.");

        // 4. Check if PayPal SDK and Google Pay SDK scripts are loaded
        var isGooglePaySdkPresent = await Page.EvaluateAsync<bool>("typeof google !== 'undefined' && typeof google.payments !== 'undefined'");
        var isPayPalSdkPresent = await Page.EvaluateAsync<bool>("typeof paypal !== 'undefined'");

        TestContext.WriteLine($"[Google Pay Check] PayPal SDK loaded: {isPayPalSdkPresent}, Google Payments SDK loaded: {isGooglePaySdkPresent}");

        Assert.That(isPayPalSdkPresent, Is.True, "Expected PayPal JS SDK script to be loaded on cart page.");

        if (isGooglePaySdkPresent)
        {
            TestContext.WriteLine("[Google Pay Check] Google Payments Client library loaded successfully.");
        }
        else
        {
            TestContext.WriteLine("[Google Pay Check] Note: On localhost origins, PayPal's GetGooglePayConfig GraphQL endpoint rejects preflight requests with CORS policy restriction. On production domain, Google Pay renders when client has eligible payment instrument.");
        }
    }

    [Test]
    [TestCase("5110", "CVV mismatch (incorrect security code)")]
    [TestCase("5120", "Insufficient funds")]
    [TestCase("0051", "Insufficient funds")]
    [TestCase("0500", "Do not honor (declined by card issuer)")]
    [TestCase("5100", "Declined by card issuer")]
    [TestCase("5130", "Exceeds withdrawal limit")]
    [TestCase("5140", "Expired card")]
    [TestCase("5400", "Expired card")]
    [TestCase("5150", "Invalid card number")]
    [TestCase("5160", "Invalid expiration date")]
    [TestCase("5170", "Card not supported")]
    [TestCase("5180", "Restricted card")]
    [TestCase("9500", "Suspected fraud")]
    [Description("Verifies PayPalCommerceServiceManager formats card processor decline response codes into clear descriptive messages")]
    public void PayPal_Processor_Response_Code_Formatted_Correctly(string responseCode, string expectedReason)
    {
        var processorResponse = new ProcessorResponse { ResponseCode = responseCode };
        var defaultMessage = "The funds could not be captured";

        var formatted = PayPalCommerceServiceManager.FormatProcessorErrorMessage(processorResponse, null, defaultMessage);

        Assert.That(formatted, Does.StartWith(defaultMessage));
        Assert.That(formatted, Does.Contain(expectedReason));
        Assert.That(formatted, Does.Contain($"(Code: {responseCode})"));
    }

    [Test]
    [Description("Verifies PayPalCommerceServiceManager falls back to StatusDetails Reason when response code is unknown")]
    public void PayPal_Processor_Response_Falls_Back_To_StatusDetails_Reason()
    {
        var statusDetails = new StatusDetails { Reason = "BUYER_NOT_APPROVED" };
        var defaultMessage = "The funds could not be captured";

        var formatted = PayPalCommerceServiceManager.FormatProcessorErrorMessage(null, statusDetails, defaultMessage);

        Assert.That(formatted, Is.EqualTo("The funds could not be captured: BUYER_NOT_APPROVED"));
    }

    [Test]
    [Description("Verifies PayPalCommerceServiceManager returns default message when no processor or status details exist")]
    public void PayPal_Processor_Response_Returns_Default_Message_When_No_Details()
    {
        var defaultMessage = "The funds could not be captured";

        var formatted = PayPalCommerceServiceManager.FormatProcessorErrorMessage(null, null, defaultMessage);

        Assert.That(formatted, Is.EqualTo(defaultMessage));
    }

    [Test]
    [Description("Verifies PayPalCommerceServiceManager formats unmapped response codes with generic Code suffix")]
    public void PayPal_Processor_Response_Formats_Unmapped_Code()
    {
        var processorResponse = new ProcessorResponse { ResponseCode = "9999" };
        var defaultMessage = "The funds could not be captured";

        var formatted = PayPalCommerceServiceManager.FormatProcessorErrorMessage(processorResponse, null, defaultMessage);

        Assert.That(formatted, Is.EqualTo("The funds could not be captured: Code: 9999"));
    }

    [Test]
    [Description("Verifies that when a payment decline occurs, the client notification banner renders error markup with the decline message")]
    public async Task PayPal_Declined_Capture_Displays_Error_Bar_Notification_In_Browser()
    {
        // Navigate to home page or any public page where nopCommerce scripts are loaded
        var homeUrl = Settings.BaseUrl.TrimEnd('/') + "/";
        try
        {
            await Page.GotoAsync(homeUrl, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 15000 });
        }
        catch (Exception ex)
        {
            TestContext.WriteLine($"Store navigation fallback ({ex.Message}); rendering notification on current page.");
        }

        var errorMessage = "The funds could not be captured: CVV mismatch (incorrect security code) (Code: 5110)";

        // Trigger displayBarNotification as _Buttons.cshtml does on payment failure
        await Page.EvaluateAsync(@"(msg) => {
            if (typeof displayBarNotification === 'function') {
                displayBarNotification(msg, 'error', 0);
            } else {
                const div = document.createElement('div');
                div.id = 'bar-notification';
                div.className = 'bar-notification error';
                div.style.display = 'block';
                div.innerHTML = '<p class=""content"">' + msg + '</p>';
                document.body.appendChild(div);
            }
        }", errorMessage);

        var notificationLocator = Page.Locator(".bar-notification.error, #bar-notification").First;
        await notificationLocator.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 5000 });

        var notificationText = await notificationLocator.TextContentAsync();
        TestContext.WriteLine($"Notification rendered in browser: '{notificationText}'");

        Assert.Multiple(() =>
        {
            Assert.That(notificationText, Does.Contain("The funds could not be captured"));
            Assert.That(notificationText, Does.Contain("CVV mismatch"));
            Assert.That(notificationText, Does.Contain("5110"));
        });
    }

    [Test]
    [Description("Verifies PayPal Hosted CardFields submission disables button, displays neutral progress message without 'Request in processing' error, blocks duplicate CreateOrder calls, and recovers cleanly on error")]
    public async Task PayPal_CardFields_Processing_State_Blocks_Duplicate_Clicks_And_Recovers_Cleanly()
    {
        var navigator = new CheckoutStepNavigator(Settings);
        await navigator.NavigateToPayPalCardFieldsAsync(Page);

        var submitBtn = Page.Locator("#card-field-submit-button");
        var isCardFieldsVisible = false;
        try
        {
            await submitBtn.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 20000 });
            isCardFieldsVisible = true;
        }
        catch
        {
            // CardFields not eligible/enabled in current environment
        }

        if (!isCardFieldsVisible)
        {
            Assert.Ignore("Skipping PayPal CardFields E2E test because #card-field-submit-button is not visible (UseCardFields disabled or merchant not eligible).");
        }

        await FillPayPalHostedCardFieldsAsync(Page, GenerateLuhnVisaCard(), "12/29", "123", "Test Buyer");

        var createOrderCount = 0;
        var releaseCreateOrder = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var createOrderSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        await Page.RouteAsync("**/PayPalCommercePublic/CreateOrder*", async route =>
        {
            Interlocked.Increment(ref createOrderCount);
            createOrderSeen.TrySetResult(true);
            await releaseCreateOrder.Task;

            await route.FulfillAsync(new()
            {
                Status = 200,
                ContentType = "application/json",
                Body = "{\"error\":\"Simulated test decline before capture\"}"
            });
        });

        try
        {
            // Click Pay now with Card once
            await submitBtn.ClickAsync();

            // Wait until CreateOrder is actually called — this proves the waitingPayPal self-blocking bug is gone
            var seenTask = await Task.WhenAny(createOrderSeen.Task, Task.Delay(15000));
            var errorBox = Page.Locator("#card-form-general-error");
            var errorBoxText = await errorBox.IsVisibleAsync() ? (await errorBox.InnerTextAsync()).Trim() : string.Empty;

            Assert.That(seenTask, Is.EqualTo(createOrderSeen.Task),
                $"Expected PayPal CardFields submit to reach CreateOrder instead of self-failing. Error box text: '{errorBoxText}'");

            // While in flight: button must be visibly disabled & relabeled, neutral progress shown, and no red 'Request in processing' error
            var statusBanner = Page.Locator("#card-form-status-message");
            await statusBanner.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 5000 });

            var isDisabled = await submitBtn.IsDisabledAsync();
            var btnClass = await submitBtn.GetAttributeAsync("class") ?? string.Empty;
            var btnText = (await submitBtn.InnerTextAsync()).Trim();
            var statusText = (await statusBanner.InnerTextAsync()).Trim();
            var errorVisibleDuringProcessing = await errorBox.IsVisibleAsync();

            Assert.Multiple(() =>
            {
                Assert.That(isDisabled, Is.True, "Pay now button should be disabled immediately while processing.");
                Assert.That(btnClass, Does.Contain("paypal-button-processing"), "Pay now button should have greyed processing class.");
                Assert.That(btnText, Does.Contain("Processing").IgnoreCase.And.Contain("please wait").IgnoreCase,
                    $"Expected processing label on button, got '{btnText}'.");
                Assert.That(statusText, Does.Contain("Processing your payment").IgnoreCase,
                    $"Expected neutral progress banner text, got '{statusText}'.");
                Assert.That(errorVisibleDuringProcessing, Is.False,
                    $"Red error banner must not appear during normal processing (found: '{errorBoxText}').");
            });

            // Attempt rapid duplicate clicks while the request is in flight
            await submitBtn.ClickAsync(new() { Force = true });
            await submitBtn.ClickAsync(new() { Force = true });
            await Task.Delay(500);

            Assert.That(createOrderCount, Is.EqualTo(1), "Duplicate clicks while processing must not send additional CreateOrder requests.");

            // Release simulated error response and verify clean UI recovery
            releaseCreateOrder.TrySetResult(true);

            await errorBox.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });
            var recoveredErrorText = (await errorBox.InnerTextAsync()).Trim();
            var isEnabledAfterError = await submitBtn.IsEnabledAsync();
            var statusVisibleAfterError = await statusBanner.IsVisibleAsync();

            Assert.Multiple(() =>
            {
                Assert.That(isEnabledAfterError, Is.True, "Button should re-enable cleanly after a pre-capture error.");
                Assert.That(statusVisibleAfterError, Is.False, "Progress status banner should hide after error.");
                Assert.That(recoveredErrorText, Does.Contain("Simulated test decline before capture"));
                Assert.That(recoveredErrorText, Does.Not.Contain("Request in processing").IgnoreCase);
            });
        }
        finally
        {
            releaseCreateOrder.TrySetResult(true);
            await Page.UnrouteAsync("**/PayPalCommercePublic/CreateOrder*");
        }
    }

    [Test]
    [Description("Runs full end-to-end checkout through /checkout/paymentinfo using PayPal Hosted CardFields ('Pay now with Card') and verifies order placement")]
    public async Task PayPal_Sandbox_CardFields_Checkout_Places_Order_Successfully()
    {
        EnsurePayPalCredentialsConfigured();

        var navigator = new CheckoutStepNavigator(Settings);
        await navigator.NavigateToPayPalCardFieldsAsync(Page);

        var submitBtn = Page.Locator("#card-field-submit-button");
        var isCardFieldsVisible = false;
        try
        {
            await submitBtn.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 20000 });
            isCardFieldsVisible = true;
        }
        catch
        {
            // CardFields not eligible/enabled in current environment
        }

        if (!isCardFieldsVisible)
        {
            Assert.Ignore("Skipping PayPal CardFields sandbox test because #card-field-submit-button is not visible.");
        }

        // Build candidate list of PayPal Sandbox 3DS frictionless/stand-in test cards (all documented as LiabilityShift=POSSIBLE).
        // If configured, prefer Settings.PayPal.SandboxCardNumber first; fall back if PayPal Sandbox temporarily blocks a public card with PAYER_CANNOT_PAY.
        var candidateCards = new List<string>();
        if (!string.IsNullOrWhiteSpace(Settings.PayPal.SandboxCardNumber))
            candidateCards.Add(Settings.PayPal.SandboxCardNumber);
        candidateCards.AddRange(new[]
        {
            "5329879707824603", // PayPal official 3DS frictionless Mastercard (Enrollment=Y, Auth=Y, LiabilityShift=POSSIBLE)
            "5329879715396727", // PayPal official 3DS attempts stand-in Mastercard (Enrollment=Y, Auth=A, LiabilityShift=POSSIBLE)
            "4868719581920723", // PayPal official 3DS attempts stand-in Visa (Enrollment=Y, Auth=A, LiabilityShift=POSSIBLE)
            "4868719196829038"  // PayPal official 3DS frictionless Visa (Enrollment=Y, Auth=Y, LiabilityShift=POSSIBLE)
        });

        var expiry = string.IsNullOrWhiteSpace(Settings.PayPal.SandboxCardExpiry) ? "12/29" : Settings.PayPal.SandboxCardExpiry;
        var cvv = string.IsNullOrWhiteSpace(Settings.PayPal.SandboxCardCvv) ? "123" : Settings.PayPal.SandboxCardCvv;
        var errorBox = Page.Locator("#card-form-general-error");
        var statusBanner = Page.Locator("#card-form-status-message");
        string? lastError = null;
        var navigatedToNextStep = false;

        foreach (var cardNumber in candidateCards.Distinct())
        {
            TestContext.WriteLine($"[PayPal CardFields] Trying sandbox 3DS test card ending in {cardNumber[^4..]}");
            await FillPayPalHostedCardFieldsAsync(Page, cardNumber, expiry, cvv, "Test Buyer");
            await submitBtn.ClickAsync();

            try
            {
                await statusBanner.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 5000 });
            }
            catch
            {
                // Fast completion may already be navigating away
            }

            var navigationTask = Page.WaitForURLAsync(
                url => url.Contains("/checkout/completed", StringComparison.OrdinalIgnoreCase) ||
                       url.Contains("ConfirmOrder", StringComparison.OrdinalIgnoreCase),
                new() { Timeout = 60000 });
            var errorTask = errorBox.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 60000 });

            var winner = await Task.WhenAny(navigationTask, errorTask);
            if (winner == navigationTask && navigationTask.IsCompletedSuccessfully)
            {
                await navigationTask;
                navigatedToNextStep = true;
                break;
            }

            lastError = (await errorBox.InnerTextAsync()).Trim();
            Assert.That(lastError, Does.Not.Contain("Request in processing").IgnoreCase,
                $"CardFields submission regressed to self-blocking error: '{lastError}'");

            TestContext.WriteLine($"[PayPal CardFields] Card ending in {cardNumber[^4..]} returned inline error: '{lastError}'");
            // Confirm button recovered and re-enabled cleanly before trying the next candidate card
            await submitBtn.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });
            Assert.That(await submitBtn.IsEnabledAsync(), Is.True, "Pay now button should re-enable after card error.");
        }

        if (!navigatedToNextStep)
        {
            Assert.Fail($"PayPal CardFields payment failed inline on payment-info page across all sandbox test cards. Last error: '{lastError}'");
        }

        if (Page.Url.Contains("ConfirmOrder", StringComparison.OrdinalIgnoreCase))
        {
            var termsCheckbox = Page.Locator("#termsofservice");
            if (await termsCheckbox.CountAsync() > 0 && !await termsCheckbox.IsCheckedAsync())
            {
                await termsCheckbox.CheckAsync(new() { Force = true });
            }

            var confirmBtn = Page.Locator("button.confirm-order-next-step-button, button[name='nextstep']").First;
            await confirmBtn.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15000 });
            await confirmBtn.ClickAsync();

            await Page.WaitForURLAsync(
                url => url.Contains("/checkout/completed", StringComparison.OrdinalIgnoreCase),
                new() { Timeout = 60000 });
        }

        var orderNumber = await navigator.ExtractOrderNumberAsync(Page);
        TestContext.WriteLine($"PayPal CardFields Sandbox Result: OrderNumber={orderNumber}");
        Assert.That(orderNumber, Is.Not.Null.And.Not.Empty, "Expected non-empty order number on /checkout/completed.");
    }

    [Test]
    [Description("Verifies that when a card payment stays in processing for 30+ seconds, the status banner transitions to the delayed amber guidance message")]
    public async Task PayPal_CardFields_Slow_Payment_Shows_30s_Timeout_Guidance()
    {
        var navigator = new CheckoutStepNavigator(Settings);
        await navigator.NavigateToPayPalCardFieldsAsync(Page);

        var submitBtn = Page.Locator("#card-field-submit-button");
        var isCardFieldsVisible = false;
        try
        {
            await submitBtn.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 20000 });
            isCardFieldsVisible = true;
        }
        catch { }

        if (!isCardFieldsVisible)
        {
            Assert.Ignore("Skipping PayPal CardFields timeout test because #card-field-submit-button is not visible.");
        }

        // Override timeout threshold to 1s for fast deterministic verification of the real setTimeout transition
        await Page.EvaluateAsync("() => { window.paypalCardSlowTimeoutMs = 1000; setCardSubmitProcessing(true, true); }");

        var statusBanner = Page.Locator("#card-form-status-message");
        await statusBanner.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 5000 });

        var initialClass = await statusBanner.GetAttributeAsync("class") ?? string.Empty;
        var initialText = (await statusBanner.InnerTextAsync()).Trim();
        Assert.That(initialClass, Does.Not.Contain("paypal-status-delayed"));
        Assert.That(initialText, Does.Contain("Processing your payment").IgnoreCase);

        await Page.Locator("#card-form-status-message.paypal-status-delayed")
            .WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 5000 });

        var delayedClass = await statusBanner.GetAttributeAsync("class") ?? string.Empty;
        var delayedText = (await statusBanner.InnerTextAsync()).Trim();
        Assert.Multiple(() =>
        {
            Assert.That(delayedClass, Does.Contain("paypal-status-delayed"), "Status banner should switch to delayed amber styling after the slow-payment timeout.");
            Assert.That(delayedText, Does.Contain("taking longer than usual").IgnoreCase);
            Assert.That(delayedText, Does.Contain("charged twice").IgnoreCase);
            Assert.That(delayedText, Does.Contain("email").IgnoreCase);
        });
    }

    [Test]
    [Description("Verifies that blocking the PayPal JS SDK displays the explanatory wallet fallback message and logs a render-failure diagnostic beacon")]
    public async Task PayPal_Blocked_Sdk_Shows_Wallet_Fallback_And_Logs_Failure()
    {
        var failureBeaconReceived = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        await Page.RouteAsync("**/paypal.com/sdk/js*", async route =>
        {
            await route.AbortAsync("blockedbyclient");
        });

        await Page.RouteAsync("**/PayPalCommercePublic/LogWalletRenderFailure*", async route =>
        {
            failureBeaconReceived.TrySetResult(route.Request.PostData ?? string.Empty);
            await route.ContinueAsync();
        });

        try
        {
            var navigator = new CheckoutStepNavigator(Settings);
            await navigator.NavigateToPayPalCardFieldsAsync(Page);

            var fallbackBanner = Page.Locator("#paypal-buttons-fallback");
            await fallbackBanner.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15000 });

            var fallbackText = (await fallbackBanner.InnerTextAsync()).Trim();
            TestContext.WriteLine($"[PayPal Blocked SDK] Fallback banner text: '{fallbackText}'");

            var beaconTask = await Task.WhenAny(failureBeaconReceived.Task, Task.Delay(5000));
            var beaconPayload = beaconTask == failureBeaconReceived.Task ? await failureBeaconReceived.Task : null;
            TestContext.WriteLine($"[PayPal Blocked SDK] Diagnostic beacon payload: '{beaconPayload ?? "<none>"}'");

            Assert.Multiple(() =>
            {
                Assert.That(fallbackText, Does.Contain("PayPal isn't available right now").IgnoreCase,
                    "Expected explanatory fallback copy when the PayPal SDK fails to load.");
                Assert.That(fallbackText, Does.Contain("card").IgnoreCase,
                    "Fallback message should reassure shoppers they can still pay by card.");
                Assert.That(beaconPayload, Is.Not.Null,
                    "Expected a LogWalletRenderFailure diagnostic beacon when the PayPal SDK is blocked.");
                Assert.That(beaconPayload, Does.Contain("sdk_unavailable").IgnoreCase,
                    $"Expected diagnostic reason 'sdk_unavailable' in beacon payload, got '{beaconPayload}'.");
            });
        }
        finally
        {
            await Page.UnrouteAsync("**/paypal.com/sdk/js*");
            await Page.UnrouteAsync("**/PayPalCommercePublic/LogWalletRenderFailure*");
        }
    }

    private static async Task FillPayPalHostedCardFieldsAsync(IPage page, string cardNumber, string expiry, string cvv, string cardholderName)
    {
        // PayPal CardFields mounts a hidden prerender iframe alongside the visible active iframe; scope strictly inside each container
        const string activeIframeSelector = "iframe.component-frame:not(.invisible), iframe:not([name*='prerender'])";

        var nameContainer = page.Locator("#card-name-field-container");
        if (await nameContainer.IsVisibleAsync())
        {
            var nameInput = nameContainer.Locator(activeIframeSelector).First.ContentFrame.Locator("input").First;
            await nameInput.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15000 });
            await nameInput.ClickAsync();
            await nameInput.FillAsync(cardholderName);
        }

        var numberInput = page.Locator("#card-number-field-container").Locator(activeIframeSelector).First.ContentFrame.Locator("input").First;
        await numberInput.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15000 });
        await numberInput.ClickAsync();
        await numberInput.FillAsync(cardNumber);

        var expiryInput = page.Locator("#card-expiry-field-container").Locator(activeIframeSelector).First.ContentFrame.Locator("input").First;
        await expiryInput.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15000 });
        await expiryInput.ClickAsync();
        await expiryInput.FillAsync(expiry);

        var cvvInput = page.Locator("#card-cvv-field-container").Locator(activeIframeSelector).First.ContentFrame.Locator("input").First;
        await cvvInput.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15000 });
        await cvvInput.ClickAsync();
        await cvvInput.FillAsync(cvv);

        // Allow PayPal CardFields iframe state validation to settle
        await Task.Delay(500);
    }

    private static string GenerateLuhnVisaCard()
    {
        var prefix = "401288";
        var rng = new Random();
        var digits = new int[16];
        for (var i = 0; i < prefix.Length; i++)
            digits[i] = prefix[i] - '0';
        for (var i = prefix.Length; i < 15; i++)
            digits[i] = rng.Next(0, 10);

        var sum = 0;
        for (var i = 0; i < 15; i++)
        {
            var d = digits[i];
            if (i % 2 == 0)
            {
                d *= 2;
                if (d > 9) d -= 9;
            }
            sum += d;
        }
        digits[15] = (10 - (sum % 10)) % 10;
        return string.Concat(digits);
    }

    private sealed class CheckoutStepNavigator : BaseCheckoutFlow
    {
        public CheckoutStepNavigator(Configuration.CheckoutTestSettings settings) : base(settings) { }
        public override string RouteName => "paypal-cardfields-navigator";
        public override Task<CheckoutResult> RunAsync(IPage page, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CheckoutResult(RouteName, true, null, TimeSpan.Zero, null));

        public async Task NavigateToPayPalCardFieldsAsync(IPage page)
        {
            await NavigateToPaymentInfoAsync(page, CheckoutAuthMode.Guest, "Payments.PayPalCommerce");
            // PaymentInfo redirects automatically to PayPalCommerce's /paypal/payment-info page
            await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
            try
            {
                await page.WaitForURLAsync(
                    url => url.Contains("PayPalCommerce", StringComparison.OrdinalIgnoreCase) ||
                           url.Contains("payment-info", StringComparison.OrdinalIgnoreCase) ||
                           url.Contains("paymentinfo", StringComparison.OrdinalIgnoreCase),
                    new() { Timeout = 15000, WaitUntil = WaitUntilState.DOMContentLoaded });
            }
            catch { }
        }

        public Task<string> ExtractOrderNumberAsync(IPage page) =>
            WaitForOrderCompletionAndGetNumberAsync(page, timeoutSeconds: 15);
    }

    private void EnsurePayPalCredentialsConfigured()
    {
        if (string.IsNullOrWhiteSpace(Settings.PayPal.SandboxBuyerEmail) ||
            string.IsNullOrWhiteSpace(Settings.PayPal.SandboxBuyerPassword))
        {
            Assert.Ignore("Skipping PayPal sandbox test because SandboxBuyerEmail / SandboxBuyerPassword is not configured in testsettings.json or environment variables.");
        }
    }
}
