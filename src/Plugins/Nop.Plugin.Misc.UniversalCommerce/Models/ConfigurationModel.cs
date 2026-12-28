#pragma warning disable CS8618
using Nop.Web.Framework.Models;
using Nop.Web.Framework.Mvc.ModelBinding;

namespace Nop.Plugin.Misc.UniversalCommerce.Models
{
    public record ConfigurationModel : BaseNopModel
    {
        [NopResourceDisplayName("Plugins.Misc.UniversalCommerce.Fields.Enabled")]
        public bool Enabled { get; set; }

        [NopResourceDisplayName("Plugins.Misc.UniversalCommerce.Fields.ProtocolVersion")]
        public string ProtocolVersion { get; set; }

        [NopResourceDisplayName("Plugins.Misc.UniversalCommerce.Fields.CartExpirationHours")]
        public int CartExpirationHours { get; set; }

        [NopResourceDisplayName("Plugins.Misc.UniversalCommerce.Fields.PublicSigningKeysJson")]
        public string? PublicSigningKeysJson { get; set; }

        public bool HasPrivateSigningKey { get; set; }

        public string? ActiveSigningKeyId { get; set; }

        [NopResourceDisplayName("Plugins.Misc.UniversalCommerce.Fields.RequireApiKey")]
        public bool RequireApiKey { get; set; }

        [NopResourceDisplayName("Plugins.Misc.UniversalCommerce.Fields.ApiKey")]
        public string? ApiKey { get; set; }

        public bool HasApiKey { get; set; }

        public string? NewlyGeneratedApiKey { get; set; }

        [NopResourceDisplayName("Plugins.Misc.UniversalCommerce.Fields.PermitLimit")]
        public int PermitLimit { get; set; }

        [NopResourceDisplayName("Plugins.Misc.UniversalCommerce.Fields.WindowInSeconds")]
        public int WindowInSeconds { get; set; }

        [NopResourceDisplayName("Plugins.Misc.UniversalCommerce.Fields.QueueLimit")]
        public int QueueLimit { get; set; }
    }
}
