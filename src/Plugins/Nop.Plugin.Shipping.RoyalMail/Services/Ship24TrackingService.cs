using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Shipping;
using Nop.Data;
using Nop.Plugin.Shipping.RoyalMail.Domain;
using Nop.Plugin.Shipping.RoyalMail.Models;
using Nop.Services.Common;
using Nop.Services.Directory;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Shipping;
using Nop.Services.Shipping.Tracking;

namespace Nop.Plugin.Shipping.RoyalMail.Services;

/// <summary>
/// Ship24 tracking orchestration service with monthly free-tier quota guard and automatic delivery notification
/// </summary>
public class Ship24TrackingService : IShip24TrackingService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly Regex ClientTrackerIdRegex = new(@"^nop-s(?<shipmentId>\d+)-", RegexOptions.Compiled);

    private readonly IRepository<Ship24TrackingRecord> _trackingRepository;
    private readonly IShip24ApiClient _ship24ApiClient;
    private readonly IOrderService _orderService;
    private readonly IShipmentService _shipmentService;
    private readonly IOrderProcessingService _orderProcessingService;
    private readonly IAddressService _addressService;
    private readonly ICountryService _countryService;
    private readonly ILogger _logger;
    private readonly RoyalMailSettings _royalMailSettings;
    private readonly Func<DateTime> _utcNowProvider;

    public Ship24TrackingService(
        IRepository<Ship24TrackingRecord> trackingRepository,
        IShip24ApiClient ship24ApiClient,
        IOrderService orderService,
        IShipmentService shipmentService,
        IOrderProcessingService orderProcessingService,
        IAddressService addressService,
        ICountryService countryService,
        ILogger logger,
        RoyalMailSettings royalMailSettings)
        : this(
            trackingRepository,
            ship24ApiClient,
            orderService,
            shipmentService,
            orderProcessingService,
            addressService,
            countryService,
            logger,
            royalMailSettings,
            () => DateTime.UtcNow)
    {
    }

    internal Ship24TrackingService(
        IRepository<Ship24TrackingRecord> trackingRepository,
        IShip24ApiClient ship24ApiClient,
        IOrderService orderService,
        IShipmentService shipmentService,
        IOrderProcessingService orderProcessingService,
        IAddressService addressService,
        ICountryService countryService,
        ILogger logger,
        RoyalMailSettings royalMailSettings,
        Func<DateTime> utcNowProvider)
    {
        _trackingRepository = trackingRepository;
        _ship24ApiClient = ship24ApiClient;
        _orderService = orderService;
        _shipmentService = shipmentService;
        _orderProcessingService = orderProcessingService;
        _addressService = addressService;
        _countryService = countryService;
        _logger = logger;
        _royalMailSettings = royalMailSettings;
        _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);
    }

    public string NormalizeTrackingNumber(string trackingNumber)
    {
        if (string.IsNullOrWhiteSpace(trackingNumber))
            return string.Empty;

        return trackingNumber.Replace(" ", string.Empty).Trim().ToUpperInvariant();
    }

    public async Task<Ship24RegistrationResult> RegisterShipmentAsync(Shipment shipment, CancellationToken cancellationToken = default)
    {
        if (!_royalMailSettings.Ship24Enabled)
            return new Ship24RegistrationResult(false, "Skipped", "Ship24 tracking is disabled in plugin settings.");

        if (string.IsNullOrWhiteSpace(_royalMailSettings.Ship24ApiKey))
            return new Ship24RegistrationResult(false, "Skipped", "Ship24 API key is not configured.");

        if (shipment == null || shipment.Id <= 0)
            return new Ship24RegistrationResult(false, "Skipped", "Shipment could not be found.");

        // Only register shipments that have actually been dispatched and are not already delivered
        if (!shipment.ShippedDateUtc.HasValue)
        {
            await _logger.InformationAsync(
                $"Royal Mail Ship24: Skipped registering shipment #{shipment.Id} because it has not been marked as Shipped yet.");
            return new Ship24RegistrationResult(false, "Skipped", $"Shipment #{shipment.Id} is not marked as Shipped yet. Mark it as Shipped first.");
        }

        if (shipment.DeliveryDateUtc.HasValue)
        {
            await _logger.InformationAsync(
                $"Royal Mail Ship24: Skipped registering shipment #{shipment.Id} because it is already marked as Delivered.");
            return new Ship24RegistrationResult(false, "Skipped", $"Shipment #{shipment.Id} is already marked as Delivered.");
        }

        var trackingNumber = NormalizeTrackingNumber(shipment.TrackingNumber);
        if (string.IsNullOrEmpty(trackingNumber))
            return new Ship24RegistrationResult(false, "Skipped", $"Shipment #{shipment.Id} does not have a tracking number.");

        var order = await _orderService.GetOrderByIdAsync(shipment.OrderId);
        if (order == null || order.Deleted)
            return new Ship24RegistrationResult(false, "Skipped", $"Order #{shipment.OrderId} could not be loaded.");

        if (order.PickupInStore)
            return new Ship24RegistrationResult(false, "Skipped", $"Order #{order.CustomOrderNumber} is a Pickup in Store order.");

        var allRecords = await _trackingRepository.GetAllAsync(query => query, getCacheKey: null);
        var now = _utcNowProvider();
        var currentMonth = FormatYearMonth(now);

        // Check existing record for this exact (ShipmentId, TrackingNumber)
        var existingRecord = allRecords.FirstOrDefault(r =>
            r.ShipmentId == shipment.Id &&
            string.Equals(r.TrackingNumber, trackingNumber, StringComparison.OrdinalIgnoreCase));

        if (existingRecord != null)
        {
            if (existingRecord.Status is RoyalMailDefaults.TrackingStatus.Registered
                or RoyalMailDefaults.TrackingStatus.Delivered
                or RoyalMailDefaults.TrackingStatus.Expired)
            {
                return new Ship24RegistrationResult(false, existingRecord.Status, $"Shipment #{shipment.Id} ({trackingNumber}) is already tracked ({existingRecord.Status}).");
            }

            // Do not re-attempt a quota-exceeded shipment during the same calendar month
            if (existingRecord.Status == RoyalMailDefaults.TrackingStatus.QuotaExceeded &&
                FormatYearMonth(existingRecord.UpdatedOnUtc) == currentMonth)
            {
                return new Ship24RegistrationResult(false, RoyalMailDefaults.TrackingStatus.QuotaExceeded, $"Shipment #{shipment.Id} ({trackingNumber}) already fell back to Royal Mail web link due to monthly quota.");
            }
        }

        // If another record already registered this exact tracking number with Ship24, reuse its trackerId
        var reusableRecord = allRecords.FirstOrDefault(r =>
            !string.IsNullOrWhiteSpace(r.Ship24TrackerId) &&
            string.Equals(r.TrackingNumber, trackingNumber, StringComparison.OrdinalIgnoreCase));

        if (reusableRecord != null)
        {
            var reused = existingRecord ?? new Ship24TrackingRecord
            {
                ShipmentId = shipment.Id,
                OrderId = shipment.OrderId,
                TrackingNumber = trackingNumber,
                CreatedOnUtc = now
            };

            reused.Ship24TrackerId = reusableRecord.Ship24TrackerId;
            reused.Status = RoyalMailDefaults.TrackingStatus.Registered;
            reused.StatusMilestone = reusableRecord.StatusMilestone ?? "pending";
            reused.EventsJson = reusableRecord.EventsJson;
            reused.LastError = null;
            reused.UpdatedOnUtc = now;

            await UpsertRecordAsync(reused);
            return new Ship24RegistrationResult(true, RoyalMailDefaults.TrackingStatus.Registered, $"Reused existing Ship24 tracker ({reused.Ship24TrackerId}) for shipment #{shipment.Id}.");
        }

        // Proactive monthly quota check (protects the 10 shipments/month free plan)
        var monthlyLimit = _royalMailSettings.Ship24MonthlyQuotaLimit;
        var usedThisMonth = allRecords.Count(r =>
            string.Equals(r.QuotaYearMonth, currentMonth, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(r.Ship24TrackerId));

        if (monthlyLimit > 0 && usedThisMonth >= monthlyLimit)
        {
            var reason = $"Monthly Ship24 quota ({usedThisMonth}/{monthlyLimit}) reached for {currentMonth}. Falling back to Royal Mail web tracking link.";
            await RecordQuotaFallbackAsync(existingRecord, shipment, trackingNumber, now, reason);
            return new Ship24RegistrationResult(false, RoyalMailDefaults.TrackingStatus.QuotaExceeded, reason);
        }

        // Build Ship24 tracker registration request (always Royal Mail -> gb-post from GB)
        var courierCode = string.IsNullOrWhiteSpace(_royalMailSettings.Ship24CourierCode)
            ? RoyalMailDefaults.Ship24DefaultCourierCode
            : _royalMailSettings.Ship24CourierCode.Trim();

        string destinationCountryCode = null;
        string destinationPostCode = null;

        if (order.ShippingAddressId.HasValue)
        {
            var shippingAddress = await _addressService.GetAddressByIdAsync(order.ShippingAddressId.Value);
            if (shippingAddress != null)
            {
                destinationPostCode = string.IsNullOrWhiteSpace(shippingAddress.ZipPostalCode)
                    ? null
                    : shippingAddress.ZipPostalCode.Trim();

                if (shippingAddress.CountryId.HasValue)
                {
                    var country = await _countryService.GetCountryByIdAsync(shippingAddress.CountryId.Value);
                    if (!string.IsNullOrWhiteSpace(country?.TwoLetterIsoCode))
                        destinationCountryCode = country.TwoLetterIsoCode.Trim().ToUpperInvariant();
                }
            }
        }

        var createRequest = new Ship24CreateTrackerRequest
        {
            TrackingNumber = trackingNumber,
            CourierCode = [courierCode],
            OriginCountryCode = "GB",
            DestinationCountryCode = destinationCountryCode,
            DestinationPostCode = destinationPostCode,
            ClientTrackerId = BuildClientTrackerId(shipment.Id, trackingNumber),
            ShipmentReference = $"Order #{order.CustomOrderNumber}"
        };

        var apiResult = await _ship24ApiClient.CreateTrackerAsync(
            createRequest,
            _royalMailSettings.Ship24ApiKey,
            cancellationToken);

        if (apiResult.Success && !string.IsNullOrWhiteSpace(apiResult.Data?.TrackerId))
        {
            var record = existingRecord ?? new Ship24TrackingRecord
            {
                ShipmentId = shipment.Id,
                OrderId = shipment.OrderId,
                TrackingNumber = trackingNumber,
                CreatedOnUtc = now
            };

            record.Ship24TrackerId = apiResult.Data.TrackerId;
            record.Status = RoyalMailDefaults.TrackingStatus.Registered;
            record.StatusMilestone = "pending";
            record.QuotaYearMonth = currentMonth;
            record.LastError = null;
            record.UpdatedOnUtc = now;

            await UpsertRecordAsync(record);

            await _logger.InformationAsync(
                $"Royal Mail Ship24: Registered shipment #{shipment.Id} (Order #{order.CustomOrderNumber}, tracking {trackingNumber}) with Ship24 trackerId {record.Ship24TrackerId}.");
            return new Ship24RegistrationResult(true, RoyalMailDefaults.TrackingStatus.Registered, $"Registered shipment #{shipment.Id} ({trackingNumber}) with Ship24.");
        }

        // Reactive quota exceeded fallback (e.g. HTTP 402 quota_limit_reached or billing cycle mismatch)
        if (apiResult.IsQuotaExceeded)
        {
            var reason = $"Ship24 API quota reached ({apiResult.ErrorMessage}). Falling back to Royal Mail web tracking link.";
            await RecordQuotaFallbackAsync(existingRecord, shipment, trackingNumber, now, reason);
            return new Ship24RegistrationResult(false, RoyalMailDefaults.TrackingStatus.QuotaExceeded, reason);
        }

        // If tracker already exists in Ship24, attempt to look up its trackerId and sync results
        if (apiResult.IsAlreadyExists)
        {
            var lookupResult = await _ship24ApiClient.GetTrackingResultsByTrackingNumberAsync(
                trackingNumber,
                _royalMailSettings.Ship24ApiKey,
                cancellationToken);

            if (lookupResult.Success && !string.IsNullOrWhiteSpace(lookupResult.Data?.Tracker?.TrackerId))
            {
                var record = existingRecord ?? new Ship24TrackingRecord
                {
                    ShipmentId = shipment.Id,
                    OrderId = shipment.OrderId,
                    TrackingNumber = trackingNumber,
                    CreatedOnUtc = now
                };

                record.Ship24TrackerId = lookupResult.Data.Tracker.TrackerId;
                record.Status = RoyalMailDefaults.TrackingStatus.Registered;
                record.LastError = null;
                record.UpdatedOnUtc = now;

                await UpsertRecordAsync(record);
                await ApplyTrackingUpdateAsync(record, lookupResult.Data, isFromWebhook: false);
                return new Ship24RegistrationResult(true, record.Status, $"Linked existing Ship24 tracker ({record.Ship24TrackerId}) for shipment #{shipment.Id}.");
            }
        }

        // Transient error (HTTP 429 rate limit, 5xx, network timeout) — save as Failed so scheduled sync can retry
        var failedRecord = existingRecord ?? new Ship24TrackingRecord
        {
            ShipmentId = shipment.Id,
            OrderId = shipment.OrderId,
            TrackingNumber = trackingNumber,
            CreatedOnUtc = now
        };

        failedRecord.Status = RoyalMailDefaults.TrackingStatus.Failed;
        failedRecord.LastError = Truncate(apiResult.ErrorMessage ?? "Unknown Ship24 registration error", 950);
        failedRecord.UpdatedOnUtc = now;

        await UpsertRecordAsync(failedRecord);

        await _logger.WarningAsync(
            $"Royal Mail Ship24: Failed to register shipment #{shipment.Id} ({trackingNumber}): {failedRecord.LastError}. Royal Mail web tracking link remains active.");
        return new Ship24RegistrationResult(false, RoyalMailDefaults.TrackingStatus.Failed, $"Failed to register shipment #{shipment.Id}: {failedRecord.LastError}");
    }

    public async Task<Ship24WebhookOutcome> ProcessWebhookPayloadAsync(
        string rawBody,
        string authorizationHeader,
        CancellationToken cancellationToken = default)
    {
        if (!ValidateWebhookAuthorization(authorizationHeader, _royalMailSettings.Ship24WebhookSecret))
        {
            await _logger.WarningAsync("Royal Mail Ship24: Rejected webhook request due to missing or invalid Authorization header.");
            return Ship24WebhookOutcome.Unauthorized;
        }

        if (string.IsNullOrWhiteSpace(rawBody))
            return Ship24WebhookOutcome.BadRequest;

        Ship24WebhookPayload payload;
        try
        {
            payload = JsonSerializer.Deserialize<Ship24WebhookPayload>(rawBody, JsonOptions);
        }
        catch (Exception ex)
        {
            await _logger.WarningAsync($"Royal Mail Ship24: Failed to deserialize webhook payload: {ex.Message}");
            return Ship24WebhookOutcome.BadRequest;
        }

        if (payload?.Trackings == null || payload.Trackings.Count == 0)
            return Ship24WebhookOutcome.Ok;

        var allRecords = await _trackingRepository.GetAllAsync(query => query, getCacheKey: null);

        foreach (var trackingItem in payload.Trackings)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var record = MatchTrackingRecord(allRecords, trackingItem);
            if (record == null)
            {
                await _logger.InformationAsync(
                    $"Royal Mail Ship24: Ignoring webhook update for untracked trackerId '{trackingItem?.Tracker?.TrackerId}' / trackingNumber '{trackingItem?.Tracker?.TrackingNumber}'.");
                continue;
            }

            await ApplyTrackingUpdateAsync(record, trackingItem, isFromWebhook: true);
        }

        return Ship24WebhookOutcome.Ok;
    }

    public async Task<Ship24SyncSummary> SyncPendingTrackingsAsync(
        bool forcePoll = false,
        CancellationToken cancellationToken = default)
    {
        if (!_royalMailSettings.Ship24Enabled || string.IsNullOrWhiteSpace(_royalMailSettings.Ship24ApiKey))
            return new Ship24SyncSummary(0, 0, 0, false);

        var now = _utcNowProvider();
        var allRecords = await _trackingRepository.GetAllAsync(query => query, getCacheKey: null);
        var retried = 0;
        var polled = 0;
        var markedDelivered = 0;
        var stoppedEarly = false;

        // 1. Retry transient Failed registrations (e.g. temporary network outage or HTTP 429)
        var retryCutoff = now.AddDays(-30);
        var failedRecords = allRecords
            .Where(r => r.Status == RoyalMailDefaults.TrackingStatus.Failed && r.CreatedOnUtc >= retryCutoff)
            .OrderBy(r => r.CreatedOnUtc)
            .ToList();

        foreach (var failed in failedRecords)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var shipment = await _shipmentService.GetShipmentByIdAsync(failed.ShipmentId);
            if (shipment == null || shipment.DeliveryDateUtc.HasValue)
            {
                failed.Status = RoyalMailDefaults.TrackingStatus.Delivered;
                failed.DeliveredOnUtc = shipment?.DeliveryDateUtc;
                failed.UpdatedOnUtc = now;
                await _trackingRepository.UpdateAsync(failed, false);
                continue;
            }

            await RegisterShipmentAsync(shipment, cancellationToken);
            retried++;
        }

        if (!_royalMailSettings.Ship24PollingEnabled && !forcePoll)
            return new Ship24SyncSummary(retried, polled, markedDelivered, stoppedEarly);

        // Refresh record list after any retries
        allRecords = await _trackingRepository.GetAllAsync(query => query, getCacheKey: null);

        var pollIntervalMinutes = _royalMailSettings.Ship24PollingIntervalMinutes > 0
            ? _royalMailSettings.Ship24PollingIntervalMinutes
            : RoyalMailDefaults.Ship24DefaultPollingIntervalMinutes;
        var pollCutoff = now.AddMinutes(-pollIntervalMinutes);
        var expiryCutoff = now.AddDays(-RoyalMailDefaults.Ship24MaxTrackingAgeDays);

        var activeRecords = allRecords
            .Where(r =>
                r.Status == RoyalMailDefaults.TrackingStatus.Registered &&
                !r.DeliveryNotified &&
                !string.IsNullOrWhiteSpace(r.Ship24TrackerId))
            .OrderBy(r => r.LastPolledOnUtc ?? DateTime.MinValue)
            .ToList();

        foreach (var record in activeRecords)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var shipment = await _shipmentService.GetShipmentByIdAsync(record.ShipmentId);
            if (shipment == null)
            {
                record.Status = RoyalMailDefaults.TrackingStatus.Expired;
                record.UpdatedOnUtc = now;
                await _trackingRepository.UpdateAsync(record, false);
                continue;
            }

            // Already marked delivered manually in nopCommerce Admin — sync status without polling Ship24
            if (shipment.DeliveryDateUtc.HasValue)
            {
                record.Status = RoyalMailDefaults.TrackingStatus.Delivered;
                record.StatusMilestone = "delivered";
                record.DeliveredOnUtc = shipment.DeliveryDateUtc;
                record.UpdatedOnUtc = now;
                await _trackingRepository.UpdateAsync(record, false);
                continue;
            }

            // Stop polling stale shipments older than 60 days
            if (record.CreatedOnUtc < expiryCutoff)
            {
                record.Status = RoyalMailDefaults.TrackingStatus.Expired;
                record.LastError = $"Stopped polling after {RoyalMailDefaults.Ship24MaxTrackingAgeDays} days without delivery confirmation.";
                record.UpdatedOnUtc = now;
                await _trackingRepository.UpdateAsync(record, false);
                continue;
            }

            if (!forcePoll && record.LastPolledOnUtc.HasValue && record.LastPolledOnUtc.Value > pollCutoff)
                continue;

            var result = await _ship24ApiClient.GetTrackerResultsAsync(
                record.Ship24TrackerId,
                _royalMailSettings.Ship24ApiKey,
                cancellationToken);

            if (result.IsRateLimited || result.IsQuotaExceeded)
            {
                stoppedEarly = true;
                await _logger.WarningAsync(
                    $"Royal Mail Ship24: Stopping polling batch early due to Ship24 limit ({result.StatusCode}: {result.ErrorMessage}).");
                break;
            }

            polled++;

            if (!result.Success)
            {
                record.LastPolledOnUtc = now;
                record.LastError = Truncate(result.ErrorMessage, 950);
                record.UpdatedOnUtc = now;
                await _trackingRepository.UpdateAsync(record, false);
                continue;
            }

            if (result.Data != null)
            {
                var deliveredNow = await ApplyTrackingUpdateAsync(record, result.Data, isFromWebhook: false);
                if (deliveredNow)
                    markedDelivered++;
            }
            else
            {
                record.LastPolledOnUtc = now;
                record.UpdatedOnUtc = now;
                await _trackingRepository.UpdateAsync(record, false);
            }
        }

        return new Ship24SyncSummary(retried, polled, markedDelivered, stoppedEarly);
    }

    public async Task<IList<ShipmentStatusEvent>> GetCachedShipmentEventsAsync(string trackingNumber, Shipment shipment = null)
    {
        var normalized = NormalizeTrackingNumber(trackingNumber);
        if (shipment == null && string.IsNullOrEmpty(normalized))
            return new List<ShipmentStatusEvent>();

        try
        {
            var records = await _trackingRepository.GetAllAsync(query => query, getCacheKey: null);

            Ship24TrackingRecord record = null;
            if (shipment != null && shipment.Id > 0)
            {
                record = records
                    .Where(r => r.ShipmentId == shipment.Id && !string.IsNullOrWhiteSpace(r.EventsJson))
                    .OrderByDescending(r => r.UpdatedOnUtc)
                    .FirstOrDefault();
            }

            if (record == null && !string.IsNullOrEmpty(normalized))
            {
                record = records
                    .Where(r =>
                        string.Equals(r.TrackingNumber, normalized, StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(r.EventsJson))
                    .OrderByDescending(r => r.UpdatedOnUtc)
                    .FirstOrDefault();
            }

            if (record == null || string.IsNullOrWhiteSpace(record.EventsJson))
                return new List<ShipmentStatusEvent>();

            var events = JsonSerializer.Deserialize<List<ShipmentStatusEvent>>(record.EventsJson, JsonOptions);
            return events ?? new List<ShipmentStatusEvent>();
        }
        catch (Exception ex)
        {
            await _logger.WarningAsync($"Royal Mail Ship24: Failed to load cached tracking events: {ex.Message}");
            return new List<ShipmentStatusEvent>();
        }
    }

    public async Task<Ship24QuotaUsage> GetCurrentMonthQuotaUsageAsync()
    {
        var currentMonth = FormatYearMonth(_utcNowProvider());
        var records = await _trackingRepository.GetAllAsync(query => query, getCacheKey: null);

        var trackedThisMonth = records.Count(r =>
            string.Equals(r.QuotaYearMonth, currentMonth, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(r.Ship24TrackerId));

        var fallbackThisMonth = records.Count(r =>
            r.Status == RoyalMailDefaults.TrackingStatus.QuotaExceeded &&
            FormatYearMonth(r.CreatedOnUtc) == currentMonth);

        return new Ship24QuotaUsage(
            currentMonth,
            trackedThisMonth,
            fallbackThisMonth,
            _royalMailSettings.Ship24MonthlyQuotaLimit);
    }

    public async Task<IList<Ship24TrackingRecord>> GetRecentTrackingRecordsAsync(int count = 20)
    {
        var records = await _trackingRepository.GetAllAsync(query => query, getCacheKey: null);
        return records
            .OrderByDescending(r => r.UpdatedOnUtc)
            .Take(Math.Max(1, count))
            .ToList();
    }

    internal static bool ValidateWebhookAuthorization(string authorizationHeader, string configuredSecret)
    {
        if (string.IsNullOrWhiteSpace(configuredSecret) || string.IsNullOrWhiteSpace(authorizationHeader))
            return false;

        var trimmedHeader = authorizationHeader.Trim();
        const string bearerPrefix = "Bearer ";
        if (!trimmedHeader.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase))
            return false;

        var providedToken = trimmedHeader[bearerPrefix.Length..].Trim();
        var expectedToken = configuredSecret.Trim();

        var providedBytes = Encoding.UTF8.GetBytes(providedToken);
        var expectedBytes = Encoding.UTF8.GetBytes(expectedToken);

        return providedBytes.Length == expectedBytes.Length &&
               CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
    }

    private async Task<bool> ApplyTrackingUpdateAsync(
        Ship24TrackingRecord record,
        Ship24TrackingItem trackingItem,
        bool isFromWebhook)
    {
        var now = _utcNowProvider();

        var incomingEvents = MapEvents(trackingItem.Events);
        if (incomingEvents.Count > 0)
        {
            var mergedEvents = MergeEvents(record.EventsJson, incomingEvents);
            record.EventsJson = JsonSerializer.Serialize(mergedEvents, JsonOptions);
        }

        var latestMilestone = DetermineStatusMilestone(trackingItem);
        if (!string.IsNullOrWhiteSpace(latestMilestone))
            record.StatusMilestone = latestMilestone;

        if (isFromWebhook)
            record.LastWebhookOnUtc = now;
        else
            record.LastPolledOnUtc = now;

        record.LastError = null;
        record.UpdatedOnUtc = now;

        var isDelivered = IsDelivered(trackingItem);
        var deliveredNow = false;

        if (isDelivered)
        {
            var deliveredAtUtc = ExtractDeliveredTimestampUtc(trackingItem) ?? now;
            var shipment = await _shipmentService.GetShipmentByIdAsync(record.ShipmentId);

            if (shipment != null && !shipment.DeliveryDateUtc.HasValue && shipment.ShippedDateUtc.HasValue)
            {
                try
                {
                    await _orderProcessingService.DeliverAsync(shipment, _royalMailSettings.Ship24NotifyCustomerOnDelivery);
                    record.DeliveryNotified = true;
                    deliveredNow = true;

                    await _logger.InformationAsync(
                        $"Royal Mail Ship24: Marked shipment #{shipment.Id} (Order #{record.OrderId}, tracking {record.TrackingNumber}) as delivered via {(isFromWebhook ? "webhook" : "polling")}. Customer notified: {_royalMailSettings.Ship24NotifyCustomerOnDelivery}.");
                }
                catch (Exception ex)
                {
                    // Re-check in case a concurrent webhook/poll already marked it delivered
                    var refreshed = await _shipmentService.GetShipmentByIdAsync(record.ShipmentId);
                    if (refreshed?.DeliveryDateUtc.HasValue == true)
                    {
                        record.DeliveryNotified = true;
                    }
                    else
                    {
                        record.LastError = Truncate($"Failed to mark delivered: {ex.Message}", 950);
                        await _logger.ErrorAsync(
                            $"Royal Mail Ship24: Error marking shipment #{record.ShipmentId} as delivered.",
                            ex);
                    }
                }
            }
            else if (shipment?.DeliveryDateUtc.HasValue == true)
            {
                // Already delivered earlier (e.g. manually in admin) — avoid double customer email
                record.DeliveryNotified = true;
            }

            if (record.DeliveryNotified || shipment?.DeliveryDateUtc.HasValue == true)
            {
                record.Status = RoyalMailDefaults.TrackingStatus.Delivered;
                record.StatusMilestone = "delivered";
                record.DeliveredOnUtc = deliveredAtUtc;
            }
        }

        await _trackingRepository.UpdateAsync(record, false);
        return deliveredNow;
    }

    private async Task RecordQuotaFallbackAsync(
        Ship24TrackingRecord existingRecord,
        Shipment shipment,
        string trackingNumber,
        DateTime now,
        string reason)
    {
        var wasAlreadyFallback = existingRecord?.Status == RoyalMailDefaults.TrackingStatus.QuotaExceeded;

        var record = existingRecord ?? new Ship24TrackingRecord
        {
            ShipmentId = shipment.Id,
            OrderId = shipment.OrderId,
            TrackingNumber = trackingNumber,
            CreatedOnUtc = now
        };

        record.Status = RoyalMailDefaults.TrackingStatus.QuotaExceeded;
        record.QuotaYearMonth = null;
        record.LastError = Truncate(reason, 950);
        record.UpdatedOnUtc = now;

        await UpsertRecordAsync(record);

        await _logger.WarningAsync($"Royal Mail Ship24: Shipment #{shipment.Id} ({trackingNumber}): {reason}");

        if (!wasAlreadyFallback)
        {
            await _orderService.InsertOrderNoteAsync(new OrderNote
            {
                OrderId = shipment.OrderId,
                Note = $"Ship24 monthly tracking quota reached for Shipment #{shipment.Id} ({trackingNumber}). Falling back to Royal Mail web tracking link; delivery status will not auto-update for this shipment.",
                DisplayToCustomer = false,
                CreatedOnUtc = now
            });
        }
    }

    private async Task UpsertRecordAsync(Ship24TrackingRecord record)
    {
        if (record.Id == 0)
            await _trackingRepository.InsertAsync(record, false);
        else
            await _trackingRepository.UpdateAsync(record, false);
    }

    private Ship24TrackingRecord MatchTrackingRecord(
        IList<Ship24TrackingRecord> records,
        Ship24TrackingItem trackingItem)
    {
        var trackerId = trackingItem?.Tracker?.TrackerId;
        if (!string.IsNullOrWhiteSpace(trackerId))
        {
            var byTrackerId = records
                .Where(r => string.Equals(r.Ship24TrackerId, trackerId, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(r => r.UpdatedOnUtc)
                .FirstOrDefault();

            if (byTrackerId != null)
                return byTrackerId;
        }

        var clientTrackerId = trackingItem?.Tracker?.ClientTrackerId;
        if (!string.IsNullOrWhiteSpace(clientTrackerId))
        {
            var match = ClientTrackerIdRegex.Match(clientTrackerId);
            if (match.Success && int.TryParse(match.Groups["shipmentId"].Value, out var shipmentId))
            {
                var byShipmentId = records
                    .Where(r => r.ShipmentId == shipmentId)
                    .OrderByDescending(r => r.UpdatedOnUtc)
                    .FirstOrDefault();

                if (byShipmentId != null)
                    return byShipmentId;
            }
        }

        var trackingNumber = NormalizeTrackingNumber(trackingItem?.Tracker?.TrackingNumber);
        if (!string.IsNullOrEmpty(trackingNumber))
        {
            return records
                .Where(r => string.Equals(r.TrackingNumber, trackingNumber, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(r => r.UpdatedOnUtc)
                .FirstOrDefault();
        }

        return null;
    }

    private static List<ShipmentStatusEvent> MergeEvents(string existingEventsJson, List<ShipmentStatusEvent> incomingEvents)
    {
        var combined = new List<ShipmentStatusEvent>();

        if (!string.IsNullOrWhiteSpace(existingEventsJson))
        {
            try
            {
                var existing = JsonSerializer.Deserialize<List<ShipmentStatusEvent>>(existingEventsJson, JsonOptions);
                if (existing != null)
                    combined.AddRange(existing);
            }
            catch
            {
                // Ignore corrupt cached JSON and replace with incoming events
            }
        }

        combined.AddRange(incomingEvents);

        return combined
            .GroupBy(e => (
                Date: e.Date?.ToUniversalTime(),
                EventName: (e.EventName ?? string.Empty).Trim().ToLowerInvariant(),
                Location: (e.Location ?? string.Empty).Trim().ToLowerInvariant()))
            .Select(g => g.Last())
            .OrderByDescending(e => e.Date ?? DateTime.MinValue)
            .ToList();
    }

    private static List<ShipmentStatusEvent> MapEvents(List<Ship24EventInfo> events)
    {
        if (events == null || events.Count == 0)
            return new List<ShipmentStatusEvent>();

        return events
            .Where(e => e != null)
            .Select(e => new ShipmentStatusEvent
            {
                EventName = !string.IsNullOrWhiteSpace(e.Status)
                    ? e.Status
                    : FormatMilestoneLabel(e.StatusMilestone),
                Status = FormatMilestoneLabel(e.StatusMilestone ?? e.StatusCategory),
                Location = e.Location,
                CountryCode = InferCountryCode(e.CourierCode),
                Date = ParseDateTimeUtc(e.OccurrenceDatetime ?? e.Datetime)
            })
            .OrderByDescending(e => e.Date ?? DateTime.MinValue)
            .ToList();
    }

    private static bool IsDelivered(Ship24TrackingItem item)
    {
        if (string.Equals(item?.Shipment?.StatusMilestone, "delivered", StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.Equals(item?.Shipment?.Delivery?.StatusCategory, "delivered", StringComparison.OrdinalIgnoreCase))
            return true;

        if (item?.Events != null &&
            item.Events.Any(e =>
                string.Equals(e?.StatusMilestone, "delivered", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e?.StatusCode, "delivery_delivered", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    private static string DetermineStatusMilestone(Ship24TrackingItem item)
    {
        if (!string.IsNullOrWhiteSpace(item?.Shipment?.StatusMilestone))
            return item.Shipment.StatusMilestone.Trim().ToLowerInvariant();

        var latestEvent = item?.Events?
            .Where(e => !string.IsNullOrWhiteSpace(e?.StatusMilestone))
            .OrderByDescending(e => ParseDateTimeUtc(e.OccurrenceDatetime ?? e.Datetime) ?? DateTime.MinValue)
            .FirstOrDefault();

        return latestEvent?.StatusMilestone?.Trim().ToLowerInvariant();
    }

    private static DateTime? ExtractDeliveredTimestampUtc(Ship24TrackingItem item)
    {
        var candidate =
            ParseDateTimeUtc(item?.Statistics?.Timestamps?.DeliveredDatetime) ??
            ParseDateTimeUtc(item?.Statistics?.Timestamps?.DeliveryDateTime) ??
            ParseDateTimeUtc(item?.Shipment?.Delivery?.DeliveredDate);

        if (candidate.HasValue)
            return candidate;

        var deliveredEvent = item?.Events?
            .Where(e =>
                string.Equals(e?.StatusMilestone, "delivered", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e?.StatusCode, "delivery_delivered", StringComparison.OrdinalIgnoreCase))
            .Select(e => ParseDateTimeUtc(e.OccurrenceDatetime ?? e.Datetime))
            .Where(d => d.HasValue)
            .OrderByDescending(d => d.Value)
            .FirstOrDefault();

        return deliveredEvent;
    }

    private static DateTime? ParseDateTimeUtc(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var dto))
        {
            return dto.UtcDateTime;
        }

        return null;
    }

    private static string FormatMilestoneLabel(string milestone)
    {
        if (string.IsNullOrWhiteSpace(milestone))
            return string.Empty;

        return milestone.Trim().ToLowerInvariant() switch
        {
            "pending" => "Pending",
            "info_received" => "Info Received",
            "in_transit" or "transit" => "In Transit",
            "out_for_delivery" => "Out for Delivery",
            "available_for_pickup" or "pickup" => "Available for Pickup",
            "failed_attempt" => "Failed Delivery Attempt",
            "delivered" => "Delivered",
            "exception" => "Exception",
            "expired" => "Expired",
            _ => milestone
        };
    }

    private static string InferCountryCode(string courierCode)
    {
        if (string.IsNullOrWhiteSpace(courierCode))
            return "GB";

        if (courierCode.StartsWith("gb-", StringComparison.OrdinalIgnoreCase))
            return "GB";

        return null;
    }

    private static string BuildClientTrackerId(int shipmentId, string normalizedTrackingNumber)
    {
        var raw = $"nop-s{shipmentId}-{normalizedTrackingNumber}";
        return raw.Length <= 64 ? raw : raw[..64];
    }

    private static string FormatYearMonth(DateTime utcDateTime) =>
        utcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private static string Truncate(string value, int maxLength) =>
        string.IsNullOrEmpty(value) || value.Length <= maxLength ? value : value[..maxLength];
}
