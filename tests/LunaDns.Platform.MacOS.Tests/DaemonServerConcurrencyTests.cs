using System.Diagnostics;
using System.Net.Sockets;
using LunaDns.Platform.MacOS.Daemon;

namespace LunaDns.Platform.MacOS.Tests;

/// <summary>E4: dịch vụ nền phục vụ song song; một client treo không chặn client khác. Dùng uid giả nên chạy được cả trên Windows.</summary>
public sealed class DaemonServerConcurrencyTests : IAsyncLifetime
{
    private readonly string _socket = Path.Combine(Path.GetTempPath(), $"lunadns-c-{Guid.NewGuid():N}.sock");
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private DaemonServer? _server;
    private int _running;
    private int _peak;

    public Task InitializeAsync()
    {
        _server = DaemonServer.Start(_socket, async (request, _) =>
        {
            if (request.Command == DaemonProtocol.Enable)
            {
                var now = Interlocked.Increment(ref _running);
                InterlockedMax(ref _peak, now);
                await _release.Task.ConfigureAwait(false);
                Interlocked.Decrement(ref _running);
            }
            return new DaemonResponse(true, Version: "test");
        }, _ => true, logger: null, peerUid: _ => 0u);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _release.TrySetResult();
        if (_server is not null) await _server.DisposeAsync();
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while (value > (seen = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, seen) != seen)
        {
        }
    }

    [Fact]
    public async Task Silent_client_does_not_block_another_client()
    {
        using var silent = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await silent.ConnectAsync(new UnixDomainSocketEndPoint(_socket));

        var watch = Stopwatch.StartNew();
        var response = await new DaemonClient(_socket).SendAsync(new DaemonRequest(DaemonProtocol.Ping));

        Assert.True(response.Ok);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"mất {watch.Elapsed}");
    }

    [Fact]
    public async Task Slow_handler_does_not_block_a_second_request()
    {
        var slow = new DaemonClient(_socket).SendAsync(new DaemonRequest(DaemonProtocol.Enable, "dns-routing"));
        while (Volatile.Read(ref _running) == 0) await Task.Delay(10);

        var watch = Stopwatch.StartNew();
        var fast = await new DaemonClient(_socket).SendAsync(new DaemonRequest(DaemonProtocol.Ping));

        Assert.True(fast.Ok);
        Assert.False(slow.IsCompleted);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"mất {watch.Elapsed}");
        _release.SetResult();
        Assert.True((await slow).Ok);
    }

    [Fact]
    public async Task At_most_eight_connections_are_served_at_once()
    {
        var clients = Enumerable.Range(0, 12)
            .Select(_ => new DaemonClient(_socket).SendAsync(new DaemonRequest(DaemonProtocol.Enable, "dns-routing")))
            .ToList();
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (Volatile.Read(ref _running) < DaemonServer.MaxConcurrent && DateTime.UtcNow < deadline) await Task.Delay(10);
        await Task.Delay(200); // cho kết nối thứ 9 trở đi cơ hội (sai) lọt vào

        Assert.Equal(DaemonServer.MaxConcurrent, Volatile.Read(ref _running));
        _release.SetResult();
        foreach (var response in await Task.WhenAll(clients)) Assert.True(response.Ok);
        Assert.Equal(DaemonServer.MaxConcurrent, Volatile.Read(ref _peak));
    }
}
