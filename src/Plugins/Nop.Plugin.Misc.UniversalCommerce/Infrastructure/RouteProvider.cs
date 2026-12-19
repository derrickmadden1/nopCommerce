using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Nop.Web.Framework.Mvc.Routing;

namespace Nop.Plugin.Misc.UniversalCommerce.Infrastructure
{
    public class RouteProvider : IRouteProvider
    {
        public void RegisterRoutes(IEndpointRouteBuilder endpointRouteBuilder)
        {
            // Standard UCP discovery profile endpoint
            endpointRouteBuilder.MapControllerRoute(
                name: "Plugin.Misc.UniversalCommerce.WellKnown",
                pattern: ".well-known/ucp",
                defaults: new { controller = "UcpApi", action = "GetManifest" });

            // Storefront cart handoff route referenced by continue_url
            endpointRouteBuilder.MapControllerRoute(
                name: "Plugin.Misc.UniversalCommerce.ContinueCart",
                pattern: "ucp/cart/{id}",
                defaults: new { controller = "UcpApi", action = "ContinueCart" });
        }

        public int Priority => 3000; // Overrides generic slug route evaluation
    }
}
