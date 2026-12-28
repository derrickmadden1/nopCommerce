using Nop.Core;
using Nop.Services.Plugins;
using Nop.Services.Helpers;
using Nop.Services.Localization;
using System.Collections.Generic;

namespace Nop.Plugin.Misc.UniversalCommerce;

public class UniversalCommercePlugin : BasePlugin
{
    private readonly IWebHelper _webHelper;
    private readonly ILocalizationService _localizationService;

    public UniversalCommercePlugin(
        IWebHelper webHelper,
        ILocalizationService localizationService)
    {
        _webHelper = webHelper;
        _localizationService = localizationService;
    }

    public override string GetConfigurationPageUrl()
    {
        return $"{_webHelper.GetStoreLocation()}Admin/UcpAdmin/Configure";
    }

    public override async Task InstallAsync()
    {
        await _localizationService.AddOrUpdateLocaleResourceAsync(new Dictionary<string, string>
        {
            ["Plugins.Misc.UniversalCommerce.Fields.Enabled"] = "Enable Google Agentic Commerce (UCP)",
            ["Plugins.Misc.UniversalCommerce.Fields.ProtocolVersion"] = "UCP Protocol Version (YYYY-MM-DD, e.g. 2026-08-25)",
            ["Plugins.Misc.UniversalCommerce.Fields.CartExpirationHours"] = "Cart Session Expiration (Hours)",
            ["Plugins.Misc.UniversalCommerce.Fields.PublicSigningKeysJson"] = "Public Signing Keys (JWK JSON Array, Optional)",
            ["Plugins.Misc.UniversalCommerce.Fields.RequireApiKey"] = "Require X-API-Key on Cart API Endpoints",
            ["Plugins.Misc.UniversalCommerce.Fields.ApiKey"] = "Cart API Key (X-API-Key)",
            ["Plugins.Misc.UniversalCommerce.Fields.PermitLimit"] = "Rate Limit (Permits per Window)",
            ["Plugins.Misc.UniversalCommerce.Fields.WindowInSeconds"] = "Rate Limit Window (Seconds)",
            ["Plugins.Misc.UniversalCommerce.Fields.QueueLimit"] = "Rate Limit Queue Size"
        });

        await base.InstallAsync();
    }

    public override async Task UninstallAsync()
    {
        await _localizationService.DeleteLocaleResourcesAsync("Plugins.Misc.UniversalCommerce");

        await base.UninstallAsync();
    }
}
