using FluentMigrator.Builders.Create.Table;
using Nop.Data.Mapping.Builders;
using Nop.Plugin.Shipping.RoyalMail.Domain;

namespace Nop.Plugin.Shipping.RoyalMail.Data;

/// <summary>
/// Represents a Ship24TrackingRecord entity builder
/// </summary>
public class Ship24TrackingRecordBuilder : NopEntityBuilder<Ship24TrackingRecord>
{
    public override void MapEntity(CreateTableExpressionBuilder table)
    {
        table
            .WithColumn(nameof(Ship24TrackingRecord.ShipmentId)).AsInt32().NotNullable()
            .WithColumn(nameof(Ship24TrackingRecord.OrderId)).AsInt32().NotNullable()
            .WithColumn(nameof(Ship24TrackingRecord.TrackingNumber)).AsString(100).NotNullable()
            .WithColumn(nameof(Ship24TrackingRecord.Ship24TrackerId)).AsString(100).Nullable()
            .WithColumn(nameof(Ship24TrackingRecord.Status)).AsString(50).NotNullable()
            .WithColumn(nameof(Ship24TrackingRecord.StatusMilestone)).AsString(50).Nullable()
            .WithColumn(nameof(Ship24TrackingRecord.EventsJson)).AsString(int.MaxValue).Nullable()
            .WithColumn(nameof(Ship24TrackingRecord.QuotaYearMonth)).AsString(16).Nullable()
            .WithColumn(nameof(Ship24TrackingRecord.DeliveryNotified)).AsBoolean().NotNullable().WithDefaultValue(false)
            .WithColumn(nameof(Ship24TrackingRecord.DeliveredOnUtc)).AsDateTime2().Nullable()
            .WithColumn(nameof(Ship24TrackingRecord.LastPolledOnUtc)).AsDateTime2().Nullable()
            .WithColumn(nameof(Ship24TrackingRecord.LastWebhookOnUtc)).AsDateTime2().Nullable()
            .WithColumn(nameof(Ship24TrackingRecord.LastError)).AsString(1000).Nullable()
            .WithColumn(nameof(Ship24TrackingRecord.CreatedOnUtc)).AsDateTime2().NotNullable()
            .WithColumn(nameof(Ship24TrackingRecord.UpdatedOnUtc)).AsDateTime2().NotNullable();
    }
}
