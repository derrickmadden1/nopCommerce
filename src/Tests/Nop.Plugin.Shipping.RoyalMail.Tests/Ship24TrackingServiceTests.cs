using FluentAssertions;
using Moq;
using Nop.Core.Caching;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Directory;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Shipping;
using Nop.Data;
using Nop.Plugin.Shipping.RoyalMail.Domain;
using Nop.Plugin.Shipping.RoyalMail.Models;
using Nop.Plugin.Shipping.RoyalMail.Services;
using Nop.Services.Common;
using Nop.Services.Directory;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Shipping;
using NUnit.Framework;

namespace Nop.Plugin.Shipping.RoyalMail.Tests;

[TestFixture]
public class Ship24TrackingServiceTests
{
    private List<Ship24TrackingRecord> _store = null!;
    private int _nextRecordId;
    private DateTime _currentUtc;
    private RoyalMailSettings _settings = null!;
    private Mock<IRepository<Ship24TrackingRecord>> _repository = null!;
    private Mock<IShip24ApiClient> _apiClient = null!;
    private Mock<IOrderService> _orderService = null!;
    private Mock<IShipmentService> _shipmentService = null!;
    private Mock<IOrderProcessingService> _orderProcessingService = null!;
    private Mock<IAddressService> _addressService = null!;
    private Mock<ICountryService> _countryService = null!;
    private Mock<ILogger> _logger = null!;
    private Ship24TrackingService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _store = [];
        _nextRecordId = 1;
        _currentUtc = new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc);

        _settings = new RoyalMailSettings
        {
            WebTrackingUrlFormat = RoyalMailDefaults.WebTrackingUrlFormat,
            Ship24Enabled = true,
            Ship24ApiKey = "apik_live_secret",
            Ship24WebhookSecret = "whsec_royalmail_123",
            Ship24MonthlyQuotaLimit = 10,
            Ship24CourierCode = "gb-post",
            Ship24NotifyCustomerOnDelivery = true,
            Ship24PollingEnabled = true,
            Ship24PollingIntervalMinutes = 240
        };

        _repository = new Mock<IRepository<Ship24TrackingRecord>>();
        _repository
            .Setup(r => r.GetAllAsync(
                It.IsAny<Func<IQueryable<Ship24TrackingRecord>, IQueryable<Ship24TrackingRecord>>>(),
                It.IsAny<Func<ICacheKeyService, CacheKey>>(),
                It.IsAny<bool>()))
            .ReturnsAsync(() => _store.ToList());

        _repository
            .Setup(r => r.InsertAsync(It.IsAny<Ship24TrackingRecord>(), It.IsAny<bool>()))
            .Callback<Ship24TrackingRecord, bool>((entity, _) =>
            {
                entity.Id = _nextRecordId++;
                _store.Add(entity);
            })
            .Returns(Task.CompletedTask);

        _repository
            .Setup(r => r.UpdateAsync(It.IsAny<Ship24TrackingRecord>(), It.IsAny<bool>()))
            .Returns(Task.CompletedTask);

        _apiClient = new Mock<IShip24ApiClient>();
        _orderService = new Mock<IOrderService>();
        _shipmentService = new Mock<IShipmentService>();
        _orderProcessingService = new Mock<IOrderProcessingService>();
        _addressService = new Mock<IAddressService>();
        _countryService = new Mock<ICountryService>();
        _logger = new Mock<ILogger>();

        _service = new Ship24TrackingService(
            _repository.Object,
            _apiClient.Object,
            _orderService.Object,
            _shipmentService.Object,
            _orderProcessingService.Object,
            _addressService.Object,
            _countryService.Object,
            _logger.Object,
            _settings,
            () => _currentUtc);
    }

    [Test]
    public async Task RegisterShipmentAsync_TracksFirst10_AndGracefullyFallsBackOn11th()
    {
        var apiCallCount = 0;
        _apiClient
            .Setup(c => c.CreateTrackerAsync(It.IsAny<Ship24CreateTrackerRequest>(), _settings.Ship24ApiKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Ship24CreateTrackerRequest req, string _, CancellationToken _) =>
            {
                apiCallCount++;
                return new Ship24ApiResult<Ship24TrackerInfo>
                {
                    Success = true,
                    StatusCode = 201,
                    Data = new Ship24TrackerInfo
                    {
                        TrackerId = $"trk-{apiCallCount}",
                        TrackingNumber = req.TrackingNumber
                    }
                };
            });

        // Register 10 Royal Mail shipments (within free-tier monthly quota)
        for (var i = 1; i <= 10; i++)
        {
            var order = CreateOrder(100 + i);
            var shipment = CreateShippedShipment(i, order.Id, $"YD 0000 000{i} 9GB");
            await _service.RegisterShipmentAsync(shipment);
        }

        apiCallCount.Should().Be(10);

        // 11th shipment should NOT call Ship24 API, should mark QuotaExceeded, add an internal order note,
        // and Royal Mail web tracking URL should still work seamlessly!
        var order11 = CreateOrder(111);
        var shipment11 = CreateShippedShipment(11, order11.Id, "YD 0000 0011 9GB");
        await _service.RegisterShipmentAsync(shipment11);

        apiCallCount.Should().Be(10, "shipment #11 must not call Ship24 once local 10/month quota is reached");

        var record11 = _store.Single(r => r.ShipmentId == 11);
        record11.Status.Should().Be(RoyalMailDefaults.TrackingStatus.QuotaExceeded);
        record11.Ship24TrackerId.Should().BeNull();
        record11.QuotaYearMonth.Should().BeNull();

        _orderService.Verify(
            o => o.InsertOrderNoteAsync(It.Is<OrderNote>(n =>
                n.OrderId == order11.Id &&
                !n.DisplayToCustomer &&
                n.Note.Contains("quota", StringComparison.OrdinalIgnoreCase))),
            Times.Once);

        var usage = await _service.GetCurrentMonthQuotaUsageAsync();
        usage.TrackedThisMonth.Should().Be(10);
        usage.FallbackThisMonth.Should().Be(1);
        usage.IsQuotaExhausted.Should().BeTrue();
        usage.Remaining.Should().Be(0);

        // Verify fallback tracking link & zero-API-call event retrieval still work
        var tracker = new RoyalMailShipmentTracker(_settings, _service);
        var url = await tracker.GetUrlAsync(shipment11.TrackingNumber, shipment11);
        url.Should().Be("https://www.royalmail.com/track-your-item#/tracking-results/YD000000119GB");

        var events = await tracker.GetShipmentEventsAsync(shipment11.TrackingNumber, shipment11);
        events.Should().BeEmpty();
    }

    [Test]
    public async Task RegisterShipmentAsync_ResetsQuotaInNextUtcMonth()
    {
        // Fill 10 trackers in December 2026
        for (var i = 1; i <= 10; i++)
        {
            _store.Add(new Ship24TrackingRecord
            {
                Id = _nextRecordId++,
                ShipmentId = i,
                OrderId = 100 + i,
                TrackingNumber = $"YD000000{i:D2}9GB",
                Ship24TrackerId = $"trk-{i}",
                Status = RoyalMailDefaults.TrackingStatus.Registered,
                QuotaYearMonth = "2026-12",
                CreatedOnUtc = _currentUtc,
                UpdatedOnUtc = _currentUtc
            });
        }

        // Advance clock to January 2027
        _currentUtc = new DateTime(2027, 1, 2, 10, 0, 0, DateTimeKind.Utc);

        _apiClient
            .Setup(c => c.CreateTrackerAsync(It.IsAny<Ship24CreateTrackerRequest>(), _settings.Ship24ApiKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Ship24ApiResult<Ship24TrackerInfo>
            {
                Success = true,
                StatusCode = 201,
                Data = new Ship24TrackerInfo { TrackerId = "trk-jan-1", TrackingNumber = "YD999999999GB" }
            });

        var janOrder = CreateOrder(201);
        var janShipment = CreateShippedShipment(50, janOrder.Id, "YD 9999 9999 9GB");

        await _service.RegisterShipmentAsync(janShipment);

        _apiClient.Verify(
            c => c.CreateTrackerAsync(
                It.Is<Ship24CreateTrackerRequest>(r =>
                    r.TrackingNumber == "YD999999999GB" &&
                    r.OriginCountryCode == "GB" &&
                    r.CourierCode!.Contains("gb-post")),
                _settings.Ship24ApiKey,
                It.IsAny<CancellationToken>()),
            Times.Once);

        var usage = await _service.GetCurrentMonthQuotaUsageAsync();
        usage.YearMonth.Should().Be("2027-01");
        usage.TrackedThisMonth.Should().Be(1);
        usage.IsQuotaExhausted.Should().BeFalse();
    }

    [Test]
    public async Task RegisterShipmentAsync_HandlesReactiveHttp402QuotaErrorGracefully()
    {
        _apiClient
            .Setup(c => c.CreateTrackerAsync(It.IsAny<Ship24CreateTrackerRequest>(), _settings.Ship24ApiKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Ship24ApiResult<Ship24TrackerInfo>
            {
                Success = false,
                StatusCode = 402,
                IsQuotaExceeded = true,
                ErrorCode = "quota_limit_reached",
                ErrorMessage = "Quota limit reached"
            });

        var order = CreateOrder(301);
        var shipment = CreateShippedShipment(60, order.Id, "YD 1234 5678 9GB");

        await _service.RegisterShipmentAsync(shipment);

        var record = _store.Single(r => r.ShipmentId == 60);
        record.Status.Should().Be(RoyalMailDefaults.TrackingStatus.QuotaExceeded);
        record.QuotaYearMonth.Should().BeNull();
        _orderService.Verify(o => o.InsertOrderNoteAsync(It.IsAny<OrderNote>()), Times.Once);
    }

    [Test]
    public async Task RegisterShipmentAsync_SkipsPickupUnshippedAndDuplicateShipments()
    {
        _apiClient
            .Setup(c => c.CreateTrackerAsync(It.IsAny<Ship24CreateTrackerRequest>(), _settings.Ship24ApiKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Ship24ApiResult<Ship24TrackerInfo>
            {
                Success = true,
                StatusCode = 201,
                Data = new Ship24TrackerInfo { TrackerId = "trk-unique", TrackingNumber = "YD111111111GB" }
            });

        // PickupInStore order -> skipped
        var pickupOrder = CreateOrder(401, pickupInStore: true);
        await _service.RegisterShipmentAsync(CreateShippedShipment(70, pickupOrder.Id, "YD111111111GB"));

        // Unshipped shipment -> skipped
        var normalOrder = CreateOrder(402);
        var unshipped = new Shipment { Id = 71, OrderId = normalOrder.Id, TrackingNumber = "YD222222222GB", ShippedDateUtc = null };
        await _service.RegisterShipmentAsync(unshipped);

        // Blank tracking number -> skipped
        await _service.RegisterShipmentAsync(CreateShippedShipment(72, normalOrder.Id, "   "));

        // Same dispatched shipment fired twice (EntityUpdatedEvent + ShipmentSentEvent) -> only 1 API call!
        var dispatched = CreateShippedShipment(73, normalOrder.Id, "YD 1111 1111 1GB");
        await _service.RegisterShipmentAsync(dispatched);
        await _service.RegisterShipmentAsync(dispatched);

        _apiClient.Verify(
            c => c.CreateTrackerAsync(It.IsAny<Ship24CreateTrackerRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Test]
    public async Task ProcessWebhookPayloadAsync_RejectsInvalidOrMissingSecret()
    {
        const string payload = """{"trackings":[]}""";

        (await _service.ProcessWebhookPayloadAsync(payload, "")).Should().Be(Ship24WebhookOutcome.Unauthorized);
        (await _service.ProcessWebhookPayloadAsync(payload, "Bearer wrong_secret")).Should().Be(Ship24WebhookOutcome.Unauthorized);
        (await _service.ProcessWebhookPayloadAsync(payload, "Basic whsec_royalmail_123")).Should().Be(Ship24WebhookOutcome.Unauthorized);

        // Unconfigured webhook secret must also fail closed
        _settings.Ship24WebhookSecret = "";
        (await _service.ProcessWebhookPayloadAsync(payload, "Bearer anything")).Should().Be(Ship24WebhookOutcome.Unauthorized);
    }

    [Test]
    public async Task ProcessWebhookPayloadAsync_MarksDelivered_EmailsCustomerOnce_AndCachesEvents()
    {
        var shipment = CreateShippedShipment(80, 501, "YD026061069GB");
        _shipmentService.Setup(s => s.GetShipmentByIdAsync(80)).ReturnsAsync(() => shipment);
        _orderProcessingService
            .Setup(o => o.DeliverAsync(shipment, true))
            .Callback<Shipment, bool>((s, _) => s.DeliveryDateUtc = _currentUtc)
            .Returns(Task.CompletedTask);

        _store.Add(new Ship24TrackingRecord
        {
            Id = _nextRecordId++,
            ShipmentId = 80,
            OrderId = 501,
            TrackingNumber = "YD026061069GB",
            Ship24TrackerId = "trk-80",
            Status = RoyalMailDefaults.TrackingStatus.Registered,
            StatusMilestone = "in_transit",
            QuotaYearMonth = "2026-12",
            CreatedOnUtc = _currentUtc.AddDays(-1),
            UpdatedOnUtc = _currentUtc.AddDays(-1)
        });

        const string deliveredWebhook = """
            {
              "trackings": [
                {
                  "tracker": {
                    "trackerId": "trk-80",
                    "trackingNumber": "YD026061069GB"
                  },
                  "shipment": {
                    "statusMilestone": "delivered"
                  },
                  "events": [
                    {
                      "eventId": "evt-2",
                      "status": "Delivered to Porch",
                      "occurrenceDatetime": "2026-12-10T08:45:00Z",
                      "location": "Bristol MC",
                      "courierCode": "gb-post",
                      "statusMilestone": "delivered"
                    }
                  ]
                }
              ]
            }
            """;

        var outcome1 = await _service.ProcessWebhookPayloadAsync(deliveredWebhook, "Bearer whsec_royalmail_123");
        outcome1.Should().Be(Ship24WebhookOutcome.Ok);

        // Duplicate webhook retry must NOT email customer a second time
        var outcome2 = await _service.ProcessWebhookPayloadAsync(deliveredWebhook, "Bearer whsec_royalmail_123");
        outcome2.Should().Be(Ship24WebhookOutcome.Ok);

        _orderProcessingService.Verify(o => o.DeliverAsync(shipment, true), Times.Once);

        var record = _store.Single(r => r.ShipmentId == 80);
        record.Status.Should().Be(RoyalMailDefaults.TrackingStatus.Delivered);
        record.StatusMilestone.Should().Be("delivered");
        record.DeliveryNotified.Should().BeTrue();
        record.LastWebhookOnUtc.Should().Be(_currentUtc);

        // Cached events should be served locally with ZERO API calls
        var cachedEvents = await _service.GetCachedShipmentEventsAsync("YD 0260 6106 9GB", shipment);
        cachedEvents.Should().HaveCount(1);
        cachedEvents[0].EventName.Should().Be("Delivered to Porch");
        cachedEvents[0].Location.Should().Be("Bristol MC");
        cachedEvents[0].CountryCode.Should().Be("GB");
        _apiClient.VerifyNoOtherCalls();
    }

    [Test]
    public async Task SyncPendingTrackingsAsync_PollsActiveTracker_AndMarksDeliveredWhenWebhookMissed()
    {
        var shipment = CreateShippedShipment(90, 601, "YD555555555GB");
        _shipmentService.Setup(s => s.GetShipmentByIdAsync(90)).ReturnsAsync(() => shipment);
        _orderProcessingService
            .Setup(o => o.DeliverAsync(shipment, true))
            .Callback<Shipment, bool>((s, _) => s.DeliveryDateUtc = _currentUtc)
            .Returns(Task.CompletedTask);

        _store.Add(new Ship24TrackingRecord
        {
            Id = _nextRecordId++,
            ShipmentId = 90,
            OrderId = 601,
            TrackingNumber = "YD555555555GB",
            Ship24TrackerId = "trk-90",
            Status = RoyalMailDefaults.TrackingStatus.Registered,
            StatusMilestone = "out_for_delivery",
            QuotaYearMonth = "2026-12",
            LastPolledOnUtc = _currentUtc.AddHours(-5), // > 4h polling interval
            CreatedOnUtc = _currentUtc.AddDays(-2),
            UpdatedOnUtc = _currentUtc.AddHours(-5)
        });

        _apiClient
            .Setup(c => c.GetTrackerResultsAsync("trk-90", _settings.Ship24ApiKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Ship24ApiResult<Ship24TrackingItem>
            {
                Success = true,
                StatusCode = 200,
                Data = new Ship24TrackingItem
                {
                    Tracker = new Ship24TrackerInfo { TrackerId = "trk-90", TrackingNumber = "YD555555555GB" },
                    Shipment = new Ship24ShipmentInfo { StatusMilestone = "delivered" },
                    Events =
                    [
                        new Ship24EventInfo
                        {
                            Status = "Delivered by Royal Mail",
                            OccurrenceDatetime = "2026-12-10T08:30:00Z",
                            Location = "Manchester DO",
                            CourierCode = "gb-post",
                            StatusMilestone = "delivered"
                        }
                    ]
                }
            });

        var summary = await _service.SyncPendingTrackingsAsync(forcePoll: false);

        summary.PolledTrackers.Should().Be(1);
        summary.MarkedDelivered.Should().Be(1);
        summary.StoppedEarlyDueToLimit.Should().BeFalse();

        _orderProcessingService.Verify(o => o.DeliverAsync(shipment, true), Times.Once);
        _store.Single(r => r.ShipmentId == 90).Status.Should().Be(RoyalMailDefaults.TrackingStatus.Delivered);
    }

    private Order CreateOrder(int orderId, bool pickupInStore = false)
    {
        var order = new Order
        {
            Id = orderId,
            CustomOrderNumber = orderId.ToString(),
            PickupInStore = pickupInStore,
            ShippingAddressId = 1000 + orderId
        };

        _orderService.Setup(o => o.GetOrderByIdAsync(orderId)).ReturnsAsync(order);
        _addressService.Setup(a => a.GetAddressByIdAsync(1000 + orderId)).ReturnsAsync(new Address
        {
            Id = 1000 + orderId,
            CountryId = 1,
            ZipPostalCode = "SW1A 1AA"
        });
        _countryService.Setup(c => c.GetCountryByIdAsync(1)).ReturnsAsync(new Country
        {
            Id = 1,
            TwoLetterIsoCode = "GB"
        });

        return order;
    }

    private Shipment CreateShippedShipment(int shipmentId, int orderId, string trackingNumber)
    {
        var shipment = new Shipment
        {
            Id = shipmentId,
            OrderId = orderId,
            TrackingNumber = trackingNumber,
            ShippedDateUtc = _currentUtc.AddHours(-1)
        };

        _shipmentService.Setup(s => s.GetShipmentByIdAsync(shipmentId)).ReturnsAsync(shipment);
        return shipment;
    }
}
