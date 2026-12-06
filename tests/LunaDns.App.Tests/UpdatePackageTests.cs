using System.Runtime.InteropServices;
using LunaDns.App.Updates;

namespace LunaDns.App.Tests;

public sealed class UpdatePackageTests
{
    private static readonly Version V = new(0, 15, 0);

    [Theory]
    [InlineData(false, Architecture.X64, "LunaDNS-Setup-0.15.0.exe")]
    [InlineData(true, Architecture.Arm64, "LunaDNS-0.15.0-macos-arm64.dmg")]
    [InlineData(true, Architecture.X64, "LunaDNS-0.15.0-macos-x64.dmg")]
    public void Asset_name_per_platform(bool mac, Architecture arch, string expected) =>
        Assert.Equal(expected, UpdatePackage.AssetName(V, mac, arch));

    [Theory]
    [InlineData(false, Architecture.Arm64)]
    [InlineData(true, Architecture.X86)]
    public void Unsupported_combination_has_no_package(bool mac, Architecture arch) =>
        Assert.Null(UpdatePackage.AssetName(V, mac, arch));
}
