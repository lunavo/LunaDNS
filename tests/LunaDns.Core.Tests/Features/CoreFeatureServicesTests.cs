using LunaDns.Core.Domains;
using System.Net;
using System.Net.Sockets;
using LunaDns.Core.Dns;
using LunaDns.Core.Features;
using LunaDns.Core.Proxy;
using LunaDns.Core.Tests.Dns;

namespace LunaDns.Core.Tests.Features;

public sealed class CoreFeatureServicesTests
{
    private static readonly IPEndPoint AnyLoopbackPort = new(IPAddress.Loopback, 0);

    private static CoreFeatureServices Create() =>
        new(() => DohServer.Defaults, dnsEndPoint: AnyLoopbackPort, pubgEndPoint: AnyLoopbackPort);

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>
    /// <see cref="FreePort"/> rồi mở dịch vụ trên cổng đó có race: giữa lúc nhả và lúc bind, test chạy song song (UDP/TCP cổng 0)
    /// có thể lấy đúng số đó — Windows báo AccessDenied khi socket kia giữ độc quyền, và stub còn cần cả UDP lẫn TCP cùng số.
    /// Thử lại với cổng mới khi cổng bị chiếm.
    /// </summary>
    private static (T Service, int Port) StartOnFreePort<T>(Func<int, T> start)
    {
        for (var attempt = 1; ; attempt++)
        {
            var port = FreePort();
            try
            {
                return (start(port), port);
            }
            catch (Exception ex) when (attempt < 10 && IsPortTaken(ex))
            {
            }
        }
    }

    private static bool IsPortTaken(Exception ex) =>
        ex is DnsStubException { Error: DnsStubError.PortInUse or DnsStubError.AccessDenied }
            or SplitProxyException { Error: ProxyStartError.PortInUse or ProxyStartError.AccessDenied };

    [Fact]
    public async Task Dns_stub_runs_until_disposed()
    {
        var stub = Create().StartDnsStub(FeatureDomains.Routed(new DomainSelection()));
        Assert.False(stub.Completion.IsCompleted);

        await stub.DisposeAsync();

        await stub.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Sni_proxy_on_fixed_port_uses_exactly_that_port()
    {
        var (proxy, port) = StartOnFreePort(p => Create().StartSniProxy(FeatureDomains.Routed(new DomainSelection()), p, FeatureTuning.Default));
        await using var _ = proxy;

        Assert.Equal(port, proxy.Port);
        Assert.Equal(new Uri($"http://127.0.0.1:{port}/proxy.pac"), proxy.PacUrl);
        Assert.Equal(0, proxy.ActiveConnections);
    }

    [Fact]
    public async Task Sni_proxy_without_port_binds_in_default_range()
    {
        await using var proxy = Create().StartSniProxy(FeatureDomains.Routed(new DomainSelection()), null, FeatureTuning.Default);

        Assert.InRange(proxy.Port, 18080, 18090);
    }

    [Fact]
    public async Task Pubg_forwarder_runs_until_disposed()
    {
        var forwarder = Create().StartPubgForwarder(FeatureDomains.Pubg, FeatureTuning.Default);
        Assert.False(forwarder.Completion.IsCompleted);

        await forwarder.DisposeAsync();

        await forwarder.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }
    [Fact]
    public async Task Dns_stub_swaps_doh_live_on_same_port_and_retires_old_client()
    {
        var servers = DohServer.Defaults;
        var created = new List<(DohClient Client, FakeHttpHandler Handler)>();
        var (stub, port) = StartOnFreePort(p =>
        {
            created.Clear(); // lần bind hỏng trước đã tạo DohClient
            return new CoreFeatureServices(() => servers, dnsEndPoint: new IPEndPoint(IPAddress.Loopback, p),
                dohFactory: s =>
                {
                    var handler = new FakeHttpHandler((request, _) =>
                    {
                        return Task.FromResult(FakeHttpHandler.DnsMessage(TestDnsMessage.Response("store.steampowered.com", 0, 300)));
                    });
                    var client = new DohClient(handler, s);
                    created.Add((client, handler));
                    return client;
                }).StartDnsStub(FeatureDomains.Routed(new DomainSelection()));
        });
        try
        {
            await AskAsync(port);
            Assert.Single(created);
            Assert.Single(created[0].Handler.Requests);

            servers = [DohServer.Quad9];
            Assert.True(stub.TryApplyTuning(FeatureTuning.Default));
            var answer = await AskAsync(port);

            Assert.Equal(DnsRcode.NoError, DnsWire.ReadRcode(answer));
            Assert.Equal(2, created.Count);
            Assert.Single(created[0].Handler.Requests); // truy vấn kế tiếp không còn tới client cũ (cache cũng đã xoá)
            Assert.Single(created[1].Handler.Requests);
            Assert.False(stub.Completion.IsCompleted);
        }
        finally
        {
            await stub.DisposeAsync();
        }
    }

    [Fact]
    public async Task Dns_stub_keeps_doh_client_and_cache_when_only_tuning_changes()
    {
        IReadOnlyList<DohServer> servers = [DohServer.Cloudflare, DohServer.Google];
        var created = new List<FakeHttpHandler>();
        var (stub, port) = StartOnFreePort(p =>
        {
            created.Clear(); // lần bind hỏng trước đã tạo DohClient
            return new CoreFeatureServices(() => servers, dnsEndPoint: new IPEndPoint(IPAddress.Loopback, p),
                dohFactory: s =>
                {
                    var handler = new FakeHttpHandler((_, _) =>
                        Task.FromResult(FakeHttpHandler.DnsMessage(TestDnsMessage.Response("store.steampowered.com", 0, 300))));
                    created.Add(handler);
                    return new DohClient(handler, s);
                }).StartDnsStub(FeatureDomains.Routed(new DomainSelection()));
        });
        try
        {
            await AskAsync(port);

            // Danh sách mới nhưng cùng endpoint/bootstrap (vd dựng lại từ settings khi chỉ đổi điểm cắt/độ trễ).
            servers = [DohServer.Cloudflare with { }, DohServer.Google with { BootstrapAddresses = [.. DohServer.Google.BootstrapAddresses] }];
            Assert.True(stub.TryApplyTuning(new FeatureTuning(new LunaDns.Core.Tls.HelloSplit(LunaDns.Core.Tls.SplitMode.MidSni),
                TimeSpan.FromMilliseconds(3))));
            await AskAsync(port);

            Assert.Single(created);
            Assert.Single(created[0].Requests); // lần hai trúng cache: cache không bị xoá

            servers = [DohServer.Cloudflare, DohServer.Google with { BootstrapAddresses = [IPAddress.Parse("8.8.8.8")] }];
            Assert.True(stub.TryApplyTuning(FeatureTuning.Default));
            Assert.Equal(2, created.Count);
        }
        finally
        {
            await stub.DisposeAsync();
        }
    }

    [Fact]
    public async Task Sni_proxy_applies_tuning_live_on_same_port()
    {
        var (proxy, port) = StartOnFreePort(p => Create().StartSniProxy(FeatureDomains.Routed(new DomainSelection()), p, FeatureTuning.Default));
        await using var _ = proxy;

        Assert.True(proxy.TryApplyTuning(new FeatureTuning(new LunaDns.Core.Tls.HelloSplit(LunaDns.Core.Tls.SplitMode.MidSni), TimeSpan.FromMilliseconds(3))));

        Assert.Equal(port, proxy.Port);
    }

    private static async Task<byte[]> AskAsync(int port)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        await udp.SendAsync(TestDnsMessage.Query("store.steampowered.com"), new IPEndPoint(IPAddress.Loopback, port));
        return (await udp.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(5))).Buffer;
    }
}
