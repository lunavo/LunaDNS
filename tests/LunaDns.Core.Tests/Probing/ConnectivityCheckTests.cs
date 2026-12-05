using System.Net;
using System.Net.Sockets;
using LunaDns.Core.Probing;
using Microsoft.Extensions.Time.Testing;

namespace LunaDns.Core.Tests.Probing;

public sealed class ConnectivityCheckTests
{
    private sealed class FakeHandler(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request.RequestUri!));
    }

    private static HttpResponseMessage Ok(string body = "") => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static HttpResponseMessage Redirect() => new(HttpStatusCode.Found) { Headers = { Location = new Uri("http://login.portal.example/") } };

    private static HttpResponseMessage Right(Uri uri) => uri.Host switch
    {
        "www.msftconnecttest.com" => Ok("Microsoft Connect Test"),
        "connectivitycheck.gstatic.com" => new HttpResponseMessage(HttpStatusCode.NoContent),
        _ => Ok("<HTML><HEAD><TITLE>Success</TITLE></HEAD><BODY>Success</BODY></HTML>"),
    };

    private static Task<ConnectivityState> Run(Func<Uri, HttpResponseMessage> respond) =>
        new ConnectivityCheck(new FakeHandler(respond)).CheckAsync(CancellationToken.None);

    [Fact]
    public async Task All_probes_right_is_online() => Assert.Equal(ConnectivityState.Online, await Run(Right));

    [Fact]
    public async Task One_right_probe_is_enough_when_the_others_are_blocked_or_redirected()
    {
        var state = await Run(uri => uri.Host switch
        {
            "www.msftconnecttest.com" => throw new HttpRequestException("pi-hole"),
            "connectivitycheck.gstatic.com" => Redirect(),
            _ => Right(uri),
        });

        Assert.Equal(ConnectivityState.Online, state);
    }

    [Fact]
    public async Task Every_probe_redirected_is_portal() => Assert.Equal(ConnectivityState.Portal, await Run(_ => Redirect()));

    [Fact]
    public async Task Unexpected_content_everywhere_is_portal()
    {
        var state = await Run(uri => uri.Host == "connectivitycheck.gstatic.com" ? Ok("<html>login</html>") : Ok("<html>Please sign in</html>"));

        Assert.Equal(ConnectivityState.Portal, state);
    }

    [Fact]
    public async Task Every_probe_failing_to_connect_is_offline() =>
        Assert.Equal(ConnectivityState.Offline, await Run(_ => throw new HttpRequestException("no route")));

    [Fact]
    public async Task Redirect_on_some_and_connect_failure_on_others_is_portal()
    {
        var state = await Run(uri => uri.Host == "captive.apple.com" ? Redirect() : throw new HttpRequestException("down"));

        Assert.Equal(ConnectivityState.Portal, state);
    }

    [Fact]
    public async Task Proxy_authentication_required_is_a_failure_not_a_portal() =>
        Assert.Equal(ConnectivityState.Offline, await Run(_ => new HttpResponseMessage(HttpStatusCode.ProxyAuthenticationRequired)));

    private static readonly IPAddress V4 = IPAddress.Parse("203.0.113.10");
    private static readonly IPAddress V6 = IPAddress.Parse("2001:db8::10");

    private static Func<string, CancellationToken, Task<IPAddress[]>> Resolve(params IPAddress[] addresses) =>
        (_, _) => Task.FromResult(addresses);

    private static async Task<Stream> Hang(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        throw new InvalidOperationException();
    }

    [Fact]
    public async Task Connect_tries_ipv4_before_a_dead_ipv6_address()
    {
        var tried = new List<IPAddress>();
        var stream = await ConnectivityCheck.ConnectAsync(new DnsEndPoint("probe.example", 80), Resolve(V6, V4), (endPoint, ct) =>
        {
            lock (tried) tried.Add(endPoint.Address);
            return endPoint.Address.Equals(V4) ? Task.FromResult<Stream>(new MemoryStream()) : Hang(ct);
        }, new FakeTimeProvider(), CancellationToken.None);

        Assert.IsType<MemoryStream>(stream);
        Assert.Equal([V4], tried);
    }

    [Fact]
    public async Task Connect_falls_over_to_the_next_address_while_the_first_one_hangs()
    {
        var time = new FakeTimeProvider();
        var connect = ConnectivityCheck.ConnectAsync(new DnsEndPoint("probe.example", 80), Resolve(V4, V6),
            (endPoint, ct) => endPoint.Address.Equals(V6) ? Task.FromResult<Stream>(new MemoryStream()) : Hang(ct),
            time, CancellationToken.None).AsTask();
        var start = time.GetUtcNow();

        await time.AdvanceUntilAsync(connect, TimeSpan.FromMilliseconds(50));

        Assert.True(time.GetUtcNow() - start < ConnectivityCheck.PerAddressConnectTimeout);
    }

    [Fact]
    public async Task Connect_gives_up_on_an_address_after_the_per_address_timeout()
    {
        var time = new FakeTimeProvider();
        var connect = ConnectivityCheck.ConnectAsync(new DnsEndPoint("probe.example", 80), Resolve(V6), (_, ct) => Hang(ct),
            time, CancellationToken.None).AsTask();
        var start = time.GetUtcNow();

        await Assert.ThrowsAsync<HttpRequestException>(() => time.AdvanceUntilAsync(connect, TimeSpan.FromMilliseconds(100)));

        Assert.True(time.GetUtcNow() - start < ConnectivityCheck.DefaultTimeout);
        Assert.Equal(TimeSpan.FromSeconds(2), ConnectivityCheck.PerAddressConnectTimeout);
    }

    [Fact]
    public async Task Connect_reports_socket_errors_as_http_request_failures()
    {
        await Assert.ThrowsAsync<HttpRequestException>(() => ConnectivityCheck.ConnectAsync(new DnsEndPoint("probe.example", 80),
            Resolve(V4, V6), (_, _) => Task.FromException<Stream>(new SocketException((int)SocketError.ConnectionRefused)),
            new FakeTimeProvider(), CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task Caller_cancellation_is_not_reported_as_offline()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ConnectivityCheck(new FakeHandler(Right)).CheckAsync(cts.Token));
    }
}
