using LunaDns.Core.Dns;
using LunaDns.Core.Domains;

namespace LunaDns.Core.Tests.Dns;

/// <summary>A3 (mọi lỗi upstream thành SERVFAIL) và A6 (gộp truy vấn đang bay).</summary>
public sealed class InFlightQueriesTests
{
    private const string Name = "store.steampowered.com";

    private sealed class GatedUpstream : IDnsUpstream
    {
        private int _calls;
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls => Volatile.Read(ref _calls);

        public async Task<byte[]> QueryAsync(ReadOnlyMemory<byte> query, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            await Gate.Task;
            Assert.True(DnsWire.TryParseQuery(query.Span, out var parsed));
            return TestDnsMessage.Response(parsed.Question.Name, 0, 300);
        }
    }

    private sealed class ThrowingUpstream(Exception exception) : IDnsUpstream
    {
        public Task<byte[]> QueryAsync(ReadOnlyMemory<byte> query, CancellationToken cancellationToken) => throw exception;
    }

    [Fact]
    public async Task Twenty_concurrent_identical_queries_reach_upstream_once()
    {
        var upstream = new GatedUpstream();
        var handler = new DnsQueryHandler(DomainCatalog.All, upstream, new DnsCache());

        var tasks = Enumerable.Range(0, 20)
            .Select(i => handler.HandleAsync(TestDnsMessage.Query(Name, id: (ushort)(100 + i)), DnsTransport.Udp, CancellationToken.None))
            .ToArray();
        await Eventually.TrueAsync(() => upstream.Calls >= 1);
        upstream.Gate.SetResult();
        var responses = await Task.WhenAll(tasks);

        Assert.Equal(1, upstream.Calls);
        for (var i = 0; i < responses.Length; i++)
        {
            Assert.Equal(100 + i, DnsWire.ReadId(responses[i]!));
            Assert.Equal(DnsRcode.NoError, DnsWire.ReadRcode(responses[i]!));
        }
    }

    [Fact]
    public async Task One_caller_cancelling_does_not_break_the_others()
    {
        var upstream = new GatedUpstream();
        var handler = new DnsQueryHandler(DomainCatalog.All, upstream, new DnsCache());
        using var cts = new CancellationTokenSource();

        var first = handler.HandleAsync(TestDnsMessage.Query(Name), DnsTransport.Udp, cts.Token);
        var second = handler.HandleAsync(TestDnsMessage.Query(Name), DnsTransport.Udp, CancellationToken.None);
        await Eventually.TrueAsync(() => upstream.Calls >= 1);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        upstream.Gate.SetResult();

        Assert.Equal(DnsRcode.NoError, DnsWire.ReadRcode((await second)!));
        Assert.Equal(1, upstream.Calls);
    }

    [Fact]
    public async Task Resolver_and_handler_sharing_a_map_share_one_upstream_query()
    {
        var upstream = new GatedUpstream();
        var shared = new InFlightQueries();
        var handler = new DnsQueryHandler(DomainCatalog.All, upstream, new DnsCache(), inFlight: shared);
        var resolver = new DohHostResolver(upstream, inFlight: shared);

        var viaHandler = handler.HandleAsync(TestDnsMessage.Query(Name), DnsTransport.Udp, CancellationToken.None);
        await Eventually.TrueAsync(() => upstream.Calls >= 1);
        var viaResolver = resolver.ResolveAsync(Name, CancellationToken.None);
        upstream.Gate.SetResult();
        await viaHandler;
        await viaResolver;

        Assert.Equal(1, upstream.Calls);
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(DohException))]
    public async Task Any_upstream_exception_becomes_servfail(Type type)
    {
        var exception = (Exception)Activator.CreateInstance(type, "boom")!;
        var handler = new DnsQueryHandler(DomainCatalog.All, new ThrowingUpstream(exception), new DnsCache());

        var r = await handler.HandleAsync(TestDnsMessage.Query(Name), DnsTransport.Udp, CancellationToken.None);

        Assert.Equal(DnsRcode.ServFail, DnsWire.ReadRcode(r!));
    }

    [Fact]
    public async Task Cancellation_by_caller_still_propagates()
    {
        var upstream = new GatedUpstream();
        var handler = new DnsQueryHandler(DomainCatalog.All, upstream, new DnsCache());
        using var cts = new CancellationTokenSource();

        var task = handler.HandleAsync(TestDnsMessage.Query(Name), DnsTransport.Udp, cts.Token);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }
}
