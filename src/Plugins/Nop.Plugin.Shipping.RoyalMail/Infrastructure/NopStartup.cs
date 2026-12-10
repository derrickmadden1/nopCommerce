using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nop.Core.Infrastructure;
using Nop.Data.Migrations;
using Nop.Plugin.Shipping.RoyalMail.Services;

namespace Nop.Plugin.Shipping.RoyalMail.Infrastructure;

/// <summary>
/// Configures Ship24 HTTP client, tracking services, and automatic upgrade migrations
/// </summary>
public class NopStartup : INopStartup
{
    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpClient(RoyalMailDefaults.Ship24HttpClientName, client =>
        {
            client.BaseAddress = new Uri(RoyalMailDefaults.Ship24ApiBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        services.AddScoped<IShip24ApiClient, Ship24ApiClient>();
        services.AddScoped<IShip24TrackingService, Ship24TrackingService>();
    }

    public void Configure(IApplicationBuilder application)
    {
        try
        {
            var migrationManager = EngineContext.Current.Resolve<IMigrationManager>();
            migrationManager?.ApplyUpMigrations(Assembly.GetExecutingAssembly(), MigrationProcessType.Update);
        }
        catch
        {
            // Ignore if database is not installed or initialized yet
        }
    }

    public int Order => 3000;
}
