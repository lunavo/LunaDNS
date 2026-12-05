using System.Net;
using LunaDns.Core.Probing;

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
    public async Task Caller_cancellation_is_not_reported_as_offline()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ConnectivityCheck(new FakeHandler(Right)).CheckAsync(cts.Token));
    }
}
