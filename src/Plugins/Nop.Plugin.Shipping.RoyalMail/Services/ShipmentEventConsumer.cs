using Nop.Core.Domain.Shipping;
using Nop.Core.Events;
using Nop.Services.Events;
using Nop.Services.Logging;
using Nop.Services.Shipping;

namespace Nop.Plugin.Shipping.RoyalMail.Services;

/// <summary>
/// Listens for dispatched shipments and tracking number updates and registers them with Ship24
/// (with graceful monthly quota fallback)
/// </summary>
public class ShipmentEventConsumer :
    IConsumer<ShipmentSentEvent>,
    IConsumer<ShipmentTrackingNumberSetEvent>,
    IConsumer<EntityUpdatedEvent<Shipment>>
{
    private readonly IShip24TrackingService _ship24TrackingService;
    private readonly IShippingPluginManager _shippingPluginManager;
    private readonly RoyalMailSettings _royalMailSettings;
    private readonly ILogger _logger;

    public ShipmentEventConsumer(
        IShip24TrackingService ship24TrackingService,
        IShippingPluginManager shippingPluginManager,
        RoyalMailSettings royalMailSettings,
        ILogger logger)
    {
        _ship24TrackingService = ship24TrackingService;
        _shippingPluginManager = shippingPluginManager;
        _royalMailSettings = royalMailSettings;
        _logger = logger;
    }

    public async Task HandleEventAsync(ShipmentSentEvent eventMessage)
    {
        if (eventMessage?.Shipment != null)
            await TryRegisterAsync(eventMessage.Shipment);
    }

    public async Task HandleEventAsync(ShipmentTrackingNumberSetEvent eventMessage)
    {
        if (eventMessage?.Shipment != null)
            await TryRegisterAsync(eventMessage.Shipment);
    }

    public async Task HandleEventAsync(EntityUpdatedEvent<Shipment> eventMessage)
    {
        // Handles the case where a tracking number is entered or updated after marking the shipment as shipped
        if (eventMessage?.Entity != null)
            await TryRegisterAsync(eventMessage.Entity);
    }

    private async Task TryRegisterAsync(Shipment shipment)
    {
        try
        {
            if (!_royalMailSettings.Ship24Enabled)
                return;

            if (!await _shippingPluginManager.IsPluginActiveAsync(RoyalMailDefaults.SystemName))
            {
                await _logger.WarningAsync(
                    $"Royal Mail Ship24: Skipped registering shipment #{shipment?.Id} because the '{RoyalMailDefaults.SystemName}' shipping provider is not marked Active under Configuration -> Shipping -> Shipping providers.");
                return;
            }

            await _ship24TrackingService.RegisterShipmentAsync(shipment);
        }
        catch (Exception ex)
        {
            // Never disrupt nopCommerce order/shipment processing if Ship24 is unreachable
            await _logger.ErrorAsync(
                $"Royal Mail Ship24: Unexpected error registering shipment #{shipment?.Id} for tracking.",
                ex);
        }
    }
}
