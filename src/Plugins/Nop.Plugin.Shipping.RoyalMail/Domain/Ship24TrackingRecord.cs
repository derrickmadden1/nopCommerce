using Nop.Core;

namespace Nop.Plugin.Shipping.RoyalMail.Domain;

/// <summary>
/// Persists Ship24 tracker registration, monthly quota accounting, and cached Royal Mail tracking events per shipment
/// </summary>
public partial class Ship24TrackingRecord : BaseEntity
{
    /// <summary>
    /// Gets or sets the nopCommerce Shipment identifier
    /// </summary>
    public int ShipmentId { get; set; }

    /// <summary>
    /// Gets or sets the nopCommerce Order identifier
    /// </summary>
    public int OrderId { get; set; }

    /// <summary>
    /// Gets or sets the sanitized tracking number (no spaces, uppercase)
    /// </summary>
    public string TrackingNumber { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Ship24 tracker identifier (null when quota was exceeded or registration failed)
    /// </summary>
    public string Ship24TrackerId { get; set; }

    /// <summary>
    /// Gets or sets the internal tracking state (Registered, Delivered, QuotaExceeded, Failed, Expired)
    /// </summary>
    public string Status { get; set; } = RoyalMailDefaults.TrackingStatus.Registered;

    /// <summary>
    /// Gets or sets the latest normalized Ship24 status milestone (e.g. pending, in_transit, out_for_delivery, delivered)
    /// </summary>
    public string StatusMilestone { get; set; }

    /// <summary>
    /// Gets or sets the cached JSON array of ShipmentStatusEvent items so customer/admin views require zero live API calls
    /// </summary>
    public string EventsJson { get; set; }

    /// <summary>
    /// Gets or sets the UTC billing month (yyyy-MM) in which a Ship24 quota slot was consumed; null if no slot was consumed
    /// </summary>
    public string QuotaYearMonth { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether nopCommerce DeliverAsync has already been triggered for this shipment
    /// </summary>
    public bool DeliveryNotified { get; set; }

    /// <summary>
    /// Gets or sets the UTC delivery timestamp reported by Ship24 or nopCommerce
    /// </summary>
    public DateTime? DeliveredOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp of the last backup polling call
    /// </summary>
    public DateTime? LastPolledOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp of the last incoming Ship24 webhook update
    /// </summary>
    public DateTime? LastWebhookOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the most recent error or fallback message
    /// </summary>
    public string LastError { get; set; }

    /// <summary>
    /// Gets or sets the UTC creation date
    /// </summary>
    public DateTime CreatedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC last-updated date
    /// </summary>
    public DateTime UpdatedOnUtc { get; set; }
}
