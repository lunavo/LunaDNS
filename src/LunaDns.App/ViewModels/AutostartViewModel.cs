using Microsoft.Extensions.Logging;

namespace LunaDns.App.ViewModels;

/// <summary>
/// Công tắc "Tự chạy khi đăng nhập" ở khu Bảo trì (spec F1). Trạng thái đọc lại từ hệ thống sau mỗi lần bấm,
/// nên bấm lỗi thì ô tự trở về giá trị thật. Ẩn khi nền tảng không có IAutostart.
/// </summary>
internal sealed partial class AutostartViewModel : ObservableObject
{
    private readonly IAutostart? _autostart;
    private readonly ILogger _logger;
    private AutostartState _state;

    public AutostartViewModel(IAutostart? autostart, Action<Exception> onError, ILogger logger)
    {
        _autostart = autostart;
        _logger = logger;
        ToggleCommand = new AsyncCommand(ToggleAsync, onError);
        _state = ReadState();
    }

    public AsyncCommand ToggleCommand { get; }

    public bool IsSupported => _autostart is not null;

    /// <summary>Đường dẫn cũ vẫn tính là bật (task còn đó), kèm gợi ý bật lại.</summary>
    public bool IsOn => _state != AutostartState.Off;

    public bool HasHint => _state == AutostartState.StalePath;

    public string HintText => HasHint ? Strings.AutostartStale : string.Empty;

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

    private async Task ToggleAsync()
    {
        var autostart = _autostart!;
        var enable = _state != AutostartState.On;
        try
        {
            await Task.Run(enable ? autostart.Enable : autostart.Disable).ConfigureAwait(true);
            LogChanged(_logger, enable);
        }
        finally
        {
            _state = ReadState();
            OnPropertyChanged(nameof(IsOn)); // luôn phát: ô đã tự đảo lúc bấm, binding OneWay cần được kéo về giá trị thật
            OnPropertyChanged(nameof(HasHint));
            OnPropertyChanged(nameof(HintText));
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Tự chạy khi đăng nhập: {Enabled}.")]
    private static partial void LogChanged(ILogger logger, bool enabled);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Không đọc được trạng thái tự chạy khi đăng nhập.")]
    private static partial void LogReadFailed(ILogger logger, Exception error);
}
