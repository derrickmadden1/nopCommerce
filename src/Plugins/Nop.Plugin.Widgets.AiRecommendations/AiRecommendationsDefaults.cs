using Nop.Core.Caching;

namespace Nop.Plugin.Widgets.AiRecommendations;

public static class AiRecommendationsDefaults
{
    public static string CachePrefix => "Nop.plugin.airecommendations.";

    public static CacheKey AllEmbeddingsCacheKey => new("Nop.plugin.airecommendations.embeddings.all");

    /// <summary>
    /// Key for similar product IDs
    /// </summary>
    /// <remarks>
    /// {0} : product id
    /// {1} : count
    /// {2} : min similarity score
    /// </remarks>
    public static CacheKey SimilarProductIdsCacheKey => new("Nop.plugin.airecommendations.similar.{0}-{1}-{2}");

    /// <summary>
    /// Key for popular/newest fallback product IDs
    /// </summary>
    /// <remarks>
    /// {0} : count
    /// </remarks>
    public static CacheKey PopularProductIdsCacheKey => new("Nop.plugin.airecommendations.popular.{0}");
}
