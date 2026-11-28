using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storefront.Models.Enums;
using Storefront.Models.Exceptions;
using Storefront.Models.Inputs;
using Storefront.Services;

namespace Storefront.Controllers;

/// <summary>
/// The developer portal's release management. Every route is scoped to an application the signed-in
/// user owns; someone else's application, release or variant is reported as 404.
/// </summary>
[ApiController]
[Authorize(Roles = "Administrator,Developer")]
[Route("api/developers/applications/{applicationId:guid}/releases")]
public class DeveloperReleasesController(ILogger<DeveloperReleasesController> logger, IReleaseService releaseService) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetReleases(Guid applicationId, [FromQuery] TargetPlatform? platform, [FromQuery] int take = 10, [FromQuery] int page = 1)
    {
        if (page < 1)
        {
            return BadRequest("Page number must be greater than 0.");
        }

        if (take < 1 || take > 100)
        {
            return BadRequest("Take parameter must be between 1 and 100.");
        }

        try
        {
            var releases = await releaseService.GetDeveloperReleasesAsync(applicationId, UserId, platform, (page - 1) * take, take);
            return Ok(releases);
        }
        catch (NotFoundException)
        {
            return NotFound();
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
            return Ok(await releaseService.GetDeveloperReleaseAsync(applicationId, releaseId, UserId));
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

    [HttpPost]
    public async Task<IActionResult> CreateRelease(Guid applicationId, [FromBody] ReleaseInput input)
    {
        try
        {
            var release = await releaseService.CreateReleaseAsync(applicationId, UserId, input);
            return CreatedAtAction(nameof(GetRelease), new { applicationId, releaseId = release.Id }, release);
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error creating release for application {ApplicationId}", applicationId);
            return StatusCode(500, "An error occurred while processing your request.");
        }
    }

    [HttpDelete("{releaseId:guid}")]
    public async Task<IActionResult> DeleteRelease(Guid applicationId, Guid releaseId)
    {
        try
        {
            await releaseService.DeleteReleaseAsync(applicationId, releaseId, UserId);
            return NoContent();
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error deleting release {ReleaseId}", releaseId);
            return StatusCode(500, "An error occurred while processing your request.");
        }
    }

    /// <summary>
    /// Uploads one binary. The request body is the raw file (any content type, e.g.
    /// application/octet-stream), streamed to object storage without buffering; the variant's metadata
    /// comes from the query string, e.g. <c>?fileName=App.dmg&amp;cpuArchitectures=X64&amp;cpuArchitectures=Arm64</c>.
    /// </summary>
    [HttpPost("{releaseId:guid}/variants")]
    [RequestSizeLimit(ReleaseService.MaxBinaryBytes)]
    public async Task<IActionResult> UploadVariant(Guid applicationId, Guid releaseId, [FromQuery] VariantInput input)
    {
        try
        {
            var variant = await releaseService.UploadVariantAsync(applicationId, releaseId, UserId, input, Request.Body, HttpContext.RequestAborted);
            return Created($"/api/releases/{releaseId}/variants/{variant.Id}", variant);
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (BadHttpRequestException ex)
        {
            // Too large, or the body ended early (the connection dropped). The upload was already aborted.
            return ex.StatusCode == StatusCodes.Status413PayloadTooLarge
                ? StatusCode(ex.StatusCode, $"Binaries must be at most {ReleaseService.MaxBinaryBytes / 1024 / 1024 / 1024} GB.")
                : StatusCode(ex.StatusCode, "The upload did not complete.");
        }
        catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
        {
            // The client went away mid-upload; the storage layer has already aborted the upload.
            return new EmptyResult();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error uploading a binary to release {ReleaseId}", releaseId);
            return StatusCode(500, "An error occurred while processing your request.");
        }
    }

    [HttpDelete("{releaseId:guid}/variants/{variantId:guid}")]
    public async Task<IActionResult> DeleteVariant(Guid applicationId, Guid releaseId, Guid variantId)
    {
        try
        {
            await releaseService.DeleteVariantAsync(applicationId, releaseId, variantId, UserId);
            return NoContent();
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error deleting variant {VariantId}", variantId);
            return StatusCode(500, "An error occurred while processing your request.");
        }
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
}
