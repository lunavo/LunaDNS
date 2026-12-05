using LunaDns.Core.Dns;
using LunaDns.Core.Domains;

namespace LunaDns.Core.Tests.Dns;

/// <summary>D1: đổi DoH nóng: holder upstream cho handler và resolver, xoá cache/in-flight, dispose upstream cũ sau khi truy vấn bay xong.</summary>
public sealed class UpstreamSwapTests
{
    private const string Name = "store.steampowered.com";

    private sealed class GatedUpstream : IDnsUpstream
    {
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<byte[]> QueryAsync(ReadOnlyMemory<byte> query, CancellationToken cancellationToken)
        {
            await Gate.Task;
            Assert.True(DnsWire.TryParseQuery(query.Span, out var parsed));
            return TestDnsMessage.Response(parsed.Question.Name, 0, 300);
        }
    }

    [Fact]
    public async Task Handler_sends_next_query_to_new_upstream_and_drops_cache()
    {
        var oldUp = new FakeUpstream();
        var newUp = new FakeUpstream();
        var handler = new DnsQueryHandler(DomainCatalog.All, oldUp, new DnsCache());
        await handler.HandleAsync(TestDnsMessage.Query(Name), DnsTransport.Udp, CancellationToken.None);
        await handler.HandleAsync(TestDnsMessage.Query(Name), DnsTransport.Udp, CancellationToken.None);
        Assert.Equal(1, oldUp.Calls); // lần hai trúng cache

        var previous = handler.SwapUpstream(newUp);
        var response = await handler.HandleAsync(TestDnsMessage.Query(Name), DnsTransport.Udp, CancellationToken.None);

        Assert.Same(oldUp, previous);
        Assert.NotNull(response);
        Assert.Equal(1, oldUp.Calls);
        Assert.Equal(1, newUp.Calls);
    }

    [Fact]
    public async Task Handler_swap_does_not_make_new_query_join_old_in_flight_query()
    {
        var oldUp = new GatedUpstream();
        var newUp = new FakeUpstream();
        var handler = new DnsQueryHandler(DomainCatalog.All, oldUp, new DnsCache());
        var pending = handler.HandleAsync(TestDnsMessage.Query(Name), DnsTransport.Udp, CancellationToken.None);
        await Task.Delay(50);

        handler.SwapUpstream(newUp);
        var fresh = await handler.HandleAsync(TestDnsMessage.Query(Name, id: 7), DnsTransport.Udp, CancellationToken.None);
        oldUp.Gate.SetResult();
        var old = await pending;

        Assert.Equal(1, newUp.Calls);
        Assert.NotNull(fresh);
        Assert.NotNull(old); // truy vấn đang bay vẫn có kết quả, không lỗi
        Assert.Equal(DnsRcode.NoError, DnsWire.ReadRcode(old));
    }

    [Fact]
    public async Task Resolver_swap_uses_new_upstream_and_drops_cache()
    {
        var oldUp = new FakeUpstream();
        var newUp = new FakeUpstream();
        var resolver = new DohHostResolver(oldUp, new DnsCache());
        await resolver.ResolveAsync(Name, CancellationToken.None);
        await resolver.ResolveAsync(Name, CancellationToken.None);
        Assert.Equal(1, oldUp.Calls);

        resolver.SwapUpstream(newUp);
        await resolver.ResolveAsync(Name, CancellationToken.None);

        Assert.Equal(1, oldUp.Calls);
        Assert.Equal(1, newUp.Calls);
    }

    [Fact]
    public async Task Tracked_upstream_disposes_only_after_in_flight_query_finishes()
    {
        var gated = new GatedUpstream();
        var tracked = new TrackedUpstream(gated);
        var query = tracked.QueryAsync(TestDnsMessage.Query(Name), CancellationToken.None);
        var disposed = false;

        var retire = tracked.RetireAsync(() => disposed = true, TimeSpan.FromSeconds(5));
        await Task.Delay(50);
        Assert.False(disposed);

        gated.Gate.SetResult();
        await query;
        await retire.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(disposed);
    }

    [Fact]
    public async Task Tracked_upstream_disposes_when_nothing_is_in_flight_and_after_limit_otherwise()
    {
        var idle = new TrackedUpstream(new FakeUpstream());
        var idleDisposed = false;
        await idle.RetireAsync(() => idleDisposed = true, TimeSpan.FromSeconds(5));
        Assert.True(idleDisposed);

        var stuck = new TrackedUpstream(new GatedUpstream());
        _ = stuck.QueryAsync(TestDnsMessage.Query(Name), CancellationToken.None);
        var stuckDisposed = false;
        await stuck.RetireAsync(() => stuckDisposed = true, TimeSpan.FromMilliseconds(100));
        Assert.True(stuckDisposed);
    }
}
