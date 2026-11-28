using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Storefront.Models;
using Storefront.Models.Inputs;
using Storefront.Services;

namespace Storefront.Controllers;

public class SearchController(ILogger<SearchController> logger, IApplicationService applicationService) : Controller
{
    /// <summary>The store's search page. Every filter is in the query string, so any result list is a shareable link.</summary>
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] SearchInput input)
    {
        try
        {
            // Values that don't bind (an unknown platform or sort) are left out by the binder; the service drops the rest.
            var results = await applicationService.SearchApplications(input);
            return View(results);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error searching applications");
            return View("Error", new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}
