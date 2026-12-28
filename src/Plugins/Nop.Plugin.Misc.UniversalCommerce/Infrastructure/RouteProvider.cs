using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Nop.Web.Framework.Mvc.Routing;

namespace Nop.Plugin.Misc.UniversalCommerce.Infrastructure
{
    public class RouteProvider : IRouteProvider
    {
        public void RegisterRoutes(IEndpointRouteBuilder endpointRouteBuilder)
        {
            // Standard UCP discovery profile endpoint (primary version, default 2026-08-25)
            endpointRouteBuilder.MapControllerRoute(
                name: "Plugin.Misc.UniversalCommerce.WellKnown",
                pattern: ".well-known/ucp",
                defaults: new { controller = "UcpApi", action = "GetManifest" });

            // Version-specific UCP leaf profile endpoint referenced by ucp.supported_versions (e.g. /.well-known/ucp/2026-04-08)
            endpointRouteBuilder.MapControllerRoute(
                name: "Plugin.Misc.UniversalCommerce.WellKnownVersioned",
                pattern: ".well-known/ucp/{version}",
                defaults: new { controller = "UcpApi", action = "GetVersionedManifest" });

            // Storefront cart handoff route referenced by continue_url
            endpointRouteBuilder.MapControllerRoute(
                name: "Plugin.Misc.UniversalCommerce.ContinueCart",
                pattern: "ucp/cart/{id}",
                defaults: new { controller = "UcpApi", action = "ContinueCart" });
        }

        public int Priority => 3000; // Overrides generic slug route evaluation
    }
}
