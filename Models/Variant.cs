using Storefront.Models.Enums;

namespace Storefront.Models;

public class Variant
{
    public Guid Id { get; set; }
    public Guid ReleaseId { get; set; }
    public Release? Release { get; set; }
    public required string ObjectKeyInStorage { get; set; }
    /// <summary>
    /// Every CPU this binary runs on natively. A fat binary lists several, e.g. a Mac Universal 2 build is
    /// [X64, Arm64] and a PowerPC/Intel Universal build is [PowerPC, X86].
    /// </summary>
    public List<CpuArchitecture> CpuArchitectures { get; set; } = [CpuArchitecture.Universal];
    
    // Optional / Platform-specific fields
    public AndroidScreenDensity? ScreenDensity { get; set; }
    public string? MinOsVersion { get; set; }
    public string? Language { get; set; }
    public long FileSizeBytes { get; set; }

    /// <summary>The file name the developer uploaded, also used as the last segment of the object key.</summary>
    public string FileName { get; set; } = "";

    /// <summary>Lowercase hex SHA-256 of the uploaded binary, so users can verify their download.</summary>
    public string? Sha256 { get; set; }

    public DateTimeOffset UploadedAt { get; set; } = DateTimeOffset.UtcNow;
}
