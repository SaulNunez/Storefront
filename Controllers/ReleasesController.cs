using Microsoft.AspNetCore.Mvc;
using Storefront.Models.Enums;
using Storefront.Models.Exceptions;
using Storefront.Services;

namespace Storefront.Controllers;

/// <summary>
/// Public, read-only release listing for the store. Developers manage releases through
/// <see cref="DeveloperReleasesController"/>.
/// </summary>
[ApiController]
[Route("api/applications/{applicationId:guid}/[controller]")]
public class ReleasesController(ILogger<ReleasesController> logger, IReleaseService releaseService) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetReleases(Guid applicationId, [FromQuery] TargetPlatform? platform, [FromQuery] int skip = 0, [FromQuery] int take = 10)
    {
        try
        {
            var releases = await releaseService.GetReleasesForAppAsync(applicationId, platform, skip, take);
            return Ok(releases);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error fetching releases for application {ApplicationId}", applicationId);
            return StatusCode(500, "An error occurred while processing your request.");
        }
    }

    [HttpGet("{releaseId:guid}")]
    public async Task<IActionResult> GetRelease(Guid applicationId, Guid releaseId)
    {
        try
        {
            var release = await releaseService.GetReleaseAsync(applicationId, releaseId);
            return Ok(release);
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error fetching release {ReleaseId}", releaseId);
            return StatusCode(500, "An error occurred while processing your request.");
        }
    }
}
