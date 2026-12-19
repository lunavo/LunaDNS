using LunaDns.App.NetworkProfiles;
using LunaDns.Core.Features;
using LunaDns.Core.Probing;

namespace LunaDns.App.Tests.NetworkProfiles;

public sealed class NetworkCheckTests
{
    private static IReadOnlyList<ProbeResult> All(ProbeVerdict verdict) =>
        [.. ProbeTargets.Steam.Select(h => new ProbeResult(h, verdict, [], [], false))];

    private static FeatureStatus Status(bool dns, bool sni) => new(dns, sni, false, sni ? 18080 : null, 0);

    [Theory]
    // Ok: đạt với mọi công tắc
    [InlineData(ProbeVerdict.Ok, false, false, "Passes", ProbeRemedies.None)]
    [InlineData(ProbeVerdict.Ok, true, false, "Passes", ProbeRemedies.None)]
    [InlineData(ProbeVerdict.Ok, false, true, "Passes", ProbeRemedies.None)]
    [InlineData(ProbeVerdict.Ok, true, true, "Passes", ProbeRemedies.None)]
    // SniFiltered: đạt khi Proxy SNI bật (không đòi Định tuyến DNS); tắt thì cần bật theo ProbeAdvisor
    [InlineData(ProbeVerdict.SniFiltered, false, false, "NeedsFeatures", ProbeRemedies.DnsRouting | ProbeRemedies.SniProxy)]
    [InlineData(ProbeVerdict.SniFiltered, true, false, "NeedsFeatures", ProbeRemedies.SniProxy)]
    [InlineData(ProbeVerdict.SniFiltered, false, true, "Passes", ProbeRemedies.None)]
    [InlineData(ProbeVerdict.SniFiltered, true, true, "Passes", ProbeRemedies.None)]
    // DnsPoisoned: Định tuyến DNS tắt thì cần bật; đang bật mà vẫn bị đè (VPN/hosts) thì bị chặn
    [InlineData(ProbeVerdict.DnsPoisoned, false, false, "NeedsFeatures", ProbeRemedies.DnsRouting)]
    [InlineData(ProbeVerdict.DnsPoisoned, true, false, "Blocked", ProbeRemedies.None)]
    [InlineData(ProbeVerdict.DnsPoisoned, false, true, "NeedsFeatures", ProbeRemedies.DnsRouting)]
    [InlineData(ProbeVerdict.DnsPoisoned, true, true, "Blocked", ProbeRemedies.None)]
    // Unreachable: luôn bị chặn
    [InlineData(ProbeVerdict.Unreachable, false, false, "Blocked", ProbeRemedies.None)]
    [InlineData(ProbeVerdict.Unreachable, true, false, "Blocked", ProbeRemedies.None)]
    [InlineData(ProbeVerdict.Unreachable, false, true, "Blocked", ProbeRemedies.None)]
    [InlineData(ProbeVerdict.Unreachable, true, true, "Blocked", ProbeRemedies.None)]
    public void Classify_table(ProbeVerdict verdict, bool dns, bool sni, string kind, ProbeRemedies missing)
    {
        var check = NetworkCheck.Classify(All(verdict), Status(dns, sni));

        Assert.Equal(Enum.Parse<NetworkCheckKind>(kind), check.Kind);
        Assert.Equal(missing, check.Missing);
    }

    [Fact]
    public void Without_steam_hosts_is_not_applicable()
    {
        var check = NetworkCheck.Classify([new ProbeResult("www.reddit.com", ProbeVerdict.Unreachable, [], [], false)], Status(false, false));

        Assert.Equal(NetworkCheckKind.NotApplicable, check.Kind);
        Assert.Equal(NetworkCheckKind.NotApplicable, NetworkCheck.Classify([], Status(true, true)).Kind);
    }

    [Fact]
    public void Unreachable_host_wins_over_hosts_that_only_need_a_switch()
    {
        IReadOnlyList<ProbeResult> results =
        [
            new(ProbeTargets.Steam[0], ProbeVerdict.SniFiltered, [], [], false),
            new(ProbeTargets.Steam[1], ProbeVerdict.Unreachable, [], [], false),
        ];

        Assert.Equal(NetworkCheckKind.Blocked, NetworkCheck.Classify(results, Status(false, false)).Kind);
    }

    [Fact]
    public void Mixed_needs_combine_and_non_steam_hosts_are_ignored()
    {
        IReadOnlyList<ProbeResult> results =
        [
            new(ProbeTargets.Steam[0], ProbeVerdict.DnsPoisoned, [], [], false),
            new(ProbeTargets.Steam[1], ProbeVerdict.Ok, [], [], false),
            new("www.reddit.com", ProbeVerdict.Unreachable, [], [], false),
        ];

        var check = NetworkCheck.Classify(results, Status(false, true));

        Assert.Equal(NetworkCheckKind.NeedsFeatures, check.Kind);
        Assert.Equal(ProbeRemedies.DnsRouting, check.Missing);
    }
}
