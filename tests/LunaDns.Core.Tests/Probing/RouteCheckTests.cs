using System.Net;
using LunaDns.Core.Dns;
using LunaDns.Core.Probing;
using Microsoft.Extensions.Time.Testing;

namespace LunaDns.Core.Tests.Probing;

public sealed class RouteCheckTests
{
    private static readonly IPAddress Real = IPAddress.Parse("23.1.2.3");
    private static readonly IPAddress OtherCdn = IPAddress.Parse("23.9.9.9");
    private static readonly string[] Hosts = ["store.steampowered.com", "steamcommunity.com"];

    private sealed class Resolver(Func<string, CancellationToken, Task<IReadOnlyList<IPAddress>>> resolve) : IHostResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken ct) => resolve(host, ct);
        public static Resolver Fixed(params IPAddress[] a) => new((_, _) => Task.FromResult<IReadOnlyList<IPAddress>>(a));
    }

    private sealed class Conn(Func<CancellationToken, Task<ConnectivityState>> check) : IConnectivityCheck
    {
        public int Calls;
        public Task<ConnectivityState> CheckAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return check(ct);
        }
    }

    private sealed class Tunnel(Func<int, string, CancellationToken, Task<ProxyTunnelResult>> probe) : IProxyTunnel
    {
        public int Calls;
        public Task<ProxyTunnelResult> ProbeAsync(int port, string host, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return probe(port, host, ct);
        }
    }

    private static Conn Online() => new(_ => Task.FromResult(ConnectivityState.Online));

    private static Tunnel Ok() => new((_, _, _) => Task.FromResult(new ProxyTunnelResult(ProxyTunnelOutcome.Established)));

    private static RouteCheck Make(IConnectivityCheck conn, IHostResolver system, IHostResolver doh, IProxyTunnel tunnel,
        FakeTlsProbe? tls = null, TimeProvider? time = null) =>
        new(conn, system, doh, tls ?? new FakeTlsProbe(), tunnel, time);

    private static readonly RouteFeatures Both = new(true, true, 18080);
    private static readonly RouteFeatures DnsOnly = new(true, false, null);
    private static readonly RouteFeatures ProxyOnly = new(false, true, 18080);

    [Fact]
    public async Task Dns_matches_doh_and_proxy_handshakes_is_through()
    {
        var tunnel = Ok();
        var report = await Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), tunnel).CheckAsync(Both, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.Through, report.Verdict);
        Assert.Equal(2, report.Hosts.Count);
        Assert.Equal(2, tunnel.Calls);
    }

    [Fact]
    public async Task Proxy_gets_the_configured_port_and_real_host()
    {
        var seen = new List<(int, string)>();
        var tunnel = new Tunnel((p, h, _) =>
        {
            lock (seen) seen.Add((p, h));
            return Task.FromResult(new ProxyTunnelResult(ProxyTunnelOutcome.Established));
        });
        await Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), tunnel).CheckAsync(ProxyOnly, Hosts, CancellationToken.None);
        Assert.Equal(Hosts.Select(h => (18080, h)).OrderBy(x => x.Item2), seen.OrderBy(x => x.Item2));
    }

    [Fact]
    public async Task System_resolver_returning_a_block_ip_is_dns_not_routed()
    {
        var report = await Make(Online(), Resolver.Fixed(IPAddress.Parse("192.168.1.1")), Resolver.Fixed(Real), Ok())
            .CheckAsync(DnsOnly, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.DnsNotRouted, report.Verdict);
    }

    [Fact]
    public async Task System_resolver_empty_is_dns_not_routed()
    {
        var report = await Make(Online(), Resolver.Fixed(), Resolver.Fixed(Real), Ok()).CheckAsync(DnsOnly, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.DnsNotRouted, report.Verdict);
    }

    [Fact]
    public async Task Cdn_difference_with_working_tls_is_through()
    {
        var report = await Make(Online(), Resolver.Fixed(OtherCdn), Resolver.Fixed(Real), Ok()).CheckAsync(DnsOnly, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.Through, report.Verdict);
    }

    [Fact]
    public async Task Different_ip_where_only_the_doh_ip_handshakes_is_dns_not_routed()
    {
        var tls = new FakeTlsProbe { RespondAsync = (a, _, _, _) => Task.FromResult(a.Equals(Real)) };
        var report = await Make(Online(), Resolver.Fixed(OtherCdn), Resolver.Fixed(Real), Ok(), tls).CheckAsync(Both, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.DnsNotRouted, report.Verdict);
    }

    [Fact]
    public async Task Different_ip_on_sni_filtered_network_is_not_dns_not_routed()
    {
        // Mạng lọc SNI: bắt tay không cắt gói luôn hỏng, CDN xoay nên IP hệ thống lệch IP DoH. Không được đổ cho VPN/hosts.
        var tls = new FakeTlsProbe { RespondAsync = (_, _, split, _) => Task.FromResult(split) };
        var report = await Make(Online(), Resolver.Fixed(OtherCdn), Resolver.Fixed(Real), Ok(), tls).CheckAsync(Both, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.Through, report.Verdict);
    }

    [Fact]
    public async Task Different_ip_with_no_handshake_anywhere_is_inconclusive_not_dns_not_routed()
    {
        var tls = new FakeTlsProbe { RespondAsync = (_, _, _, _) => Task.FromResult(false) };
        var report = await Make(Online(), Resolver.Fixed(OtherCdn), Resolver.Fixed(Real), Ok(), tls).CheckAsync(Both, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.Through, report.Verdict);
    }

    [Fact]
    public async Task Doh_failure_is_not_dns_not_routed()
    {
        var doh = new Resolver((_, _) => throw new DohException("doh down"));
        var tls = new FakeTlsProbe { RespondAsync = (_, _, split, _) => Task.FromResult(split) };
        var report = await Make(Online(), Resolver.Fixed(OtherCdn), doh, Ok(), tls).CheckAsync(Both, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.Through, report.Verdict);
    }

    [Fact]
    public async Task Doh_hanging_is_not_dns_not_routed()
    {
        var time = new FakeTimeProvider();
        var doh = new Resolver(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return [Real];
        });
        var task = Make(Online(), Resolver.Fixed(OtherCdn), doh, Ok(), time: time).CheckAsync(Both, Hosts, CancellationToken.None);
        await time.AdvanceUntilAsync(task, TimeSpan.FromSeconds(1));
        Assert.Equal(RouteVerdict.Through, (await task).Verdict);
    }

    [Fact]
    public async Task Dns_only_with_plain_tls_failing_needs_sni_proxy()
    {
        var tls = new FakeTlsProbe { RespondAsync = (_, _, split, _) => Task.FromResult(split) };
        var report = await Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), Ok(), tls).CheckAsync(DnsOnly, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.NeedsSniProxy, report.Verdict);
        Assert.Contains(tls.Calls, c => !c.Split && c.Address.Equals(Real));
    }

    [Fact]
    public async Task Dns_only_with_plain_tls_hanging_needs_sni_proxy()
    {
        var time = new FakeTimeProvider();
        var tls = new FakeTlsProbe
        {
            RespondAsync = async (_, _, _, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return true;
            },
        };
        var task = Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), Ok(), tls, time).CheckAsync(DnsOnly, Hosts, CancellationToken.None);
        await time.AdvanceUntilAsync(task, TimeSpan.FromSeconds(1));
        Assert.Equal(RouteVerdict.NeedsSniProxy, (await task).Verdict);
    }

    [Fact]
    public async Task Dns_only_with_plain_tls_ok_is_through()
    {
        var tls = new FakeTlsProbe();
        var report = await Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), Ok(), tls).CheckAsync(DnsOnly, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.Through, report.Verdict);
        Assert.All(tls.Calls, c => Assert.False(c.Split));
    }

    [Fact]
    public async Task Both_on_does_not_require_plain_tls()
    {
        var tls = new FakeTlsProbe { RespondAsync = (_, _, split, _) => Task.FromResult(split) };
        var report = await Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), Ok(), tls).CheckAsync(Both, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.Through, report.Verdict);
        Assert.DoesNotContain(tls.Calls, c => !c.Split);
    }

    [Fact]
    public async Task Proxy_on_without_port_still_checks_dns_and_marks_proxy_unverified()
    {
        var tunnel = Ok();
        var features = new RouteFeatures(true, true, null);
        var bad = await Make(Online(), Resolver.Fixed(IPAddress.Parse("192.168.1.1")), Resolver.Fixed(Real), tunnel)
            .CheckAsync(features, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.DnsNotRouted, bad.Verdict);

        var tls = new FakeTlsProbe { RespondAsync = (_, _, split, _) => Task.FromResult(split) };
        var good = await Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), tunnel, tls).CheckAsync(features, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.ProxyUnverified, good.Verdict);
        Assert.Equal(0, tunnel.Calls);
    }

    [Fact]
    public async Task Proxy_only_without_port_is_proxy_unverified()
    {
        var report = await Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), Ok())
            .CheckAsync(new RouteFeatures(false, true, null), Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.ProxyUnverified, report.Verdict);
    }

    [Fact]
    public async Task Proxy_runs_alongside_the_dns_step()
    {
        var release = new TaskCompletionSource<IReadOnlyList<IPAddress>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tunnel = Ok();
        var task = Make(Online(), new Resolver((_, _) => release.Task), Resolver.Fixed(Real), tunnel).CheckAsync(Both, Hosts, CancellationToken.None);
        await Eventually.TrueAsync(() => tunnel.Calls == 2);
        release.SetResult([Real]);
        Assert.Equal(RouteVerdict.Through, (await task).Verdict);
    }

    [Fact]
    public async Task Report_is_stamped_with_the_check_time()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-12-06T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var report = await Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), Ok(), time: time).CheckAsync(Both, Hosts, CancellationToken.None);
        Assert.Equal(time.GetUtcNow(), report.CheckedAt);
    }

    [Fact]
    public async Task Proxy_503_is_busy()
    {
        var tunnel = new Tunnel((_, _, _) => Task.FromResult(new ProxyTunnelResult(ProxyTunnelOutcome.Busy, "503")));
        var report = await Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), tunnel).CheckAsync(ProxyOnly, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.ProxyBusy, report.Verdict);
    }

    [Fact]
    public async Task Proxy_failure_is_failed_and_beats_busy()
    {
        var tunnel = new Tunnel((_, h, _) => Task.FromResult(new ProxyTunnelResult(
            h == Hosts[0] ? ProxyTunnelOutcome.Failed : ProxyTunnelOutcome.Busy, "x")));
        var report = await Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), tunnel).CheckAsync(ProxyOnly, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.ProxyFailed, report.Verdict);
    }

    [Theory]
    [InlineData(ConnectivityState.Offline)]
    [InlineData(ConnectivityState.Portal)]
    public async Task Not_online_skips_dns_and_proxy(ConnectivityState state)
    {
        var tunnel = Ok();
        var dnsCalls = 0;
        var system = new Resolver((_, _) =>
        {
            Interlocked.Increment(ref dnsCalls);
            return Task.FromResult<IReadOnlyList<IPAddress>>([Real]);
        });
        var report = await Make(new Conn(_ => Task.FromResult(state)), system, Resolver.Fixed(Real), tunnel)
            .CheckAsync(Both, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.NotOnline, report.Verdict);
        Assert.Equal(0, tunnel.Calls);
        Assert.Equal(0, dnsCalls);
    }

    [Theory]
    [InlineData(false, false, null)]
    [InlineData(false, false, 18080)]
    public async Task No_feature_on_is_not_applicable_and_makes_no_calls(bool dns, bool proxy, int? port)
    {
        var conn = Online();
        var report = await Make(conn, Resolver.Fixed(Real), Resolver.Fixed(Real), Ok())
            .CheckAsync(new RouteFeatures(dns, proxy, port), Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.NotApplicable, report.Verdict);
        Assert.Equal(0, conn.Calls);
    }

    [Fact]
    public async Task Empty_host_list_is_not_applicable()
    {
        var report = await Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), Ok()).CheckAsync(Both, [], CancellationToken.None);
        Assert.Equal(RouteVerdict.NotApplicable, report.Verdict);
    }

    [Fact]
    public async Task Stuck_proxy_is_failed_after_the_eight_second_budget()
    {
        var time = new FakeTimeProvider();
        var tunnel = new Tunnel(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new ProxyTunnelResult(ProxyTunnelOutcome.Established);
        });
        var task = Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), tunnel, time: time).CheckAsync(ProxyOnly, Hosts, CancellationToken.None);
        await time.AdvanceUntilAsync(task, TimeSpan.FromSeconds(1));
        Assert.Equal(RouteVerdict.ProxyFailed, (await task).Verdict);
    }

    [Fact]
    public async Task Stuck_system_resolver_is_dns_not_routed_after_the_budget()
    {
        var time = new FakeTimeProvider();
        var system = new Resolver(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return [Real];
        });
        var task = Make(Online(), system, Resolver.Fixed(Real), Ok(), time: time).CheckAsync(DnsOnly, Hosts, CancellationToken.None);
        await time.AdvanceUntilAsync(task, TimeSpan.FromSeconds(1));
        Assert.Equal(RouteVerdict.DnsNotRouted, (await task).Verdict);
    }

    [Fact]
    public async Task Caller_cancellation_throws()
    {
        using var cts = new CancellationTokenSource();
        var tunnel = new Tunnel(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new ProxyTunnelResult(ProxyTunnelOutcome.Established);
        });
        var task = Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), tunnel).CheckAsync(ProxyOnly, Hosts, cts.Token);
        await Eventually.TrueAsync(() => tunnel.Calls == 2);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }
}
