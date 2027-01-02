using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Nop.Core.Caching;
using Nop.Core.Domain.Discounts;
using Nop.Plugin.DiscountRules.MultiBuy.Models;
using Nop.Plugin.DiscountRules.MultiBuy.Services;
using Nop.Services.Catalog;
using Nop.Services.Configuration;
using Nop.Services.Discounts;
using Nop.Services.Plugins;
using Nop.Services.Security;
using Nop.Web.Areas.Admin.Factories;
using Nop.Web.Areas.Admin.Models.Catalog;
using Nop.Web.Framework;
using Nop.Web.Framework.Controllers;
using Nop.Web.Framework.Mvc.Filters;

namespace Nop.Plugin.DiscountRules.MultiBuy.Controllers;

[AuthorizeAdmin]
[Area(AreaNames.ADMIN)]
[AutoValidateAntiforgeryToken]
public class DiscountRulesMultiBuyController : BasePluginController
{
    #region Fields

    private const char IDS_SEPARATOR = ',';
    private const char QUANTITY_SEPARATOR = ':';
    private readonly IDiscountService _discountService;
    private readonly IProductModelFactory _productModelFactory;
    private readonly IProductService _productService;
    private readonly ISettingService _settingService;
    private readonly IStaticCacheManager _staticCacheManager;
    private readonly MultiBuyBundleSyncService _multiBuyBundleSyncService;

    #endregion

    #region Ctor

    public DiscountRulesMultiBuyController(IDiscountService discountService,
        IProductModelFactory productModelFactory,
        IProductService productService,
        ISettingService settingService,
        IStaticCacheManager staticCacheManager,
        MultiBuyBundleSyncService multiBuyBundleSyncService)
    {
        _discountService = discountService;
        _productModelFactory = productModelFactory;
        _productService = productService;
        _settingService = settingService;
        _staticCacheManager = staticCacheManager;
        _multiBuyBundleSyncService = multiBuyBundleSyncService;
    }

    #endregion

    #region Utilities

    private IEnumerable<string> GetErrorsFromModelState()
    {
        return ModelState.Values.SelectMany(v => v.Errors.Select(e => e.ErrorMessage));
    }

    #endregion

    #region Methods

    [CheckPermission(StandardPermission.Promotions.DISCOUNTS_VIEW)]
    public async Task<IActionResult> Configure(int discountId, int? discountRequirementId)
    {
        // when called from the plugin list, there is no specific discount context,
        // so just redirect admins to the discounts page instead of throwing
        if (discountId <= 0)
            return RedirectToAction("List", "Discount");

        //load the discount
        var discount = await _discountService.GetDiscountByIdAsync(discountId) ?? throw new ArgumentException("Discount could not be loaded");

        //check whether the discount requirement exists
        if (discountRequirementId.HasValue && await _discountService.GetDiscountRequirementByIdAsync(discountRequirementId.Value) is null)
            return Content("Failed to load requirement.");

        //load per-requirement settings (if any)
        var settingsKey = string.Format(DiscountRequirementDefaults.SETTINGS_KEY, discountRequirementId ?? 0);
        var requirementSettingsJson = await _settingService.GetSettingByKeyAsync<string>(settingsKey);
        MultiBuyRequirementSettings requirementSettings = null;
        if (!string.IsNullOrEmpty(requirementSettingsJson))
        {
            try
            {
                requirementSettings = Newtonsoft.Json.JsonConvert.DeserializeObject<MultiBuyRequirementSettings>(requirementSettingsJson);
            }
            catch
            {
                //settings were likely saved in an old format (e.g. "Nop.Plugin...") or are corrupted
                //ignore exception, we'll use default settings
            }
        }
        
        requirementSettings ??= new MultiBuyRequirementSettings();

        var model = new ConfigureModel
        {
            RequirementId = discountRequirementId ?? 0,
            DiscountId = discount.Id,
            ProductIds = string.Join(",", requirementSettings.EligibleProductIds),
            BundleSize = requirementSettings.BundleSize,
            BundlePrice = requirementSettings.BundlePrice,
            ApplyAcrossMixedProducts = requirementSettings.ApplyAcrossMixedProducts,
            BundleTypeId = (int)requirementSettings.BundleType,
            AvailableBundleTypes = new List<SelectListItem>
            {
                new() { Value = "0", Text = "Any (Mix & Match)", Selected = requirementSettings.BundleType == MultiBuyBundleType.Any },
                new() { Value = "1", Text = "All (Complete Bundle / Set)", Selected = requirementSettings.BundleType == MultiBuyBundleType.All }
            },
            BundledProductId = requirementSettings.BundledProductId,
            AttributePromptTemplate = string.IsNullOrEmpty(requirementSettings.AttributePromptTemplate) ? "Choose Item {0}" : requirementSettings.AttributePromptTemplate,
            TargetCategoryId = requirementSettings.TargetCategoryId
        };

        if (requirementSettings.BundledProductId > 0)
        {
            var bundledProduct = await _productService.GetProductByIdAsync(requirementSettings.BundledProductId);
            if (bundledProduct != null)
            {
                model.BundledProductName = bundledProduct.Name;
                model.BundledProductPublished = bundledProduct.Published;
            }
        }

        model.AvailableCategories = await _multiBuyBundleSyncService.GetAvailableCategoriesAsync(requirementSettings.TargetCategoryId);

        //set the HTML field prefix
        ViewData.TemplateInfo.HtmlFieldPrefix = string.Format(DiscountRequirementDefaults.HTML_FIELD_PREFIX, discountRequirementId ?? 0);

        return View("~/Plugins/DiscountRules.MultiBuy/Views/Configure.cshtml", model);
    }

    [HttpPost]
    [CheckPermission(StandardPermission.Promotions.DISCOUNTS_CREATE_EDIT_DELETE)]
    public async Task<IActionResult> Configure(ConfigureModel model)
    {
        //nopCommerce uses prefixes for discount requirements. 
        //We need to ensure the model is bound correctly even if prefixes are used in the POST.
        var prefix = string.Format(DiscountRequirementDefaults.HTML_FIELD_PREFIX, model.RequirementId);
        if (string.IsNullOrEmpty(model.ProductIds) && Request.Form.ContainsKey($"{prefix}.ProductIds"))
            model.ProductIds = Request.Form[$"{prefix}.ProductIds"];
        
        if (model.BundleSize == 0 && Request.Form.ContainsKey($"{prefix}.BundleSize"))
            model.BundleSize = int.Parse(Request.Form[$"{prefix}.BundleSize"]);
            
        if (model.BundlePrice == 0 && Request.Form.ContainsKey($"{prefix}.BundlePrice"))
            model.BundlePrice = decimal.Parse(Request.Form[$"{prefix}.BundlePrice"], System.Globalization.CultureInfo.InvariantCulture);

        if (Request.Form.ContainsKey($"{prefix}.BundleTypeId") && int.TryParse(Request.Form[$"{prefix}.BundleTypeId"], out var bundleTypeId))
            model.BundleTypeId = bundleTypeId;

        if (Request.Form.ContainsKey($"{prefix}.BundledProductId") && int.TryParse(Request.Form[$"{prefix}.BundledProductId"], out var bundledProductId))
            model.BundledProductId = bundledProductId;

        if (Request.Form.ContainsKey($"{prefix}.TargetCategoryId") && int.TryParse(Request.Form[$"{prefix}.TargetCategoryId"], out var targetCategoryId))
            model.TargetCategoryId = targetCategoryId;

        if (Request.Form.ContainsKey($"{prefix}.AttributePromptTemplate") && !string.IsNullOrWhiteSpace(Request.Form[$"{prefix}.AttributePromptTemplate"]))
            model.AttributePromptTemplate = Request.Form[$"{prefix}.AttributePromptTemplate"];

        //parse eligible product IDs from the string
        var eligibleProductIds = new List<int>();
        if (!string.IsNullOrWhiteSpace(model.ProductIds))
        {
            var split = model.ProductIds
                .Split(IDS_SEPARATOR, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim());

            foreach (var part in split)
            {
                if (int.TryParse(part, out var id))
                    eligibleProductIds.Add(id);
            }
        }

        var isAllBundle = (MultiBuyBundleType)model.BundleTypeId == MultiBuyBundleType.All;
        if (isAllBundle && model.BundleSize <= 0 && eligibleProductIds.Any())
        {
            model.BundleSize = eligibleProductIds.Count;
        }

        if (!ModelState.IsValid)
        {
            // If the standard binder failed due to prefixes, check if we have the data manually
            if (model.BundleSize < 1 || model.BundlePrice <= 0)
                return BadRequest(new { Errors = GetErrorsFromModelState() });
        }

        if (model.BundleSize < 1)
            ModelState.AddModelError(nameof(model.BundleSize), "Bundle size must be at least 1.");

        if (model.BundlePrice <= 0)
            ModelState.AddModelError(nameof(model.BundlePrice), "Bundle price must be greater than zero.");

        if (!ModelState.IsValid)
            return BadRequest(new { Errors = GetErrorsFromModelState() });

        //load the discount
        var discount = await _discountService.GetDiscountByIdAsync(model.DiscountId);
        if (discount == null)
            return BadRequest(new { Errors = new[] { "Discount could not be loaded" } });

        //get the discount requirement
        var discountRequirement = model.RequirementId > 0 
            ? await _discountService.GetDiscountRequirementByIdAsync(model.RequirementId)
            : null;

        //the discount requirement does not exist, so create a new one
        if (discountRequirement == null)
        {
            discountRequirement = new DiscountRequirement
            {
                DiscountId = discount.Id,
                DiscountRequirementRuleSystemName = DiscountRequirementDefaults.SYSTEM_NAME
            };

            await _discountService.InsertDiscountRequirementAsync(discountRequirement);
        }

        var settings = new MultiBuyRequirementSettings
        {
            BundleSize = model.BundleSize,
            BundlePrice = model.BundlePrice,
            ApplyAcrossMixedProducts = model.ApplyAcrossMixedProducts,
            BundleType = (MultiBuyBundleType)model.BundleTypeId,
            EligibleProductIds = eligibleProductIds,
            BundledProductId = model.BundledProductId,
            TargetCategoryId = model.TargetCategoryId,
            AttributePromptTemplate = string.IsNullOrWhiteSpace(model.AttributePromptTemplate) ? "Choose Item {0}" : model.AttributePromptTemplate
        };

        var settingsKey = string.Format(DiscountRequirementDefaults.SETTINGS_KEY, discountRequirement.Id);
        await _settingService.SetSettingAsync(settingsKey, Newtonsoft.Json.JsonConvert.SerializeObject(settings));
        await _staticCacheManager.RemoveAsync(DiscountRequirementDefaults.MultiBuySettingsByRequirementCacheKey, discountRequirement.Id);

        // Full sync to linked bundle product if configured
        if (settings.BundledProductId > 0)
        {
            await _multiBuyBundleSyncService.SyncBundleProductAsync(
                settings.BundledProductId,
                settings,
                settings.AttributePromptTemplate,
                settings.TargetCategoryId);
        }

        return Ok(new { NewRequirementId = discountRequirement.Id, BundledProductId = settings.BundledProductId });
    }

    [HttpPost]
    [CheckPermission(StandardPermission.Promotions.DISCOUNTS_CREATE_EDIT_DELETE)]
    public async Task<IActionResult> CreateBundleProduct(int discountId, int requirementId, int targetCategoryId, string promptTemplate)
    {
        if (discountId <= 0 || requirementId <= 0)
            return BadRequest(new { Errors = new[] { "Invalid discount or requirement ID" } });

        var settingsKey = string.Format(DiscountRequirementDefaults.SETTINGS_KEY, requirementId);
        var requirementSettingsJson = await _settingService.GetSettingByKeyAsync<string>(settingsKey);
        var settings = !string.IsNullOrEmpty(requirementSettingsJson)
            ? Newtonsoft.Json.JsonConvert.DeserializeObject<MultiBuyRequirementSettings>(requirementSettingsJson)
            : new MultiBuyRequirementSettings();

        if (settings == null)
            return BadRequest(new { Errors = new[] { "Requirement settings not found" } });

        var product = await _multiBuyBundleSyncService.CreateBundleProductAsync(
            discountId,
            requirementId,
            settings,
            promptTemplate,
            targetCategoryId);

        await _staticCacheManager.RemoveAsync(DiscountRequirementDefaults.MultiBuySettingsByRequirementCacheKey, requirementId);

        return Ok(new
        {
            Success = true,
            ProductId = product.Id,
            ProductName = product.Name,
            Published = product.Published
        });
    }

    [HttpPost]
    [CheckPermission(StandardPermission.Promotions.DISCOUNTS_CREATE_EDIT_DELETE)]
    public async Task<IActionResult> UnlinkBundleProduct(int requirementId)
    {
        if (requirementId <= 0)
            return BadRequest(new { Errors = new[] { "Invalid requirement ID" } });

        var settingsKey = string.Format(DiscountRequirementDefaults.SETTINGS_KEY, requirementId);
        var requirementSettingsJson = await _settingService.GetSettingByKeyAsync<string>(settingsKey);
        if (string.IsNullOrEmpty(requirementSettingsJson))
            return Ok(new { Success = true });

        var settings = Newtonsoft.Json.JsonConvert.DeserializeObject<MultiBuyRequirementSettings>(requirementSettingsJson);
        if (settings != null)
        {
            await _multiBuyBundleSyncService.UnlinkBundleProductAsync(requirementId, settings);
            await _staticCacheManager.RemoveAsync(DiscountRequirementDefaults.MultiBuySettingsByRequirementCacheKey, requirementId);
        }

        return Ok(new { Success = true });
    }

    [HttpPost]
    [CheckPermission(StandardPermission.Promotions.DISCOUNTS_CREATE_EDIT_DELETE)]
    public async Task<IActionResult> SyncBundleProduct(int requirementId)
    {
        if (requirementId <= 0)
            return BadRequest(new { Errors = new[] { "Invalid requirement ID" } });

        var settingsKey = string.Format(DiscountRequirementDefaults.SETTINGS_KEY, requirementId);
        var requirementSettingsJson = await _settingService.GetSettingByKeyAsync<string>(settingsKey);
        if (string.IsNullOrEmpty(requirementSettingsJson))
            return BadRequest(new { Errors = new[] { "Settings not found" } });

        var settings = Newtonsoft.Json.JsonConvert.DeserializeObject<MultiBuyRequirementSettings>(requirementSettingsJson);
        if (settings == null || settings.BundledProductId <= 0)
            return BadRequest(new { Errors = new[] { "No bundle product is linked to this requirement" } });

        await _multiBuyBundleSyncService.SyncBundleProductAsync(
            settings.BundledProductId,
            settings,
            settings.AttributePromptTemplate,
            settings.TargetCategoryId);

        return Ok(new { Success = true });
    }

    [CheckPermission(StandardPermission.Catalog.PRODUCTS_VIEW)]
    public async Task<IActionResult> ProductAddPopup()
    {
        //prepare model
        var model = await _productModelFactory.PrepareProductSearchModelAsync(new ProductSearchModel());

        return View("~/Plugins/DiscountRules.MultiBuy/Views/ProductAddPopup.cshtml", model);
    }

    [HttpPost]
    [CheckPermission(StandardPermission.Catalog.PRODUCTS_VIEW)]
    public async Task<IActionResult> LoadProductFriendlyNames(string productIds)
    {
        if (string.IsNullOrWhiteSpace(productIds))
            return Json(new { Text = string.Empty });

        var parsedIds = new List<int>();
        var rangeArray = productIds.Split(IDS_SEPARATOR, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();

        //we support three ways of specifying products:
        //1. The comma-separated list of product identifiers (e.g. 77, 123, 156).
        //2. The comma-separated list of product identifiers with quantities.
        //      {Product ID}:{Quantity}. For example, 77:1, 123:2, 156:3
        //3. The comma-separated list of product identifiers with quantity range.
        //      {Product ID}:{Min quantity}-{Max quantity}. For example, 77:1-3, 123:2-5, 156:3-8
        foreach (var productQuantityPair in rangeArray)
        {
            var temp = productQuantityPair;

            //we do not display specified quantities and ranges
            //so let's parse only product names (before : sign)
            if (productQuantityPair.Contains(':'))
                temp = productQuantityPair.Split(QUANTITY_SEPARATOR, StringSplitOptions.RemoveEmptyEntries)[0];

            if (int.TryParse(temp, out var productId))
                parsedIds.Add(productId);
        }

        var products = await _productService.GetProductsByIdsAsync(parsedIds.ToArray());
        var productNames = string.Join(", ", products.Select(p => p.Name));

        return Json(new { Text = productNames });
    }

    #endregion
}