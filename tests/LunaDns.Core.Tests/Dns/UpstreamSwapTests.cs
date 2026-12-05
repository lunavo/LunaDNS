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

    /// <summary>Như DohClient: hỏi sau khi Dispose thì ném ObjectDisposedException.</summary>
    private sealed class DisposableUpstream : IDnsUpstream
    {
        private volatile bool _disposed;

        public int Calls;

        public void Dispose() => _disposed = true;

        public async Task<byte[]> QueryAsync(ReadOnlyMemory<byte> query, CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Interlocked.Increment(ref Calls);
            await Task.Yield();
            ObjectDisposedException.ThrowIf(_disposed, this);
            Assert.True(DnsWire.TryParseQuery(query.Span, out var parsed));
            return TestDnsMessage.Response(parsed.Question.Name, 0, 300);
        }
    }

    /// <summary>Đổi upstream liên tục như DohSlot.Replace: đổi rồi cho bản cũ nghỉ hưu (dispose khi hết truy vấn bay).</summary>
    private static Task SwapContinuouslyAsync(Func<IDnsUpstream, IDnsUpstream> swap, TimeSpan duration, CancellationTokenSource done) => Task.Run(async () =>
    {
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.Elapsed < duration)
            {
                var old = (TrackedUpstream)swap(new TrackedUpstream(new DisposableUpstream()));
                _ = old.RetireAsync(((DisposableUpstream)old.Inner).Dispose, TimeSpan.FromSeconds(5));
                await Task.Yield();
            }
        }
        finally
        {
            done.Cancel();
        }
    });

    [Fact]
    public async Task Handler_never_answers_servfail_while_doh_is_swapped_continuously()
    {
        var handler = new DnsQueryHandler(DomainCatalog.All, new TrackedUpstream(new DisposableUpstream()), new DnsCache());
        using var done = new CancellationTokenSource();
        var failures = 0;
        var answered = 0;
        var swapper = SwapContinuouslyAsync(handler.SwapUpstream, TimeSpan.FromSeconds(1), done);
        var askers = Enumerable.Range(0, 8).Select(worker => Task.Run(async () =>
        {
            for (var n = 0; !done.IsCancellationRequested; n++)
            {
                var response = await handler.HandleAsync(TestDnsMessage.Query($"w{worker}-{n}.{Name}"), DnsTransport.Udp, CancellationToken.None);
                if (DnsWire.ReadRcode(response!) == DnsRcode.NoError) Interlocked.Increment(ref answered);
                else Interlocked.Increment(ref failures);
            }
        }));

        await Task.WhenAll(askers.Append(swapper)).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.True(answered > 0);
        Assert.Equal(0, failures);
    }

    [Fact]
    public async Task Resolver_never_fails_while_doh_is_swapped_continuously()
    {
        var resolver = new DohHostResolver(new TrackedUpstream(new DisposableUpstream()), new DnsCache());
        using var done = new CancellationTokenSource();
        var failures = 0;
        var answered = 0;
        var swapper = SwapContinuouslyAsync(resolver.SwapUpstream, TimeSpan.FromSeconds(1), done);
        var askers = Enumerable.Range(0, 8).Select(worker => Task.Run(async () =>
        {
            for (var n = 0; !done.IsCancellationRequested; n++)
            {
                try
                {
                    await resolver.ResolveAsync($"w{worker}-{n}.{Name}", CancellationToken.None);
                    Interlocked.Increment(ref answered);
                }
                catch (Exception)
                {
                    Interlocked.Increment(ref failures);
                }
            }
        }));

        await Task.WhenAll(askers.Append(swapper)).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.True(answered > 0);
        Assert.Equal(0, failures);
    }

    [Fact]
    public async Task Retired_upstream_refuses_new_queries_without_touching_the_inner_client()
    {
        var inner = new DisposableUpstream();
        var tracked = new TrackedUpstream(inner);
        await tracked.RetireAsync(inner.Dispose, TimeSpan.FromSeconds(5));

        var current = (IDnsUpstream)tracked;
        var next = new FakeUpstream();
        var swapped = TrackedUpstream.QueryCurrentAsync(() => current, TestDnsMessage.Query(Name), CancellationToken.None);
        await Assert.ThrowsAsync<DohException>(() => swapped); // không có bản thay thì báo lỗi DoH, không phải ObjectDisposedException
        Assert.Equal(0, inner.Calls);

        var reads = 0;
        var answer = await TrackedUpstream.QueryCurrentAsync(() => reads++ == 0 ? tracked : next, TestDnsMessage.Query(Name),
            CancellationToken.None);
        Assert.Equal(DnsRcode.NoError, DnsWire.ReadRcode(answer));
        Assert.Equal(1, next.Calls);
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
