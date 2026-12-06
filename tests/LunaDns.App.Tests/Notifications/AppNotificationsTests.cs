using LunaDns.App.Notifications;
using LunaDns.Core.Features;
using Microsoft.Extensions.Time.Testing;

namespace LunaDns.App.Tests.Notifications;

public sealed class AppNotificationsTests
{
    private sealed class RecordingNotifier : INotifier
    {
        public List<(string Title, string Body)> Shown { get; } = [];

        public void Show(string title, string body) => Shown.Add((title, body));
    }

    private readonly FakeTimeProvider _time = new();
    private readonly RecordingNotifier _notifier = new();
    private bool _active;

    private AppNotifications Create() => new(new NotificationGate(_time, _notifier, () => _active));

    [Fact]
    public void FeatureStopped_shows_title_and_the_stopped_sentence()
    {
        var e = new FeatureStoppedEventArgs(Feature.SniProxy, false);

        Create().FeatureStopped(e);

        var shown = Assert.Single(_notifier.Shown);
        Assert.Equal(Strings.NotifyFeatureStoppedTitle, shown.Title);
        Assert.Equal(ErrorMessages.Stopped(e), shown.Body);
    }

    [Fact]
    public void FeatureStopped_is_dropped_while_the_window_is_active()
    {
        _active = true;

        Create().FeatureStopped(new FeatureStoppedEventArgs(Feature.DnsRouting, true));

        Assert.Empty(_notifier.Shown);
    }

    [Fact]
    public void NetworkBlocked_notifies_only_when_the_banner_newly_enters_the_queue()
    {
        var n = Create();

        n.NetworkBlockedQueued(false);
        Assert.Empty(_notifier.Shown);

        n.NetworkBlockedQueued(true);
        n.NetworkBlockedQueued(true);
        var shown = Assert.Single(_notifier.Shown);
        Assert.Equal((Strings.NotifyNetworkBlockedTitle, Strings.NotifyNetworkBlockedBody), shown);
    }

    [Fact]
    public void NetworkBlocked_notifies_again_after_the_banner_left_and_the_gate_interval_passed()
    {
        var n = Create();
        n.NetworkBlockedQueued(true);
        n.NetworkBlockedQueued(false);
        _time.Advance(NotificationGate.MinInterval + TimeSpan.FromSeconds(1));

        n.NetworkBlockedQueued(true);

        Assert.Equal(2, _notifier.Shown.Count);
    }

    [Fact]
    public void NetworkBlocked_and_FeatureStopped_have_independent_quotas()
    {
        var n = Create();

        n.NetworkBlockedQueued(true);
        n.FeatureStopped(new FeatureStoppedEventArgs(Feature.SniProxy, false));

        Assert.Equal(2, _notifier.Shown.Count);
    }

    [Fact]
    public void ResumeFailed_shows_once_per_failure_and_again_after_it_clears()
    {
        var n = Create();
        var failure = new FeatureResult(Feature.DnsRouting, FeatureOutcome.Failed, FeatureError.DnsPortBusy);

        n.ResumeFailed(failure);
        n.ResumeFailed(failure with { });
        _time.Advance(NotificationGate.MinInterval);
        n.ResumeFailed(failure with { });

        var shown = Assert.Single(_notifier.Shown);
        Assert.Equal(Strings.NotifyResumeFailedTitle, shown.Title);
        Assert.Contains(Strings.FeatureTitle(Feature.DnsRouting), shown.Body, StringComparison.Ordinal);

        n.ResumeFailed(null);
        n.ResumeFailed(failure);
        Assert.Equal(2, _notifier.Shown.Count);
    }

    [Fact]
    public void ResumeFailed_shares_the_feature_stopped_limit()
    {
        var n = Create();

        n.FeatureStopped(new FeatureStoppedEventArgs(Feature.SniProxy, false));
        n.ResumeFailed(new FeatureResult(Feature.DnsRouting, FeatureOutcome.Failed, FeatureError.DnsPortBusy));

        Assert.Single(_notifier.Shown);
    }
}
