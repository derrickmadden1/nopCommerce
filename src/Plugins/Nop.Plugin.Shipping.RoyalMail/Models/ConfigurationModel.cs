using Nop.Web.Framework.Models;
using Nop.Web.Framework.Mvc.ModelBinding;

namespace Nop.Plugin.Shipping.RoyalMail.Models;

/// <summary>
/// Represents Royal Mail plugin configuration model
/// </summary>
public record ConfigurationModel : BaseNopModel
{
    public int ActiveStoreScopeConfiguration { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.RoyalMail.Fields.WebTrackingUrlFormat")]
    public string WebTrackingUrlFormat { get; set; }
    public bool WebTrackingUrlFormat_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.RoyalMail.Fields.Ship24Enabled")]
    public bool Ship24Enabled { get; set; }
    public bool Ship24Enabled_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.RoyalMail.Fields.Ship24ApiKey")]
    public string Ship24ApiKey { get; set; }
    public bool Ship24ApiKey_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.RoyalMail.Fields.Ship24WebhookSecret")]
    public string Ship24WebhookSecret { get; set; }
    public bool Ship24WebhookSecret_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.RoyalMail.Fields.Ship24MonthlyQuotaLimit")]
    public int Ship24MonthlyQuotaLimit { get; set; }
    public bool Ship24MonthlyQuotaLimit_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.RoyalMail.Fields.Ship24CourierCode")]
    public string Ship24CourierCode { get; set; }
    public bool Ship24CourierCode_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.RoyalMail.Fields.Ship24NotifyCustomerOnDelivery")]
    public bool Ship24NotifyCustomerOnDelivery { get; set; }
    public bool Ship24NotifyCustomerOnDelivery_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.RoyalMail.Fields.Ship24PollingEnabled")]
    public bool Ship24PollingEnabled { get; set; }
    public bool Ship24PollingEnabled_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Shipping.RoyalMail.Fields.Ship24PollingIntervalMinutes")]
    public int Ship24PollingIntervalMinutes { get; set; }
    public bool Ship24PollingIntervalMinutes_OverrideForStore { get; set; }

    // Read-only operational dashboard fields
    public bool IsProviderActive { get; set; }
    public string WebhookUrl { get; set; }
    public string CurrentQuotaMonth { get; set; }
    public int TrackedThisMonth { get; set; }
    public int FallbackThisMonth { get; set; }
    public bool IsQuotaExhausted { get; set; }
    public IList<RecentTrackingItemModel> RecentTrackings { get; set; } = new List<RecentTrackingItemModel>();
}

/// <summary>
/// Read-only view model row for recent Ship24 tracking records on the configuration page
/// </summary>
public record RecentTrackingItemModel
{
    public int ShipmentId { get; set; }
    public int OrderId { get; set; }
    public string TrackingNumber { get; set; }
    public string Status { get; set; }
    public string StatusMilestone { get; set; }
    public bool DeliveryNotified { get; set; }
    public DateTime UpdatedOnUtc { get; set; }
    public string LastError { get; set; }
}
