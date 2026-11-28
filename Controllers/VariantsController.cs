using Microsoft.AspNetCore.Mvc;
using Storefront.Models.Enums;
using Storefront.Models.Exceptions;
using Storefront.Services;

namespace Storefront.Controllers;

/// <summary>
/// Public, read-only variant lookup for the store. Developers upload and delete variants through
/// <see cref="DeveloperReleasesController"/>.
/// </summary>
[ApiController]
[Route("api/releases/{releaseId:guid}/[controller]")]
public class VariantsController(ILogger<VariantsController> logger, IReleaseService releaseService) : ControllerBase
{
    [HttpGet("{variantId:guid}")]
    public async Task<IActionResult> GetVariant(Guid releaseId, Guid variantId)
    {
        try
        {
            var variant = await releaseService.GetVariantAsync(releaseId, variantId);
            return Ok(variant);
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error fetching variant {VariantId}", variantId);
            return StatusCode(500, "An error occurred while processing your request.");
        }
    }

    /// <summary>
    /// The store's download link: counts the download, then redirects to a short-lived link to the binary
    /// in object storage, so the bucket stays private and every download goes through here.
    /// </summary>
    [HttpGet("{variantId:guid}/download")]
    public async Task<IActionResult> Download(Guid releaseId, Guid variantId)
    {
        try
        {
            return Redirect(await releaseService.GetDownloadLinkAsync(releaseId, variantId));
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error creating a download link for variant {VariantId}", variantId);
            return StatusCode(500, "An error occurred while processing your request.");
        }
    }

    [HttpGet("select")]
    public async Task<IActionResult> MatchVariant(Guid releaseId, [FromQuery] CpuArchitecture cpu, [FromQuery] AndroidScreenDensity? density)
    {
        try
        {
            var variant = await releaseService.SelectBestVariantAsync(releaseId, cpu, density);
            return variant != null ? Ok(variant) : NotFound("No compatible variant found for specified hardware specifications.");
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error selecting variant for release {ReleaseId}", releaseId);
            return StatusCode(500, "An error occurred while processing your request.");
        }
    }
}
