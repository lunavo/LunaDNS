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
    public async Task Different_ip_and_failing_tls_is_dns_not_routed()
    {
        var tls = new FakeTlsProbe { RespondAsync = (_, _, _, _) => Task.FromResult(false) };
        var report = await Make(Online(), Resolver.Fixed(OtherCdn), Resolver.Fixed(Real), Ok(), tls).CheckAsync(DnsOnly, Hosts, CancellationToken.None);
        Assert.Equal(RouteVerdict.DnsNotRouted, report.Verdict);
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
    [InlineData(false, true, null)]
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
    public async Task Stuck_proxy_is_busy_after_the_eight_second_budget()
    {
        var time = new FakeTimeProvider();
        var tunnel = new Tunnel(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new ProxyTunnelResult(ProxyTunnelOutcome.Established);
        });
        var task = Make(Online(), Resolver.Fixed(Real), Resolver.Fixed(Real), tunnel, time: time).CheckAsync(ProxyOnly, Hosts, CancellationToken.None);
        await time.AdvanceUntilAsync(task, TimeSpan.FromSeconds(1));
        Assert.Equal(RouteVerdict.ProxyBusy, (await task).Verdict);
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
