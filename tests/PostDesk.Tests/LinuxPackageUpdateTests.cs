using System.Runtime.InteropServices;
using PostDesk.Services;

namespace PostDesk.Tests;

public sealed class LinuxPackageUpdateTests
{
    [Theory]
    [InlineData("deb", Architecture.X64, "PostDesk_2.0.0-1_amd64.deb")]
    [InlineData("deb", Architecture.Arm64, "PostDesk_2.0.0-1_arm64.deb")]
    [InlineData("rpm", Architecture.X64, "PostDesk-2.0.0-1.x86_64.rpm")]
    [InlineData("rpm", Architecture.Arm64, "PostDesk-2.0.0-1.aarch64.rpm")]
    public void SelectsMatchingVerifiedPackage(string kind, Architecture architecture, string name)
    {
        var asset = new ReleaseAsset { Name = name, Digest = "sha256:" + new string('a', 64) };
        var release = new ReleaseInfo { Assets = [new ReleaseAsset { Name = name }, asset] };
        Assert.Same(asset, UpdateAssetSelector.SelectLinuxPackage(release, kind, architecture));
        asset.Digest = null;
        Assert.Null(UpdateAssetSelector.SelectLinuxPackage(release, kind, architecture));
    }
}
