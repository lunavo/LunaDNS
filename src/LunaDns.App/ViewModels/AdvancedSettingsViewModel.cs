using LunaDns.App.Features;
using LunaDns.Core.Dns;
using LunaDns.Core.Probing;
using LunaDns.Core.Settings;
using LunaDns.Core.Tls;

namespace LunaDns.App.ViewModels;

/// <summary>
/// The advanced settings block on the Settings page: split mode, split delay, DoH server list, the custom DoH
/// server and "Measure". Settings are written through the host's save callback, which calls back
/// <see cref="OnSettingsSaved"/> and <see cref="NotifySettingsChanged"/>.
/// </summary>
internal sealed class AdvancedSettingsViewModel : ObservableObject
{
    private readonly Func<AppSettings> _settings;
    private readonly Action<Func<AppSettings, AppSettings>> _save;
    private readonly Func<TimeSpan, CancellationToken, Task<DohMeasurement>> _measure;
    private readonly Func<CustomDoh, CancellationToken, Task<CustomDoh>> _resolve;
    private readonly Func<CustomDoh, Task<CustomDohApplyResult>> _store;
    private readonly Action<string, Tone> _showMessage;
    private readonly Func<bool> _isTuning;
    private readonly Action _busyChanged;
    private readonly Action _busyEnded;

    public AdvancedSettingsViewModel(
        Func<AppSettings> settings,
        Action<Func<AppSettings, AppSettings>> save,
        Func<TimeSpan, CancellationToken, Task<DohMeasurement>> measure,
        Func<CustomDoh, CancellationToken, Task<CustomDoh>> resolve,
        Func<CustomDoh, Task<CustomDohApplyResult>> store,
        Action<string, Tone> showMessage,
        Func<bool> isTuning,
        Action busyChanged,
        Action busyEnded,
        Action<Exception> onError,
        bool supportsCustomDoh)
    {
        _settings = settings;
        _save = save;
        _measure = measure;
        _resolve = resolve;
        _store = store;
        _showMessage = showMessage;
        _isTuning = isTuning;
        _busyChanged = busyChanged;
        _busyEnded = busyEnded;
        _dohOrder = supportsCustomDoh
            ? [DohProvider.Cloudflare, DohProvider.Google, DohProvider.Quad9, DohProvider.AdGuard, DohProvider.Custom]
            : [DohProvider.Cloudflare, DohProvider.Google, DohProvider.Quad9, DohProvider.AdGuard];
        _dohItems = BuildDohItems(new Dictionary<DohProvider, DohLatency>());
        MeasureDohCommand = new AsyncCommand(MeasureDohAsync, onError, () => !_isSavingCustomDoh && !_isTuning());
        SaveCustomDohCommand = new AsyncCommand(SaveCustomDohAsync, onError, () => !_isMeasuringDoh);
        LoadCustomDohFields();
    }

    /// <summary>Reads the custom DoH fields and status line from the saved settings (at start, and after adopting the service's copy).</summary>
    internal void LoadCustomDohFields()
    {
        CustomDohUrl = _settings().CustomDoh?.Endpoint ?? string.Empty;
        CustomDohAddresses = string.Join(", ", _settings().CustomDoh?.ManualAddresses ?? []);
        RefreshCustomDohStatus();
    }

    // Mục Nâng cao: ghi settings.json ngay; tính năng đang chạy thì sau 800 ms yên lặng áp nóng (D1), tắt thì chỉ lưu.
    public int SplitModeIndex
    {
        get => _settings().SplitMode == SplitMode.MidSni ? 1 : 0;
        set => _save(s => s with { SplitMode = value == 1 ? SplitMode.MidSni : SplitMode.FirstByte });
    }

    public bool SplitRecords
    {
        get => _settings().SplitRecords;
        set => _save(s => s with { SplitRecords = value });
    }

    public decimal? SplitDelayMs
    {
        get => _settings().SplitDelayMs;
        set => _save(s => s with { SplitDelayMs = (int)Math.Clamp(value ?? 0, 0, AppSettings.MaxSplitDelayMs) });
    }

    /// <summary>Thứ tự mục trong combobox "Máy chủ DoH" (D2).</summary>
    private readonly DohProvider[] _dohOrder;

    private static readonly TimeSpan DohMeasureTimeout = TimeSpan.FromSeconds(30);

    private IReadOnlyDictionary<DohProvider, DohLatency> _dohLatencies = new Dictionary<DohProvider, DohLatency>();
    private IReadOnlyList<string> _dohItems;
    private bool _isMeasuringDoh;
    private bool _isSavingCustomDoh;
    private string _customDohUrl = string.Empty;
    private string _customDohAddresses = string.Empty;
    private string _customDohStatus = string.Empty;

    private Action? _cancelDoh; // huỷ lượt đo đang chạy; không giữ CTS để khỏi phải làm VM thành IDisposable

    public IReadOnlyList<string> DohItems
    {
        get => _dohItems;
        private set => SetProperty(ref _dohItems, value);
    }

    public int DohIndex
    {
        get => Array.IndexOf(_dohOrder, _settings().EffectiveDoh());
        set
        {
            // ComboBox đặt -1 khi ItemsSource đổi: bỏ qua, không phải lựa chọn của người dùng.
            if (value < 0 || value >= _dohOrder.Length) return;
            _save(s => s.WithDoh(_dohOrder[value]));
        }
    }

    public bool IsCustomDoh => _settings().EffectiveDoh() == DohProvider.Custom;

    public string CustomDohUrl
    {
        get => _customDohUrl;
        set => SetProperty(ref _customDohUrl, value ?? string.Empty);
    }

    public string CustomDohAddresses
    {
        get => _customDohAddresses;
        set => SetProperty(ref _customDohAddresses, value ?? string.Empty);
    }

    public string CustomDohStatus
    {
        get => _customDohStatus;
        private set => SetProperty(ref _customDohStatus, value);
    }

    public string DohMeasureLabel => _isMeasuringDoh ? Strings.DohMeasuring : Strings.DohMeasureButton;

    public AsyncCommand MeasureDohCommand { get; }

    public AsyncCommand SaveCustomDohCommand { get; }

    /// <summary>Cấu hình đang lưu, một dòng phụ ở header mục Nâng cao khi thu gọn ("FirstByte · 0 ms · Cloudflare").</summary>
    public string AdvancedSummary => TuningText.Summary(_settings().EffectiveDoh(), _settings().CurrentCandidate());

    /// <summary>True while Measure or Save (custom DoH) runs; the host blocks Tune and network profiles meanwhile.</summary>
    public bool IsBusy => _isMeasuringDoh || _isSavingCustomDoh;

    /// <summary>The host calls this when its tuning state changes.</summary>
    public void RaiseCommands()
    {
        MeasureDohCommand.RaiseCanExecuteChanged();
        SaveCustomDohCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Called by the host's save after settings were written.</summary>
    public void OnSettingsSaved(AppSettings before, AppSettings after)
    {
        if (ShouldRefreshCustomDohStatus(before, after, _isSavingCustomDoh)) RefreshCustomDohStatus();
    }

    public void NotifySettingsChanged()
    {
        OnPropertyChanged(nameof(SplitModeIndex));
        OnPropertyChanged(nameof(SplitRecords));
        OnPropertyChanged(nameof(SplitDelayMs));
        OnPropertyChanged(nameof(AdvancedSummary));
        OnPropertyChanged(nameof(DohIndex));
        OnPropertyChanged(nameof(IsCustomDoh));
    }

    /// <summary>Cancels a running Measure.</summary>
    public void Stop() => _cancelDoh?.Invoke();

    private IReadOnlyList<string> BuildDohItems(IReadOnlyDictionary<DohProvider, DohLatency> latencies) =>
        [.. _dohOrder.Select(p => latencies.TryGetValue(p, out var l)
            ? l.Median is { } median
                ? Strings.Format(nameof(Strings.DohLatencyFormat), TuneText.DohName(p), (int)Math.Round(median.TotalMilliseconds))
                : Strings.Format(nameof(Strings.DohLatencyFailedFormat), TuneText.DohName(p))
            : TuneText.DohName(p))];

    /// <summary>Dòng trạng thái khối Tự nhập: IP đang dùng, hoặc "đang dùng Cloudflare".</summary>
    private void RefreshCustomDohStatus() =>
        CustomDohStatus = CustomDohParser.ToServer(_settings().CustomDoh) is { } server
            ? Strings.Format(nameof(Strings.DohCustomUsingFormat), string.Join(", ", server.BootstrapAddresses))
            : Strings.DohCustomNotSaved;

    /// <summary>
    /// Vừa chọn lại Tự nhập thì đọc lại dòng trạng thái (có thể cũ sau khi "Đo" chuyển máy chính đi).
    /// Không đổi lúc đang "Lưu" hay khi vẫn ở Tự nhập, để không đè thông báo lỗi vừa hiện.
    /// </summary>
    internal static bool ShouldRefreshCustomDohStatus(AppSettings before, AppSettings after, bool savingCustomDoh) =>
        !savingCustomDoh && before.EffectiveDoh() != DohProvider.Custom && after.EffectiveDoh() == DohProvider.Custom;

    private async Task MeasureDohAsync()
    {
        _isMeasuringDoh = true;
        SaveCustomDohCommand.RaiseCanExecuteChanged();
        _busyChanged();
        OnPropertyChanged(nameof(DohMeasureLabel));
        // CTS chỉ để Stop() huỷ; hết giờ do meter tự lo, giữ kết quả từng phần.
        using var cts = new CancellationTokenSource();
        _cancelDoh = cts.Cancel;
        try
        {
            var token = cts.Token;
            var measurement = await Task.Run(() => _measure(DohMeasureTimeout, token));
            var results = measurement.Results;
            // Ghi settings chỉ ở luồng UI; bỏ qua nếu URL Tự nhập đã đổi trong lúc đo.
            if (measurement.Resolved is { } resolvedCustom)
                _save(s => s.CustomDoh?.Endpoint == resolvedCustom.Endpoint ? s with { CustomDoh = resolvedCustom } : s);
            _dohLatencies = results.ToDictionary(r => r.Provider);
            DohItems = BuildDohItems(_dohLatencies);
            if (results.FirstOrDefault(r => r.Median is not null) is { Median: { } median } best)
            {
                _save(s => s.WithDoh(best.Provider));
                _showMessage(Strings.Format(nameof(Strings.DohMeasureChosenFormat), TuneText.DohName(best.Provider), (int)Math.Round(median.TotalMilliseconds)), Tone.Good);
            }
            else
            {
                OnPropertyChanged(nameof(DohIndex)); // ItemsSource vừa đổi: combobox cần đọc lại lựa chọn cũ
                _showMessage(Strings.DohMeasureAllFailed, Tone.Error);
            }
            if (IsCustomDoh) RefreshCustomDohStatus();
        }
        catch (OperationCanceledException)
        {
            _showMessage(Strings.DohMeasureAllFailed, Tone.Error);
        }
        finally
        {
            _cancelDoh = null;
            _isMeasuringDoh = false;
            SaveCustomDohCommand.RaiseCanExecuteChanged();
            _busyChanged();
            OnPropertyChanged(nameof(DohMeasureLabel));
            _busyEnded();
        }
    }

    private async Task SaveCustomDohAsync()
    {
        if (!CustomDohParser.TryParseEndpoint(CustomDohUrl, out _))
        {
            CustomDohStatus = Strings.DohCustomInvalidUrl;
            return;
        }
        if (!CustomDohParser.TryParseAddresses(CustomDohAddresses, out var manual))
        {
            CustomDohStatus = Strings.DohCustomInvalidAddresses;
            return;
        }
        var endpoint = CustomDohUrl.Trim();
        var old = _settings().CustomDoh;
        var draft = CustomDohBootstrap.Draft(old, endpoint, [.. manual.Select(a => a.ToString())]);
        CustomDohStatus = Strings.DohCustomResolving;
        _isSavingCustomDoh = true;
        MeasureDohCommand.RaiseCanExecuteChanged();
        _busyChanged();
        using var timeout = new CancellationTokenSource(DohMeasureTimeout);
        try
        {
            var resolved = await Task.Run(() => _resolve(draft, timeout.Token));
            var stored = await _store(resolved);
            if (!stored.Success)
            {
                CustomDohStatus = stored.Message ?? Strings.DohCustomResolveFailed;
                return;
            }
            _save(s => s with { CustomDoh = stored.Stored });
            RefreshCustomDohStatus();
        }
        catch (Exception ex) when (ex is DohException or OperationCanceledException)
        {
            // URL mới không có IP thì không ghi: máy Tự nhập cũ vẫn dùng tiếp.
            // The owner (macOS: background service) must accept it first; refused means nothing is saved.
            if (CustomDohBootstrap.AfterFailedResolve(old, draft) is { } keep
                && await _store(keep) is { Success: true } kept)
                _save(s => s with { CustomDoh = kept.Stored });
            CustomDohStatus = Strings.DohCustomResolveFailed;
        }
        finally
        {
            _isSavingCustomDoh = false;
            MeasureDohCommand.RaiseCanExecuteChanged();
            _busyChanged();
            _busyEnded();
        }
    }
}
