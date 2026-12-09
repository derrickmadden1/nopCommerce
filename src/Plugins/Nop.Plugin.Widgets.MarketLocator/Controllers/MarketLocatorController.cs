using Microsoft.AspNetCore.Mvc;
using Nop.Core;
using Nop.Plugin.Widgets.MarketLocator.Services;
using Nop.Services.Configuration;
using Nop.Services.Helpers;

namespace Nop.Plugin.Widgets.MarketLocator.Controllers;

public partial class MarketLocatorController : Controller
{
    private readonly IMarketLocationService _locationService;
    private readonly ISettingService _settingService;
    private readonly IWebHelper _webHelper;
    private readonly IIcsBuilder _icsBuilder;

    public MarketLocatorController(
        IMarketLocationService locationService,
        ISettingService settingService,
        IWebHelper webHelper,
        IIcsBuilder icsBuilder)
    {
        _locationService = locationService;
        _settingService = settingService;
        _webHelper = webHelper;
        _icsBuilder = icsBuilder;
    }

    /// <summary>GET /market-locations — renders the full-page map.</summary>
    [HttpGet, Route("market-locations")]
    public async Task<IActionResult> Index(int? id)
    {
        if (id.HasValue || Request.Query.ContainsKey("id"))
        {
            if (!id.HasValue || id.Value <= 0)
                return NotFound();

            var location = await _locationService.GetByIdAsync(id.Value);
            if (location is null || !location.Published)
                return NotFound();

            ViewBag.SelectedMarket = location;
        }

        var settings = await _settingService.LoadSettingAsync<MarketLocatorSettings>();
        ViewBag.AzureMapsKey = settings.AzureMapsKey;
        ViewBag.DefaultZoom  = settings.DefaultZoom;
        ViewBag.DefaultLat   = settings.DefaultLatitude;
        ViewBag.DefaultLng   = settings.DefaultLongitude;
        ViewBag.SelectedId   = id;

        return View("~/Plugins/Widgets.MarketLocator/Views/MarketLocator/Index.cshtml");
    }

    /// <summary>GET /market-locations/data — JSON feed for the Leaflet front-end.</summary>
    [HttpGet, Route("market-locations/data")]
    [ResponseCache(Duration = 300, Location = ResponseCacheLocation.Any)]
    public async Task<IActionResult> Data()
    {
        var dtos = await _locationService.GetPublishedDtosAsync();
        return Json(dtos);
    }

    /// <summary>
    /// GET /market-locations/ics/{id}
    /// Downloads a .ics file for a single market (all upcoming dates).
    /// </summary>
    [HttpGet, Route("market-locations/ics/{id:int}")]
    public async Task<IActionResult> IcsSingle(int id)
    {
        var location = await _locationService.GetByIdAsync(id);
        if (location is null || !location.Published)
            return NotFound();

        var ics      = _icsBuilder.BuildForLocation(location, _webHelper.GetStoreLocation());
        var fileName = $"{SanitiseFileName(location.Name)}-market-dates.ics";

        Response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
        Response.Headers["Pragma"] = "no-cache";
        Response.Headers["Expires"] = "0";

        return File(System.Text.Encoding.UTF8.GetBytes(ics), "text/calendar; charset=utf-8", fileName);
    }

    /// <summary>
    /// GET /market-locations/ics
    /// Subscribable .ics feed of ALL published locations.
    /// Paste this URL into Google Calendar / Apple Calendar / Outlook "Subscribe by URL".
    /// </summary>
    [HttpGet, Route("market-locations/ics")]
    public async Task<IActionResult> IcsAll()
    {
        var locations = await _locationService.GetAllAsync(showUnpublished: false);
        var ics       = _icsBuilder.BuildForAll(locations, _webHelper.GetStoreLocation());
        
        Response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
        Response.Headers["Pragma"] = "no-cache";
        Response.Headers["Expires"] = "0";
        Response.Headers["Content-Disposition"] = "inline; filename=\"market-locations.ics\"";

        return Content(ics, "text/calendar; charset=utf-8");
    }

    private static string SanitiseFileName(string name) =>
        System.Text.RegularExpressions.Regex.Replace(name, @"[^\w\-]", "-")
              .Trim('-').ToLowerInvariant();
}
