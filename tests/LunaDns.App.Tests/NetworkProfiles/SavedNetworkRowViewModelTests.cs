using LunaDns.App.NetworkProfiles;
using LunaDns.Core.Dns;
using LunaDns.Core.Probing;
using LunaDns.Core.Settings;
using LunaDns.Core.Tls;

namespace LunaDns.App.Tests.NetworkProfiles;

public sealed class SavedNetworkRowViewModelTests
{
    private static readonly DateTimeOffset Seen = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    private static NetworkProfile Profile(bool stale = false) =>
        new("id-1", false, "Wi-Fi · 192.168.1.1", DohProvider.Google, new TuneCandidate(new HelloSplit(SplitMode.MidSni, Records: true), 10), Seen, Seen, stale);

    [Fact]
    public void Row_shows_label_last_use_doh_and_split()
    {
        var row = new SavedNetworkRowViewModel(Profile(), _ => { }, _ => { });

        Assert.Equal("Wi-Fi · 192.168.1.1", row.Label);
        Assert.Contains("Google", row.Detail, StringComparison.Ordinal);
        Assert.Contains(Seen.ToLocalTime().ToString("dd/MM", System.Globalization.CultureInfo.InvariantCulture), row.Detail, StringComparison.Ordinal);
        Assert.Contains("10 ms", row.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("kiểm lại", row.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Stale_profile_is_marked()
    {
        var row = new SavedNetworkRowViewModel(Profile(stale: true), _ => { }, _ => { });

        Assert.Contains("kiểm lại", row.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Forget_command_passes_the_profile_id()
    {
        string? forgotten = null;
        var row = new SavedNetworkRowViewModel(Profile(), id => forgotten = id, _ => { });

        row.ForgetCommand.Execute(null);

        Assert.Equal("id-1", forgotten);
    }
}
