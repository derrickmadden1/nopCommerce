using System.Net;
using System.Text;
using FluentAssertions;
using Moq;
using Nop.Plugin.Shipping.RoyalMail.Models;
using Nop.Plugin.Shipping.RoyalMail.Services;
using NUnit.Framework;

namespace Nop.Plugin.Shipping.RoyalMail.Tests;

[TestFixture]
public class Ship24ApiClientTests
{
    [Test]
    public async Task CreateTrackerAsync_ReturnsTrackerId_AndSendsBearerAuth()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;

        var handler = new StubHttpMessageHandler(async req =>
        {
            capturedRequest = req;
            capturedBody = await req.Content!.ReadAsStringAsync();

            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent(
                    """
                    {
                      "data": {
                        "tracker": {
                          "trackerId": "trk-royalmail-123",
                          "trackingNumber": "YD026061069GB",
                          "isSubscribed": true
                        }
                      }
                    }
                    """,
                    Encoding.UTF8,
                    "application/json")
            };
        });

        var client = CreateClient(handler);

        var result = await client.CreateTrackerAsync(
            new Ship24CreateTrackerRequest
            {
                TrackingNumber = "YD026061069GB",
                CourierCode = ["gb-post"],
                OriginCountryCode = "GB",
                DestinationCountryCode = "GB",
                DestinationPostCode = "SW1A 1AA"
            },
            "apik_test_123");

        result.Success.Should().BeTrue();
        result.Data.Should().NotBeNull();
        result.Data.TrackerId.Should().Be("trk-royalmail-123");
        capturedRequest.Should().NotBeNull();
        capturedRequest!.Headers.Authorization!.Scheme.Should().Be("Bearer");
        capturedRequest.Headers.Authorization.Parameter.Should().Be("apik_test_123");
        capturedBody.Should().Contain("gb-post");
        capturedBody.Should().Contain("YD026061069GB");
    }

    [Test]
    public async Task CreateTrackerAsync_MapsHttp402QuotaLimitReached_ToIsQuotaExceeded()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.PaymentRequired)
            {
                Content = new StringContent(
                    """
                    {
                      "errors": [
                        {
                          "code": "quota_limit_reached",
                          "message": "Monthly shipment quota exceeded."
                        }
                      ],
                      "data": null
                    }
                    """,
                    Encoding.UTF8,
                    "application/json")
            }));

        var client = CreateClient(handler);

        var result = await client.CreateTrackerAsync(
            new Ship24CreateTrackerRequest { TrackingNumber = "YD026061069GB" },
            "apik_test_123");

        result.Success.Should().BeFalse();
        result.StatusCode.Should().Be(402);
        result.IsQuotaExceeded.Should().BeTrue();
        result.IsRateLimited.Should().BeFalse();
        result.ErrorCode.Should().Be("quota_limit_reached");
    }

    [Test]
    public async Task CreateTrackerAsync_MapsHttp429_ToIsRateLimited_NotQuotaExceeded()
    {
        var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("""{"errors":[{"code":"rate_limit_exceeded","message":"Too many requests"}]}""", Encoding.UTF8, "application/json")
        };
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(12));

        var handler = new StubHttpMessageHandler(_ => Task.FromResult(response));
        var client = CreateClient(handler);

        var result = await client.CreateTrackerAsync(
            new Ship24CreateTrackerRequest { TrackingNumber = "YD026061069GB" },
            "apik_test_123");

        result.Success.Should().BeFalse();
        result.StatusCode.Should().Be(429);
        result.IsRateLimited.Should().BeTrue();
        result.IsQuotaExceeded.Should().BeFalse();
        result.RetryAfterSeconds.Should().Be(12);
    }

    [Test]
    public async Task GetTrackerResultsAsync_DeserializesDeliveredMilestoneAndEvents()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    {
                      "data": {
                        "trackings": [
                          {
                            "tracker": {
                              "trackerId": "trk-1",
                              "trackingNumber": "YD026061069GB"
                            },
                            "shipment": {
                              "statusMilestone": "delivered"
                            },
                            "events": [
                              {
                                "eventId": "evt-1",
                                "status": "Delivered to safeplace",
                                "occurrenceDatetime": "2026-12-10T10:15:00Z",
                                "location": "London DO",
                                "courierCode": "gb-post",
                                "statusMilestone": "delivered"
                              }
                            ]
                          }
                        ]
                      }
                    }
                    """,
                    Encoding.UTF8,
                    "application/json")
            }));

        var client = CreateClient(handler);

        var result = await client.GetTrackerResultsAsync("trk-1", "apik_test_123");

        result.Success.Should().BeTrue();
        result.Data.Should().NotBeNull();
        result.Data.Shipment.StatusMilestone.Should().Be("delivered");
        result.Data.Events.Should().HaveCount(1);
        result.Data.Events[0].Status.Should().Be("Delivered to safeplace");
    }

    private static Ship24ApiClient CreateClient(HttpMessageHandler handler)
    {
        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri(RoyalMailDefaults.Ship24ApiBaseUrl)
        };

        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(RoyalMailDefaults.Ship24HttpClientName))
            .Returns(httpClient);

        return new Ship24ApiClient(factory.Object);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _responder(request);
    }
}
