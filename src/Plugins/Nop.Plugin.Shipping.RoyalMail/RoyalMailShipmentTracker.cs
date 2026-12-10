using Nop.Core.Domain.Shipping;
using Nop.Plugin.Shipping.RoyalMail.Services;
using Nop.Services.Shipping.Tracking;

namespace Nop.Plugin.Shipping.RoyalMail;

/// <summary>
/// Represents Royal Mail shipment tracker implementing IShipmentTracker.
/// Always provides the direct Royal Mail public tracking URL (including as fallback when Ship24 quota is reached),
/// and serves cached Ship24 tracking events from the local database with zero extra API calls.
/// </summary>
public class RoyalMailShipmentTracker : IShipmentTracker
{
    #region Fields

    private readonly RoyalMailSettings _royalMailSettings;
    private readonly IShip24TrackingService _ship24TrackingService;

    #endregion

    #region Ctor

    public RoyalMailShipmentTracker(
        RoyalMailSettings royalMailSettings,
        IShip24TrackingService ship24TrackingService = null)
    {
        _royalMailSettings = royalMailSettings;
        _ship24TrackingService = ship24TrackingService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Gets URL for third-party Royal Mail web tracking page
    /// </summary>
    /// <param name="trackingNumber">Tracking number</param>
    /// <param name="shipment">Shipment</param>
    /// <returns>Tracking URL string</returns>
    public Task<string> GetUrlAsync(string trackingNumber, Shipment shipment = null)
    {
        if (string.IsNullOrWhiteSpace(trackingNumber))
            return Task.FromResult(string.Empty);

        // Remove any spaces (e.g. "YD 0260 6106 9GB" -> "YD026061069GB") for reliable web tracking
        var cleanTrackingNumber = trackingNumber.Replace(" ", string.Empty).Trim();

        var format = string.IsNullOrWhiteSpace(_royalMailSettings?.WebTrackingUrlFormat)
            ? RoyalMailDefaults.WebTrackingUrlFormat
            : _royalMailSettings.WebTrackingUrlFormat;

        var url = string.Format(format, Uri.EscapeDataString(cleanTrackingNumber));
        return Task.FromResult(url);
    }

    /// <summary>
    /// Gets cached shipment tracking events populated by Ship24 webhooks / scheduled sync.
    /// Returns an empty list for link-only fallback shipments without making live API calls.
    /// </summary>
    /// <param name="trackingNumber">Tracking number</param>
    /// <param name="shipment">Shipment</param>
    /// <returns>List of shipment status events</returns>
    public async Task<IList<ShipmentStatusEvent>> GetShipmentEventsAsync(string trackingNumber, Shipment shipment = null)
    {
        if (_ship24TrackingService == null || !_royalMailSettings.Ship24Enabled)
            return new List<ShipmentStatusEvent>();

        return await _ship24TrackingService.GetCachedShipmentEventsAsync(trackingNumber, shipment);
    }

    #endregion
}
