using System.Runtime.InteropServices;

namespace LunaDns.App.Updates;

/// <summary>Tên asset trên Release theo nền tảng (spec 0.15.0). null: tổ hợp không phát hành (vd. Windows arm64).</summary>
internal static class UpdatePackage
{
    public static string? AssetName(Version version, bool mac, Architecture arch)
    {
        ArgumentNullException.ThrowIfNull(version);
        var v = $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";
        return (mac, arch) switch
        {
            (false, Architecture.X64) => $"LunaDNS-Setup-{v}.exe",
            (true, Architecture.Arm64) => $"LunaDNS-{v}-macos-arm64.dmg",
            (true, Architecture.X64) => $"LunaDNS-{v}-macos-x64.dmg",
            _ => null,
        };
    }
}
