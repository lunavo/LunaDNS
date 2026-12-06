using LunaDns.App.Notifications;
using Microsoft.Extensions.Time.Testing;

namespace LunaDns.App.Tests.Notifications;

public sealed class NotificationGateTests
{
    private sealed class RecordingNotifier : INotifier
    {
        public List<(string Title, string Body)> Shown { get; } = [];

        public void Show(string title, string body) => Shown.Add((title, body));
    }

    private readonly FakeTimeProvider _time = new();
    private readonly RecordingNotifier _notifier = new();
    private bool _active;

    private NotificationGate Gate() => new(_time, _notifier, () => _active);

    [Fact]
    public void Shows_when_window_is_not_active()
    {
        Assert.True(Gate().TryShow(NotificationKind.FeatureStopped, "t", "b"));
        Assert.Equal([("t", "b")], _notifier.Shown);
    }

    [Fact]
    public void Drops_when_window_is_active_and_does_not_spend_the_quota()
    {
        var gate = Gate();
        _active = true;
        Assert.False(gate.TryShow(NotificationKind.NetworkBlocked, "t", "b"));
        Assert.Empty(_notifier.Shown);

        _active = false;
        Assert.True(gate.TryShow(NotificationKind.NetworkBlocked, "t", "b"));
    }

    [Fact]
    public void Same_kind_is_limited_to_once_per_ten_minutes()
    {
        var gate = Gate();
        Assert.True(gate.TryShow(NotificationKind.FeatureStopped, "1", "b"));
        _time.Advance(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59));
        Assert.False(gate.TryShow(NotificationKind.FeatureStopped, "2", "b"));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(gate.TryShow(NotificationKind.FeatureStopped, "3", "b"));
        Assert.Equal(["1", "3"], _notifier.Shown.Select(s => s.Title));
    }

    [Fact]
    public void Kinds_are_limited_independently()
    {
        var gate = Gate();
        Assert.True(gate.TryShow(NotificationKind.FeatureStopped, "a", "b"));
        Assert.True(gate.TryShow(NotificationKind.NetworkBlocked, "c", "d"));
        Assert.False(gate.TryShow(NotificationKind.NetworkBlocked, "e", "f"));
    }
}
