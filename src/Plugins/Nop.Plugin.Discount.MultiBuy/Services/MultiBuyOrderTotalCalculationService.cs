using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nop.Core;
using Nop.Core.Caching;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Discounts;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Shipping;
using Nop.Core.Domain.Tax;
using Nop.Services.Attributes;
using Nop.Services.Catalog;
using Nop.Services.Common;
using Nop.Services.Customers;
using Nop.Services.Discounts;
using Nop.Services.Orders;
using Nop.Services.Payments;
using Nop.Services.Shipping;
using Nop.Services.Tax;
using Nop.Services.Configuration;
using Nop.Services.Localization;

namespace Nop.Plugin.DiscountRules.MultiBuy.Services
{
    /// <summary>
    /// Extends the core order total calculation to support dynamic multi-buy discounts
    /// for discounts that use the MultiBuy requirement rule.
    /// </summary>
    public class MultiBuyOrderTotalCalculationService : OrderTotalCalculationService
    {
        private readonly ISettingService _settingService;
        private readonly IStaticCacheManager _staticCacheManager;
        private readonly MultiBuyDiscountService _multiBuyDiscountService;

        public MultiBuyOrderTotalCalculationService(
            CatalogSettings catalogSettings,
            IAddressService addressService,
            IAttributeParser<CheckoutAttribute, CheckoutAttributeValue> checkoutAttributeParser,
            ICustomerService customerService,
            IDiscountService discountService,
            IGenericAttributeService genericAttributeService,
            IGiftCardService giftCardService,
            ILocalizationService localizationService,
            IOrderService orderService,
            IPaymentService paymentService,
            IPriceCalculationService priceCalculationService,
            IProductService productService,
            IRewardPointService rewardPointService,
            IShippingMethodsService shippingMethodsService,
            IShippingPluginManager shippingPluginManager,
            IShippingService shippingService,
            IShoppingCartService shoppingCartService,
            IStoreContext storeContext,
            ITaxService taxService,
            IWorkContext workContext,
            RewardPointsSettings rewardPointsSettings,
            ShippingSettings shippingSettings,
            ShoppingCartSettings shoppingCartSettings,
            TaxSettings taxSettings,
            ISettingService settingService,
            IStaticCacheManager staticCacheManager,
            MultiBuyDiscountService multiBuyDiscountService)
            : base(
                catalogSettings,
                addressService,
                checkoutAttributeParser,
                customerService,
                discountService,
                genericAttributeService,
                giftCardService,
                localizationService,
                orderService,
                paymentService,
                priceCalculationService,
                productService,
                rewardPointService,
                shippingMethodsService,
                shippingPluginManager,
                shippingService,
                shoppingCartService,
                storeContext,
                taxService,
                workContext,
                rewardPointsSettings,
                shippingSettings,
                shoppingCartSettings,
                taxSettings)
        {
            _settingService = settingService;
            _staticCacheManager = staticCacheManager;
            _multiBuyDiscountService = multiBuyDiscountService;
        }

        /// <summary>
        /// Computes the order subtotal discount, preferring a dynamic MultiBuy discount
        /// when a discount configured with the MultiBuy requirement exists and is valid.
        /// </summary>
        protected virtual async Task<(decimal discountAmount, List<Nop.Core.Domain.Discounts.Discount> appliedDiscounts)>
            GetOrderSubtotalDiscountWithMultiBuyAsync(Customer customer, decimal orderSubTotalExclTax, IList<ShoppingCartItem> cart)
        {
            Console.WriteLine($"[MultiBuy DEBUG] Entering GetOrderSubtotalDiscountWithMultiBuyAsync. Cart items: {cart?.Count ?? 0}");
            var discountAmount = decimal.Zero;
            var appliedDiscounts = new List<Nop.Core.Domain.Discounts.Discount>();

            if (_catalogSettings.IgnoreDiscounts)
                return (discountAmount, appliedDiscounts);

            var allDiscounts = (await _discountService.GetAllDiscountsAsync())
                .Where(d => d.DiscountType == DiscountType.AssignedToOrderSubTotal || d.DiscountType == DiscountType.AssignedToOrderTotal)
                .ToList();
            var couponCodesToValidate = await _customerService.ParseAppliedDiscountCouponCodesAsync(customer);
            
            var allowedDiscounts = new List<Nop.Core.Domain.Discounts.Discount>();
            if (allDiscounts?.Any() == true)
            {
                foreach (var discount in allDiscounts)
                {
                    var validationResult = await _discountService.ValidateDiscountAsync(discount, customer, couponCodesToValidate);
                    if (!_discountService.ContainsDiscount(allowedDiscounts, discount) && validationResult.IsValid)
                    {
                        allowedDiscounts.Add(discount);
                    }
                }
            }

            if (!allowedDiscounts.Any())
                return (discountAmount, appliedDiscounts);

            // Collect all applicable MultiBuy discounts
            var multiBuyDiscounts = new List<(Nop.Core.Domain.Discounts.Discount discount, DiscountRequirement requirement)>();
            foreach (var discount in allowedDiscounts)
            {
                var reqCacheKey = _staticCacheManager.PrepareKeyForDefaultCache(NopDiscountDefaults.DiscountRequirementsByDiscountCacheKey, discount.Id);
                var requirements = await _staticCacheManager.GetAsync(reqCacheKey, async () =>
                    await _discountService.GetAllDiscountRequirementsAsync(discount.Id));
                var mbReq = requirements.FirstOrDefault(r =>
                    r.DiscountRequirementRuleSystemName == DiscountRequirementDefaults.SYSTEM_NAME);

                if (mbReq != null)
                {
                    multiBuyDiscounts.Add((discount, mbReq));
                }
            }

            if (multiBuyDiscounts.Any())
            {
                var store = await _storeContext.GetCurrentStoreAsync();
                var cartForStore = cart ?? await _shoppingCartService.GetShoppingCartAsync(customer,
                    ShoppingCartType.ShoppingCart, storeId: store.Id);

                var totalMbDiscountAmount = decimal.Zero;
                var appliedMbDiscounts = new List<Nop.Core.Domain.Discounts.Discount>();

                foreach (var (discount, requirement) in multiBuyDiscounts)
                {
                    var settingsCacheKey = _staticCacheManager.PrepareKeyForDefaultCache(DiscountRequirementDefaults.MultiBuySettingsByRequirementCacheKey, requirement.Id);
                    var mbSettings = await _staticCacheManager.GetAsync(settingsCacheKey, async () =>
                    {
                        var settingsKey = string.Format(DiscountRequirementDefaults.SETTINGS_KEY, requirement.Id);
                        var mbSettingsJson = await _settingService.GetSettingByKeyAsync<string>(settingsKey);

                        if (!string.IsNullOrEmpty(mbSettingsJson))
                        {
                            try
                            {
                                return Newtonsoft.Json.JsonConvert.DeserializeObject<MultiBuyRequirementSettings>(mbSettingsJson);
                            }
                            catch (Exception)
                            {
                                // ignore
                            }
                        }

                        return null;
                    });

                    if (mbSettings != null)
                    {
                        var mbDiscountAmount = await _multiBuyDiscountService.CalculateDiscountAsync(cartForStore, mbSettings);
                        if (mbDiscountAmount > decimal.Zero)
                        {
                            totalMbDiscountAmount += mbDiscountAmount;
                            appliedMbDiscounts.Add(discount);
                        }
                    }
                }

                if (totalMbDiscountAmount > decimal.Zero)
                {
                    // Also check for non-MultiBuy subtotal discounts (e.g. cumulative coupon codes)
                    var otherSubtotalDiscounts = allowedDiscounts
                        .Where(d => d.DiscountType == DiscountType.AssignedToOrderSubTotal &&
                                    !appliedMbDiscounts.Any(mb => mb.Id == d.Id))
                        .ToList();

                    if (otherSubtotalDiscounts.Any())
                    {
                        var remainingSubTotal = Math.Max(decimal.Zero, orderSubTotalExclTax - totalMbDiscountAmount);
                        var otherAppliedDiscounts = _discountService.GetPreferredDiscount(otherSubtotalDiscounts, remainingSubTotal, out var otherDiscountAmount);

                        if (otherDiscountAmount > decimal.Zero)
                        {
                            totalMbDiscountAmount += otherDiscountAmount;
                            foreach (var disc in otherAppliedDiscounts)
                            {
                                if (!_discountService.ContainsDiscount(appliedMbDiscounts, disc))
                                    appliedMbDiscounts.Add(disc);
                            }
                        }
                    }

                    return (totalMbDiscountAmount, appliedMbDiscounts);
                }
            }

            // Fallback to core preferred-discount behavior (only apply discounts assigned to subtotal)
            var subtotalAllowedDiscounts = allowedDiscounts
                .Where(d => d.DiscountType == DiscountType.AssignedToOrderSubTotal)
                .ToList();

            appliedDiscounts = _discountService.GetPreferredDiscount(subtotalAllowedDiscounts, orderSubTotalExclTax,
                out discountAmount);

            if (discountAmount < decimal.Zero)
                discountAmount = decimal.Zero;

            return (discountAmount, appliedDiscounts);
        }

        /// <summary>
        /// Gets shopping cart subtotal, extended to support dynamic MultiBuy discount amounts.
        /// </summary>
        public override async Task<(decimal discountAmount, List<Nop.Core.Domain.Discounts.Discount> appliedDiscounts, decimal subTotalWithoutDiscount, decimal subTotalWithDiscount, SortedDictionary<decimal, decimal> taxRates)>
            GetShoppingCartSubTotalAsync(IList<ShoppingCartItem> cart, bool includingTax)
        {
            var (discountAmountInclTax, discountAmountExclTax, appliedDiscounts, subTotalWithoutDiscountInclTax, subTotalWithoutDiscountExclTax, subTotalWithDiscountInclTax, subTotalWithDiscountExclTax, taxRates) =
                await GetShoppingCartSubTotalsAsync(cart);

            return includingTax
                ? (discountAmountInclTax, appliedDiscounts, subTotalWithoutDiscountInclTax, subTotalWithDiscountInclTax, taxRates)
                : (discountAmountExclTax, appliedDiscounts, subTotalWithoutDiscountExclTax, subTotalWithDiscountExclTax, taxRates);
        }

        /// <summary>
        /// Gets shopping cart subtotal, extended to support dynamic MultiBuy discount amounts.
        /// Method body is based on the core implementation with the discount-calculation
        /// section replaced to call <see cref="GetOrderSubtotalDiscountWithMultiBuyAsync"/>.
        /// </summary>
        public override async Task<(decimal discountAmountInclTax, decimal discountAmountExclTax,
            List<Nop.Core.Domain.Discounts.Discount> appliedDiscounts, decimal subTotalWithoutDiscountInclTax,
            decimal subTotalWithoutDiscountExclTax, decimal subTotalWithDiscountInclTax,
            decimal subTotalWithDiscountExclTax, SortedDictionary<decimal, decimal> taxRates)>
            GetShoppingCartSubTotalsAsync(IList<ShoppingCartItem> cart)
        {
            var discountAmountExclTax = decimal.Zero;
            var discountAmountInclTax = decimal.Zero;
            var appliedDiscounts = new List<Nop.Core.Domain.Discounts.Discount>();
            var subTotalWithoutDiscountExclTax = decimal.Zero;
            var subTotalWithoutDiscountInclTax = decimal.Zero;

            var subTotalWithDiscountExclTax = decimal.Zero;
            var subTotalWithDiscountInclTax = decimal.Zero;

            var taxRates = new SortedDictionary<decimal, decimal>();

            if (!cart.Any())
                return (discountAmountInclTax, discountAmountExclTax, appliedDiscounts,
                    subTotalWithoutDiscountInclTax, subTotalWithoutDiscountExclTax,
                    subTotalWithDiscountInclTax, subTotalWithDiscountExclTax, taxRates);

            //get the customer 
            var customer = await _customerService.GetShoppingCartCustomerAsync(cart);

            //sub totals
            foreach (var shoppingCartItem in cart)
            {
                var sciSubTotal = (await _shoppingCartService.GetSubTotalAsync(shoppingCartItem, true)).subTotal;
                var product = await _productService.GetProductByIdAsync(shoppingCartItem.ProductId);

                var (sciExclTax, taxRate) = await _taxService.GetProductPriceAsync(product, sciSubTotal, false, customer);
                var (sciInclTax, _) = await _taxService.GetProductPriceAsync(product, sciSubTotal, true, customer);

                subTotalWithoutDiscountExclTax += sciExclTax;
                subTotalWithoutDiscountInclTax += sciInclTax;

                //tax rates
                var sciTax = sciInclTax - sciExclTax;
                if (taxRate <= decimal.Zero || sciTax <= decimal.Zero)
                    continue;

                if (!taxRates.ContainsKey(taxRate))
                    taxRates.Add(taxRate, sciTax);
                else
                    taxRates[taxRate] += sciTax;
            }

            //checkout attributes
            if (customer != null)
            {
                var store = await _storeContext.GetCurrentStoreAsync();
                var checkoutAttributesXml = await _genericAttributeService.GetAttributeAsync<string>(customer,
                    NopCustomerDefaults.CheckoutAttributes, store.Id);
                var attributeValues = _checkoutAttributeParser.ParseAttributeValues(checkoutAttributesXml);
                if (attributeValues != null)
                {
                    await foreach (var (attribute, values) in attributeValues)
                    {
                        await foreach (var attributeValue in values)
                        {
                            var (caExclTax, taxRate) =
                                await _taxService.GetCheckoutAttributePriceAsync(attribute, attributeValue, false,
                                    customer);
                            var (caInclTax, _) =
                                await _taxService.GetCheckoutAttributePriceAsync(attribute, attributeValue, true,
                                    customer);

                            subTotalWithoutDiscountExclTax += caExclTax;
                            subTotalWithoutDiscountInclTax += caInclTax;

                            //tax rates
                            var caTax = caInclTax - caExclTax;
                            if (taxRate <= decimal.Zero || caTax <= decimal.Zero)
                                continue;

                            if (!taxRates.ContainsKey(taxRate))
                                taxRates.Add(taxRate, caTax);
                            else
                                taxRates[taxRate] += caTax;
                        }
                    }
                }
            }

            if (subTotalWithoutDiscountExclTax < decimal.Zero)
                subTotalWithoutDiscountExclTax = decimal.Zero;

            if (subTotalWithoutDiscountInclTax < decimal.Zero)
                subTotalWithoutDiscountInclTax = decimal.Zero;

            if (_shoppingCartSettings.RoundPricesDuringCalculation)
            {
                subTotalWithoutDiscountInclTax =
                    await _priceCalculationService.RoundPriceAsync(subTotalWithoutDiscountInclTax);
                subTotalWithoutDiscountExclTax =
                    await _priceCalculationService.RoundPriceAsync(subTotalWithoutDiscountExclTax);
            }

            // calculate discount amount ('Assigned to order subtotal' discounts),
            // preferring a dynamic MultiBuy discount if available
            (discountAmountExclTax, appliedDiscounts) =
                await GetOrderSubtotalDiscountWithMultiBuyAsync(customer, subTotalWithoutDiscountExclTax, cart);

            if (subTotalWithoutDiscountExclTax < discountAmountExclTax)
                discountAmountExclTax = subTotalWithoutDiscountExclTax;
            discountAmountInclTax = discountAmountExclTax;

            //subtotal with discount (excl tax)
            subTotalWithDiscountExclTax = subTotalWithoutDiscountExclTax - discountAmountExclTax;
            subTotalWithDiscountInclTax = subTotalWithDiscountExclTax;

            //add tax for shopping items & checkout attributes
            var tempTaxRates = new Dictionary<decimal, decimal>(taxRates);
            foreach (var kvp in tempTaxRates)
            {
                var taxRate = kvp.Key;
                var taxValue = kvp.Value;

                if (taxValue == decimal.Zero)
                    continue;

                //discount the tax amount that applies to subtotal items
                if (subTotalWithoutDiscountExclTax > decimal.Zero)
                {
                    var discountTax = taxRates[taxRate] * (discountAmountExclTax / subTotalWithoutDiscountExclTax);
                    discountAmountInclTax += discountTax;
                    taxValue = taxRates[taxRate] - discountTax;
                    if (_shoppingCartSettings.RoundPricesDuringCalculation)
                        taxValue = await _priceCalculationService.RoundPriceAsync(taxValue);
                    taxRates[taxRate] = taxValue;
                }

                //subtotal with discount (incl tax)
                subTotalWithDiscountInclTax += taxValue;
            }

            if (subTotalWithDiscountInclTax < decimal.Zero)
                subTotalWithDiscountInclTax = decimal.Zero;

            if (subTotalWithDiscountExclTax < decimal.Zero)
                subTotalWithDiscountExclTax = decimal.Zero;

            if (_shoppingCartSettings.RoundPricesDuringCalculation)
            {
                subTotalWithDiscountInclTax =
                    await _priceCalculationService.RoundPriceAsync(subTotalWithDiscountInclTax);
                subTotalWithDiscountExclTax =
                    await _priceCalculationService.RoundPriceAsync(subTotalWithDiscountExclTax);
                discountAmountInclTax = await _priceCalculationService.RoundPriceAsync(discountAmountInclTax);
                discountAmountExclTax = await _priceCalculationService.RoundPriceAsync(discountAmountExclTax);
            }

            return (discountAmountInclTax, discountAmountExclTax, appliedDiscounts,
                subTotalWithoutDiscountInclTax, subTotalWithoutDiscountExclTax,
                subTotalWithDiscountInclTax, subTotalWithDiscountExclTax, taxRates);
        }
    }
}


