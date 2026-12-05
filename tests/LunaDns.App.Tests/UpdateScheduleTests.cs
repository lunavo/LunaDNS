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
        var time = new CountingTimeProvider();
        var calls = 0;
        using var cts = new CancellationTokenSource();
        var run = new UpdateSchedule(time, Startup, Interval).RunAsync(_ => { calls++; return Task.CompletedTask; }, cts.Token);

        await time.TimersAsync(1);
        Assert.Equal(0, calls);

        time.Advance(Startup);
        await time.TimersAsync(2);
        Assert.Equal(1, calls);

        time.Advance(Interval - TimeSpan.FromMinutes(1));
        await Settle();
        Assert.Equal(1, calls);

        time.Advance(TimeSpan.FromMinutes(1));
        await time.TimersAsync(3);
        Assert.Equal(2, calls);

        time.Advance(Interval);
        await time.TimersAsync(4);
        Assert.Equal(3, calls);

        await cts.CancelAsync();
        await run;
    }

    [Fact]
    public async Task A_failing_check_does_not_stop_the_schedule()
    {
        var time = new CountingTimeProvider();
        var calls = 0;
        using var cts = new CancellationTokenSource();
        var run = new UpdateSchedule(time, Startup, Interval).RunAsync(_ =>
        {
            calls++;
            throw new InvalidOperationException("lỗi giả");
        }, cts.Token);

        await time.TimersAsync(1);
        time.Advance(Startup);
        await time.TimersAsync(2);
        time.Advance(Interval);
        await time.TimersAsync(3);

        Assert.Equal(2, calls);
        await cts.CancelAsync();
        await run;
    }

    [Fact]
    public async Task Cancelling_before_the_first_check_ends_without_calling()
    {
        var time = new CountingTimeProvider();
        var calls = 0;
        using var cts = new CancellationTokenSource();
        var run = new UpdateSchedule(time, Startup, Interval).RunAsync(_ => { calls++; return Task.CompletedTask; }, cts.Token);

        await cts.CancelAsync();
        await run;

        Assert.Equal(0, calls);
    }

    /// <summary>Nhường luồng cho vòng lặp chạy tới điểm chờ kế tiếp (chỉ dùng khi chờ "không có gì xảy ra").</summary>
    private static async Task Settle()
    {
        for (var i = 0; i < 20; i++) await Task.Yield();
        await Task.Delay(20);
    }

    /// <summary>
    /// Đếm số hẹn giờ đã tạo: chờ lịch đăng ký <c>Task.Delay</c> kế tiếp rồi mới Advance, tránh race khi Advance rơi
    /// vào khoảng giữa lúc gọi kiểm tra xong và lúc hẹn giờ mới được tạo (hẹn giờ khi đó tính từ mốc đã tiến).
    /// </summary>
    private sealed class CountingTimeProvider : FakeTimeProvider
    {
        private int _timers;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Interlocked.Increment(ref _timers);
            return base.CreateTimer(callback, state, dueTime, period);
        }

        public async Task TimersAsync(int count)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (Volatile.Read(ref _timers) < count)
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException($"Chưa có {count} hẹn giờ sau 5 giây.");
                await Task.Delay(5);
            }
        }
    }
}
