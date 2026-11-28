using System.Text.RegularExpressions;
using Storefront.Models;
using Storefront.Models.DAO;
using Storefront.Models.Enums;
using Storefront.Models.Exceptions;
using Storefront.Models.Inputs;
using Storefront.Repositories;

namespace Storefront.Services;

public interface IReleaseService
{
    // Public store reads.
    Task<ReleaseDao> GetReleaseAsync(Guid applicationId, Guid releaseId);
    Task<List<ReleaseDao>> GetReleasesForAppAsync(Guid applicationId, TargetPlatform? platform = null, int skip = 0, int take = 10);
    Task<VariantDao> GetVariantAsync(Guid releaseId, Guid variantId);
    Task<VariantDao?> SelectBestVariantAsync(Guid releaseId, CpuArchitecture clientCpu, AndroidScreenDensity? clientDensity = null);

    /// <summary>Counts a download of the application and returns a short-lived link to the binary.</summary>
    Task<string> GetDownloadLinkAsync(Guid releaseId, Guid variantId);

    // Developer portal: every call is scoped to an application the user owns.
    Task<List<ReleaseDao>> GetDeveloperReleasesAsync(Guid applicationId, string userId, TargetPlatform? platform = null, int skip = 0, int take = 10);
    Task<ReleaseDao> GetDeveloperReleaseAsync(Guid applicationId, Guid releaseId, string userId);
    Task<ReleaseDao> CreateReleaseAsync(Guid applicationId, string userId, ReleaseInput input);
    Task DeleteReleaseAsync(Guid applicationId, Guid releaseId, string userId);
    Task<VariantDao> UploadVariantAsync(Guid applicationId, Guid releaseId, string userId, VariantInput input, Stream content, CancellationToken token = default);
    Task DeleteVariantAsync(Guid applicationId, Guid releaseId, Guid variantId, string userId);
}

public class ReleaseService(
    IReleaseRepository releaseRepository,
    IApplicationRepository applicationRepository,
    IApplicationObjectStorageRepository objectStorage) : IReleaseService
{
    /// <summary>Largest binary accepted in one upload (2 GB).</summary>
    public const long MaxBinaryBytes = 2L * 1024 * 1024 * 1024;

    // Binaries share the icons' bucket but are uploaded without a public ACL.
    private const string BinaryBucket = "application";

    // Long enough to start the download; the link is fetched again for every click.
    private static readonly TimeSpan DownloadLinkLifetime = TimeSpan.FromMinutes(5);

    public async Task<ReleaseDao> GetReleaseAsync(Guid applicationId, Guid releaseId)
    {
        var release = await releaseRepository.GetReleaseAsync(releaseId);
        if (release is null || release.ApplicationId != applicationId)
        {
            throw new NotFoundException($"Release with ID {releaseId} not found.");
        }
        return ReleaseDao.FromEntity(release);
    }

    public async Task<List<ReleaseDao>> GetReleasesForAppAsync(Guid applicationId, TargetPlatform? platform = null, int skip = 0, int take = 10)
    {
        var releases = await releaseRepository.GetReleasesForAppAsync(applicationId, platform, skip, take);
        return releases.Select(ReleaseDao.FromEntity).ToList();
    }

    public async Task<VariantDao> GetVariantAsync(Guid releaseId, Guid variantId)
    {
        var variant = await releaseRepository.GetVariantAsync(variantId);
        if (variant is null || variant.ReleaseId != releaseId)
        {
            throw new NotFoundException($"Variant with ID {variantId} not found.");
        }
        return VariantDao.FromEntity(variant);
    }

    public async Task<VariantDao?> SelectBestVariantAsync(Guid releaseId, CpuArchitecture clientCpu, AndroidScreenDensity? clientDensity = null)
    {
        var release = await releaseRepository.GetReleaseAsync(releaseId)
            ?? throw new NotFoundException($"Release with ID {releaseId} not found.");

        var matchingVariant = release.Variants
            .Where(v => v.CpuArchitectures.Contains(CpuArchitecture.Universal) || v.CpuArchitectures.Contains(clientCpu))
            .Where(v => !clientDensity.HasValue || v.ScreenDensity == null || v.ScreenDensity == clientDensity.Value || v.ScreenDensity == AndroidScreenDensity.nodpi)
            .OrderByDescending(v => v.CpuArchitectures.Contains(clientCpu))
            .ThenByDescending(v => v.ScreenDensity == clientDensity)
            // Among native matches, prefer the thinnest binary (an Arm64-only build over a Universal 2 one).
            .ThenBy(v => v.CpuArchitectures.Count)
            .FirstOrDefault();

        return matchingVariant != null ? VariantDao.FromEntity(matchingVariant) : null;
    }

    public async Task<string> GetDownloadLinkAsync(Guid releaseId, Guid variantId)
    {
        var release = await releaseRepository.GetReleaseAsync(releaseId);
        var variant = release?.Variants.FirstOrDefault(v => v.Id == variantId);
        if (release is null || variant is null)
        {
            throw new NotFoundException($"Variant with ID {variantId} not found.");
        }

        var extension = Path.GetExtension(variant.FileName).ToLowerInvariant();
        var link = objectStorage.CreateDownloadLink(BinaryBucket, variant.ObjectKeyInStorage, variant.FileName, ContentTypeFor(extension), DownloadLinkLifetime);
        await applicationRepository.IncrementDownloadCountAsync(release.ApplicationId);
        return link;
    }

    public async Task<List<ReleaseDao>> GetDeveloperReleasesAsync(Guid applicationId, string userId, TargetPlatform? platform = null, int skip = 0, int take = 10)
    {
        GetOwnedApplication(applicationId, userId);
        return await GetReleasesForAppAsync(applicationId, platform, skip, take);
    }

    public Task<ReleaseDao> GetDeveloperReleaseAsync(Guid applicationId, Guid releaseId, string userId)
    {
        return Task.FromResult(ReleaseDao.FromEntity(GetOwnedRelease(applicationId, releaseId, userId)));
    }

    public async Task<ReleaseDao> CreateReleaseAsync(Guid applicationId, string userId, ReleaseInput input)
    {
        var application = GetOwnedApplication(applicationId, userId);

        if (!AllowedArchitectures.ContainsKey(input.Platform))
        {
            throw new ArgumentException($"{input.Platform} releases aren't supported yet.");
        }

        var versionId = input.VersionId.Trim();
        if (versionId.Length == 0)
        {
            throw new ArgumentException("A version is required.");
        }

        if (application.Releases.Any(r => r.Platform == input.Platform && r.VersionId == versionId))
        {
            throw new ArgumentException($"There is already a {input.Platform} release for version {versionId}.");
        }

        var release = new Release
        {
            ApplicationId = applicationId,
            Platform = input.Platform,
            VersionId = versionId,
            ReleaseNotes = input.ReleaseNotes,
            CreatedAt = DateTimeOffset.UtcNow
        };

        var created = await releaseRepository.CreateReleaseAsync(applicationId, release);
        return ReleaseDao.FromEntity(created);
    }

    public async Task DeleteReleaseAsync(Guid applicationId, Guid releaseId, string userId)
    {
        var release = GetOwnedRelease(applicationId, releaseId, userId);

        // Remove the binaries first: if storage fails, the release is still there to retry the delete.
        foreach (var variant in release.Variants)
        {
            await objectStorage.DeleteObjectAsync(BinaryBucket, variant.ObjectKeyInStorage);
        }

        await releaseRepository.DeleteReleaseAsync(releaseId);
    }

    public async Task<VariantDao> UploadVariantAsync(Guid applicationId, Guid releaseId, string userId, VariantInput input, Stream content, CancellationToken token = default)
    {
        var release = GetOwnedRelease(applicationId, releaseId, userId);

        ValidateCpuArchitectures(release.Platform, input.CpuArchitectures);
        var architectures = input.CpuArchitectures.Distinct().ToList();

        if (release.Variants.Any(v => v.CpuArchitectures.ToHashSet().SetEquals(architectures)
                                      && v.ScreenDensity == input.ScreenDensity
                                      && v.Language == input.Language))
        {
            throw new ArgumentException("This release already has a binary for that CPU, screen density and language. Delete it first to replace it.");
        }

        var fileName = SanitizeFileName(input.FileName);
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var allowedFiles = AllowedFiles[release.Platform];
        if (!allowedFiles.TryGetValue(extension, out var signature))
        {
            throw new ArgumentException($"{release.Platform} binaries must be one of: {string.Join(", ", allowedFiles.Keys)}.");
        }

        await using var upload = new BinaryUploadStream(content);
        var header = await upload.PeekAsync(8, token);
        if (header.Length == 0)
        {
            throw new ArgumentException("The uploaded file is empty.");
        }

        // The extension is the developer's claim; check the file's own signature where the format has one.
        if (signature is not null && !header.Span.StartsWith(signature))
        {
            throw new ArgumentException($"The file's contents don't match its {extension} extension.");
        }

        var variantId = Guid.CreateVersion7();
        var objectKey = $"{applicationId}/releases/{releaseId}/{variantId}/{fileName}";
        await objectStorage.UploadBinaryAsync(BinaryBucket, objectKey, upload, token);

        var variant = new Variant
        {
            Id = variantId,
            ReleaseId = releaseId,
            ObjectKeyInStorage = objectKey,
            CpuArchitectures = architectures,
            ScreenDensity = input.ScreenDensity,
            MinOsVersion = input.MinOsVersion,
            Language = input.Language,
            FileSizeBytes = upload.BytesRead,
            FileName = fileName,
            Sha256 = upload.GetSha256(),
            UploadedAt = DateTimeOffset.UtcNow
        };

        try
        {
            var created = await releaseRepository.CreateVariantAsync(releaseId, variant);
            return VariantDao.FromEntity(created);
        }
        catch
        {
            // Don't leave an object behind that no variant points to.
            await objectStorage.DeleteObjectAsync(BinaryBucket, objectKey);
            throw;
        }
    }

    public async Task DeleteVariantAsync(Guid applicationId, Guid releaseId, Guid variantId, string userId)
    {
        var release = GetOwnedRelease(applicationId, releaseId, userId);
        var variant = release.Variants.FirstOrDefault(v => v.Id == variantId)
            ?? throw new NotFoundException($"Variant with ID {variantId} not found.");

        await objectStorage.DeleteObjectAsync(BinaryBucket, variant.ObjectKeyInStorage);
        await releaseRepository.DeleteVariantAsync(variantId);
    }

    /// <summary>
    /// The application, if <paramref name="userId"/> owns it. Someone else's application is reported as
    /// missing rather than forbidden, so its existence isn't revealed.
    /// </summary>
    private Application GetOwnedApplication(Guid applicationId, string userId)
    {
        var application = applicationRepository.GetApplication(applicationId);
        if (application is null || application.OwnerId != userId)
        {
            throw new NotFoundException($"Application with ID {applicationId} not found.");
        }
        return application;
    }

    private Release GetOwnedRelease(Guid applicationId, Guid releaseId, string userId)
    {
        return GetOwnedApplication(applicationId, userId).Releases.FirstOrDefault(r => r.Id == releaseId)
            ?? throw new NotFoundException($"Release with ID {releaseId} not found.");
    }

    /// <summary>
    /// CPUs a variant may target on each platform. Platforms missing here can't have releases yet.
    /// </summary>
    private static readonly Dictionary<TargetPlatform, CpuArchitecture[]> AllowedArchitectures = new()
    {
        [TargetPlatform.Windows] = [CpuArchitecture.Universal, CpuArchitecture.X86, CpuArchitecture.X64, CpuArchitecture.Arm32, CpuArchitecture.Arm64],
        [TargetPlatform.MacOs] = [CpuArchitecture.Universal, CpuArchitecture.Arm64, CpuArchitecture.X64, CpuArchitecture.X86, CpuArchitecture.PowerPC, CpuArchitecture.M68k],
        [TargetPlatform.Android] = [CpuArchitecture.Universal, CpuArchitecture.Arm32, CpuArchitecture.Arm64, CpuArchitecture.X86, CpuArchitecture.X64],
    };

    private static readonly byte[] ZipSignature = "PK\u0003\u0004"u8.ToArray();
    private static readonly byte[] ExeSignature = "MZ"u8.ToArray();
    private static readonly byte[] MsiSignature = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
    private static readonly byte[] XarSignature = "xar!"u8.ToArray();

    /// <summary>
    /// File extensions accepted per platform, with the leading bytes the file must start with, or null for
    /// formats without a fixed signature (disk images, and classic Mac archives for PowerPC and 68k).
    /// </summary>
    private static readonly Dictionary<TargetPlatform, Dictionary<string, byte[]?>> AllowedFiles = new()
    {
        [TargetPlatform.Windows] = new()
        {
            [".exe"] = ExeSignature,
            [".msi"] = MsiSignature,
            [".msix"] = ZipSignature,
            [".msixbundle"] = ZipSignature,
            [".appx"] = ZipSignature,
            [".appxbundle"] = ZipSignature,
            [".zip"] = ZipSignature,
        },
        [TargetPlatform.MacOs] = new()
        {
            [".dmg"] = null,
            [".pkg"] = XarSignature,
            [".zip"] = ZipSignature,
            [".sit"] = null,
            [".sea"] = null,
            [".hqx"] = null,
            [".bin"] = null,
            [".img"] = null,
            [".smi"] = null,
            [".dsk"] = null,
        },
        [TargetPlatform.Android] = new()
        {
            [".apk"] = ZipSignature,
        },
    };

    private static string ContentTypeFor(string extension) => extension switch
    {
        ".apk" => "application/vnd.android.package-archive",
        ".zip" => "application/zip",
        _ => "application/octet-stream",
    };

    /// <summary>Keeps the uploaded name readable but safe to use as an object key and download name.</summary>
    private static string SanitizeFileName(string fileName)
    {
        var name = Path.GetFileName(fileName.Replace('\\', '/')).Trim();
        name = Regex.Replace(name, @"[^A-Za-z0-9._()+\- ]", "_");
        if (name.Length > 200)
        {
            var extension = Path.GetExtension(name);
            name = name[..(200 - extension.Length)] + extension;
        }
        if (name.Trim('.', ' ', '_').Length == 0)
        {
            throw new ArgumentException("A file name is required.");
        }
        return name;
    }

    private static void ValidateCpuArchitectures(TargetPlatform platform, List<CpuArchitecture> architectures)
    {
        if (architectures.Count == 0)
        {
            throw new ArgumentException("A variant must target at least one CPU architecture.");
        }

        if (architectures.Contains(CpuArchitecture.Universal) && architectures.Distinct().Count() > 1)
        {
            throw new ArgumentException("Universal already covers every CPU and can't be combined with specific architectures.");
        }

        if (AllowedArchitectures.TryGetValue(platform, out var allowed))
        {
            var unsupported = architectures.Where(a => !allowed.Contains(a)).Distinct().ToList();
            if (unsupported.Count > 0)
            {
                throw new ArgumentException($"{platform} variants can't target {string.Join(", ", unsupported)}.");
            }
        }
    }
}
