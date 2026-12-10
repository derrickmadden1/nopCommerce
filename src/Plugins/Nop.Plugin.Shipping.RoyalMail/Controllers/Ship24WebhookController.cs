using System.Text;
using Microsoft.AspNetCore.Mvc;
using Nop.Plugin.Shipping.RoyalMail.Models;
using Nop.Plugin.Shipping.RoyalMail.Services;

namespace Nop.Plugin.Shipping.RoyalMail.Controllers;

/// <summary>
/// Public endpoint for receiving Ship24 tracking status webhooks
/// </summary>
public class Ship24WebhookController : Controller
{
    private readonly IShip24TrackingService _ship24TrackingService;

    public Ship24WebhookController(IShip24TrackingService ship24TrackingService)
    {
        _ship24TrackingService = ship24TrackingService;
    }

    [HttpPost]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Webhook(CancellationToken cancellationToken)
    {
        string rawBody;
        using (var reader = new StreamReader(Request.Body, Encoding.UTF8))
            rawBody = await reader.ReadToEndAsync(cancellationToken);

        var authorizationHeader = Request.Headers.Authorization.ToString();

        var outcome = await _ship24TrackingService.ProcessWebhookPayloadAsync(
            rawBody,
            authorizationHeader,
            cancellationToken);

        return outcome switch
        {
            Ship24WebhookOutcome.Unauthorized => Unauthorized(),
            Ship24WebhookOutcome.BadRequest => BadRequest(),
            _ => Ok()
        };
    }
}
