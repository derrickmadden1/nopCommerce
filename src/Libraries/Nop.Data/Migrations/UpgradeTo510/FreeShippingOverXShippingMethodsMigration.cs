using FluentMigrator;
using Nop.Core.Domain.Localization;

namespace Nop.Data.Migrations.UpgradeTo510;

[NopUpdateMigration("2026-12-10 13:15:00", "5.10", UpdateMigrationType.Data)]
public class FreeShippingOverXShippingMethodsMigration : Migration
{
    private readonly INopDataProvider _dataProvider;

    public FreeShippingOverXShippingMethodsMigration(INopDataProvider dataProvider)
    {
        _dataProvider = dataProvider;
    }

    public override void Up()
    {
        var languages = _dataProvider.GetTable<Language>().ToList();
        var lsrTable = _dataProvider.GetTable<LocaleStringResource>();

        var resources = new Dictionary<string, string>
        {
            ["Admin.Configuration.Settings.Shipping.FreeShippingOverXShippingMethodIds"] = "Eligible shipping methods",
            ["Admin.Configuration.Settings.Shipping.FreeShippingOverXShippingMethodIds.Hint"] = "Select the shipping methods eligible for 'Free shipping over X'. Leave empty to apply free shipping to all shipping methods."
        };

        foreach (var lang in languages)
        {
            foreach (var (name, value) in resources)
            {
                if (!lsrTable.Any(r => r.LanguageId == lang.Id && r.ResourceName == name))
                {
                    _dataProvider.InsertEntity(new LocaleStringResource
                    {
                        LanguageId = lang.Id,
                        ResourceName = name,
                        ResourceValue = value
                    });
                }
            }
        }
    }

    public override void Down()
    {
    }
}
