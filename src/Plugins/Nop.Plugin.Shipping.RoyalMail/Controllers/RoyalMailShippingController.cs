using Microsoft.AspNetCore.Mvc;
using Nop.Core;
using Nop.Plugin.Shipping.RoyalMail.Models;
using Nop.Plugin.Shipping.RoyalMail.Services;
using Nop.Services.Configuration;
using Nop.Services.Helpers;
using Nop.Services.Localization;
using Nop.Services.Messages;
using Nop.Services.ScheduleTasks;
using Nop.Services.Security;
using Nop.Services.Shipping;
using Nop.Web.Framework;
using Nop.Web.Framework.Controllers;
using Nop.Web.Framework.Mvc.Filters;

namespace Nop.Plugin.Shipping.RoyalMail.Controllers;

[AuthorizeAdmin]
[Area(AreaNames.ADMIN)]
[AutoValidateAntiforgeryToken]
public class RoyalMailShippingController : BasePluginController
{
    #region Fields

    private readonly ILocalizationService _localizationService;
    private readonly INotificationService _notificationService;
    private readonly IScheduleTaskService _scheduleTaskService;
    private readonly ISettingService _settingService;
    private readonly IShip24TrackingService _ship24TrackingService;
    private readonly IShipmentService _shipmentService;
    private readonly IShippingPluginManager _shippingPluginManager;
    private readonly IStoreContext _storeContext;
    private readonly IWebHelper _webHelper;

    #endregion

    #region Ctor

    public RoyalMailShippingController(ILocalizationService localizationService,
        INotificationService notificationService,
        IScheduleTaskService scheduleTaskService,
        ISettingService settingService,
        IShip24TrackingService ship24TrackingService,
        IShipmentService shipmentService,
        IShippingPluginManager shippingPluginManager,
        IStoreContext storeContext,
        IWebHelper webHelper)
    {
        _localizationService = localizationService;
        _notificationService = notificationService;
        _scheduleTaskService = scheduleTaskService;
        _settingService = settingService;
        _ship24TrackingService = ship24TrackingService;
        _shipmentService = shipmentService;
        _shippingPluginManager = shippingPluginManager;
        _storeContext = storeContext;
        _webHelper = webHelper;
    }

    #endregion

    #region Methods

    [CheckPermission(StandardPermission.Configuration.MANAGE_SHIPPING_SETTINGS)]
    public async Task<IActionResult> Configure()
    {
        // Ensure upgraded installations have Ship24 locale strings & backup scheduled task registered
        await RoyalMailComputationMethod.EnsureResourcesAndScheduleTaskAsync(
            _localizationService,
            _scheduleTaskService);

        var storeScope = await _storeContext.GetActiveStoreScopeConfigurationAsync();
        var royalMailSettings = await _settingService.LoadSettingAsync<RoyalMailSettings>(storeScope);

        var quotaUsage = await _ship24TrackingService.GetCurrentMonthQuotaUsageAsync();
        var recentRecords = await _ship24TrackingService.GetRecentTrackingRecordsAsync(20);
        var isProviderActive = await _shippingPluginManager.IsPluginActiveAsync(RoyalMailDefaults.SystemName);

        var storeLocation = _webHelper.GetStoreLocation(useSsl: true).TrimEnd('/');
        var webhookUrl = $"{storeLocation}/{RoyalMailDefaults.Ship24WebhookRoutePattern}";

        var model = new ConfigurationModel
        {
            WebTrackingUrlFormat = string.IsNullOrWhiteSpace(royalMailSettings.WebTrackingUrlFormat)
                ? RoyalMailDefaults.WebTrackingUrlFormat
                : royalMailSettings.WebTrackingUrlFormat,
            Ship24Enabled = royalMailSettings.Ship24Enabled,
            Ship24ApiKey = royalMailSettings.Ship24ApiKey,
            Ship24WebhookSecret = royalMailSettings.Ship24WebhookSecret,
            Ship24MonthlyQuotaLimit = royalMailSettings.Ship24MonthlyQuotaLimit,
            Ship24CourierCode = string.IsNullOrWhiteSpace(royalMailSettings.Ship24CourierCode)
                ? RoyalMailDefaults.Ship24DefaultCourierCode
                : royalMailSettings.Ship24CourierCode,
            Ship24NotifyCustomerOnDelivery = royalMailSettings.Ship24NotifyCustomerOnDelivery,
            Ship24PollingEnabled = royalMailSettings.Ship24PollingEnabled,
            Ship24PollingIntervalMinutes = royalMailSettings.Ship24PollingIntervalMinutes > 0
                ? royalMailSettings.Ship24PollingIntervalMinutes
                : RoyalMailDefaults.Ship24DefaultPollingIntervalMinutes,
            ActiveStoreScopeConfiguration = storeScope,
            IsProviderActive = isProviderActive,
            WebhookUrl = webhookUrl,
            CurrentQuotaMonth = quotaUsage.YearMonth,
            TrackedThisMonth = quotaUsage.TrackedThisMonth,
            FallbackThisMonth = quotaUsage.FallbackThisMonth,
            IsQuotaExhausted = quotaUsage.IsQuotaExhausted,
            RecentTrackings = recentRecords.Select(r => new RecentTrackingItemModel
            {
                ShipmentId = r.ShipmentId,
                OrderId = r.OrderId,
                TrackingNumber = r.TrackingNumber,
                Status = r.Status,
                StatusMilestone = r.StatusMilestone,
                DeliveryNotified = r.DeliveryNotified,
                UpdatedOnUtc = r.UpdatedOnUtc,
                LastError = r.LastError
            }).ToList()
        };

        if (storeScope > 0)
        {
            model.WebTrackingUrlFormat_OverrideForStore = await _settingService.SettingExistsAsync(royalMailSettings, x => x.WebTrackingUrlFormat, storeScope);
            model.Ship24Enabled_OverrideForStore = await _settingService.SettingExistsAsync(royalMailSettings, x => x.Ship24Enabled, storeScope);
            model.Ship24ApiKey_OverrideForStore = await _settingService.SettingExistsAsync(royalMailSettings, x => x.Ship24ApiKey, storeScope);
            model.Ship24WebhookSecret_OverrideForStore = await _settingService.SettingExistsAsync(royalMailSettings, x => x.Ship24WebhookSecret, storeScope);
            model.Ship24MonthlyQuotaLimit_OverrideForStore = await _settingService.SettingExistsAsync(royalMailSettings, x => x.Ship24MonthlyQuotaLimit, storeScope);
            model.Ship24CourierCode_OverrideForStore = await _settingService.SettingExistsAsync(royalMailSettings, x => x.Ship24CourierCode, storeScope);
            model.Ship24NotifyCustomerOnDelivery_OverrideForStore = await _settingService.SettingExistsAsync(royalMailSettings, x => x.Ship24NotifyCustomerOnDelivery, storeScope);
            model.Ship24PollingEnabled_OverrideForStore = await _settingService.SettingExistsAsync(royalMailSettings, x => x.Ship24PollingEnabled, storeScope);
            model.Ship24PollingIntervalMinutes_OverrideForStore = await _settingService.SettingExistsAsync(royalMailSettings, x => x.Ship24PollingIntervalMinutes, storeScope);
        }

        return View("~/Plugins/Shipping.RoyalMail/Views/Configure.cshtml", model);
    }

    [HttpPost]
    [CheckPermission(StandardPermission.Configuration.MANAGE_SHIPPING_SETTINGS)]
    public async Task<IActionResult> Configure(ConfigurationModel model)
    {
        if (!ModelState.IsValid)
            return await Configure();

        var storeScope = await _storeContext.GetActiveStoreScopeConfigurationAsync();
        var royalMailSettings = await _settingService.LoadSettingAsync<RoyalMailSettings>(storeScope);

        royalMailSettings.WebTrackingUrlFormat = string.IsNullOrWhiteSpace(model.WebTrackingUrlFormat)
            ? RoyalMailDefaults.WebTrackingUrlFormat
            : model.WebTrackingUrlFormat.Trim();
        royalMailSettings.Ship24Enabled = model.Ship24Enabled;
        royalMailSettings.Ship24ApiKey = (model.Ship24ApiKey ?? string.Empty).Trim();
        royalMailSettings.Ship24WebhookSecret = (model.Ship24WebhookSecret ?? string.Empty).Trim();
        royalMailSettings.Ship24MonthlyQuotaLimit = Math.Max(0, model.Ship24MonthlyQuotaLimit);
        royalMailSettings.Ship24CourierCode = string.IsNullOrWhiteSpace(model.Ship24CourierCode)
            ? RoyalMailDefaults.Ship24DefaultCourierCode
            : model.Ship24CourierCode.Trim();
        royalMailSettings.Ship24NotifyCustomerOnDelivery = model.Ship24NotifyCustomerOnDelivery;
        royalMailSettings.Ship24PollingEnabled = model.Ship24PollingEnabled;
        royalMailSettings.Ship24PollingIntervalMinutes = model.Ship24PollingIntervalMinutes > 0
            ? model.Ship24PollingIntervalMinutes
            : RoyalMailDefaults.Ship24DefaultPollingIntervalMinutes;

        await _settingService.SaveSettingOverridablePerStoreAsync(royalMailSettings, x => x.WebTrackingUrlFormat, model.WebTrackingUrlFormat_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(royalMailSettings, x => x.Ship24Enabled, model.Ship24Enabled_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(royalMailSettings, x => x.Ship24ApiKey, model.Ship24ApiKey_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(royalMailSettings, x => x.Ship24WebhookSecret, model.Ship24WebhookSecret_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(royalMailSettings, x => x.Ship24MonthlyQuotaLimit, model.Ship24MonthlyQuotaLimit_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(royalMailSettings, x => x.Ship24CourierCode, model.Ship24CourierCode_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(royalMailSettings, x => x.Ship24NotifyCustomerOnDelivery, model.Ship24NotifyCustomerOnDelivery_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(royalMailSettings, x => x.Ship24PollingEnabled, model.Ship24PollingEnabled_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(royalMailSettings, x => x.Ship24PollingIntervalMinutes, model.Ship24PollingIntervalMinutes_OverrideForStore, storeScope, false);

        await _settingService.ClearCacheAsync();

        _notificationService.SuccessNotification(await _localizationService.GetResourceAsync("Admin.Plugins.Saved"));

        return await Configure();
    }

    [HttpPost]
    [CheckPermission(StandardPermission.Configuration.MANAGE_SHIPPING_SETTINGS)]
    public async Task<IActionResult> SyncNow()
    {
        var summary = await _ship24TrackingService.SyncPendingTrackingsAsync(forcePoll: true);

        var message = $"Ship24 sync complete: polled {summary.PolledTrackers} active tracker(s), retried {summary.RetriedRegistrations} registration(s), marked {summary.MarkedDelivered} shipment(s) as delivered.";
        if (summary.StoppedEarlyDueToLimit)
            message += " Stopped early due to Ship24 rate/quota limit.";

        _notificationService.SuccessNotification(message);

        return RedirectToAction(nameof(Configure));
    }

    [HttpPost]
    [CheckPermission(StandardPermission.Configuration.MANAGE_SHIPPING_SETTINGS)]
    public async Task<IActionResult> TrackShipment(int shipmentId)
    {
        if (shipmentId <= 0)
        {
            _notificationService.WarningNotification("Please enter a valid Shipment #.");
            return RedirectToAction(nameof(Configure));
        }

        var shipment = await _shipmentService.GetShipmentByIdAsync(shipmentId);
        if (shipment == null)
        {
            _notificationService.WarningNotification($"Shipment #{shipmentId} was not found.");
            return RedirectToAction(nameof(Configure));
        }

        var result = await _ship24TrackingService.RegisterShipmentAsync(shipment);
        if (result.Registered)
            _notificationService.SuccessNotification(result.Message);
        else
            _notificationService.WarningNotification(result.Message);

        return RedirectToAction(nameof(Configure));
    }

    #endregion
}
