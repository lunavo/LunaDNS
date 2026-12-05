using LunaDns.App.Updates;

namespace LunaDns.App.ViewModels;

/// <summary>
/// Dải báo "có bản mới" (spec 2026-11-15). Hiện khi tự kiểm lúc mở app hay nút "Kiểm tra cập nhật" thấy bản mới;
/// UpToDate/Failed không đổi gì. Tải mở trang Release (URL đã lọc trong UpdateChecker), ✕ ẩn đến lần mở app sau.
/// </summary>
internal sealed class UpdateBannerViewModel : ObservableObject
{
    private readonly ISystemShell _shell;
    private readonly string _current;
    private readonly Func<string?> _skippedVersion;
    private readonly Action<string> _saveSkippedVersion;
    private readonly BannerQueue? _queue;
    private UpdateCheckResult? _update;

    /// <param name="skippedVersion">Phiên bản đã "Bỏ qua bản này" (D5); null nếu chưa. Bản mới hơn nữa vẫn báo.</param>
    /// <param name="saveSkippedVersion">Lưu phiên bản bỏ qua vào settings.</param>
    public UpdateBannerViewModel(ISystemShell shell, Version current, Action<Exception> onError,
        Func<string?>? skippedVersion = null, Action<string>? saveSkippedVersion = null, BannerQueue? queue = null)
    {
        _queue = queue;
        _shell = shell;
        _current = UpdateChecker.Normalize(current).ToString();
        _skippedVersion = skippedVersion ?? (() => null);
        _saveSkippedVersion = saveSkippedVersion ?? (_ => { });
        OpenCommand = new AsyncCommand(OpenAsync, onError);
        ReleaseNotesCommand = new AsyncCommand(OpenAsync, onError);
        SkipCommand = new AsyncCommand(SkipAsync, onError);
        DismissCommand = new AsyncCommand(DismissAsync, onError);
    }

    public AsyncCommand OpenCommand { get; }

    /// <summary>D5: "Xem ghi chú", mở trang Release của bản mới.</summary>
    public AsyncCommand ReleaseNotesCommand { get; }

    /// <summary>D5: "Bỏ qua bản này", lưu phiên bản vào settings và ẩn dải.</summary>
    public AsyncCommand SkipCommand { get; }

    public AsyncCommand DismissCommand { get; }

    public bool IsVisible => _update is not null;

    public string Text => _update is null ? string.Empty : Strings.Format(nameof(Strings.UpdateBannerFormat), _update.Latest, _current);

    /// <param name="respectSkip">Tự kiểm ngầm: bản đã bỏ qua thì không hiện lại. Nút "Kiểm tra cập nhật" của người dùng thì luôn hiện.</param>
    public void Show(UpdateCheckResult result, bool respectSkip = false)
    {
        if (result.Status != UpdateStatus.NewerAvailable) return;
        if (respectSkip && result.Latest?.ToString() is { } latest && latest == _skippedVersion()) return;
        Set(result);
    }

    private Task SkipAsync()
    {
        if (_update?.Latest is { } latest) _saveSkippedVersion(latest.ToString());
        Set(null);
        return Task.CompletedTask;
    }

    private Task OpenAsync()
    {
        if (_update?.Url is { } url) _shell.OpenUrl(url);
        return Task.CompletedTask;
    }

    private Task DismissAsync()
    {
        Set(null);
        return Task.CompletedTask;
    }

    private void Set(UpdateCheckResult? update)
    {
        _update = update;
        OnPropertyChanged(nameof(IsVisible));
        OnPropertyChanged(nameof(Text));
        _queue?.Set(BannerKind.Update, _update is null ? null : Text);
    }
}
