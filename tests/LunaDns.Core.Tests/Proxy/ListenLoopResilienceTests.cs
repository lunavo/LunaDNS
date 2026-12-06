using System.Net;
using System.Net.Sockets;
using LunaDns.Core.Dns;
using LunaDns.Core.Domains;
using LunaDns.Core.Net;
using LunaDns.Core.Proxy;
using LunaDns.Core.Tests.Dns;
using LunaDns.Core.Tests.Tls;
using Microsoft.Extensions.Logging;

namespace LunaDns.Core.Tests.Proxy;

/// <summary>A2: lỗi socket lạ ở vòng nghe thì log, nghỉ rồi chạy tiếp. A9: hết 256 chỗ thì trả 503, log phân biệt lỗi DoH và TCP.</summary>
public sealed class ListenLoopResilienceTests
{
    private const string Host = "store.steampowered.com";
    private static readonly IPEndPoint AnyLoopbackPort = new(IPAddress.Loopback, 0);

    /// <summary>Ném đúng <paramref name="times"/> lần rồi thôi.</summary>
    private static Action ThrowTimes(int times)
    {
        var left = times;
        return () =>
        {
            if (Interlocked.Decrement(ref left) >= 0) throw new SocketException((int)SocketError.TooManyOpenSockets);
        };
    }

    [Fact]
    public void Backoff_starts_at_50ms_doubles_and_caps_at_one_second()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(50), LoopBackoff.DelayFor(1));
        Assert.Equal(TimeSpan.FromMilliseconds(100), LoopBackoff.DelayFor(2));
        Assert.Equal(TimeSpan.FromMilliseconds(400), LoopBackoff.DelayFor(4));
        Assert.Equal(TimeSpan.FromSeconds(1), LoopBackoff.DelayFor(6));
        Assert.Equal(TimeSpan.FromSeconds(1), LoopBackoff.DelayFor(500));
    }

    [Fact]
    public async Task Backoff_wait_returns_false_when_cancelled()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        Assert.False(await LoopBackoff.WaitAsync(1, cts.Token));
    }

    [Fact]
    public async Task Stub_keeps_answering_over_udp_and_tcp_after_socket_faults()
    {
        var handler = new DnsQueryHandler(DomainCatalog.All, new FakeUpstream(), new DnsCache());
        await using var server = DohStubServer.Start(AnyLoopbackPort, handler);
        var query = TestDnsMessage.Query(Host);
        Assert.Equal(DnsRcode.NoError, DnsWire.ReadRcode(await DnsTestClient.UdpAsync(server.LocalEndPoint, query)));
        // Hai vòng (UDP và TCP) cùng dùng hook; mỗi vòng gặp lỗi ít nhất một lần ở lượt kế.
        server.FaultHook = ThrowTimes(4);

        Assert.Equal(DnsRcode.NoError, DnsWire.ReadRcode(await DnsTestClient.UdpAsync(server.LocalEndPoint, query)));
        Assert.Equal(DnsRcode.NoError, DnsWire.ReadRcode(await DnsTestClient.UdpAsync(server.LocalEndPoint, query)));
        await using var tcp = await DnsTestClient.ConnectTcpAsync(server.LocalEndPoint);
        Assert.Equal(DnsRcode.NoError, DnsWire.ReadRcode(await DnsTestClient.TcpAsync(tcp, query)));
        Assert.False(server.Completion.IsCompleted);
    }

    [Fact]
    public async Task Proxy_keeps_serving_after_accept_fault()
    {
        await using var proxy = SplitProxy.Start(new SplitProxyOptions { Domains = DomainCatalog.All, FirstPort = 0, LastPort = 0 }, new FakeConnector());
        Assert.Contains("200 OK", await ProxyTestClient.RequestAsync(proxy.Port, "GET /proxy.pac HTTP/1.1\r\nHost: x\r\n\r\n"), StringComparison.Ordinal);
        proxy.FaultHook = ThrowTimes(2);

        Assert.Contains("200 OK", await ProxyTestClient.RequestAsync(proxy.Port, "GET /proxy.pac HTTP/1.1\r\nHost: x\r\n\r\n"), StringComparison.Ordinal);
        Assert.Contains("200 OK", await ProxyTestClient.RequestAsync(proxy.Port, "GET /proxy.pac HTTP/1.1\r\nHost: x\r\n\r\n"), StringComparison.Ordinal);
        Assert.False(proxy.Completion.IsCompleted);
    }

    [Fact]
    public async Task Sni_forwarder_keeps_forwarding_after_accept_fault()
    {
        var connector = new FakeConnector();
        await using var forwarder = SniForwarder.Start(AnyLoopbackPort,
            new SniForwarderOptions { Domains = DomainCatalog.For(DomainGroup.Pubg) }, connector);
        forwarder.FaultHook = ThrowTimes(2);
        const string pubgHost = "prod-live-front.playbattlegrounds.com";

        for (var i = 0; i < 2; i++)
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            await socket.ConnectAsync(forwarder.LocalEndPoint);
            await using var stream = new NetworkStream(socket, ownsSocket: true);
            await stream.WriteAsync(TestClientHello.Build(pubgHost));
            await ProxyTestClient.WaitUntilAsync(() => connector.Calls == i + 1);
        }
        Assert.False(forwarder.Completion.IsCompleted);
    }

    [Fact]
    public async Task Connection_257_gets_503_when_all_slots_are_taken()
    {
        await using var proxy = SplitProxy.Start(new SplitProxyOptions { Domains = DomainCatalog.All, FirstPort = 0, LastPort = 0 }, new FakeConnector());
        var idle = new List<NetworkStream>();
        try
        {
            for (var i = 0; i < 256; i++) idle.Add(await ProxyTestClient.ConnectAsync(proxy.Port));
            await ProxyTestClient.WaitUntilAsync(() => proxy.ActiveConnections == 256);

            var response = await ProxyTestClient.RequestAsync(proxy.Port, "GET /proxy.pac HTTP/1.1\r\nHost: x\r\n\r\n");

            Assert.StartsWith("HTTP/1.1 503 ", response, StringComparison.Ordinal);
        }
        finally
        {
            foreach (var stream in idle) await stream.DisposeAsync();
        }
    }

    [Fact]
    public async Task Busy_rejections_are_counted_and_age_out()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        await using var proxy = SplitProxy.Start(
            new SplitProxyOptions { Domains = DomainCatalog.All, FirstPort = 0, LastPort = 0, Clock = time }, new FakeConnector());
        var idle = new List<NetworkStream>();
        try
        {
            for (var i = 0; i < 256; i++) idle.Add(await ProxyTestClient.ConnectAsync(proxy.Port));
            await ProxyTestClient.WaitUntilAsync(() => proxy.ActiveConnections == 256);
            Assert.Equal(0, proxy.Rejections.InLastMinute);

            await ProxyTestClient.RequestAsync(proxy.Port, "GET /proxy.pac HTTP/1.1\r\nHost: x\r\n\r\n");
            await ProxyTestClient.RequestAsync(proxy.Port, "GET /proxy.pac HTTP/1.1\r\nHost: x\r\n\r\n");

            Assert.Equal(2, proxy.Rejections.InLastMinute);
            Assert.Equal(time.GetUtcNow(), proxy.Rejections.Last);
            time.Advance(TimeSpan.FromSeconds(61));
            Assert.Equal(0, proxy.Rejections.InLastMinute);
            Assert.NotNull(proxy.Rejections.Last);
        }
        finally
        {
            foreach (var stream in idle) await stream.DisposeAsync();
        }
    }

    [Theory]
    [InlineData(true, "phân giải")]
    [InlineData(false, "TCP")]
    public async Task Resolve_and_tcp_failures_log_differently_but_both_return_502(bool resolveFailure, string expected)
    {
        var logger = new ListLogger<SplitProxy>();
        var connector = new FakeConnector
        {
            Connect = (_, _) => resolveFailure
                ? throw new DohException("Mọi máy chủ DoH đều lỗi.")
                : throw new IOException("Không kết nối được.", new SocketException((int)SocketError.ConnectionRefused)),
        };
        await using var proxy = SplitProxy.Start(new SplitProxyOptions { Domains = DomainCatalog.All, FirstPort = 0, LastPort = 0 }, connector, logger);

        var response = await ProxyTestClient.RequestAsync(proxy.Port, $"CONNECT {Host}:443 HTTP/1.1\r\n\r\n");

        Assert.StartsWith("HTTP/1.1 502 ", response, StringComparison.Ordinal);
        Assert.Contains(logger.Messages, m => m.Contains(expected, StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Messages, m => m.Contains(resolveFailure ? "nối được TCP" : "phân giải", StringComparison.Ordinal));
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        private readonly List<string> _messages = [];

        public List<string> Messages
        {
            get { lock (_messages) return [.. _messages]; }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_messages) _messages.Add(formatter(state, exception));
        }
    }
}
