using System.Linq.Expressions;
using Storefront.Models.Enums;

namespace Storefront.Models.DAO;

/// <summary>What a result card shows, without the releases and variants an <see cref="ApplicationDao"/> carries.</summary>
public record ApplicationCardDao
{
    public required Guid ApplicationId { get; init; }
    public required string Name { get; init; }
    public required string ElevatorPitch { get; init; }
    public string? StoreIcon { get; init; }
    /// <summary>Platforms with at least one uploaded binary.</summary>
    public List<TargetPlatform> SupportedPlatforms { get; init; } = [];
    public long DownloadCount { get; init; }

    public static readonly Expression<Func<Application, ApplicationCardDao>> MapFromEntity = application => new ApplicationCardDao
    {
        ApplicationId = application.Id,
        Name = application.Name,
        ElevatorPitch = application.ElevatorPitch,
        StoreIcon = application.StoreIconUrl,
        SupportedPlatforms = application.Releases.Where(r => r.Variants.Any()).Select(r => r.Platform).Distinct().ToList(),
        DownloadCount = application.DownloadCount
    };

    public static readonly Func<Application, ApplicationCardDao> FromEntity = MapFromEntity.Compile();
}
