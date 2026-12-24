using LunaDns.App.Features;
using LunaDns.Core.Dns;
using LunaDns.Core.Domains;
using LunaDns.Core.Features;
using LunaDns.Core.Journal;
using LunaDns.Core.Logging;
using LunaDns.Core.Platform;
using LunaDns.Core.Probing;
using LunaDns.Core.Settings;
using Microsoft.Extensions.Logging;

namespace LunaDns.App;

/// <summary>
/// Composition root của giao diện. Tính năng nằm sau <see cref="IFeatureController"/>: Windows tự giữ FeatureSet
/// (LocalFeatureController, ctor hoàn tác Journal còn sót; bên gọi phải giữ khoá một-bản-chạy trước), macOS gửi lệnh tới dịch vụ nền.
/// DisposeAsync của bản Windows hoàn tác toàn bộ: KHÔNG dựng lớp này cho --report hay --cleanup.
/// </summary>
internal sealed partial class AppServices : IAsyncDisposable
{
    private readonly JsonFileSettingsStore _settingsStore;
    private readonly ProbeRunner _probes;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly object _settingsLock = new();
    private volatile AppSettings _settings;

    public AppServices(AppPaths paths, Func<AppServices, IFeatureController> features, ILoggerFactory loggerFactory, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        paths.EnsureCreated();
        Paths = paths;
        LoggerFactory = loggerFactory;
        _time = time ?? TimeProvider.System;
        _logger = loggerFactory.CreateLogger<AppServices>();
        _settingsStore = new JsonFileSettingsStore(paths.SettingsFile);
        _settings = _settingsStore.Load();
        if (_settingsStore.DroppedDomains > 0) LogDroppedDomains(_logger, _settingsStore.DroppedDomains);
        Features = features(this);
        _probes = new ProbeRunner(() => Settings, loggerFactory);
    }

    /// <summary>Bản tại chỗ (Windows, và test): FeatureSet đọc settings hiện tại của chính AppServices này.</summary>
    public AppServices(AppPaths paths, INetworkConfigurator configurator, ILoggerFactory loggerFactory, TimeProvider? time = null)
        : this(paths, s => new LocalFeatureController(paths, configurator, () => s.Settings, loggerFactory, time, change => s.UpdateSettings(change)),
            loggerFactory, time)
    {
    }

    public AppPaths Paths { get; }

    /// <summary>D7: kiểm tra mạng đã ra Internet chưa (HTTP thường tới điểm đối chứng). Test thay bằng bản giả.</summary>
    public ConnectivityCheck Connectivity { get; set; } = new(ConnectivityCheck.CreateHandler());

    public ILoggerFactory LoggerFactory { get; }

    public IFeatureController Features { get; }

    public RollbackResult StartupRollback => Features.StartupRollback;

    /// <summary>Gán là lưu settings.json ngay. Watchdog và DoH đọc giá trị mới ở lần khởi động dịch vụ kế tiếp.</summary>
    public AppSettings Settings
    {
        get => _settings;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_settingsLock)
            {
                _settingsStore.Save(value);
                _settings = value;
            }
        }
    }

    /// <summary>
    /// Đọc-sửa-ghi settings.json trong một khoá: giao diện (luồng UI) và FeatureResumer/DomainListService (luồng nền) cùng sửa
    /// các trường khác nhau, ghi đè cả bản sẽ làm mất thay đổi của bên kia (0.14.1). <paramref name="change"/> phải thuần, nhanh.
    /// Ghi file lỗi thì ném IOException/UnauthorizedAccessException và Settings giữ nguyên.
    /// </summary>
    public (AppSettings Before, AppSettings After) UpdateSettings(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_settingsLock)
        {
            var before = _settings;
            var after = change(before);
            ArgumentNullException.ThrowIfNull(after);
            _settingsStore.Save(after);
            _settings = after;
            return (before, after);
        }
    }

    /// <summary>Kết quả "Kiểm tra" gần nhất, dùng cho nút "Chẩn đoán" (KH5 quyết định 15).</summary>
    public IReadOnlyList<ProbeResult>? LastProbe { get; private set; }

    /// <summary>Lượt "Tìm cấu hình hợp mạng" gần nhất trong phiên này (cho báo cáo và bản tóm tắt); null nếu chưa chạy.</summary>
    public TuneResult? LastTune { get; private set; }

    /// <summary>
    /// Log file xoay vòng trong thư mục log của AppPaths (spec 6). Dùng LoggerFactory.AddProvider (không dùng LoggerFactory.Create)
    /// để factory sở hữu provider và đóng file khi Dispose. --cleanup và --report (T7) dùng chung hàm này.
    /// </summary>
    public static ILoggerFactory CreateLoggerFactory(AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var factory = new LoggerFactory();
        factory.AddProvider(new RollingFileLoggerProvider(paths.LogDirectory));
        return factory;
    }

    public Task<DomainSelection?> GetDomainsAsync() => Features.GetDomainsAsync();

    /// <summary>
    /// Áp rồi mới lưu (spec KH8 3.1): settings.json chỉ ghi khi máy đã chạy theo danh sách mới. Windows: controller lưu
    /// trong cổng của DomainListService (D4); macOS: daemon tự lưu.
    /// </summary>
    public Task<DomainApplyResult> ApplyDomainsAsync(DomainSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        return Features.ApplyDomainsAsync(selection);
    }

    public Task<DomainListState?> GetDomainListAsync() => Features.GetDomainListAsync();

    /// <summary>Sends the custom DoH server to its owner (macOS: the background service); Windows stores nothing here.</summary>
    public Task<CustomDohApplyResult> SetCustomDohAsync(CustomDoh custom) => Features.SetCustomDohAsync(custom);

    public Task<DomainListOfferResult> OfferDomainListAsync(byte[] file) => Features.OfferDomainListAsync(file);

    /// <summary>Áp rồi mới lưu DomainListUpdates, trong cổng của DomainListService (Windows) hoặc daemon (macOS). Lưu lỗi thì áp ngược lại.</summary>
    public Task<DomainListOfferResult> SetDomainListEnabledAsync(bool enabled) => Features.SetDomainListEnabledAsync(enabled);

    /// <summary>Catalog đang có hiệu lực ở nơi giữ thật; hỏi không được thì chỉ lớp 1.</summary>
    public async Task<EffectiveCatalog> CatalogAsync() =>
        await GetDomainListAsync().ConfigureAwait(false) is { } state ? EffectiveCatalog.From(state.Added, state.Issued) : EffectiveCatalog.Builtin;

    /// <summary>Lấy IP cho URL DoH tự nhập qua chuỗi DoH dựng sẵn (D2), không qua DNS hệ thống.</summary>
    public async Task<CustomDoh> ResolveCustomDohAsync(CustomDoh custom, CancellationToken cancellationToken)
    {
        using var doh = DohClient.Create(Settings.BootstrapDohServers(), LoggerFactory.CreateLogger<DohClient>());
        return await CustomDohBootstrap.ResolveAsync(custom, new DohHostResolver(doh), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Nút "Đo" (D2). Tự nhập phân giải lại trước; lỗi thì đo bằng IP cũ, máy đó có thể ra "lỗi".
    /// Không ghi Settings (hàm chạy ở luồng nền): trả về CustomDoh đã phân giải lại để giao diện tự áp ở luồng UI.
    /// </summary>
    /// <param name="timeout">Thời gian tổng cho cả phân giải lại lẫn đo; hết giờ thì máy chưa xong ra "lỗi".</param>
    public async Task<DohMeasurement> MeasureDohAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var started = _time.GetTimestamp();
        var resolved = await RefreshCustomDohAsync(timeout, cancellationToken).ConfigureAwait(false);
        var remaining = timeout - _time.GetElapsedTime(started);
        var results = await DohLatencyMeter.Create(LoggerFactory)
            .MeasureAsync(DohCatalog.Choices(resolved ?? Settings.CustomDoh), remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero, cancellationToken)
            .ConfigureAwait(false);
        return new DohMeasurement(results, resolved);
    }

    /// <summary>Phân giải lại host Tự nhập (D2). Lỗi hoặc không có Tự nhập thì null; người gọi dùng IP cũ.</summary>
    /// <param name="resolve">Test seam; null resolves through <see cref="ResolveCustomDohAsync"/>.</param>
    internal async Task<CustomDoh?> RefreshCustomDohAsync(TimeSpan timeout, CancellationToken cancellationToken,
        Func<CustomDoh, CancellationToken, Task<CustomDoh>>? resolve = null)
    {
        var custom = Settings.CustomDoh;
        if (custom is null || !CustomDohParser.TryParseEndpoint(custom.Endpoint, out _)) return null;
        using var resolveTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        resolveTimeout.CancelAfter(timeout);
        try
        {
            var resolved = await (resolve ?? ResolveCustomDohAsync)(custom, resolveTimeout.Token).ConfigureAwait(false);
            if (resolved.SameAs(custom)) return resolved;
            // Review I3: the user may have saved another server while this resolved. Pushing the stale one would
            // overwrite it in the background service, and the next start would copy it back into the app. Drop it.
            if (!SameServer(custom, Settings.CustomDoh)) return null;
            // macOS: the background service owns the server; if it refuses, treat it as not re-resolved. The check above
            // and the push are not atomic, so the service compares against the server this started from (custom-doh-changed).
            var stored = await Features.SetCustomDohAsync(resolved, expected: custom).ConfigureAwait(false);
            return stored.Success ? stored.Stored : null;
        }
        catch (Exception ex) when (ex is DohException
                                   || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null; // giữ IP cũ; kết quả đo cho thấy máy đó có dùng được không
        }
    }

    /// <summary>Same endpoint and manual addresses: what the user typed, as opposed to the addresses resolved for it.</summary>
    internal static bool SameServer(CustomDoh started, CustomDoh? now) =>
        now is not null
        && string.Equals(started.Endpoint, now.Endpoint, StringComparison.Ordinal)
        && started.ManualAddresses.SequenceEqual(now.ManualAddresses, StringComparer.Ordinal);

    /// <summary>Thời gian đo DoH trong một lượt dò D3 (cả lượt tối đa 60 giây, do giao diện giữ).</summary>
    internal static readonly TimeSpan TuneDohTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// "Tìm cấu hình hợp mạng" (D3) trên 4 host Steam. Không ghi Settings (chạy ở luồng nền): trả TuneRun để giao diện áp ở
    /// luồng UI. Tổ hợp "đang dùng" lấy từ nơi giữ thật (macOS: daemon); hỏi không được thì dùng mặc định.
    /// </summary>
    public async Task<TuneRun> TuneAsync(IProgress<TuneProgress>? progress, CancellationToken cancellationToken)
    {
        var current = await Features.GetTuningAsync().ConfigureAwait(false);
        // Phân giải lại Tự nhập và đo chung một hạn 10 giây (như MeasureDohAsync).
        var started = _time.GetTimestamp();
        var resolved = await RefreshCustomDohAsync(TuneDohTimeout, cancellationToken).ConfigureAwait(false);
        var choices = TuneChoices(resolved ?? Settings.CustomDoh);
        var meter = DohLatencyMeter.Create(LoggerFactory);
        var clients = new List<DohClient>();
        try
        {
            var tuner = new NetworkTuner(
                (c, token) =>
                {
                    var remaining = TuneDohTimeout - _time.GetElapsedTime(started);
                    return meter.MeasureAsync(c, remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero, token);
                },
                new SystemHostResolver(LoggerFactory.CreateLogger<SystemHostResolver>()),
                server =>
                {
                    var client = DohClient.Create([server], LoggerFactory.CreateLogger<DohClient>());
                    lock (clients) clients.Add(client);
                    return new DohHostResolver(client);
                },
                candidate => new TlsProbe(candidate.Split, candidate.Delay, LoggerFactory.CreateLogger<TlsProbe>()),
                loggers: LoggerFactory);
            var result = await tuner
                .RunAsync(ProbeTargets.Steam, choices, current?.Candidate ?? TuneCandidate.Default, progress, cancellationToken)
                .ConfigureAwait(false);
            LastTune = result;
            ProbeSummary? summary = null;
            if (result.Probe.Count > 0)
            {
                LastProbe = result.Probe;
                summary = ProbeSummary.Create(result.Probe, _time.GetLocalNow(), _ => DomainGroup.Steam);
            }
            return new TuneRun(result, current, resolved, summary);
        }
        finally
        {
            foreach (var client in clients) client.Dispose();
        }
    }

    /// <summary>Máy DoH để dò: 4 máy dựng sẵn và máy Tự nhập nếu dùng được, trên cả hai nền tảng (0.17).</summary>
    internal static IReadOnlyList<DohChoice> TuneChoices(CustomDoh? custom) => DohCatalog.Choices(custom);

    /// <summary>
    /// Windows: lưu trước (FeatureSet đọc settings lúc khởi động lại); lỗi thì FeatureSet đặt lại bản cũ và bật lại đúng các
    /// tính năng đang chạy. macOS: daemon tự áp và lưu; xong mới chép vào settings.json của app để Kiểm tra dùng cùng cấu hình.
    /// Không ghi được settings.json thì báo lỗi thay vì ném.
    /// </summary>
    public async Task<TuningApplyResult> ApplyTuningAsync(DohProvider doh, TuneCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (Features.Availability != ControllerAvailability.Local)
        {
            var remote = await Features.ApplyTuningAsync(doh, candidate).ConfigureAwait(false);
            if (!remote.Success) return remote;
            if (!TryUpdateSettings(s => s.WithTuning(doh, candidate), out _, out _))
            {
                // daemon đã áp và lưu; bản chép của app chỉ giữ trong bộ nhớ
                lock (_settingsLock) _settings = _settings.WithTuning(doh, candidate);
            }
            return remote;
        }
        if (!TryUpdateSettings(s => s.WithTuning(doh, candidate), out var previous, out var saveError))
            return new TuningApplyResult(false, saveError); // chưa đổi gì
        string? restoreError = null;
        var result = await Features.ApplyTuningAsync(doh, candidate, () =>
        {
            // Chỉ trả lại các trường WithTuning đã đổi: trường khác (Wanted của FeatureResumer...) có thể đã đổi trong lúc áp.
            // Ghi file lỗi thì vẫn đặt bản cũ trong bộ nhớ để lần chạy lại đọc đúng cấu hình cũ.
            if (!TryUpdateSettings(s => RestoreTuning(s, previous), out _, out restoreError))
            {
                lock (_settingsLock) _settings = RestoreTuning(_settings, previous);
            }
        }).ConfigureAwait(false);
        return result.Success || restoreError is null ? result : result with { Message = $"{result.Message} {restoreError}" };
    }

    /// <summary>Đúng các trường <see cref="AppSettings.WithTuning"/> ghi, lấy từ <paramref name="previous"/>.</summary>
    internal static AppSettings RestoreTuning(AppSettings current, AppSettings previous) =>
        current with
        {
            Doh = previous.Doh,
            PreferGoogleDoh = previous.PreferGoogleDoh,
            SplitMode = previous.SplitMode,
            SplitRecords = previous.SplitRecords,
            SplitDelayMs = previous.SplitDelayMs,
        };

    /// <summary>
    /// D1 áp nóng sau khi người dùng chỉnh: settings đã lưu lúc chỉnh (luồng UI), ở đây chỉ đẩy bản đang lưu xuống FeatureSet
    /// (Windows) hoặc daemon (macOS) và KHÔNG ghi lại settings.json. Ghi lại sau khi chờ câu trả lời sẽ đè chỉnh tay mới hơn
    /// (50 → 80 trong lúc áp 50) và ghi settings từ luồng nền. Lỗi áp thì báo; settings giữ bản người dùng chọn.
    /// </summary>
    public Task<TuningApplyResult> ApplySavedTuningAsync()
    {
        var settings = Settings;
        return Features.ApplyTuningAsync(LiveDoh(settings, Features.Availability), settings.CurrentCandidate());
    }

    /// <summary>
    /// The provider a live apply sends. macOS: the URL fields only show once "Tự nhập" is picked, and the background service
    /// refuses Custom until set-custom-doh has stored a server. Until a usable server is saved, send what
    /// <see cref="AppSettings.DohServers"/> falls back to (Cloudflare, as Windows does with Custom and no server), so app and
    /// service resolve through the same servers and no error shows. Saving the server changes the tuning signature, and the
    /// next live apply sends Custom. Windows is unchanged: FeatureSet reads the settings itself.
    /// </summary>
    internal static DohProvider LiveDoh(AppSettings settings, ControllerAvailability availability) =>
        availability != ControllerAvailability.Local
        && settings.EffectiveDoh() == DohProvider.Custom
        && CustomDohParser.ToServer(settings.CustomDoh) is null
            ? DohProvider.Cloudflare
            : settings.EffectiveDoh();

    /// <summary>
    /// <see cref="UpdateSettings"/>; lỗi ghi file thì trả lời cho người dùng thay vì ném (Settings giữ nguyên).
    /// <paramref name="before"/> là bản ngay trước khi sửa, kể cả khi ghi lỗi.
    /// </summary>
    private bool TryUpdateSettings(Func<AppSettings, AppSettings> change, out AppSettings before, out string? error)
    {
        before = _settings;
        try
        {
            before = UpdateSettings(change).Before;
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogSettingsSaveFailed(_logger, ex);
            error = Strings.Format(nameof(Strings.SettingsSaveFailedFormat), ex.Message);
            return false;
        }
    }

    public async Task<ProbeSummary> ProbeAsync(CancellationToken cancellationToken)
    {
        var selection = await ProbeSelectionAsync();
        var catalog = await CatalogAsync();
        var results = await _probes.RunAsync(selection, cancellationToken);
        LastProbe = results;
        return ProbeSummary.Create(results, _time.GetLocalNow(), h => ProbeTargets.GroupOf(h, selection, catalog));
    }

    /// <summary>Kiểm tra theo lựa chọn của nơi giữ thật (macOS: dịch vụ nền); hỏi không được thì dùng settings.json của app.</summary>
    internal async Task<DomainSelection> ProbeSelectionAsync() => await GetDomainsAsync() ?? Settings.Domains;

    public Task<IReadOnlyList<ProbeResult>> ProbeDomainsAsync(IReadOnlyList<string> hosts, CancellationToken cancellationToken) =>
        _probes.RunAsync(hosts, cancellationToken);

    /// <summary>
    /// K1: đường đi qua LunaDNS cho 4 host Steam (thẻ Kết luận chỉ nói về Steam; nhóm khác giữ trạng thái riêng ở khu Tên miền).
    /// Nhóm Steam không nằm trong danh sách định tuyến thì không có gì để thử: <see cref="RouteVerdict.NotApplicable"/>.
    /// Ném OperationCanceledException khi <paramref name="cancellationToken"/> bị huỷ (lượt mới thay chỗ).
    /// </summary>
    public async Task<RouteReport> CheckRouteAsync(RouteFeatures features, CancellationToken cancellationToken)
    {
        var selection = await ProbeSelectionAsync();
        IReadOnlyList<string> hosts = selection.IsEnabled(DomainGroup.Steam) ? ProbeTargets.Steam : [];
        return await _probes.CheckRouteAsync(features, hosts, Connectivity, cancellationToken);
    }

    /// <summary>Kiểm tra ngầm 4 host Steam cho hồ sơ theo mạng; không ghi LastProbe để nút Chẩn đoán giữ lần Kiểm tra của người dùng.</summary>
    public Task<IReadOnlyList<ProbeResult>> ProbeSteamAsync(CancellationToken cancellationToken) =>
        _probes.RunAsync(ProbeTargets.Steam, cancellationToken);

    private volatile bool _serviceRemoved;

    /// <summary>
    /// macOS: dịch vụ nền vừa được gỡ (osascript thành công; nó đã tự hoàn tác khi nhận SIGTERM). Lần thoát sau đó không gửi
    /// disable-all/shutdown tới dịch vụ không còn, để không hiện hộp "không chắc đã khôi phục".
    /// </summary>
    public void MarkServiceRemoved() => _serviceRemoved = true;

    public Task<int> ShutdownAsync(ShutdownReason reason) => _serviceRemoved ? Task.FromResult(0) : Features.ShutdownAsync(reason);

    public async ValueTask DisposeAsync()
    {
        await Features.DisposeAsync();
        LoggerFactory.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Không ghi được settings.json khi áp cấu hình dò được.")]
    private static partial void LogSettingsSaveFailed(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "settings.json có {Count} tên miền tuỳ chỉnh không hợp lệ, đã bỏ qua.")]
    private static partial void LogDroppedDomains(ILogger logger, int count);
}

/// <summary>Kết quả nút "Đo": số đo từng máy và CustomDoh vừa phân giải lại (null nếu không có/không phân giải được).</summary>
public sealed record DohMeasurement(IReadOnlyList<DohLatency> Results, CustomDoh? Resolved);

/// <param name="Current">Cấu hình trước khi dò; null nếu không hỏi được nơi giữ thật.</param>
/// <param name="ResolvedCustom">Tự nhập đã phân giải lại, để giao diện lưu ở luồng UI (như nút Đo).</param>
/// <param name="Summary">Kết quả phân loại nhóm Steam cho khối Kiểm tra; null khi không máy DoH nào trả lời.</param>
public sealed record TuneRun(TuneResult Result, TuningState? Current, CustomDoh? ResolvedCustom, ProbeSummary? Summary);
