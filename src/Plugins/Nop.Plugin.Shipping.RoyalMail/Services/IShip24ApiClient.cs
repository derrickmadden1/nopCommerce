using Nop.Plugin.Shipping.RoyalMail.Models;

namespace Nop.Plugin.Shipping.RoyalMail.Services;

/// <summary>
/// Low-level HTTP client for Ship24 Tracking API v1
/// </summary>
public interface IShip24ApiClient
{
    /// <summary>
    /// Creates a Ship24 tracker via POST /public/v1/trackers
    /// </summary>
    Task<Ship24ApiResult<Ship24TrackerInfo>> CreateTrackerAsync(
        Ship24CreateTrackerRequest request,
        string apiKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches latest tracking results for an existing tracker via GET /public/v1/trackers/{trackerId}/results
    /// </summary>
    Task<Ship24ApiResult<Ship24TrackingItem>> GetTrackerResultsAsync(
        string trackerId,
        string apiKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Searches existing tracking results by tracking number via GET /public/v1/trackers/search/{trackingNumber}/results
    /// </summary>
    Task<Ship24ApiResult<Ship24TrackingItem>> GetTrackingResultsByTrackingNumberAsync(
        string trackingNumber,
        string apiKey,
        CancellationToken cancellationToken = default);
}
