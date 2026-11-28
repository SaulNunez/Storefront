using Storefront.Models.Enums;
using static Storefront.Tests.ReleaseServiceHarness;

namespace Storefront.Tests;

public class VariantArchitectureTests
{
    private readonly ReleaseServiceHarness _harness = new();

    [Theory]
    [InlineData(CpuArchitecture.PowerPC)]
    [InlineData(CpuArchitecture.M68k)]
    [InlineData(CpuArchitecture.Universal)]
    public async Task Mac_accepts_vintage_and_universal_cpus(CpuArchitecture cpu)
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.MacOs);

        var variant = await _harness.UploadAsync(releaseId, "App.sit", FileFor("App.sit"), cpu);

        Assert.Equal([cpu], variant.CpuArchitectures);
    }

    [Fact]
    public async Task Mac_accepts_a_powerpc_intel_universal_binary()
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.MacOs);

        var variant = await _harness.UploadAsync(releaseId, "App.dmg", FileFor("App.dmg"), CpuArchitecture.PowerPC, CpuArchitecture.X86);

        Assert.Equal([CpuArchitecture.PowerPC, CpuArchitecture.X86], variant.CpuArchitectures);
    }

    [Theory]
    [InlineData(TargetPlatform.Windows, "App.exe", CpuArchitecture.PowerPC)]
    [InlineData(TargetPlatform.Android, "App.apk", CpuArchitecture.M68k)]
    public async Task Other_platforms_reject_mac_only_cpus(TargetPlatform platform, string fileName, CpuArchitecture cpu)
    {
        var releaseId = await _harness.CreateReleaseAsync(platform);

        await Assert.ThrowsAsync<ArgumentException>(() => _harness.UploadAsync(releaseId, fileName, FileFor(fileName), cpu));
    }

    [Fact]
    public async Task Universal_cannot_be_combined_with_specific_cpus()
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.MacOs);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _harness.UploadAsync(releaseId, "App.dmg", FileFor("App.dmg"), CpuArchitecture.Universal, CpuArchitecture.Arm64));
    }

    [Fact]
    public async Task Empty_cpu_list_is_rejected()
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.MacOs);

        await Assert.ThrowsAsync<ArgumentException>(() => _harness.UploadAsync(releaseId, "App.dmg", FileFor("App.dmg")));
    }

    [Fact]
    public async Task Selection_skips_a_powerpc_intel_build_for_apple_silicon_and_prefers_the_thinnest_match()
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.MacOs);
        var ppcIntel = await _harness.UploadAsync(releaseId, "Classic.sit", FileFor("Classic.sit"), CpuArchitecture.PowerPC, CpuArchitecture.X86);
        var universal2 = await _harness.UploadAsync(releaseId, "App.dmg", FileFor("App.dmg"), CpuArchitecture.X64, CpuArchitecture.Arm64);
        var arm64 = await _harness.UploadAsync(releaseId, "App-arm64.dmg", FileFor("App.dmg"), CpuArchitecture.Arm64);
        var m68k = await _harness.UploadAsync(releaseId, "App68k.hqx", FileFor("App68k.hqx"), CpuArchitecture.M68k);

        var service = _harness.Service;
        Assert.Equal(arm64.Id, (await service.SelectBestVariantAsync(releaseId, CpuArchitecture.Arm64))?.Id);
        Assert.Equal(universal2.Id, (await service.SelectBestVariantAsync(releaseId, CpuArchitecture.X64))?.Id);
        Assert.Equal(ppcIntel.Id, (await service.SelectBestVariantAsync(releaseId, CpuArchitecture.PowerPC))?.Id);
        Assert.Equal(m68k.Id, (await service.SelectBestVariantAsync(releaseId, CpuArchitecture.M68k))?.Id);
    }
}
