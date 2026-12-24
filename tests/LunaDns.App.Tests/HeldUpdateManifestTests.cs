using LunaDns.App.Updates;
using LunaDns.Core.Updates;

namespace LunaDns.App.Tests;

public sealed class HeldUpdateManifestTests
{
    private static readonly Version V0171 = new(0, 17, 1);

    private static UpdateCheckResult Newer(Version version) =>
        new(UpdateStatus.NewerAvailable, version, null, new ReleaseManifest(version, DateTimeOffset.UnixEpoch, new Dictionary<string, ReleaseFile>()));

    [Fact]
    public void Newer_is_held_for_its_own_version_only()
    {
        var held = new HeldUpdateManifest();
        held.Record(Newer(V0171));

        Assert.Equal(V0171, held.For(V0171)!.Version);
        Assert.Null(held.For(new Version(0, 17, 2)));
    }

    /// <summary>0.17 spec 4.3: after the index is rolled back, the withdrawn version cannot be downloaded any more.</summary>
    [Fact]
    public void Up_to_date_drops_the_held_manifest()
    {
        var held = new HeldUpdateManifest();
        held.Record(Newer(V0171));

        held.Record(new UpdateCheckResult(UpdateStatus.UpToDate, new Version(0, 17, 0), null));

        Assert.Null(held.For(V0171));
    }

    [Fact]
    public void Failed_keeps_the_held_manifest()
    {
        var held = new HeldUpdateManifest();
        held.Record(Newer(V0171));

        held.Record(UpdateCheckResult.Failed);

        Assert.NotNull(held.For(V0171));
    }
}
