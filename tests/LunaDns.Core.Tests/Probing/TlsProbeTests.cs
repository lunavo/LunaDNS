using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using LunaDns.Core.Probing;
using LunaDns.Core.Tls;

namespace LunaDns.Core.Tests.Probing;

public sealed class TlsProbeTests : IAsyncLifetime
{
    private const string Host = "store.steampowered.com";
    private LoopbackTlsServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new LoopbackTlsServer(Host);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _server.DisposeAsync();

    private TlsProbe Trusting(int? port = null) => new(port ?? _server.Port, HelloSplit.Default, _server.Trusts, null);

    [Fact]
    public async Task Intact_handshake_succeeds_with_trusted_certificate() =>
        Assert.True((await Trusting().HandshakeAsync(IPAddress.Loopback, Host, split: false, CancellationToken.None)).Success);

    [Fact]
    public async Task Split_handshake_is_reassembled_by_the_server() =>
        Assert.True((await Trusting().HandshakeAsync(IPAddress.Loopback, Host, split: true, CancellationToken.None)).Success);

    [Fact]
    public async Task Untrusted_certificate_is_a_failure()
    {
        // Không truyền callback: dùng kiểm tra mặc định của hệ điều hành, chứng chỉ tự ký bị từ chối.
        var probe = new TlsProbe(_server.Port, HelloSplit.Default, null, null);

        Assert.Equal(HandshakeFailure.CertInvalid,
            (await probe.HandshakeAsync(IPAddress.Loopback, Host, split: false, CancellationToken.None)).Failure);
    }

    [Fact]
    public async Task Refused_connection_is_a_failure()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var deadPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        Assert.Equal(HandshakeFailure.ConnectRefused,
            (await Trusting(deadPort).HandshakeAsync(IPAddress.Loopback, Host, split: false, CancellationToken.None)).Failure);
    }

    [Fact]
    public async Task Connection_reset_by_peer_is_a_tls_reset()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var accept = listener.AcceptSocketAsync();
            var handshake = Trusting(((IPEndPoint)listener.LocalEndpoint).Port)
                .HandshakeAsync(IPAddress.Loopback, Host, split: false, CancellationToken.None);
            var peer = await accept;
            peer.LingerState = new LingerOption(true, 0); // đóng kiểu RST, như thiết bị lọc SNI
            peer.Close();

            Assert.Equal(HandshakeFailure.TlsReset, (await handshake).Failure);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Silent_server_is_a_tls_timeout()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(); // nhận kết nối nhưng không trả lời
        try
        {
            var probe = new TlsProbe(((IPEndPoint)listener.LocalEndpoint).Port, HelloSplit.Default, _server.Trusts, null,
                timeout: TimeSpan.FromMilliseconds(300));

            var outcome = await probe.HandshakeAsync(IPAddress.Loopback, Host, split: false, CancellationToken.None);

            Assert.Equal(HandshakeFailure.TlsTimeout, outcome.Failure);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Success_reports_family_and_elapsed()
    {
        var outcome = await Trusting().HandshakeAsync(IPAddress.Loopback, Host, split: false, CancellationToken.None);

        Assert.True(outcome.Success);
        Assert.Equal(AddressFamily.InterNetwork, outcome.Family);
        Assert.True(outcome.Elapsed > TimeSpan.Zero);
    }

    [Fact]
    public async Task Connect_timeout_against_a_black_hole_address()
    {
        if (Environment.GetEnvironmentVariable("LUNADNS_NETWORK_TESTS") != "1") return;
        var probe = new TlsProbe(443, HelloSplit.Default, null, null, timeout: TimeSpan.FromMilliseconds(500));

        var outcome = await probe.HandshakeAsync(IPAddress.Parse("10.255.255.1"), Host, split: false, CancellationToken.None);

        Assert.Equal(HandshakeFailure.ConnectTimeout, outcome.Failure);
    }

    public static TheoryData<Exception, bool, bool, HandshakeFailure> ClassifyCases => new()
    {
        { new OperationCanceledException(), false, true, HandshakeFailure.ConnectTimeout },
        { new OperationCanceledException(), true, true, HandshakeFailure.TlsTimeout },
        { new SocketException((int)SocketError.TimedOut), false, false, HandshakeFailure.ConnectTimeout },
        { new SocketException((int)SocketError.TimedOut), true, false, HandshakeFailure.TlsTimeout },
        { new SocketException((int)SocketError.ConnectionRefused), false, false, HandshakeFailure.ConnectRefused },
        { new SocketException((int)SocketError.ConnectionReset), false, false, HandshakeFailure.ConnectReset },
        { new SocketException((int)SocketError.ConnectionAborted), true, false, HandshakeFailure.TlsReset },
        { new IOException("x", new SocketException((int)SocketError.ConnectionReset)), true, false, HandshakeFailure.TlsReset },
        { new IOException("x"), true, false, HandshakeFailure.TlsReset },
        { new AuthenticationException("cert"), true, false, HandshakeFailure.CertInvalid },
        { new AuthenticationException("io", new IOException("x")), true, false, HandshakeFailure.TlsReset },
        { new AuthenticationException("x"), false, false, HandshakeFailure.Other },
        { new SocketException((int)SocketError.NetworkUnreachable), false, false, HandshakeFailure.Other },
        { new IOException("x"), false, false, HandshakeFailure.Other },
    };

    [Theory]
    [MemberData(nameof(ClassifyCases))]
    public void Classify_maps_exceptions_to_reasons(Exception ex, bool tlsPhase, bool timedOut, HandshakeFailure expected) =>
        Assert.Equal(expected, TlsProbe.Classify(ex, tlsPhase, timedOut));

    [Fact]
    public async Task Cancellation_is_thrown_not_swallowed()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(); // nhận kết nối vào hàng chờ nhưng không bao giờ trả lời
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            var probe = Trusting(((IPEndPoint)listener.LocalEndpoint).Port);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                probe.HandshakeAsync(IPAddress.Loopback, Host, split: false, cts.Token));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Theory]
    [InlineData(SplitMode.FirstByte)]
    [InlineData(SplitMode.MidSni)]
    public async Task Record_split_handshake_is_accepted_by_the_server(SplitMode mode)
    {
        var probe = new TlsProbe(_server.Port, new HelloSplit(mode, Records: true), _server.Trusts, null);

        Assert.True((await probe.HandshakeAsync(IPAddress.Loopback, Host, split: true, CancellationToken.None)).Success);
    }

    [Fact]
    public async Task Split_handshake_with_delay_is_accepted_by_the_server()
    {
        var probe = new TlsProbe(_server.Port, new HelloSplit(SplitMode.MidSni, Records: true), _server.Trusts, null, TimeSpan.FromMilliseconds(10));

        Assert.True((await probe.HandshakeAsync(IPAddress.Loopback, Host, split: true, CancellationToken.None)).Success);
    }

    [Fact]
    public void Delay_above_max_is_rejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new TlsProbe(HelloSplit.Default, TimeSpan.FromMilliseconds(21)));
}
