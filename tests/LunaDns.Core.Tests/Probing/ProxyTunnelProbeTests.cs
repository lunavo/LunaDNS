using System.Net;
using System.Net.Sockets;
using System.Text;
using LunaDns.Core.Probing;

namespace LunaDns.Core.Tests.Probing;

public sealed class ProxyTunnelProbeTests
{
    /// <summary>Proxy giả trên 127.0.0.1: đọc yêu cầu CONNECT rồi chạy <paramref name="serve"/>.</summary>
    private static async Task<ProxyTunnelResult> RunAsync(Func<NetworkStream, Task> serve, TimeSpan? reply = null)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var buf = new byte[1024];
            var read = await stream.ReadAsync(buf);
            Assert.StartsWith("CONNECT store.steampowered.com:443", Encoding.ASCII.GetString(buf, 0, read));
            await serve(stream);
        });
        var result = await new ProxyTunnelProbe(reply).ProbeAsync(port, "store.steampowered.com", CancellationToken.None);
        listener.Stop();
        try { await server; } catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException) { }
        return result;
    }

    private static Task Reply(NetworkStream s, string line) => s.WriteAsync(Encoding.ASCII.GetBytes($"{line}\r\n\r\n")).AsTask();

    [Fact]
    public async Task Status_503_is_busy()
    {
        var r = await RunAsync(s => Reply(s, "HTTP/1.1 503 Service Unavailable"));
        Assert.Equal(ProxyTunnelOutcome.Busy, r.Outcome);
    }

    [Fact]
    public async Task Status_502_and_403_are_failed()
    {
        Assert.Equal(ProxyTunnelOutcome.Failed, (await RunAsync(s => Reply(s, "HTTP/1.1 502 Bad Gateway"))).Outcome);
        Assert.Equal(ProxyTunnelOutcome.Failed, (await RunAsync(s => Reply(s, "HTTP/1.1 403 Forbidden"))).Outcome);
    }

    [Fact]
    public async Task Silent_proxy_after_accepting_is_failed_not_busy()
    {
        var r = await RunAsync(s => Task.Delay(1500), TimeSpan.FromMilliseconds(200));
        Assert.Equal(ProxyTunnelOutcome.Failed, r.Outcome);
    }

    [Fact]
    public void Default_reply_wait_outlasts_the_proxy_upstream_connect()
    {
        // Proxy chờ DoH + nối upstream trong SplitProxy.UpstreamConnectTimeout rồi mới trả 502; probe phải chờ lâu hơn thế.
        Assert.True(ProxyTunnelProbe.DefaultReplyTimeout > LunaDns.Core.Proxy.SplitProxy.UpstreamConnectTimeout);
        Assert.True(ProxyTunnelProbe.DefaultReplyTimeout < RouteCheck.DefaultBudget);
    }

    [Fact]
    public async Task Established_200_then_garbage_instead_of_tls_is_failed()
    {
        var r = await RunAsync(async s =>
        {
            await Reply(s, "HTTP/1.1 200 Connection Established");
            await s.WriteAsync(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 });
            await Task.Delay(200);
        });
        Assert.Equal(ProxyTunnelOutcome.Failed, r.Outcome);
    }

    [Fact]
    public async Task Nothing_listening_is_failed()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        var r = await new ProxyTunnelProbe().ProbeAsync(port, "store.steampowered.com", CancellationToken.None);
        Assert.Equal(ProxyTunnelOutcome.Failed, r.Outcome);
    }
}
