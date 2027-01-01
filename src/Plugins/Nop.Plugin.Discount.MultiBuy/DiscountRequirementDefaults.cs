
using Nop.Core.Caching;

namespace Nop.Plugin.DiscountRules.MultiBuy;

/// <summary>
/// Represents constants for the discount requirement rule
/// </summary>
public static class DiscountRequirementDefaults
{
    /// <summary>
    /// The HTML field prefix for discount requirements
    /// </summary>
    public const string HTML_FIELD_PREFIX = "DiscountRulesMultiBuy{0}";

    /// <summary>
    /// The key of the settings to save restricted product identifiers
    /// </summary>
    public const string SETTINGS_KEY = "DiscountRequirement.MultiBuy-{0}";

    /// <summary>
    /// The system name of the discount requirement rule
    /// </summary>
    public const string SYSTEM_NAME = "DiscountRules.MultiBuy";

    /// <summary>
    /// Cache key for deserialized MultiBuy settings per discount requirement identifier
    /// </summary>
    /// <remarks>
    /// {0} : discount requirement id
    /// </remarks>
    public static CacheKey MultiBuySettingsByRequirementCacheKey => new("Nop.plugin.multibuy.settings.byreq.{0}");
}
