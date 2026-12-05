using LunaDns.Core.Features;
using LunaDns.Core.Probing;

namespace LunaDns.App.Tests;

/// <summary>K1 trong App: kiểm tra đường đi chạy theo sự kiện, lượt mới huỷ lượt cũ, kết quả gắn với tổ hợp tính năng đã kiểm.</summary>
public sealed class RouteMonitorTests
{
    private static readonly FeatureStatus Off = new(false, false, false, null, 0);
    private static readonly FeatureStatus DnsOnly = new(true, false, false, null, 0);
    private static readonly FeatureStatus BothOn = new(true, true, false, 18080, 0);

    private static RouteReport Report(RouteVerdict verdict) => new(verdict, []);

    [Fact]
    public async Task Nothing_on_does_not_check_and_clears_result()
    {
        var calls = 0;
        var monitor = new RouteMonitor((_, _) =>
        {
            calls++;
            return Task.FromResult(Report(RouteVerdict.Through));
        });
        await monitor.RunAsync(BothOn);

        await monitor.RunAsync(Off);

        Assert.Equal(1, calls);
        Assert.Null(monitor.For(Off));
        Assert.Null(monitor.For(BothOn));
        Assert.False(monitor.IsChecking);
    }

    [Fact]
    public async Task Passes_features_and_proxy_port()
    {
        RouteFeatures? seen = null;
        var monitor = new RouteMonitor((f, _) =>
        {
            seen = f;
            return Task.FromResult(Report(RouteVerdict.Through));
        });

        await monitor.RunAsync(BothOn);

        Assert.Equal(new RouteFeatures(true, true, 18080), seen);
        Assert.Equal(RouteVerdict.Through, monitor.For(BothOn)!.Verdict);
    }

    [Fact]
    public async Task Result_only_counts_for_the_features_it_was_checked_with()
    {
        var monitor = new RouteMonitor((_, _) => Task.FromResult(Report(RouteVerdict.Through)));

        await monitor.RunAsync(DnsOnly);

        Assert.NotNull(monitor.For(DnsOnly));
        Assert.Null(monitor.For(BothOn));
    }

    [Fact]
    public async Task New_run_cancels_the_old_one_and_its_result_is_dropped()
    {
        var first = new TaskCompletionSource<RouteReport>();
        CancellationToken firstToken = default;
        var calls = 0;
        var monitor = new RouteMonitor((_, token) =>
        {
            if (++calls == 1)
            {
                firstToken = token;
                return first.Task;
            }
            return Task.FromResult(Report(RouteVerdict.ProxyBusy));
        });

        var running = monitor.RunAsync(BothOn);
        Assert.True(monitor.IsChecking);
        await monitor.RunAsync(BothOn);
        first.SetResult(Report(RouteVerdict.Through)); // lượt cũ về muộn
        await running;

        Assert.True(firstToken.IsCancellationRequested);
        Assert.Equal(RouteVerdict.ProxyBusy, monitor.For(BothOn)!.Verdict);
        Assert.False(monitor.IsChecking);
    }

    [Fact]
    public async Task Cancelled_check_is_swallowed()
    {
        var monitor = new RouteMonitor(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return Report(RouteVerdict.Through);
        });

        var running = monitor.RunAsync(BothOn);
        monitor.Cancel();
        await running;

        Assert.Null(monitor.For(BothOn));
        Assert.False(monitor.IsChecking);
    }

    [Fact]
    public async Task Changed_fires_when_checking_starts_and_ends()
    {
        var monitor = new RouteMonitor((_, _) => Task.FromResult(Report(RouteVerdict.Through)));
        var states = new List<bool>();
        monitor.Changed += (_, _) => states.Add(monitor.IsChecking);

        await monitor.RunAsync(BothOn);

        Assert.Equal([true, false], states);
    }

    [Fact]
    public async Task Forget_drops_the_last_result()
    {
        var monitor = new RouteMonitor((_, _) => Task.FromResult(Report(RouteVerdict.Through)));
        await monitor.RunAsync(BothOn);

        monitor.Forget();

        Assert.Null(monitor.For(BothOn));
    }
}
