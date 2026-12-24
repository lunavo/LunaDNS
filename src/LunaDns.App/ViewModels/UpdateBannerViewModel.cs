using LunaDns.App.Updates;

namespace LunaDns.App.ViewModels;

/// <summary>
/// Dải báo "có bản mới" (spec 2026-11-15). Hiện khi tự kiểm lúc mở app hay nút "Kiểm tra cập nhật" thấy bản mới;
/// 0.17: UpToDate ẩn dải (chỉ mục đã thu hồi bản đó), Failed không đổi gì. Tải mở trang Release (URL đã lọc trong UpdateChecker), ✕ ẩn đến lần mở app sau.
/// </summary>
internal sealed class UpdateBannerViewModel : ObservableObject
{
    private readonly ISystemShell _shell;
    private readonly string _current;
    private readonly Func<string?> _skippedVersion;
    private readonly Action<string> _saveSkippedVersion;
    private readonly BannerQueue? _queue;
    private UpdateCheckResult? _update;
    private readonly Func<Version, IProgress<int>, CancellationToken, Task<DownloadResult>>? _download;
    private readonly IUpdateInstaller? _installer;
    private readonly IUserPrompts? _prompts;
    private Action? _cancel;
    private bool _busy;
    private string? _status;

    /// <param name="skippedVersion">Phiên bản đã "Bỏ qua bản này" (D5); null nếu chưa. Bản mới hơn nữa vẫn báo.</param>
    /// <param name="saveSkippedVersion">Lưu phiên bản bỏ qua vào settings.</param>
    public UpdateBannerViewModel(ISystemShell shell, Version current, Action<Exception> onError,
        Func<string?>? skippedVersion = null, Action<string>? saveSkippedVersion = null, BannerQueue? queue = null,
        Func<Version, IProgress<int>, CancellationToken, Task<DownloadResult>>? download = null,
        IUpdateInstaller? installer = null, IUserPrompts? prompts = null)
    {
        _download = download;
        _installer = installer;
        _prompts = prompts;
        _queue = queue;
        _shell = shell;
        _current = UpdateChecker.Normalize(current).ToString();
        _skippedVersion = skippedVersion ?? (() => null);
        _saveSkippedVersion = saveSkippedVersion ?? (_ => { });
        OpenCommand = new AsyncCommand(PrimaryAsync, onError);
        CancelCommand = new AsyncCommand(CancelAsync, onError);
        ReleaseNotesCommand = new AsyncCommand(OpenAsync, onError);
        SkipCommand = new AsyncCommand(SkipAsync, onError);
        DismissCommand = new AsyncCommand(DismissAsync, onError);
    }

    public AsyncCommand OpenCommand { get; }

    public AsyncCommand CancelCommand { get; }

    public bool CanSelfUpdate => _download is not null && _installer is not null && _prompts is not null;

    public string PrimaryButtonText => CanSelfUpdate ? Strings.UpdateInstallButton : Strings.UpdateDownloadButton;

    public bool IsBusy => _busy;

    public string? Status => _status;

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
        if (result.Status == UpdateStatus.UpToDate)
        {
            // 0.17 spec 4.3: the index no longer offers the shown version (rolled back). Withdraw it, and stop a
            // download that is still running; Failed says nothing about the index and leaves the banner as it is.
            if (_update is not null) Hide();
            return;
        }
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
        Hide();
        return Task.CompletedTask;
    }

    private void Hide()
    {
        _cancel?.Invoke();
        Set(null);
    }

    private Task PrimaryAsync() => CanSelfUpdate ? InstallAsync() : OpenAsync();

    private async Task InstallAsync()
    {
        if (_busy || _update?.Latest is not { } latest) return;
        if (!await _prompts!.ConfirmAsync(Strings.AppTitle, Strings.Format(nameof(Strings.UpdateConfirm), latest)).ConfigureAwait(true)) return;
        using var cts = new CancellationTokenSource();
        _cancel = cts.Cancel;
        SetBusy(true);
        SetStatus(Strings.Format(nameof(Strings.UpdateDownloadingFormat), latest, 0));
        try
        {
            var result = await _download!(latest, new InlineProgress(p => SetStatus(Strings.Format(nameof(Strings.UpdateDownloadingFormat), latest, p))), cts.Token)
                .ConfigureAwait(true);
            switch (result.Outcome)
            {
                case DownloadOutcome.Ready:
                    SetStatus(await _installer!.InstallAsync(result.Update!).ConfigureAwait(true) == UpdateInstallOutcome.Opened ? Strings.UpdateMacDragHint : null);
                    break;
                case DownloadOutcome.NoManifest:
                case DownloadOutcome.NoPackage: // 0.15.2: manifest hợp lệ nhưng không có gói cho máy này, không phải lỗi chữ ký
                    SetStatus(null);
                    await OpenAsync().ConfigureAwait(true);
                    break;
                case DownloadOutcome.Network:
                    SetStatus(Strings.UpdateDownloadFailed);
                    break;
                default: // Invalid, HashMismatch
                    SetStatus(Strings.Format(nameof(Strings.UpdateVerifyFailed), latest));
                    break;
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            SetStatus(null);
        }
        finally
        {
            _cancel = null;
            SetBusy(false);
        }
    }

    private Task CancelAsync()
    {
        _cancel?.Invoke();
        return Task.CompletedTask;
    }

    private void SetBusy(bool busy) { _busy = busy; OnPropertyChanged(nameof(IsBusy)); }

    private void SetStatus(string? status) { _status = status; OnPropertyChanged(nameof(Status)); }

    private sealed class InlineProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    private void Set(UpdateCheckResult? update)
    {
        if (!_busy && !Equals(_update?.Latest, update?.Latest)) SetStatus(null);
        _update = update;
        OnPropertyChanged(nameof(IsVisible));
        OnPropertyChanged(nameof(Text));
        _queue?.Set(BannerKind.Update, _update is null ? null : Text);
    }
}
