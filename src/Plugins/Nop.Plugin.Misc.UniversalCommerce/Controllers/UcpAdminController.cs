using System;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Nop.Core.Configuration;
using Nop.Plugin.Misc.UniversalCommerce.Domain;
using Nop.Plugin.Misc.UniversalCommerce.Infrastructure;
using Nop.Plugin.Misc.UniversalCommerce.Models;
using Nop.Services.Messages;
using Nop.Services.Configuration;
using Nop.Services.Security;
using Nop.Web.Framework;
using Nop.Web.Framework.Controllers;
using Nop.Web.Framework.Mvc.Filters;

namespace Nop.Plugin.Misc.UniversalCommerce.Controllers
{
    [AuthorizeAdmin]
    [Area(AreaNames.ADMIN)]
    [AutoValidateAntiforgeryToken]
    public class UcpAdminController : BasePluginController
    {
        private const string NewApiKeyTempDataKey = "Ucp.NewlyGeneratedApiKey";

        private readonly ISettingService _settingService;
        private readonly INotificationService _notificationService;
        private readonly IEncryptionService _encryptionService;
        private readonly UcpSettings _ucpSettings;

        public UcpAdminController(
            ISettingService settingService,
            INotificationService notificationService,
            IEncryptionService encryptionService,
            UcpSettings ucpSettings)
        {
            _settingService = settingService;
            _notificationService = notificationService;
            _encryptionService = encryptionService;
            _ucpSettings = ucpSettings;
        }

        [HttpGet]
        public IActionResult Configure()
        {
            var model = new ConfigurationModel
            {
                Enabled = _ucpSettings.Enabled,
                ProtocolVersion = _ucpSettings.GetEffectiveProtocolVersion(),
                CartExpirationHours = _ucpSettings.CartExpirationHours > 0 ? _ucpSettings.CartExpirationHours : 24,
                PublicSigningKeysJson = _ucpSettings.PublicSigningKeysJson,
                HasPrivateSigningKey = !string.IsNullOrWhiteSpace(_ucpSettings.EncryptedSigningPrivateKeyPem),
                ActiveSigningKeyId = _ucpSettings.ActiveSigningKeyId,
                RequireApiKey = _ucpSettings.RequireApiKey,
                HasApiKey = !string.IsNullOrWhiteSpace(_ucpSettings.EncryptedApiKey),
                NewlyGeneratedApiKey = TempData?[NewApiKeyTempDataKey] as string,
                PermitLimit = _ucpSettings.PermitLimit,
                WindowInSeconds = _ucpSettings.WindowInSeconds,
                QueueLimit = _ucpSettings.QueueLimit
            };

            return View("~/Plugins/Misc.UniversalCommerce/Views/Configure.cshtml", model);
        }

        [HttpPost]
        public async Task<IActionResult> Configure(ConfigurationModel model)
        {
            if (!ModelState.IsValid) return Configure();

            var rawKeysJson = model.PublicSigningKeysJson?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(rawKeysJson) && UcpApiController.TryParsePublicKeys(rawKeysJson) == null)
            {
                model.HasPrivateSigningKey = !string.IsNullOrWhiteSpace(_ucpSettings.EncryptedSigningPrivateKeyPem);
                model.ActiveSigningKeyId = _ucpSettings.ActiveSigningKeyId;
                model.HasApiKey = !string.IsNullOrWhiteSpace(_ucpSettings.EncryptedApiKey);
                _notificationService.ErrorNotification("Public Signing Keys must be a valid JSON array of public JWK objects (containing 'kty' and 'kid', and never a private 'd' parameter).");
                return View("~/Plugins/Misc.UniversalCommerce/Views/Configure.cshtml", model);
            }

            var enteredApiKey = model.ApiKey?.Trim() ?? string.Empty;
            var hasExistingApiKey = !string.IsNullOrWhiteSpace(_ucpSettings.EncryptedApiKey);
            if (model.RequireApiKey && string.IsNullOrEmpty(enteredApiKey) && !hasExistingApiKey)
            {
                model.HasPrivateSigningKey = !string.IsNullOrWhiteSpace(_ucpSettings.EncryptedSigningPrivateKeyPem);
                model.ActiveSigningKeyId = _ucpSettings.ActiveSigningKeyId;
                model.HasApiKey = false;
                _notificationService.ErrorNotification("Generate or enter an API key before enabling 'Require X-API-Key on Cart API Endpoints'.");
                return View("~/Plugins/Misc.UniversalCommerce/Views/Configure.cshtml", model);
            }

            // Map UI updates back onto the persistent settings instance
            _ucpSettings.Enabled = model.Enabled;
            _ucpSettings.ProtocolVersion = string.IsNullOrWhiteSpace(model.ProtocolVersion)
                ? UcpSettings.DefaultProtocolVersion
                : model.ProtocolVersion.Trim();
            _ucpSettings.CartExpirationHours = model.CartExpirationHours > 0 ? model.CartExpirationHours : 24;
            _ucpSettings.PublicSigningKeysJson = rawKeysJson;
            if (string.IsNullOrEmpty(rawKeysJson))
            {
                _ucpSettings.EncryptedSigningPrivateKeyPem = string.Empty;
                _ucpSettings.ActiveSigningKeyId = string.Empty;
            }
            _ucpSettings.RequireApiKey = model.RequireApiKey;
            if (!string.IsNullOrEmpty(enteredApiKey))
            {
                _ucpSettings.EncryptedApiKey = _encryptionService.EncryptText(enteredApiKey);
            }
            _ucpSettings.ManifestLastModifiedUtc = DateTime.UtcNow;
            _ucpSettings.PermitLimit = model.PermitLimit;
            _ucpSettings.WindowInSeconds = model.WindowInSeconds;
            _ucpSettings.QueueLimit = model.QueueLimit;

            await _settingService.SaveSettingAsync(_ucpSettings);
            _notificationService.SuccessNotification("Google Universal Commerce configurations updated successfully.");

            return Configure();
        }

        [HttpPost]
        public async Task<IActionResult> GenerateSigningKey()
        {
            var generated = UcpSigningKeyGenerator.GenerateEcP256KeyPair();

            _ucpSettings.PublicSigningKeysJson = generated.PublicKeysJwkJson;
            _ucpSettings.EncryptedSigningPrivateKeyPem = _encryptionService.EncryptText(generated.PrivateKeyPkcs8Pem);
            _ucpSettings.ActiveSigningKeyId = generated.KeyId;
            _ucpSettings.ManifestLastModifiedUtc = DateTime.UtcNow;

            await _settingService.SaveSettingAsync(_ucpSettings);
            _notificationService.SuccessNotification($"Generated new EC P-256 (ES256) signing keypair (kid: {generated.KeyId}). Public JWK is now published in /.well-known/ucp and the private key is stored encrypted.");

            return RedirectToAction(nameof(Configure));
        }

        [HttpPost]
        public async Task<IActionResult> GenerateApiKey()
        {
            var randomBytes = RandomNumberGenerator.GetBytes(32);
            var token = "ucp_live_" + Convert.ToBase64String(randomBytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');

            _ucpSettings.EncryptedApiKey = _encryptionService.EncryptText(token);
            await _settingService.SaveSettingAsync(_ucpSettings);

            if (TempData != null)
            {
                TempData[NewApiKeyTempDataKey] = token;
            }

            _notificationService.SuccessNotification("Generated a new UCP Cart API key (stored encrypted). Copy it below now — it will not be shown again.");
            return RedirectToAction(nameof(Configure));
        }
    }
}
