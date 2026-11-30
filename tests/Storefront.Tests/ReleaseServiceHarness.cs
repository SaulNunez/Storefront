using Storefront.Models;
using Storefront.Models.Enums;
using Storefront.Models.Inputs;
using Storefront.Repositories;
using Storefront.Services;

namespace Storefront.Tests;

/// <summary>
/// A <see cref="ReleaseService"/> over in-memory repositories and object storage, holding one application
/// owned by <see cref="OwnerId"/>.
/// </summary>
public class ReleaseServiceHarness
{
    public const string OwnerId = "owner";

    public Application Application { get; } = new()
    {
        Id = Guid.NewGuid(),
        Name = "App",
        Description = "",
        ElevatorPitch = "",
        PhotoUrls = [],
        OwnerId = OwnerId,
    };

    public InMemoryObjectStorage Storage { get; } = new();
    public ReleaseService Service { get; }

    public ReleaseServiceHarness()
    {
        Service = new ReleaseService(new InMemoryReleaseRepository(Application), new InMemoryApplicationRepository(Application), Storage);
    }

    public async Task<Guid> CreateReleaseAsync(TargetPlatform platform, string version = "1.0")
    {
        var release = await Service.CreateReleaseAsync(Application.Id, OwnerId, new ReleaseInput
        {
            Platform = platform,
            VersionId = version,
            ReleaseNotes = "Notes",
        });
        return release.Id;
    }

    public Task<Models.DAO.VariantDao> UploadAsync(Guid releaseId, string fileName, byte[] content, params CpuArchitecture[] cpus) =>
        Service.UploadVariantAsync(Application.Id, releaseId, OwnerId, Input(fileName, cpus), new MemoryStream(content));

    public static VariantInput Input(string fileName, params CpuArchitecture[] cpus) => new()
    {
        FileName = fileName,
        CpuArchitectures = [.. cpus],
    };

    /// <summary>A minimal file with the right leading bytes for each extension the tests use.</summary>
    public static byte[] FileFor(string fileName) => Path.GetExtension(fileName) switch
    {
        ".exe" => [(byte)'M', (byte)'Z', 1, 2, 3],
        ".apk" or ".zip" => [(byte)'P', (byte)'K', 3, 4, 5, 6],
        ".pkg" => [(byte)'x', (byte)'a', (byte)'r', (byte)'!', 0],
        _ => [1, 2, 3, 4],
    };

    public sealed class InMemoryObjectStorage : IApplicationObjectStorageRepository
    {
        public Dictionary<string, byte[]> Objects { get; } = [];
        public List<string> Deleted { get; } = [];

        public async Task UploadBinaryAsync(string bucket, string key, Stream file, CancellationToken token = default)
        {
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, token);
            Objects[key] = buffer.ToArray();
        }

        public Task DeleteObjectAsync(string bucket, string key)
        {
            Objects.Remove(key);
            Deleted.Add(key);
            return Task.CompletedTask;
        }

        public string CreateDownloadLink(string bucket, string key, string fileName, string contentType, TimeSpan expiresIn) =>
            $"https://storage.test/{bucket}/{key}?filename={fileName}&type={contentType}";

        public Task UploadAppIcon(string bucket, string key, Stream file, string contentType) => throw new NotSupportedException();
        public Task UploadApplicationScreenshotsAsync(string bucket, string key, Stream file) => throw new NotSupportedException();
    }

    private sealed class InMemoryApplicationRepository(Application application) : IApplicationRepository
    {
        public Application? GetApplication(Guid id) => id == application.Id ? application : null;

        public Task IncrementDownloadCountAsync(Guid applicationId)
        {
            if (applicationId == application.Id)
            {
                application.DownloadCount++;
            }
            return Task.CompletedTask;
        }

        public Application CreateApplication(Application a) => throw new NotSupportedException();
        public Application UpdateApplication(Application a) => throw new NotSupportedException();
        public IQueryable<Application> GetLatestApplications(int maxLength = 10) => throw new NotSupportedException();
        public IQueryable<Application> GetMostPopularApplications(int maxLength = 10) => throw new NotSupportedException();
        public IQueryable<Application> GetApplicationsByDeveloper(string userId, int take = 10, int skip = 0) => throw new NotSupportedException();
        public IQueryable<Application> SearchApplications(string? text, int? categoryId, IReadOnlyCollection<TargetPlatform> platforms, SearchSort sort) => throw new NotSupportedException();
    }

    private sealed class InMemoryReleaseRepository(Application application) : IReleaseRepository
    {
        private IEnumerable<Release> Releases => application.Releases;

        public Task<Release> CreateReleaseAsync(Guid applicationId, Release release)
        {
            release.Id = Guid.NewGuid();
            application.Releases.Add(release);
            return Task.FromResult(release);
        }

        public Task<Release?> GetReleaseAsync(Guid releaseId) => Task.FromResult(Releases.FirstOrDefault(r => r.Id == releaseId));

        public Task<IEnumerable<Release>> GetReleasesForAppAsync(Guid applicationId, TargetPlatform? platform = null, int skip = 0, int take = 10) =>
            Task.FromResult(Releases.Where(r => platform == null || r.Platform == platform).Skip(skip).Take(take));

        public Task<bool> DeleteReleaseAsync(Guid releaseId) => Task.FromResult(application.Releases.RemoveAll(r => r.Id == releaseId) > 0);

        public Task<Variant> CreateVariantAsync(Guid releaseId, Variant variant)
        {
            Releases.Single(r => r.Id == releaseId).Variants.Add(variant);
            return Task.FromResult(variant);
        }

        public Task<Variant?> GetVariantAsync(Guid variantId) =>
            Task.FromResult(Releases.SelectMany(r => r.Variants).FirstOrDefault(v => v.Id == variantId));

        public Task<bool> DeleteVariantAsync(Guid variantId) =>
            Task.FromResult(Releases.Any(r => r.Variants.RemoveAll(v => v.Id == variantId) > 0));
    }
}
