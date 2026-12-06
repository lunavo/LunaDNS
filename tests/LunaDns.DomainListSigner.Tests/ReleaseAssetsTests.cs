using System.Security.Cryptography;
using LunaDns.DomainListSigner;

namespace LunaDns.DomainListSigner.Tests;

public sealed class ReleaseAssetsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lunadns-sign-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Put(string name, string content)
    {
        File.WriteAllText(Path.Combine(_dir, name), content);
        return $"{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(_dir, name)))).ToLowerInvariant()}  {name}";
    }

    private void Complete(string v = "0.15.0")
    {
        File.WriteAllLines(Path.Combine(_dir, "SHA256SUMS.txt"), [Put($"LunaDNS-Setup-{v}.exe", "setup"), Put($"LunaDNS-{v}-portable.zip", "zip")]);
        File.WriteAllLines(Path.Combine(_dir, "SHA256SUMS-macos.txt"), [Put($"LunaDNS-{v}-macos-arm64.dmg", "arm"), Put($"LunaDNS-{v}-macos-x64.dmg", "x64")]);
    }

    [Fact]
    public void Complete_release_collects_every_listed_file()
    {
        Complete();
        var (files, errors) = ReleaseAssets.Collect(_dir, "0.15.0");
        Assert.Empty(errors);
        Assert.Equal(4, files.Count);
        Assert.Equal(5, files["LunaDNS-Setup-0.15.0.exe"].Size);
    }

    [Fact]
    public void File_changed_after_sums_is_an_error()
    {
        Complete();
        File.WriteAllText(Path.Combine(_dir, "LunaDNS-Setup-0.15.0.exe"), "evil");
        Assert.Contains(ReleaseAssets.Collect(_dir, "0.15.0").Errors, e => e.Contains("LunaDNS-Setup-0.15.0.exe", StringComparison.Ordinal));
    }

    [Fact]
    public void Missing_dmg_is_an_error()
    {
        Complete();
        File.WriteAllLines(Path.Combine(_dir, "SHA256SUMS-macos.txt"), [Put("LunaDNS-0.15.0-macos-arm64.dmg", "arm")]);
        Assert.Contains(ReleaseAssets.Collect(_dir, "0.15.0").Errors, e => e.Contains("macos-x64", StringComparison.Ordinal));
    }

    [Fact]
    public void Wrong_version_in_names_is_an_error() =>
        Assert.NotEmpty(Collect("0.14.1", "0.15.0"));

    [Fact]
    public void Missing_sums_file_is_an_error() =>
        Assert.NotEmpty(ReleaseAssets.Collect(_dir, "0.15.0").Errors);

    private IReadOnlyList<string> Collect(string built, string asked)
    {
        Complete(built);
        return ReleaseAssets.Collect(_dir, asked).Errors;
    }
}
