using System.Security.Cryptography;
using Storefront.Models.Enums;
using Storefront.Models.Exceptions;
using Storefront.Models.Inputs;
using static Storefront.Tests.ReleaseServiceHarness;

namespace Storefront.Tests;

public class ReleaseServiceTests
{
    private readonly ReleaseServiceHarness _harness = new();
    private Guid AppId => _harness.Application.Id;

    [Fact]
    public async Task Another_developer_cannot_see_or_change_the_releases()
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.Windows);
        var service = _harness.Service;
        var input = new ReleaseInput { Platform = TargetPlatform.Windows, VersionId = "2.0", ReleaseNotes = "" };

        await Assert.ThrowsAsync<NotFoundException>(() => service.CreateReleaseAsync(AppId, "someone-else", input));
        await Assert.ThrowsAsync<NotFoundException>(() => service.GetDeveloperReleasesAsync(AppId, "someone-else"));
        await Assert.ThrowsAsync<NotFoundException>(() => service.DeleteReleaseAsync(AppId, releaseId, "someone-else"));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.UploadVariantAsync(AppId, releaseId, "someone-else", Input("App.exe", CpuArchitecture.X64), new MemoryStream(FileFor("App.exe"))));
        Assert.Single(_harness.Application.Releases);
        Assert.Empty(_harness.Storage.Objects);
    }

    [Fact]
    public async Task A_release_of_another_application_is_not_found()
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.Windows);

        await Assert.ThrowsAsync<NotFoundException>(() => _harness.Service.GetReleaseAsync(Guid.NewGuid(), releaseId));
    }

    [Fact]
    public async Task Linux_releases_are_rejected_for_now()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _harness.CreateReleaseAsync(TargetPlatform.Linux));
    }

    [Fact]
    public async Task The_same_version_cannot_be_released_twice_on_one_platform()
    {
        await _harness.CreateReleaseAsync(TargetPlatform.Android, "1.0");
        await _harness.CreateReleaseAsync(TargetPlatform.Windows, "1.0");

        await Assert.ThrowsAsync<ArgumentException>(() => _harness.CreateReleaseAsync(TargetPlatform.Android, " 1.0 "));
    }

    [Fact]
    public async Task Upload_stores_the_binary_under_the_release_and_records_size_and_hash()
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.Android);
        var content = new byte[3 * 1024 * 1024];
        Random.Shared.NextBytes(content);
        "PK\u0003\u0004"u8.CopyTo(content);

        var variant = await _harness.UploadAsync(releaseId, "My App.apk", content, CpuArchitecture.Arm64);

        Assert.Equal($"{AppId}/releases/{releaseId}/{variant.Id}/My App.apk", variant.ObjectKeyInStorage);
        Assert.Equal(content, _harness.Storage.Objects[variant.ObjectKeyInStorage]);
        Assert.Equal(content.Length, variant.FileSizeBytes);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(content)), variant.Sha256);
        Assert.Equal("My App.apk", variant.FileName);
    }

    [Theory]
    [InlineData("../../etc/App.apk", "App.apk")]
    [InlineData(@"C:\Users\me\App.apk", "App.apk")]
    [InlineData("Ap$p?.apk", "Ap_p_.apk")]
    public async Task File_names_are_reduced_to_a_safe_name(string fileName, string expected)
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.Android);

        var variant = await _harness.UploadAsync(releaseId, fileName, FileFor("App.apk"), CpuArchitecture.Universal);

        Assert.Equal(expected, variant.FileName);
    }

    [Theory]
    [InlineData(TargetPlatform.Android, "App.exe")]
    [InlineData(TargetPlatform.Windows, "App.dmg")]
    [InlineData(TargetPlatform.MacOs, "App.apk")]
    public async Task Files_for_another_platform_are_rejected(TargetPlatform platform, string fileName)
    {
        var releaseId = await _harness.CreateReleaseAsync(platform);

        await Assert.ThrowsAsync<ArgumentException>(() => _harness.UploadAsync(releaseId, fileName, FileFor(fileName), CpuArchitecture.Universal));
        Assert.Empty(_harness.Storage.Objects);
    }

    [Fact]
    public async Task A_file_whose_contents_do_not_match_its_extension_is_rejected_before_upload()
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.Windows);

        await Assert.ThrowsAsync<ArgumentException>(() => _harness.UploadAsync(releaseId, "App.exe", FileFor("App.apk"), CpuArchitecture.X64));
        Assert.Empty(_harness.Storage.Objects);
    }

    [Fact]
    public async Task An_empty_file_is_rejected()
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.MacOs);

        await Assert.ThrowsAsync<ArgumentException>(() => _harness.UploadAsync(releaseId, "App.dmg", [], CpuArchitecture.Arm64));
    }

    [Fact]
    public async Task A_second_binary_for_the_same_cpus_is_rejected()
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.MacOs);
        await _harness.UploadAsync(releaseId, "App.dmg", FileFor("App.dmg"), CpuArchitecture.X64, CpuArchitecture.Arm64);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _harness.UploadAsync(releaseId, "App2.dmg", FileFor("App.dmg"), CpuArchitecture.Arm64, CpuArchitecture.X64));
    }

    [Fact]
    public async Task Deleting_a_variant_or_release_deletes_its_binaries()
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.Windows);
        var x64 = await _harness.UploadAsync(releaseId, "App-x64.exe", FileFor("App.exe"), CpuArchitecture.X64);
        var arm64 = await _harness.UploadAsync(releaseId, "App-arm64.exe", FileFor("App.exe"), CpuArchitecture.Arm64);

        await _harness.Service.DeleteVariantAsync(AppId, releaseId, x64.Id, OwnerId);
        Assert.Equal([x64.ObjectKeyInStorage], _harness.Storage.Deleted);

        await _harness.Service.DeleteReleaseAsync(AppId, releaseId, OwnerId);
        Assert.Equal([x64.ObjectKeyInStorage, arm64.ObjectKeyInStorage], _harness.Storage.Deleted);
        Assert.Empty(_harness.Storage.Objects);
        Assert.Empty(_harness.Application.Releases);
    }

    [Fact]
    public async Task A_download_is_counted_and_gets_a_link_with_the_file_name_and_type()
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.Android);
        var variant = await _harness.UploadAsync(releaseId, "App.apk", FileFor("App.apk"), CpuArchitecture.Universal);

        var link = await _harness.Service.GetDownloadLinkAsync(releaseId, variant.Id);

        Assert.Contains(variant.ObjectKeyInStorage, link);
        Assert.Contains("filename=App.apk", link);
        Assert.Contains("type=application/vnd.android.package-archive", link);
        Assert.Equal(1, _harness.Application.DownloadCount);
    }

    [Fact]
    public async Task A_variant_of_another_release_cannot_be_downloaded_through_this_one()
    {
        var releaseId = await _harness.CreateReleaseAsync(TargetPlatform.Android, "1.0");
        var otherReleaseId = await _harness.CreateReleaseAsync(TargetPlatform.Android, "2.0");
        var variant = await _harness.UploadAsync(otherReleaseId, "App.apk", FileFor("App.apk"), CpuArchitecture.Universal);

        await Assert.ThrowsAsync<NotFoundException>(() => _harness.Service.GetDownloadLinkAsync(releaseId, variant.Id));
        Assert.Equal(0, _harness.Application.DownloadCount);
    }
}
