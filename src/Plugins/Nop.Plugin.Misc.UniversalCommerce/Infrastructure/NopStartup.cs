using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nop.Core.Infrastructure;

namespace Nop.Plugin.Misc.UniversalCommerce.Infrastructure
{
    public class NopStartup : INopStartup
    {
        public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
        {
            // Register HttpClient and resolver for UCP-Agent platform profile version negotiation
            services.AddHttpClient(UcpPlatformVersionResolver.HttpClientName, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(2);
            });
            services.AddScoped<IUcpPlatformVersionResolver, UcpPlatformVersionResolver>();

            // Register per-caller rate-limiting policy backed by UcpSettings
            services.AddRateLimiter(options =>
            {
                options.AddPolicy("UcpAgentPolicy", new UcpAgentRateLimiterPolicy());
            });
        }

        public void Configure(IApplicationBuilder application)
        {
            // nopCommerce natively registers application.UseRateLimiter() via Nop.Web.Framework.
        }

        // Must execute high enough in the stack sequence to handle requests before standard UI routing catches them
        public int Order => 400;
    }
}
