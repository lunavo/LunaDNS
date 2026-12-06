namespace LunaDns.App.Notifications;

/// <summary>Hai sự kiện được phép bật thông báo hệ thống (spec 0.14 L2).</summary>
internal enum NotificationKind
{
    /// <summary>Tính năng tự tắt vì lỗi (watchdog bỏ cuộc / tự bật lại thất bại).</summary>
    FeatureStopped,

    /// <summary>Mạng mới bị chặn.</summary>
    NetworkBlocked,
}

/// <summary>
/// Cổng lọc trước <see cref="INotifier"/>: bỏ khi cửa sổ đang hiện và active; mỗi loại tối đa một lần trong 10 phút.
/// Chỉ lần hiện thật mới tính mốc (bị bỏ vì cửa sổ active thì không tiêu hạn mức).
/// </summary>
internal sealed class NotificationGate(TimeProvider time, INotifier notifier, Func<bool> windowActive)
{
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(10);

    private readonly Dictionary<NotificationKind, long> _lastShown = []; // TimeProvider.GetTimestamp: đổi giờ hệ thống không ảnh hưởng

    /// <summary>true nếu đã chuyển cho notifier.</summary>
    public bool TryShow(NotificationKind kind, string title, string body)
    {
        if (windowActive()) return false;

        if (_lastShown.TryGetValue(kind, out var last) && time.GetElapsedTime(last) < MinInterval) return false;

        _lastShown[kind] = time.GetTimestamp();
        notifier.Show(title, body);
        return true;
    }
}
