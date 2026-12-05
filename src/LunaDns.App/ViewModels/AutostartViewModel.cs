using Microsoft.Extensions.Logging;

namespace LunaDns.App.ViewModels;

/// <summary>
/// Công tắc "Tự chạy khi đăng nhập" ở khu Bảo trì (spec F1). Trạng thái đọc lại từ hệ thống sau mỗi lần bấm,
/// nên bấm lỗi thì ô tự trở về giá trị thật. Ẩn khi nền tảng không có IAutostart.
/// Đường dẫn cũ (StalePath): ô vẫn tích, bỏ tích là tắt; sửa đường dẫn bằng nút riêng (hoặc tắt rồi tích lại).
/// Vị trí hiện tại không bật được (macOS chạy từ chỗ tạm): không bật/sửa, hiện lý do; tắt mục cũ vẫn được.
/// </summary>
internal sealed partial class AutostartViewModel : ObservableObject
{
    private readonly IAutostart? _autostart;
    private readonly ILogger _logger;
    private readonly string? _blockedReason;
    private AutostartState _state;

    public AutostartViewModel(IAutostart? autostart, Action<Exception> onError, ILogger logger)
    {
        _autostart = autostart;
        _logger = logger;
        _blockedReason = autostart?.EnableBlockedReason;
        ToggleCommand = new AsyncCommand(ToggleAsync, onError);
        RepairCommand = new AsyncCommand(() => ChangeAsync(enable: true), onError);
        _state = ReadState();
    }

    public AsyncCommand ToggleCommand { get; }

    /// <summary>"Sửa đường dẫn": ghi lại task/plist trỏ tới exe đang chạy.</summary>
    public AsyncCommand RepairCommand { get; }

    public bool IsSupported => _autostart is not null;

    /// <summary>Đường dẫn cũ vẫn tính là bật (task còn đó), kèm gợi ý và nút sửa.</summary>
    public bool IsOn => _state != AutostartState.Off;

    public bool HasHint => _blockedReason is not null || _state == AutostartState.StalePath;

    public bool CanRepair => _blockedReason is null && _state == AutostartState.StalePath;

    public string HintText => _blockedReason ?? (_state == AutostartState.StalePath ? Strings.AutostartStale : string.Empty);

    private AutostartState ReadState()
    {
        if (_autostart is null) return AutostartState.Off;
        try
        {
            return _autostart.Get();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            LogReadFailed(_logger, ex);
            return AutostartState.Off;
        }
    }

    /// <summary>Bỏ tích luôn là tắt, kể cả khi đường dẫn cũ; chỉ ô đang trống mới bật.</summary>
    private Task ToggleAsync() => ChangeAsync(enable: _state == AutostartState.Off);

    private async Task ChangeAsync(bool enable)
    {
        var autostart = _autostart!;
        try
        {
            if (enable && _blockedReason is not null) return; // gợi ý đã hiện; finally kéo ô về giá trị thật
            await Task.Run(enable ? autostart.Enable : autostart.Disable).ConfigureAwait(true);
            LogChanged(_logger, enable);
        }
        finally
        {
            _state = ReadState();
            OnPropertyChanged(nameof(IsOn)); // luôn phát: ô đã tự đảo lúc bấm, binding OneWay cần được kéo về giá trị thật
            OnPropertyChanged(nameof(HasHint));
            OnPropertyChanged(nameof(HintText));
            OnPropertyChanged(nameof(CanRepair));
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Tự chạy khi đăng nhập: {Enabled}.")]
    private static partial void LogChanged(ILogger logger, bool enabled);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Không đọc được trạng thái tự chạy khi đăng nhập.")]
    private static partial void LogReadFailed(ILogger logger, Exception error);
}
