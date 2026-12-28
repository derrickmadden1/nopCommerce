using System;
using System.Text.RegularExpressions;
using Nop.Core.Configuration;

namespace Nop.Plugin.Misc.UniversalCommerce.Domain
{
    public class UcpSettings : ISettings
    {
        public const string DefaultProtocolVersion = "2026-08-25";

        public bool Enabled { get; set; } = true;
        public string ProtocolVersion { get; set; } = DefaultProtocolVersion;
        public int CartExpirationHours { get; set; } = 24;
        /// <summary>
        /// Optional JSON array of public JWK objects published under top-level "keys" in /.well-known/ucp (UCP 2026-08-25).
        /// Leave blank to omit "keys" (never store placeholder or private key material here).
        /// </summary>
        public string PublicSigningKeysJson { get; set; } = string.Empty;
        /// <summary>
        /// Private PKCS#8 PEM encrypted via nopCommerce IEncryptionService (never exposed in /.well-known/ucp or Admin UI).
        /// </summary>
        public string EncryptedSigningPrivateKeyPem { get; set; } = string.Empty;
        public string ActiveSigningKeyId { get; set; } = string.Empty;
        public DateTime? ManifestLastModifiedUtc { get; set; }
        /// <summary>
        /// When true, /api/ucp/*/carts requests must supply a matching X-API-Key header.
        /// /.well-known/ucp* and /ucp/cart/{id} always remain publicly accessible.
        /// </summary>
        public bool RequireApiKey { get; set; } = false;
        /// <summary>
        /// Pre-shared X-API-Key encrypted via nopCommerce IEncryptionService.
        /// </summary>
        public string EncryptedApiKey { get; set; } = string.Empty;
        public int PermitLimit { get; set; } = 100;
        public int WindowInSeconds { get; set; } = 60;
        public int QueueLimit { get; set; } = 10;

        /// <summary>
        /// Returns a valid YYYY-MM-DD UCP protocol version, falling back to <see cref="DefaultProtocolVersion"/>
        /// when legacy values (e.g. "1.0" or "ap2") are still stored in settings.
        /// </summary>
        public string GetEffectiveProtocolVersion()
        {
            return !string.IsNullOrWhiteSpace(ProtocolVersion) &&
                   Regex.IsMatch(ProtocolVersion.Trim(), @"^\d{4}-\d{2}-\d{2}$")
                ? ProtocolVersion.Trim()
                : DefaultProtocolVersion;
        }
    }
}
