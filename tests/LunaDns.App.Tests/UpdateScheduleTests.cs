using LunaDns.App.Updates;
using Microsoft.Extensions.Time.Testing;

namespace LunaDns.App.Tests;

public sealed class UpdateScheduleTests
{
    private static readonly TimeSpan Startup = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    [Fact]
    public async Task Checks_after_startup_delay_then_every_24_hours()
    {
        var time = new FakeTimeProvider();
        var calls = 0;
        using var cts = new CancellationTokenSource();
        var run = new UpdateSchedule(time, Startup, Interval).RunAsync(_ => { calls++; return Task.CompletedTask; }, cts.Token);

        await Settle();
        Assert.Equal(0, calls);

        time.Advance(Startup);
        await Settle();
        Assert.Equal(1, calls);

        time.Advance(Interval - TimeSpan.FromMinutes(1));
        await Settle();
        Assert.Equal(1, calls);

        time.Advance(TimeSpan.FromMinutes(1));
        await Settle();
        Assert.Equal(2, calls);

        time.Advance(Interval);
        await Settle();
        Assert.Equal(3, calls);

        await cts.CancelAsync();
        await run;
    }

    [Fact]
    public async Task A_failing_check_does_not_stop_the_schedule()
    {
        var time = new FakeTimeProvider();
        var calls = 0;
        using var cts = new CancellationTokenSource();
        var run = new UpdateSchedule(time, Startup, Interval).RunAsync(_ =>
        {
            calls++;
            throw new InvalidOperationException("lỗi giả");
        }, cts.Token);

        time.Advance(Startup);
        await Settle();
        time.Advance(Interval);
        await Settle();

        Assert.Equal(2, calls);
        await cts.CancelAsync();
        await run;
    }

    [Fact]
    public async Task Cancelling_before_the_first_check_ends_without_calling()
    {
        var time = new FakeTimeProvider();
        var calls = 0;
        using var cts = new CancellationTokenSource();
        var run = new UpdateSchedule(time, Startup, Interval).RunAsync(_ => { calls++; return Task.CompletedTask; }, cts.Token);

        await cts.CancelAsync();
        await run;

        Assert.Equal(0, calls);
    }

    /// <summary>Nhường luồng cho vòng lặp chạy tới điểm chờ kế tiếp.</summary>
    private static async Task Settle()
    {
        for (var i = 0; i < 20; i++) await Task.Yield();
    }
}
