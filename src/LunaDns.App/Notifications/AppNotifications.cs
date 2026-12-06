using LunaDns.Core.Features;

namespace LunaDns.App.Notifications;

/// <summary>
/// Quyết định hai (và chỉ hai) sự kiện nào gọi <see cref="NotificationGate"/> (spec 0.14 L2): tính năng tự tắt vì lỗi,
/// và banner "mạng mới bị chặn" vừa được đưa vào hàng đợi. Giữ ngoài MainViewModel để test bằng notifier giả.
/// </summary>
internal sealed class AppNotifications(NotificationGate gate)
{
    private bool _blockedQueued;

    public void FeatureStopped(FeatureStoppedEventArgs e) =>
        gate.TryShow(NotificationKind.FeatureStopped, Strings.NotifyFeatureStoppedTitle, ErrorMessages.Stopped(e));

    /// <summary>Gọi mỗi lần trạng thái mạng đổi, kèm việc banner NetworkBlocked có đang trong hàng đợi không; chỉ lần chuyển sang "có" mới báo.</summary>
    public void NetworkBlockedQueued(bool queued)
    {
        var rising = queued && !_blockedQueued;
        _blockedQueued = queued;
        if (rising) gate.TryShow(NotificationKind.NetworkBlocked, Strings.NotifyNetworkBlockedTitle, Strings.NotifyNetworkBlockedBody);
    }
}
