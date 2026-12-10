using Nop.Core.Domain.Shipping;
using Nop.Plugin.Shipping.RoyalMail.Domain;
using Nop.Plugin.Shipping.RoyalMail.Models;
using Nop.Services.Shipping.Tracking;

namespace Nop.Plugin.Shipping.RoyalMail.Services;

/// <summary>
/// Orchestrates Ship24 tracker registration, monthly free-tier quota guard, webhook processing,
/// backup polling, cached event retrieval, and automatic nopCommerce delivery notification
/// </summary>
public interface IShip24TrackingService
{
    /// <summary>
    /// Normalizes a Royal Mail tracking number by stripping spaces, trimming, and uppercasing
    /// </summary>
    string NormalizeTrackingNumber(string trackingNumber);

    /// <summary>
    /// Registers a shipped Royal Mail shipment with Ship24 (or records a graceful quota fallback)
    /// </summary>
    Task<Ship24RegistrationResult> RegisterShipmentAsync(Shipment shipment, CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates and processes an incoming Ship24 webhook payload
    /// </summary>
    Task<Ship24WebhookOutcome> ProcessWebhookPayloadAsync(
        string rawBody,
        string authorizationHeader,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls active Ship24 trackers and retries transient registration failures
    /// </summary>
    Task<Ship24SyncSummary> SyncPendingTrackingsAsync(
        bool forcePoll = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns cached Ship24 tracking events from the local database without consuming API calls
    /// </summary>
    Task<IList<ShipmentStatusEvent>> GetCachedShipmentEventsAsync(string trackingNumber, Shipment shipment = null);

    /// <summary>
    /// Gets Ship24 quota usage statistics for the current UTC calendar month
    /// </summary>
    Task<Ship24QuotaUsage> GetCurrentMonthQuotaUsageAsync();

    /// <summary>
    /// Gets recent Ship24 tracking records for display in the admin configuration page
    /// </summary>
    Task<IList<Ship24TrackingRecord>> GetRecentTrackingRecordsAsync(int count = 20);
}
