using Nop.Core.Configuration;

namespace Nop.Plugin.Shipping.RoyalMail;

/// <summary>
/// Represents settings of the Royal Mail shipping plugin
/// </summary>
public class RoyalMailSettings : ISettings
{
    /// <summary>
    /// Gets or sets the web tracking URL pattern
    /// </summary>
    public string WebTrackingUrlFormat { get; set; } = RoyalMailDefaults.WebTrackingUrlFormat;

    /// <summary>
    /// Gets or sets a value indicating whether Ship24 automated tracking is enabled
    /// </summary>
    public bool Ship24Enabled { get; set; }

    /// <summary>
    /// Gets or sets the Ship24 API key (Bearer token)
    /// </summary>
    public string Ship24ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Ship24 webhook secret used to validate incoming Authorization Bearer headers
    /// </summary>
    public string Ship24WebhookSecret { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the monthly Ship24 tracker quota limit (10 for the free tier; 0 = unlimited)
    /// </summary>
    public int Ship24MonthlyQuotaLimit { get; set; } = RoyalMailDefaults.Ship24DefaultMonthlyQuotaLimit;

    /// <summary>
    /// Gets or sets the Ship24 courier code (defaults to "gb-post" for Royal Mail)
    /// </summary>
    public string Ship24CourierCode { get; set; } = RoyalMailDefaults.Ship24DefaultCourierCode;

    /// <summary>
    /// Gets or sets a value indicating whether marking a shipment delivered via Ship24 should email the customer
    /// </summary>
    public bool Ship24NotifyCustomerOnDelivery { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the scheduled polling backup task is enabled
    /// </summary>
    public bool Ship24PollingEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the minimum interval in minutes between polling calls for each active shipment
    /// </summary>
    public int Ship24PollingIntervalMinutes { get; set; } = RoyalMailDefaults.Ship24DefaultPollingIntervalMinutes;
}
