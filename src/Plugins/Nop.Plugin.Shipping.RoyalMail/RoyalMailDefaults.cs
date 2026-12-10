namespace Nop.Plugin.Shipping.RoyalMail;

/// <summary>
/// Represents plugin constants
/// </summary>
public static class RoyalMailDefaults
{
    /// <summary>
    /// Gets the system name
    /// </summary>
    public static string SystemName => "Shipping.RoyalMail";

    /// <summary>
    /// Gets the default web tracking URL pattern
    /// </summary>
    public static string WebTrackingUrlFormat => "https://www.royalmail.com/track-your-item#/tracking-results/{0}";

    /// <summary>
    /// Gets the Ship24 Tracking API v1 base URL
    /// </summary>
    public static string Ship24ApiBaseUrl => "https://api.ship24.com/public/v1/";

    /// <summary>
    /// Gets the named HttpClient identifier for Ship24 API calls
    /// </summary>
    public static string Ship24HttpClientName => "RoyalMailShip24";

    /// <summary>
    /// Gets the default Ship24 courier code for Royal Mail
    /// </summary>
    public static string Ship24DefaultCourierCode => "gb-post";

    /// <summary>
    /// Gets the default monthly tracker quota (Ship24 free tier = 10 shipments/month)
    /// </summary>
    public static int Ship24DefaultMonthlyQuotaLimit => 10;

    /// <summary>
    /// Gets the default polling interval in minutes for the backup scheduled task
    /// </summary>
    public static int Ship24DefaultPollingIntervalMinutes => 240;

    /// <summary>
    /// Gets the maximum age in days for polling undelivered shipments
    /// </summary>
    public static int Ship24MaxTrackingAgeDays => 60;

    /// <summary>
    /// Gets the Ship24 webhook route name
    /// </summary>
    public static string Ship24WebhookRouteName => "Plugin.Shipping.RoyalMail.Ship24Webhook";

    /// <summary>
    /// Gets the Ship24 webhook route pattern
    /// </summary>
    public static string Ship24WebhookRoutePattern => "Plugins/ShippingRoyalMail/Ship24Webhook";

    /// <summary>
    /// Gets the scheduled task name
    /// </summary>
    public static string Ship24SyncTaskName => "Royal Mail Ship24 Tracking Sync";

    /// <summary>
    /// Gets the scheduled task type
    /// </summary>
    public static string Ship24SyncTaskType => "Nop.Plugin.Shipping.RoyalMail.Tasks.Ship24TrackingSyncTask, Nop.Plugin.Shipping.RoyalMail";

    /// <summary>
    /// Gets the default scheduled task run interval in seconds (1 hour)
    /// </summary>
    public static int Ship24SyncTaskSeconds => 3600;

    /// <summary>
    /// Represents internal Ship24 tracker record statuses
    /// </summary>
    public static class TrackingStatus
    {
        public const string Registered = "Registered";
        public const string Delivered = "Delivered";
        public const string QuotaExceeded = "QuotaExceeded";
        public const string Failed = "Failed";
        public const string Expired = "Expired";
    }
}
