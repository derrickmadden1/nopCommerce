using FluentMigrator;
using Nop.Data;
using Nop.Data.Extensions;
using Nop.Data.Migrations;
using Nop.Plugin.Shipping.RoyalMail.Domain;

namespace Nop.Plugin.Shipping.RoyalMail.Migrations;

/// <summary>
/// Creates the Ship24TrackingRecord table on both fresh plugin installs and upgrades of existing installations
/// </summary>
[NopMigration("2026-12-10 08:00:00", "Shipping.RoyalMail 1.20. Add Ship24 tracking support", MigrationProcessType.NoMatter)]
public class Ship24Migration : Migration
{
    public override void Up()
    {
        if (!DataSettingsManager.IsDatabaseInstalled())
            return;

        this.CreateTableIfNotExists<Ship24TrackingRecord>();
    }

    public override void Down()
    {
        if (!DataSettingsManager.IsDatabaseInstalled())
            return;

        this.DeleteTableIfExists<Ship24TrackingRecord>();
    }
}
