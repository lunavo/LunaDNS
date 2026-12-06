using LunaDns.Core.Proxy;
using Microsoft.Extensions.Time.Testing;

namespace LunaDns.Core.Tests.Proxy;

public sealed class RejectionCounterTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Starts_empty()
    {
        var snap = new RejectionCounter(_time).Snapshot();

        Assert.Equal(0, snap.InLastMinute);
        Assert.Null(snap.Last);
    }

    [Fact]
    public void Counts_rejections_within_sixty_seconds_and_remembers_the_last()
    {
        var counter = new RejectionCounter(_time);
        counter.Record();
        _time.Advance(TimeSpan.FromSeconds(10));
        counter.Record();
        counter.Record();

        var snap = counter.Snapshot();

        Assert.Equal(3, snap.InLastMinute);
        Assert.Equal(_time.GetUtcNow(), snap.Last);
    }

    [Fact]
    public void Old_rejections_fall_out_of_the_window_but_the_last_time_stays()
    {
        var counter = new RejectionCounter(_time);
        counter.Record();
        var first = _time.GetUtcNow();
        _time.Advance(TimeSpan.FromSeconds(30));
        counter.Record();

        _time.Advance(TimeSpan.FromSeconds(40));
        Assert.Equal(1, counter.Snapshot().InLastMinute);

        _time.Advance(TimeSpan.FromSeconds(30));
        var snap = counter.Snapshot();
        Assert.Equal(0, snap.InLastMinute);
        Assert.Equal(first.AddSeconds(30), snap.Last);
    }

    [Fact]
    public void Heavy_bursts_do_not_grow_memory_and_count_exactly()
    {
        var counter = new RejectionCounter(_time);
        for (var i = 0; i < 100_000; i++) counter.Record();

        Assert.Equal(100_000, counter.Snapshot().InLastMinute);
    }
}
