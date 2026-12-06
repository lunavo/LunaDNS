namespace LunaDns.App.ViewModels;

/// <summary>
/// Banner một lần (spec 0.14 L3): sau lần đầu một tính năng bật thành công, nhắc thoát hẳn Steam (khay Steam, Exit) rồi mở lại.
/// "Mở Steam" là nút phụ, không bao giờ tự mở. Đóng hay bấm một trong hai nút đều đặt cờ <c>SteamRestartHintShown</c> và lưu.
/// </summary>
internal sealed class SteamRestartHintViewModel : ObservableObject
{
    public const string SteamUrl = "steam://open/main";

    private readonly ISystemShell _shell;
    private readonly BannerQueue _queue;
    private readonly Func<bool> _alreadyShown;
    private readonly Action _markShown;
    private bool _visible;
    private bool _saved;

    public SteamRestartHintViewModel(ISystemShell shell, BannerQueue queue, Func<bool> alreadyShown, Action markShown, Action<Exception> onError)
    {
        _shell = shell;
        _queue = queue;
        _alreadyShown = alreadyShown;
        _markShown = markShown;
        OpenSteamCommand = new AsyncCommand(OpenSteamAsync, onError);
        DismissCommand = new AsyncCommand(DismissAsync, onError);
    }

    public AsyncCommand OpenSteamCommand { get; }

    public AsyncCommand DismissCommand { get; }

    public bool IsVisible => _visible;

    public string Text { get; } = Strings.SteamRestartHint;

    /// <summary>Gọi mỗi khi một tính năng bật thành công; chỉ lần đầu (chưa có cờ) mới hiện banner.</summary>
    public void OnFeatureEnabled()
    {
        if (_visible || _alreadyShown()) return;
        _visible = true;
        OnPropertyChanged(nameof(IsVisible));
        _queue.Set(BannerKind.SteamHint, Text);
    }

    /// <summary>Banner đã thật sự hiện trước mắt người dùng (cửa sổ đang mở, banner giữ khe): lưu cờ ngay, banner vẫn ở đó tới khi đóng.</summary>
    public void MarkSeen()
    {
        if (!_visible || _saved) return;
        _saved = true;
        _markShown();
    }

    private Task OpenSteamAsync()
    {
        Close();
        _shell.OpenUrl(SteamUrl);
        return Task.CompletedTask;
    }

    private Task DismissAsync()
    {
        Close();
        return Task.CompletedTask;
    }

    private void Close()
    {
        if (!_visible) return;
        _visible = false;
        OnPropertyChanged(nameof(IsVisible));
        _queue.Clear(BannerKind.SteamHint);
        if (_saved) return;
        _saved = true;
        _markShown();
    }
}
