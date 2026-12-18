using System.Text.RegularExpressions;
using FluentMigrator;
using Nop.Core.Domain.Blogs;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Localization;
using Nop.Core.Domain.Logging;
using Nop.Core.Domain.Messages;

namespace Nop.Data.Migrations.UpgradeTo510;

[NopUpdateMigration("2026-11-02 15:30:00", "5.10", UpdateMigrationType.Data)]
public class DataMigration : Migration
{
    private const int PAGE_SIZE = 500;
    private readonly INopDataProvider _dataProvider;

    public DataMigration(INopDataProvider dataProvider)
    {
        _dataProvider = dataProvider;
    }

    /// <summary>
    /// Collect the UP migration expressions
    /// </summary>
    public override void Up()
    {
        var trackingLine = $"%if (!String.IsNullOrEmpty(%Shipment.TrackingNumber%))Tracking number: %if (!String.IsNullOrEmpty(%Shipment.TrackingNumberURL%))<a href=\"%Shipment.TrackingNumberURL%\" target=\"_blank\">%Shipment.TrackingNumber%</a>endif%%if (String.IsNullOrEmpty(%Shipment.TrackingNumberURL%))%Shipment.TrackingNumber%endif%{Environment.NewLine}<br />{Environment.NewLine}endif%%if (!String.IsNullOrEmpty(%Shipment.TrackingNumberURL%))Tracking URL: <a href=\"%Shipment.TrackingNumberURL%\" target=\"_blank\">%Shipment.TrackingNumberURL%</a>{Environment.NewLine}<br />{Environment.NewLine}endif%<br />";
        var shippingMethodRegex = new Regex(@"Shipping Method: %Order\.ShippingMethod%\s*<br\s*/?>\s*<br\s*/?>", RegexOptions.IgnoreCase);
        var oldTrackingRegex = new Regex(@"%if \(!String\.IsNullOrEmpty\(%Shipment\.TrackingNumber%\)\).*?endif%(?:endif%)?<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Singleline);

        var shipmentSentTemplates = _dataProvider.GetTable<MessageTemplate>()
            .Where(st => st.Name == MessageTemplateSystemNames.SHIPMENT_SENT_CUSTOMER_NOTIFICATION)
            .ToList();

        foreach (var shipmentSentTemplate in shipmentSentTemplates)
        {
            if (string.IsNullOrEmpty(shipmentSentTemplate.Body))
                continue;

            if (!shipmentSentTemplate.Body.Contains("%Shipment.TrackingNumber%"))
            {
                if (shippingMethodRegex.IsMatch(shipmentSentTemplate.Body))
                {
                    shipmentSentTemplate.Body = shippingMethodRegex.Replace(
                        shipmentSentTemplate.Body,
                        $"Shipping Method: %Order.ShippingMethod%{Environment.NewLine}<br />{Environment.NewLine}{trackingLine}");
                    _dataProvider.UpdateEntity(shipmentSentTemplate);
                }
            }
            else if (!shipmentSentTemplate.Body.Contains("endif%%if (!String.IsNullOrEmpty(%Shipment.TrackingNumberURL%))Tracking URL:"))
            {
                if (oldTrackingRegex.IsMatch(shipmentSentTemplate.Body))
                {
                    shipmentSentTemplate.Body = oldTrackingRegex.Replace(shipmentSentTemplate.Body, trackingLine);
                    _dataProvider.UpdateEntity(shipmentSentTemplate);
                }
            }
        }
        var languages = _dataProvider.GetTable<Language>().ToList();
        var lsrTable = _dataProvider.GetTable<LocaleStringResource>();
        foreach (var lang in languages)
        {
            if (!lsrTable.Any(r => r.LanguageId == lang.Id && r.ResourceName == "Admin.Catalog.Products.Fields.FixedPriceBundle"))
            {
                _dataProvider.InsertEntity(new LocaleStringResource
                {
                    LanguageId = lang.Id,
                    ResourceName = "Admin.Catalog.Products.Fields.FixedPriceBundle",
                    ResourceValue = "Fixed price bundle"
                });
            }
            if (!lsrTable.Any(r => r.LanguageId == lang.Id && r.ResourceName == "Admin.Catalog.Products.Fields.FixedPriceBundle.Hint"))
            {
                _dataProvider.InsertEntity(new LocaleStringResource
                {
                    LanguageId = lang.Id,
                    ResourceName = "Admin.Catalog.Products.Fields.FixedPriceBundle.Hint",
                    ResourceValue = "Check if this product is a fixed price bundle. When enabled, associated product prices will not be added to this bundle; the product uses its own base price plus any manual attribute price adjustments, while still tracking stock on associated products."
                });
            }
            if (!lsrTable.Any(r => r.LanguageId == lang.Id && r.ResourceName == "Admin.Catalog.Products.Fields.DynamicDualPreview"))
            {
                _dataProvider.InsertEntity(new LocaleStringResource
                {
                    LanguageId = lang.Id,
                    ResourceName = "Admin.Catalog.Products.Fields.DynamicDualPreview",
                    ResourceValue = "Dynamic dual preview"
                });
            }
            if (!lsrTable.Any(r => r.LanguageId == lang.Id && r.ResourceName == "Admin.Catalog.Products.Fields.DynamicDualPreview.Hint"))
            {
                _dataProvider.InsertEntity(new LocaleStringResource
                {
                    LanguageId = lang.Id,
                    ResourceName = "Admin.Catalog.Products.Fields.DynamicDualPreview.Hint",
                    ResourceValue = "Check to dynamically display a side-by-side preview of the selected bundle attributes (e.g. soap and candle together) in the main product image gallery. If unchecked, the product defaults to standard nopCommerce attribute combinations."
                });
            }
        }

        //#8224
        while (true)
        {
            var comments = _dataProvider.GetTable<BlogComment>()
                .Join(_dataProvider.GetTable<Customer>(), bc => bc.CustomerId, c => c.Id, (bc, c) => new { bc, c })
                .Where(t => string.IsNullOrEmpty(t.c.Email))
                .Select(t => t.bc).Take(PAGE_SIZE).ToList();

            if (!comments.Any())
                break;

            foreach (var comment in comments)
                comment.CustomerId = null;

            _dataProvider.UpdateEntities(comments);
        }

        while (true)
        {
            var productReviews = _dataProvider.GetTable<ProductReview>()
                .Join(_dataProvider.GetTable<Customer>(), pr => pr.CustomerId, c => c.Id, (pr, c) => new { pr, c })
                .Where(t => string.IsNullOrEmpty(t.c.Email))
                .Select(t => t.pr).Take(PAGE_SIZE).ToList();

            if (!productReviews.Any())
                break;

            foreach (var pr in productReviews)
                pr.CustomerId = null;

            _dataProvider.UpdateEntities(productReviews);
        }

        while (true)
        {
            var searchTerms = _dataProvider.GetTable<SearchTerm>()
                .Join(_dataProvider.GetTable<Customer>(), term => term.CustomerId, c => c.Id,
                    (term, c) => new { term, c })
                .Where(t => string.IsNullOrEmpty(t.c.Email))
                .Select(t => t.term).Take(PAGE_SIZE).ToList();

            if (!searchTerms.Any())
                break;

            foreach (var term in searchTerms)
                term.CustomerId = null;

            _dataProvider.UpdateEntities(searchTerms);
        }

        //#8273
        if (!_dataProvider.GetTable<MessageTemplate>().Any(st => string.Compare(st.Name,
            MessageTemplateSystemNames.NEW_AFFILIATE_ACCOUNT_APPLY_STORE_OWNER_NOTIFICATION,
            StringComparison.InvariantCultureIgnoreCase) == 0))
        {
            var eaGeneral = _dataProvider.GetTable<EmailAccount>().FirstOrDefault()
                ?? throw new Exception("Default email account cannot be loaded");

            _dataProvider.InsertEntity(new MessageTemplate
            {
                Name = MessageTemplateSystemNames.NEW_AFFILIATE_ACCOUNT_APPLY_STORE_OWNER_NOTIFICATION,
                Subject = "%Store.Name%. New affiliate account submitted.",
                Body =
                    $"<p>{Environment.NewLine}<a href=\"%Store.URL%\">%Store.Name%</a>{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}%Customer.FullName% (%Customer.Email%) has just submitted for an affiliate account. Details are below:{Environment.NewLine}<br />{Environment.NewLine}Affiliate friendly URL name: %Affiliate.FriendlyUrlName%{Environment.NewLine}<br />{Environment.NewLine}Affiliate email: %Affiliate.Email%{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}You can activate it in admin area.{Environment.NewLine}</p>{Environment.NewLine}",
                IsActive = true,
                EmailAccountId = eaGeneral.Id
            });
        }

        if (!_dataProvider.GetTable<MessageTemplate>().Any(st => string.Compare(st.Name,
            MessageTemplateSystemNames.AFFILIATE_ACCOUNT_ACTIVE_CUSTOMER_NOTIFICATION,
            StringComparison.InvariantCultureIgnoreCase) == 0))
        {
            var eaGeneral = _dataProvider.GetTable<EmailAccount>().FirstOrDefault()
                ?? throw new Exception("Default email account cannot be loaded");

            _dataProvider.InsertEntity(new MessageTemplate
            {
                Name = MessageTemplateSystemNames.AFFILIATE_ACCOUNT_ACTIVE_CUSTOMER_NOTIFICATION,
                Subject = "%Store.Name%. Affiliate account activated.",
                Body =
                    $"<p>{Environment.NewLine}<a href=\"%Store.URL%\">%Store.Name%</a>{Environment.NewLine}<br />{Environment.NewLine}<br />{Environment.NewLine}Your affiliate account has just been activated. Details are below:{Environment.NewLine}<br />{Environment.NewLine}Affiliate friendly URL name: %Affiliate.FriendlyUrlName%",
                IsActive = true,
                EmailAccountId = eaGeneral.Id
            });
        }

        var activityLogTypeTable = _dataProvider.GetTable<ActivityLogType>();

        if (!activityLogTypeTable.Any(alt =>
                string.Compare(alt.SystemKeyword, "AddNewAffiliateCommission",
                    StringComparison.InvariantCultureIgnoreCase) == 0))
        {
            _dataProvider.InsertEntity(new ActivityLogType
            {
                SystemKeyword = "AddNewAffiliateCommission",
                Enabled = true,
                Name = "Add a new affiliate commission"
            });
        }

        if (!activityLogTypeTable.Any(alt =>
                string.Compare(alt.SystemKeyword, "DeleteAffiliateCommission",
                    StringComparison.InvariantCultureIgnoreCase) == 0))
        {
            _dataProvider.InsertEntity(new ActivityLogType
            {
                SystemKeyword = "DeleteAffiliateCommission",
                Enabled = true,
                Name = "Delete an affiliate commission"
            });
        }

        if (!activityLogTypeTable.Any(alt =>
                string.Compare(alt.SystemKeyword, "EditAffiliateCommission",
                    StringComparison.InvariantCultureIgnoreCase) == 0))
        {
            _dataProvider.InsertEntity(new ActivityLogType
            {
                SystemKeyword = "EditAffiliateCommission",
                Enabled = true,
                Name = "Edit an affiliate commission"
            });
        }
    }

    /// <summary>Collects the DOWN migration expressions</summary>
    public override void Down()
    {
        //add the downgrade logic if necessary 
    }
}
