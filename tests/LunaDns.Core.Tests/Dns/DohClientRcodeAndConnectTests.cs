using System.Net;
using System.Net.Sockets;
using LunaDns.Core.Dns;
using Microsoft.Extensions.Time.Testing;

namespace LunaDns.Core.Tests.Dns;

/// <summary>A4 (SERVFAIL/REFUSED là lỗi của máy đó) và A1 (nối IP bootstrap chạy đua).</summary>
public sealed class DohClientRcodeAndConnectTests
{
    private const string Name = "store.steampowered.com";
    private static readonly byte[] StoreQuery = TestDnsMessage.Query(Name);
    private readonly FakeTimeProvider _time = new();

    private static byte[] WithRcode(DnsRcode rcode)
    {
        var message = TestDnsMessage.Response(Name, 0);
        message[3] = (byte)((message[3] & 0xF0) | (int)rcode);
        return message;
    }

    private static FakeHttpHandler Handler(List<string> hosts, Func<string, byte[]> answer) => new((request, _) =>
    {
        var host = request.RequestUri!.Host;
        lock (hosts) hosts.Add(host);
        return Task.FromResult(FakeHttpHandler.DnsMessage(answer(host)));
    });

    [Fact]
    public async Task Servfail_from_first_server_moves_on_without_putting_it_in_cooldown()
    {
        var hosts = new List<string>();
        var ok = TestDnsMessage.Response(Name, 0, 300);
        using var client = new DohClient(
            Handler(hosts, host => host == DohServer.Cloudflare.Endpoint.Host ? WithRcode(DnsRcode.ServFail) : ok),
            [DohServer.Cloudflare, DohServer.Google], time: _time);

        // SERVFAIL cho một tên là câu trả lời của máy đó cho tên đó, không phải máy hỏng: máy chính vẫn được hỏi trước,
        // kể cả sau nhiều lần (không bị tính là "chậm hơn máy sau").
        for (var i = 0; i < DohClient.SlowLossesBeforeCooldown + 1; i++)
            Assert.Equal(DnsRcode.NoError, DnsWire.ReadRcode(await client.QueryAsync(StoreQuery, CancellationToken.None)));

        Assert.Equal(Enumerable.Repeat<string[]>(["cloudflare-dns.com", "dns.google"], DohClient.SlowLossesBeforeCooldown + 1).SelectMany(h => h),
            hosts);
    }

    [Fact]
    public async Task Refused_is_treated_like_servfail()
    {
        var hosts = new List<string>();
        var ok = TestDnsMessage.Response(Name, 0, 300);
        using var client = new DohClient(
            Handler(hosts, host => host == DohServer.Cloudflare.Endpoint.Host ? WithRcode(DnsRcode.Refused) : ok),
            [DohServer.Cloudflare, DohServer.Google], time: _time);

        Assert.Equal(DnsRcode.NoError, DnsWire.ReadRcode(await client.QueryAsync(StoreQuery, CancellationToken.None)));
    }

    [Fact]
    public async Task All_servers_servfail_returns_the_last_answer_not_an_exception()
    {
        var hosts = new List<string>();
        using var client = new DohClient(Handler(hosts, _ => WithRcode(DnsRcode.ServFail)),
            [DohServer.Cloudflare, DohServer.Google], time: _time);

        var response = await client.QueryAsync(StoreQuery, CancellationToken.None);

        Assert.Equal(DnsRcode.ServFail, DnsWire.ReadRcode(response));
        Assert.Equal(2, hosts.Count);
    }

    [Fact]
    public async Task Nxdomain_is_a_final_answer()
    {
        var hosts = new List<string>();
        using var client = new DohClient(Handler(hosts, _ => TestDnsMessage.NxDomain(Name, 0, 60)),
            [DohServer.Cloudflare, DohServer.Google], time: _time);

        Assert.Equal(DnsRcode.NxDomain, DnsWire.ReadRcode(await client.QueryAsync(StoreQuery, CancellationToken.None)));
        Assert.Single(hosts);
    }

    private static readonly IPAddress First = IPAddress.Parse("10.0.0.1");
    private static readonly IPAddress Second = IPAddress.Parse("10.0.0.2");
    private static readonly DohServer TwoIps = new("Test", new Uri("https://test.example/dns-query"), [First, Second]);

    [Fact]
    public async Task Silent_first_ip_is_raced_by_the_second_within_the_deadline()
    {
        var attempts = new List<IPAddress>();
        var marker = new MemoryStream();
        async Task<Stream> Connect(IPEndPoint endPoint, CancellationToken ct)
        {
            lock (attempts) attempts.Add(endPoint.Address);
            if (endPoint.Address.Equals(First)) await Task.Delay(Timeout.Infinite, ct);
            return marker;
        }

        var connecting = DohClient.ConnectRaceAsync(TwoIps, 443, Connect, _time, CancellationToken.None).AsTask();
        _time.Advance(DohClient.ConnectStagger);

        Assert.Same(marker, await connecting);
        Assert.Equal([First, Second], attempts);
    }

    [Fact]
    public async Task Refusing_first_ip_does_not_wait_for_the_stagger()
    {
        var marker = new MemoryStream();
        Task<Stream> Connect(IPEndPoint endPoint, CancellationToken ct) =>
            endPoint.Address.Equals(First) ? throw new SocketException((int)SocketError.ConnectionRefused) : Task.FromResult<Stream>(marker);

        Assert.Same(marker, await DohClient.ConnectRaceAsync(TwoIps, 443, Connect, _time, CancellationToken.None));
    }

    [Fact]
    public async Task All_ips_failing_throws_doh_exception_with_the_socket_error()
    {
        Task<Stream> Connect(IPEndPoint endPoint, CancellationToken ct) =>
            throw new SocketException((int)SocketError.ConnectionRefused);

        var ex = await Assert.ThrowsAsync<DohException>(() => DohClient.ConnectRaceAsync(TwoIps, 443, Connect, _time, CancellationToken.None).AsTask());

        Assert.IsType<SocketException>(ex.InnerException);
    }
}
