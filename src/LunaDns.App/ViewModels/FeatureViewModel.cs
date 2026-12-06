using System.Globalization;
using LunaDns.Core.Features;

namespace LunaDns.App.ViewModels;

/// <summary>
/// Một thẻ công tắc (spec 4.8, KH6 U6). IsOn chỉ đổi qua Update; ToggleSwitch bind OneWay.
/// Tone: Đang xử lý &gt; Lỗi &gt; Bật &gt; Tắt; dải màu bên trái, icon và dòng trạng thái đổi theo Tone.
/// </summary>
internal sealed class FeatureViewModel : ObservableObject
{
    private bool _isOn;
    private bool _isBusy;
    private bool _isAvailable = true;
    private string _statusText = Strings.StatusOff;
    private string _errorText = string.Empty;
    private string _warningText = string.Empty;

    public FeatureViewModel(Feature feature, Func<FeatureViewModel, Task> toggle, Action<Exception> onError)
    {
        Feature = feature;
        Title = Strings.FeatureTitle(feature);
        Description = Strings.FeatureDescription(feature);
        ToggleCommand = new AsyncCommand(() => toggle(this), onError);
    }

    public Feature Feature { get; }

    /// <summary>Chọn icon của huy hiệu (PathIcon.feature.dns).</summary>
    public bool IsDns => Feature == Feature.DnsRouting;

    public string Title { get; }

    public string Description { get; }

    public AsyncCommand ToggleCommand { get; }

    public bool IsOn => _isOn;

    /// <summary>MainViewModel đặt trong lúc bật/tắt: khoá toggle, hiện thanh tiến trình.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            OnPropertyChanged(nameof(CanToggle));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(Tone));
        }
    }

    /// <summary>macOS: false khi dịch vụ nền chưa cài hoặc không trả lời (toggle xám, banner giải thích).</summary>
    public bool IsAvailable
    {
        get => _isAvailable;
        set
        {
            if (SetProperty(ref _isAvailable, value)) OnPropertyChanged(nameof(CanToggle));
        }
    }

    public bool CanToggle => !_isBusy && _isAvailable;

    public string StatusText => _isBusy ? Strings.FeatureBusy : _statusText;

    public string ErrorText => _errorText;

    public bool HasError => _errorText.Length > 0;

    /// <summary>D3: cảnh báo vàng của thẻ Định tuyến DNS (tên miền bị bỏ qua vì phần mềm khác đã có luật); rỗng khi không có.</summary>
    public string WarningText => _warningText;

    public bool HasWarning => _warningText.Length > 0;

    private const int MaxNamesInWarning = 6;

    /// <summary>"Bỏ qua N tên miền vì đã có luật DNS của phần mềm khác: a, b, c…"; rỗng khi danh sách rỗng.</summary>
    public static string SkippedWarning(IReadOnlyList<string>? skipped)
    {
        if (skipped is not { Count: > 0 }) return string.Empty;
        var names = skipped.Select(n => n.TrimStart('.')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var shown = string.Join(", ", names.Take(MaxNamesInWarning));
        if (names.Count > MaxNamesInWarning) shown += "…";
        return Strings.Format(nameof(Strings.DnsSkippedWarningFormat), names.Count, shown);
    }

    public Tone Tone => _isBusy ? Tone.Busy : HasError ? Tone.Error : _isOn ? Tone.Good : Tone.Neutral;

    /// <summary>Lý do ngắn hiện trên thẻ; chuỗi rỗng để xoá.</summary>
    public void SetError(string text)
    {
        if (_errorText == text) return;
        _errorText = text;
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(Tone));
    }

    /// <summary>Luôn phát IsOn, kể cả khi không đổi: ToggleSwitch đã tự lật lúc bấm, binding OneWay cần được đẩy lại giá trị thật.</summary>
    public void Update(FeatureStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        _isOn = IsDns ? status.DnsRouting : status.SniProxy;
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(Tone));
        UpdateStatusText(status);
        SetWarning(status);
    }

    /// <summary>D3 (thẻ DNS: tên miền bị bỏ qua) và L4 (thẻ Proxy SNI: có từ chối 503 trong 60 s gần nhất).</summary>
    private void SetWarning(FeatureStatus status)
    {
        var warning = !_isOn ? string.Empty
            : IsDns ? SkippedWarning(status.SkippedDnsNamespaces)
            : status.ProxyRejectionsLastMinute > 0 ? Strings.ProxyOverloadWarning
            : string.Empty;
        if (_warningText == warning) return;
        _warningText = warning;
        OnPropertyChanged(nameof(WarningText));
        OnPropertyChanged(nameof(HasWarning));
    }

    /// <summary>Gọi từ timer: chỉ đổi dòng trạng thái, không đụng IsOn.</summary>
    public void UpdateStatusText(FeatureStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        var text = !_isOn ? Strings.StatusOff
            : Feature == Feature.SniProxy && status.ProxyPort is int port
                ? Strings.Format(nameof(Strings.StatusProxyFormat), port.ToString(CultureInfo.InvariantCulture), status.ProxyConnections)
            : IsDns && status.Doh is { } doh
                ? Strings.Format(doh.Fallback ? nameof(Strings.StatusDnsDohFallbackFormat) : nameof(Strings.StatusDnsDohFormat), doh.Server)
                : Strings.StatusOn;
        if (!IsDns) SetWarning(status);
        if (_statusText == text) return;
        _statusText = text;
        OnPropertyChanged(nameof(StatusText));
    }
}
