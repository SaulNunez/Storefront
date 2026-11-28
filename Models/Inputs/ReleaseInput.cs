using Storefront.Models.Enums;

namespace Storefront.Models.Inputs;

public record ReleaseInput
{
    public required TargetPlatform Platform { get; init; }
    public required string VersionId { get; init; }
    public required string ReleaseNotes { get; init; }
}

/// <summary>
/// Metadata for a binary upload. Bound from the query string: the request body is the binary itself.
/// </summary>
public record VariantInput
{
    public required string FileName { get; init; }
    public List<CpuArchitecture> CpuArchitectures { get; init; } = [CpuArchitecture.Universal];
    public AndroidScreenDensity? ScreenDensity { get; init; }
    public string? MinOsVersion { get; init; }
    public string? Language { get; init; }
}
