using Nop.Core.Caching;
using Nop.Data;
using Nop.Plugin.Widgets.SeoEnhancements.Domain;

namespace Nop.Plugin.Widgets.SeoEnhancements.Services;

public class FaqService : IFaqService
{
    private const string FaqCachePrefix = "Nop.plugin.seoenhancements.faq.";
    private static readonly CacheKey FaqByEntityCacheKey = new("Nop.plugin.seoenhancements.faq.byentity.{0}-{1}-{2}");
    private static readonly CacheKey FaqAllCacheKey = new("Nop.plugin.seoenhancements.faq.all.{0}");

    private readonly IRepository<SeoFaqItem> _faqItemRepository;
    private readonly IStaticCacheManager _staticCacheManager;

    public FaqService(IRepository<SeoFaqItem> faqItemRepository,
        IStaticCacheManager staticCacheManager)
    {
        _faqItemRepository = faqItemRepository;
        _staticCacheManager = staticCacheManager;
    }

    public async Task<IList<SeoFaqItem>> GetFaqItemsAsync(SeoFaqEntityType entityType, int entityId, bool publishedOnly = true)
    {
        var cacheKey = _staticCacheManager.PrepareKeyForDefaultCache(
            FaqByEntityCacheKey,
            (int)entityType,
            entityId,
            publishedOnly);

        return await _staticCacheManager.GetAsync(cacheKey, async () =>
        {
            var query = _faqItemRepository.Table
                .Where(f => f.EntityTypeId == (int)entityType && f.EntityId == entityId);

            if (publishedOnly)
                query = query.Where(f => f.Published);

            return await query.OrderBy(f => f.DisplayOrder).ThenBy(f => f.Id).ToListAsync();
        });
    }

    public async Task<IList<SeoFaqItem>> GetAllFaqItemsAsync(bool publishedOnly = false)
    {
        var cacheKey = _staticCacheManager.PrepareKeyForDefaultCache(FaqAllCacheKey, publishedOnly);

        return await _staticCacheManager.GetAsync(cacheKey, async () =>
        {
            var query = _faqItemRepository.Table;

            if (publishedOnly)
                query = query.Where(f => f.Published);

            return await query.OrderBy(f => f.EntityTypeId).ThenBy(f => f.EntityId).ThenBy(f => f.DisplayOrder).ToListAsync();
        });
    }

    public async Task<SeoFaqItem?> GetFaqItemByIdAsync(int id)
    {
        return await _faqItemRepository.GetByIdAsync(id, cache => default);
    }

    public async Task InsertFaqItemAsync(SeoFaqItem item)
    {
        item.CreatedOnUtc = DateTime.UtcNow;
        item.UpdatedOnUtc = DateTime.UtcNow;
        await _faqItemRepository.InsertAsync(item);
        await _staticCacheManager.RemoveByPrefixAsync(FaqCachePrefix);
    }

    public async Task UpdateFaqItemAsync(SeoFaqItem item)
    {
        item.UpdatedOnUtc = DateTime.UtcNow;
        await _faqItemRepository.UpdateAsync(item);
        await _staticCacheManager.RemoveByPrefixAsync(FaqCachePrefix);
    }

    public async Task DeleteFaqItemAsync(SeoFaqItem item)
    {
        await _faqItemRepository.DeleteAsync(item);
        await _staticCacheManager.RemoveByPrefixAsync(FaqCachePrefix);
    }
}
