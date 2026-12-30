using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Nop.Core;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Media;
using Nop.Plugin.Widgets.AgentSearch.Models;
using Nop.Services.Catalog;
using Nop.Services.Directory;
using Nop.Services.Helpers;
using Nop.Services.Media;
using Nop.Services.Seo;
using Nop.Web.Framework.Mvc.Routing;

namespace Nop.Plugin.Widgets.AgentSearch.Services
{
    public interface IAgentSearchService
    {
        Task<AgentSearchResponse> SearchAsync(AgentSearchRequest request, AgentSearchSettings settings);
    }

    public class AgentSearchService : IAgentSearchService
    {
        private readonly IAzureProductSearchClient _searchClient;
        private readonly IQueryUnderstandingService _queryUnderstanding;
        private readonly IProductService _productService;
        private readonly IManufacturerService _manufacturerService;
        private readonly ICountryService _countryService;
        private readonly IStoreContext _storeContext;
        private readonly IPictureService _pictureService;
        private readonly IUrlRecordService _urlRecordService;
        private readonly IWebHelper _webHelper;
        private readonly INopUrlHelper _nopUrlHelper;
        private readonly MediaSettings _mediaSettings;

        public AgentSearchService(
            IAzureProductSearchClient searchClient,
            IQueryUnderstandingService queryUnderstanding,
            IProductService productService,
            IManufacturerService manufacturerService,
            ICountryService countryService,
            IStoreContext storeContext,
            IPictureService pictureService,
            IUrlRecordService urlRecordService,
            IWebHelper webHelper,
            INopUrlHelper nopUrlHelper,
            MediaSettings mediaSettings)
        {
            _searchClient = searchClient;
            _queryUnderstanding = queryUnderstanding;
            _productService = productService;
            _manufacturerService = manufacturerService;
            _countryService = countryService;
            _storeContext = storeContext;
            _pictureService = pictureService;
            _urlRecordService = urlRecordService;
            _webHelper = webHelper;
            _nopUrlHelper = nopUrlHelper;
            _mediaSettings = mediaSettings;
        }

        public async Task<AgentSearchResponse> SearchAsync(AgentSearchRequest request, AgentSearchSettings settings)
        {
            var top = request.MaxResults ?? settings.MaxResultsDefault;
            if (top > settings.MaxResultsCap)
                top = settings.MaxResultsCap;

            var filters = request.Filters ?? new AgentSearchFilters();
            var queryText = request.Query ?? string.Empty;
            var interpretedSummary = queryText;

            if (settings.UseQueryUnderstanding)
            {
                var extracted = await _queryUnderstanding.ExtractAsync(queryText);
                queryText = extracted.CleanedQuery;
                filters = MergeFilters(filters, extracted.InferredFilters);
                interpretedSummary = extracted.Summary;
            }

            var result = await _searchClient.SearchAsync(queryText, filters, top);

            var enrichedProducts = result.Products;
            if (enrichedProducts.Any())
            {
                enrichedProducts = await EnrichAndFilterProductsAsync(enrichedProducts, filters);
            }

            return new AgentSearchResponse
            {
                Results = enrichedProducts,
                Total = enrichedProducts.Count,
                QueryInterpreted = interpretedSummary
            };
        }

        private async Task<List<AgentProductResult>> EnrichAndFilterProductsAsync(
            List<AgentProductResult> items,
            AgentSearchFilters filters)
        {
            var ids = items
                .Select(p => int.TryParse(p.Id, out var id) ? id : 0)
                .Where(id => id > 0)
                .Distinct()
                .ToArray();

            if (ids.Length == 0)
                return items;

            var products = (await _productService.GetProductsByIdsAsync(ids)).ToDictionary(p => p.Id);
            var storeLocation = _webHelper.GetStoreLocation();
            var pictureSize = _mediaSettings.ProductDetailsPictureSize > 0 ? _mediaSettings.ProductDetailsPictureSize : 550;

            var store = await _storeContext.GetCurrentStoreAsync();
            var fallbackBrandName = !string.IsNullOrWhiteSpace(store?.Name) ? store.Name.Trim() : null;

            // Batch-load manufacturers for all returned products (2 queries total, no N+1)
            var productManufacturerIds = await _manufacturerService.GetProductManufacturerIdsAsync(ids)
                ?? new Dictionary<int, int[]>();
            var distinctManufacturerIds = productManufacturerIds.Values
                .Where(v => v != null)
                .SelectMany(v => v)
                .Distinct()
                .ToArray();
            var manufacturersById = distinctManufacturerIds.Length > 0
                ? (await _manufacturerService.GetManufacturersByIdsAsync(distinctManufacturerIds))
                    .Where(m => m != null && !m.Deleted && !string.IsNullOrWhiteSpace(m.Name))
                    .ToDictionary(m => m.Id, m => m.Name.Trim())
                : new Dictionary<int, string>();

            // Resolve store shipping countries (ISO 3166-1 alpha-2, e.g. ["GB"])
            var shippingCountries = await GetStoreShippingCountryCodesAsync();
            var requestedShipsTo = NormalizeCountryCode(filters?.ShipsTo);

            var enrichedList = new List<AgentProductResult>();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item.Id) || seenIds.Contains(item.Id))
                    continue;

                if (int.TryParse(item.Id, out var id) && products.TryGetValue(id, out var product))
                {
                    // Exclude products that are unpublished, deleted, or marked not visible individually
                    if (!product.Published || product.Deleted || !product.VisibleIndividually)
                        continue;

                    // Enrich URL if missing
                    if (string.IsNullOrWhiteSpace(item.Url))
                    {
                        var seName = await _urlRecordService.GetSeNameAsync(product);
                        item.Url = !string.IsNullOrWhiteSpace(seName)
                            ? $"{storeLocation.TrimEnd('/')}/{seName}"
                            : await _nopUrlHelper.RouteGenericUrlAsync<Product>(product, _webHelper.GetCurrentRequestProtocol());
                    }

                    // Enrich Image URL if missing
                    if (string.IsNullOrWhiteSpace(item.Image))
                    {
                        var pictures = await _pictureService.GetPicturesByProductIdAsync(product.Id, 1);
                        if (pictures.Any())
                        {
                            var (imageUrl, _) = await _pictureService.GetPictureUrlAsync(pictures[0], pictureSize, storeLocation: storeLocation);
                            item.Image = imageUrl;
                        }
                        else
                        {
                            item.Image = await _pictureService.GetDefaultPictureUrlAsync(pictureSize, storeLocation: storeLocation);
                        }
                    }

                    // Enrich ManufacturerNames from nopCommerce catalog (fallback to store name if unmapped)
                    if (productManufacturerIds.TryGetValue(product.Id, out var mappedMfgIds) && mappedMfgIds != null)
                    {
                        var dbManufacturerNames = mappedMfgIds
                            .Where(mId => manufacturersById.ContainsKey(mId))
                            .Select(mId => manufacturersById[mId])
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();

                        if (dbManufacturerNames.Count > 0)
                        {
                            item.ManufacturerNames = dbManufacturerNames;
                        }
                    }

                    if (item.ManufacturerNames == null || item.ManufacturerNames.Count == 0)
                    {
                        item.ManufacturerNames = fallbackBrandName != null
                            ? new List<string> { fallbackBrandName }
                            : new List<string>();
                    }

                    // Enrich ShipsTo from store shipping countries for shippable products
                    if (item.ShipsTo == null || item.ShipsTo.Count == 0)
                    {
                        var isNonShippableDigital = !product.IsShipEnabled && (product.IsDownload || product.IsGiftCard);
                        item.ShipsTo = isNonShippableDigital
                            ? new List<string>()
                            : new List<string>(shippingCountries);
                    }

                    // Enforce ships_to filter if caller requested a specific destination country
                    if (!string.IsNullOrWhiteSpace(requestedShipsTo) &&
                        !item.ShipsTo.Contains(requestedShipsTo, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // Clean and enrich description
                    var rawDescription = item.Description;
                    if (string.IsNullOrWhiteSpace(rawDescription))
                    {
                        rawDescription = !string.IsNullOrWhiteSpace(product.ShortDescription)
                            ? product.ShortDescription
                            : product.FullDescription;
                    }

                    item.Description = CleanDescription(rawDescription);

                    // If still empty after stripping HTML tags, fallback to cleaned full description or name
                    if (string.IsNullOrWhiteSpace(item.Description))
                    {
                        item.Description = CleanDescription(product.FullDescription);
                    }

                    if (string.IsNullOrWhiteSpace(item.Description))
                    {
                        item.Description = product.Name;
                    }

                    seenIds.Add(item.Id);
                    enrichedList.Add(item);
                }
            }

            return enrichedList;
        }

        private async Task<List<string>> GetStoreShippingCountryCodesAsync()
        {
            var countries = await _countryService.GetAllCountriesForShippingAsync();
            var codes = countries?
                .Where(c => c != null && !string.IsNullOrWhiteSpace(c.TwoLetterIsoCode))
                .Select(c => c.TwoLetterIsoCode.Trim().ToUpperInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (codes == null || codes.Count == 0)
                return new List<string> { "GB" };

            return codes;
        }

        private static string? NormalizeCountryCode(string? code)
        {
            if (string.IsNullOrWhiteSpace(code))
                return null;

            var normalized = code.Trim().ToUpperInvariant();
            return normalized == "UK" ? "GB" : normalized;
        }

        private static string CleanDescription(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
                return string.Empty;

            // 1. Remove script, style, and head blocks along with their content
            var text = Regex.Replace(input, @"<(script|style|head)[^>]*?>.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);

            // 2. Remove HTML comments
            text = Regex.Replace(text, @"<!--.*?-->", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);

            // 3. Replace common block and break tags with appropriate spacing
            text = Regex.Replace(text, @"<br\s*/?>", " ", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"</(?:p|div|h[1-6]|tr|blockquote|section|article|li)>", " ", RegexOptions.IgnoreCase);

            // 4. Strip all remaining HTML tags
            text = Regex.Replace(text, @"<[^>]+>", " ");

            // 5. Decode HTML entities
            text = WebUtility.HtmlDecode(text);
            if (text.Contains('&'))
                text = WebUtility.HtmlDecode(text);

            if (text.Contains('<') && text.Contains('>'))
                text = Regex.Replace(text, @"<[^>]+>", " ");

            // 6. Replace non-breaking spaces and zero-width spaces with standard spaces
            text = text.Replace('\u00A0', ' ')
                       .Replace('\u200B', ' ')
                       .Replace('\uFEFF', ' ')
                       .Replace("\t", " ");

            // 7. Collapse whitespace and trim
            text = Regex.Replace(text, @"\s+", " ").Trim();

            return text;
        }

        // Explicit filters on the request always win over anything the LLM inferred.
        private static AgentSearchFilters MergeFilters(AgentSearchFilters explicitFilters, AgentSearchFilters inferred)
        {
            if (inferred == null)
                return explicitFilters;

            return new AgentSearchFilters
            {
                InStock = explicitFilters.InStock ?? inferred.InStock,
                MaxPrice = explicitFilters.MaxPrice ?? inferred.MaxPrice,
                MinPrice = explicitFilters.MinPrice ?? inferred.MinPrice,
                ShipsTo = explicitFilters.ShipsTo ?? inferred.ShipsTo,
                Category = explicitFilters.Category ?? inferred.Category
            };
        }
    }
}
