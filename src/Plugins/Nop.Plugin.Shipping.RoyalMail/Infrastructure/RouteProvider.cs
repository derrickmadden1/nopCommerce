using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Nop.Web.Framework.Mvc.Routing;

namespace Nop.Plugin.Shipping.RoyalMail.Infrastructure;

/// <summary>
/// Registers the public Ship24 webhook route
/// </summary>
public class RouteProvider : IRouteProvider
{
    public void RegisterRoutes(IEndpointRouteBuilder endpointRouteBuilder)
    {
        endpointRouteBuilder.MapControllerRoute(
            name: RoyalMailDefaults.Ship24WebhookRouteName,
            pattern: RoyalMailDefaults.Ship24WebhookRoutePattern,
            defaults: new { controller = "Ship24Webhook", action = "Webhook" });
    }

    public int Priority => 0;
}
