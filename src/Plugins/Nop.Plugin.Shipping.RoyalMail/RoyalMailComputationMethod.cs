using Nop.Core.Domain.ScheduleTasks;
using Nop.Plugin.Shipping.RoyalMail.Services;
using Nop.Services.Configuration;
using Nop.Services.Helpers;
using Nop.Services.Localization;
using Nop.Services.Plugins;
using Nop.Services.ScheduleTasks;
using Nop.Services.Shipping;
using Nop.Services.Shipping.Tracking;

namespace Nop.Plugin.Shipping.RoyalMail;

/// <summary>
/// Represents Royal Mail shipping & tracking computation method
/// </summary>
public class RoyalMailComputationMethod : BasePlugin, IShippingRateComputationMethod
{
    #region Fields

    private readonly ILocalizationService _localizationService;
    private readonly IScheduleTaskService _scheduleTaskService;
    private readonly ISettingService _settingService;
    private readonly IShip24TrackingService _ship24TrackingService;
    private readonly IWebHelper _webHelper;
    private readonly RoyalMailSettings _royalMailSettings;

    #endregion

    #region Ctor

    public RoyalMailComputationMethod(ILocalizationService localizationService,
        IScheduleTaskService scheduleTaskService,
        ISettingService settingService,
        IShip24TrackingService ship24TrackingService,
        IWebHelper webHelper,
        RoyalMailSettings royalMailSettings)
    {
        _localizationService = localizationService;
        _scheduleTaskService = scheduleTaskService;
        _settingService = settingService;
        _ship24TrackingService = ship24TrackingService;
        _webHelper = webHelper;
        _royalMailSettings = royalMailSettings;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Gets available shipping options
    /// </summary>
    public Task<GetShippingOptionResponse> GetShippingOptionsAsync(GetShippingOptionRequest getShippingOptionRequest)
    {
        ArgumentNullException.ThrowIfNull(getShippingOptionRequest);
        return Task.FromResult(new GetShippingOptionResponse());
    }

    /// <summary>
    /// Gets fixed shipping rate
    /// </summary>
    public Task<decimal?> GetFixedRateAsync(GetShippingOptionRequest getShippingOptionRequest)
    {
        return Task.FromResult<decimal?>(null);
    }

    /// <summary>
    /// Gets associated shipment tracker
    /// </summary>
    public Task<IShipmentTracker> GetShipmentTrackerAsync()
    {
        return Task.FromResult<IShipmentTracker>(
            new RoyalMailShipmentTracker(_royalMailSettings, _ship24TrackingService));
    }

    /// <summary>
    /// Gets a configuration page URL
    /// </summary>
    public override string GetConfigurationPageUrl()
    {
        return $"{_webHelper.GetStoreLocation()}Admin/RoyalMailShipping/Configure";
    }

    /// <summary>
    /// Install plugin
    /// </summary>
    public override async Task InstallAsync()
    {
        var settings = new RoyalMailSettings
        {
            WebTrackingUrlFormat = RoyalMailDefaults.WebTrackingUrlFormat,
            Ship24Enabled = false,
            Ship24ApiKey = string.Empty,
            Ship24WebhookSecret = string.Empty,
            Ship24MonthlyQuotaLimit = RoyalMailDefaults.Ship24DefaultMonthlyQuotaLimit,
            Ship24CourierCode = RoyalMailDefaults.Ship24DefaultCourierCode,
            Ship24NotifyCustomerOnDelivery = true,
            Ship24PollingEnabled = true,
            Ship24PollingIntervalMinutes = RoyalMailDefaults.Ship24DefaultPollingIntervalMinutes
        };
        await _settingService.SaveSettingAsync(settings);

        await EnsureResourcesAndScheduleTaskAsync(_localizationService, _scheduleTaskService);

        await base.InstallAsync();
    }

    /// <summary>
    /// Uninstall plugin
    /// </summary>
    public override async Task UninstallAsync()
    {
        await _settingService.DeleteSettingAsync<RoyalMailSettings>();
        await _localizationService.DeleteLocaleResourcesAsync("Plugins.Shipping.RoyalMail");

        var task = await _scheduleTaskService.GetTaskByTypeAsync(RoyalMailDefaults.Ship24SyncTaskType);
        if (task != null)
            await _scheduleTaskService.DeleteTaskAsync(task);

        await base.UninstallAsync();
    }

    /// <summary>
    /// Idempotently ensures Ship24 locale resources and the backup polling schedule task exist
    /// (supports seamless upgrades of already-installed plugins without requiring reinstall)
    /// </summary>
    internal static async Task EnsureResourcesAndScheduleTaskAsync(
        ILocalizationService localizationService,
        IScheduleTaskService scheduleTaskService)
    {
        await localizationService.AddOrUpdateLocaleResourceAsync(new Dictionary<string, string>
        {
            ["Plugins.Shipping.RoyalMail.Fields.WebTrackingUrlFormat"] = "Web Tracking URL Format",
            ["Plugins.Shipping.RoyalMail.Fields.WebTrackingUrlFormat.Hint"] = "The URL pattern used to redirect to Royal Mail's public tracking page. {0} will be replaced with the sanitized tracking number.",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24Enabled"] = "Enable Ship24 Tracking",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24Enabled.Hint"] = "Automatically register dispatched Royal Mail shipments with Ship24 and update delivery status when delivered.",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24ApiKey"] = "Ship24 API Key",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24ApiKey.Hint"] = "Your Ship24 Tracking API key (from your Ship24 Dashboard -> API Keys).",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24WebhookSecret"] = "Ship24 Webhook Secret",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24WebhookSecret.Hint"] = "The webhook secret from your Ship24 Dashboard. Incoming webhooks are verified against the Authorization: Bearer header.",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24MonthlyQuotaLimit"] = "Monthly Quota Limit",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24MonthlyQuotaLimit.Hint"] = "Maximum shipments to register with Ship24 per UTC calendar month (10 for the free plan; set to 0 for unlimited). Shipments beyond this limit gracefully fall back to the Royal Mail web tracking link.",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24CourierCode"] = "Ship24 Courier Code",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24CourierCode.Hint"] = "Ship24 courier code passed when creating trackers. Defaults to 'gb-post' for Royal Mail.",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24NotifyCustomerOnDelivery"] = "Email Customer on Delivery",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24NotifyCustomerOnDelivery.Hint"] = "When Ship24 confirms a parcel is delivered, mark the shipment delivered in nopCommerce and send the customer 'Shipment Delivered' email.",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24PollingEnabled"] = "Enable Scheduled Backup Polling",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24PollingEnabled.Hint"] = "Periodically poll Ship24 for active undelivered trackers as a fallback in case a webhook was missed.",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24PollingIntervalMinutes"] = "Polling Interval (Minutes)",
            ["Plugins.Shipping.RoyalMail.Fields.Ship24PollingIntervalMinutes.Hint"] = "Minimum minutes between backup polling checks per active shipment (default 240 = 4 hours). Polling existing trackers does not consume extra monthly shipment slots."
        });

        var task = await scheduleTaskService.GetTaskByTypeAsync(RoyalMailDefaults.Ship24SyncTaskType);
        if (task == null)
        {
            await scheduleTaskService.InsertTaskAsync(new ScheduleTask
            {
                Name = RoyalMailDefaults.Ship24SyncTaskName,
                Seconds = RoyalMailDefaults.Ship24SyncTaskSeconds,
                Type = RoyalMailDefaults.Ship24SyncTaskType,
                Enabled = true,
                LastEnabledUtc = DateTime.UtcNow,
                StopOnError = false
            });
        }
    }

    #endregion
}
