namespace LunaDns.App.Updates;

internal enum UpdateInstallOutcome
{
    /// <summary>Windows: app đang thoát; Program.Windows sẽ chạy Setup.</summary>
    Quitting,
    /// <summary>macOS: đã mở .dmg trong Finder.</summary>
    Opened,
}

internal interface IUpdateInstaller
{
    Task<UpdateInstallOutcome> InstallAsync(VerifiedUpdate update);
}

/// <summary>
/// Giao bản cài đã xác minh từ giao diện sang Program.Windows, chạy sau khi GUI thoát và AppServices đã hoàn tác.
/// Tĩnh vì Program không giữ tham chiếu tới App sau StartWithClassicDesktopLifetime.
/// </summary>
internal static class UpdateHandoff
{
    private static readonly object Gate = new();
    private static VerifiedUpdate? _pending;

    public static void Set(VerifiedUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        lock (Gate)
        {
            if (!ReferenceEquals(_pending, update)) _pending?.Dispose();
            _pending = update;
        }
    }

    public static VerifiedUpdate? Take()
    {
        lock (Gate)
        {
            var update = _pending;
            _pending = null;
            return update;
        }
    }

    /// <summary>QuitForUpdateAsync gọi trước Shutdown: hoàn tác chưa sạch ⇒ không chạy Setup.</summary>
    public static void Settle(bool restored)
    {
        if (!restored) Take()?.Dispose();
    }
}
