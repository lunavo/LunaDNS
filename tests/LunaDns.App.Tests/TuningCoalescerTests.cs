using LunaDns.App;
using Microsoft.Extensions.Time.Testing;

namespace LunaDns.App.Tests;

/// <summary>D1: chỉnh mục Nâng cao liên tiếp trong 800 ms chỉ áp một lần; tính năng tắt thì chỉ lưu.</summary>
public sealed class TuningCoalescerTests
{
    private static readonly TimeSpan Window = TimeSpan.FromMilliseconds(800);
    private readonly FakeTimeProvider _time = new();
    private int _applied;
    private bool _active = true;

    private TuningCoalescer Create() => new(Window, _time, () => _active, _ =>
    {
        Interlocked.Increment(ref _applied);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task Five_requests_inside_window_apply_once_after_the_last()
    {
        using var coalescer = Create();
        for (var i = 0; i < 5; i++)
        {
            coalescer.Request();
            _time.Advance(TimeSpan.FromMilliseconds(100));
        }
        Assert.Equal(0, _applied);

        _time.Advance(Window);
        await coalescer.IdleAsync();

        Assert.Equal(1, _applied);
    }

    [Fact]
    public async Task Does_not_apply_before_window_ends()
    {
        using var coalescer = Create();
        coalescer.Request();

        _time.Advance(TimeSpan.FromMilliseconds(799));
        await coalescer.IdleAsync();

        Assert.Equal(0, _applied);
    }

    [Fact]
    public async Task Feature_off_only_saves_and_never_applies()
    {
        _active = false;
        using var coalescer = Create();
        coalescer.Request();

        _time.Advance(Window);
        await coalescer.IdleAsync();

        Assert.Equal(0, _applied);
    }

    [Fact]
    public async Task Request_after_an_apply_starts_a_new_window()
    {
        using var coalescer = Create();
        coalescer.Request();
        _time.Advance(Window);
        await coalescer.IdleAsync();
        coalescer.Request();
        _time.Advance(Window);
        await coalescer.IdleAsync();

        Assert.Equal(2, _applied);
    }

    [Fact]
    public async Task Disposed_coalescer_does_not_apply()
    {
        var coalescer = Create();
        coalescer.Request();
        coalescer.Dispose();

        _time.Advance(Window);
        await coalescer.IdleAsync();

        Assert.Equal(0, _applied);
    }
}
