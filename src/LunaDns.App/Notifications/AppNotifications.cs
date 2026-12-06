using LunaDns.Core.Features;

namespace LunaDns.App.Notifications;

/// <summary>
/// Quyết định hai (và chỉ hai) sự kiện nào gọi <see cref="NotificationGate"/> (spec 0.14 L2): tính năng tự tắt vì lỗi
/// (watchdog bỏ cuộc, hoặc tự bật lại thất bại — chung hạn mức <see cref="NotificationKind.FeatureStopped"/>), và banner "mạng mới bị chặn" vừa được đưa vào hàng đợi. Giữ ngoài MainViewModel để test bằng notifier giả.
/// </summary>
internal sealed class AppNotifications(NotificationGate gate)
{
    private bool _blockedQueued;
    private FeatureResult? _resumeFailure;

    public void FeatureStopped(FeatureStoppedEventArgs e) =>
        gate.TryShow(NotificationKind.FeatureStopped, Strings.NotifyFeatureStoppedTitle, ErrorMessages.Stopped(e));

    /// <summary>
    /// Gọi mỗi lần tính lại trạng thái tự bật lại: <paramref name="failure"/> là lỗi tự bật lại của tính năng còn thiếu (null khi không có
    /// hoặc đang thử). Mỗi lỗi chỉ báo một lần; hết lỗi rồi lỗi lại thì báo lại.
    /// </summary>
    public void ResumeFailed(FeatureResult? failure)
    {
        if (failure == _resumeFailure) return;
        _resumeFailure = failure;
        if (failure is null) return;
        var text = Strings.Format(nameof(Strings.ResumeNoticeFormat), Strings.FeatureTitle(failure.Feature));
        var reason = failure.Outcome == FeatureOutcome.NeedsProxyOverride ? Strings.ResumeNoticeProxy : ErrorMessages.For(failure);
        gate.TryShow(NotificationKind.FeatureStopped, Strings.NotifyResumeFailedTitle, $"{text} {reason}");
    }

    /// <summary>Gọi mỗi lần trạng thái mạng đổi, kèm việc banner NetworkBlocked có đang trong hàng đợi không; chỉ lần chuyển sang "có" mới báo.</summary>
    public void NetworkBlockedQueued(bool queued)
    {
        var rising = queued && !_blockedQueued;
        _blockedQueued = queued;
        if (rising) gate.TryShow(NotificationKind.NetworkBlocked, Strings.NotifyNetworkBlockedTitle, Strings.NotifyNetworkBlockedBody);
    }
}
