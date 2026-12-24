using System.Collections.ObjectModel;
using Avalonia.Threading;
using LunaDns.App.DomainList;
using LunaDns.App.Features;
using LunaDns.App.NetworkProfiles;
using LunaDns.App.Notifications;
using LunaDns.App.Updates;
using LunaDns.Core.Diagnostics;
using LunaDns.Core.Dns;
using LunaDns.Core.Domains;
using LunaDns.Core.Features;
using LunaDns.Core.Hosts;
using LunaDns.Core.Platform;
using LunaDns.Core.Probing;
using LunaDns.Core.Settings;
using LunaDns.Core.Tls;
using LunaDns.Core.Updates;
using Microsoft.Extensions.Logging;

namespace LunaDns.App.ViewModels;

/// <summary>
/// Màn hình chính (spec 4.8, KH6 3.1). Mọi lệnh gọi IFeatureController qua Task.Run vì Configurator (Windows) chặn luồng.
/// FeatureStopped (luồng nền của watchdog) được chuyển về luồng UI bằng Dispatcher.UIThread.Post.
/// Timer 2 giây hỏi lại trạng thái (macOS: hỏi dịch vụ nền, nên bắt được cả "lunadns on/off" từ Terminal).
/// Overall (huy hiệu header, icon khay) tính lại mỗi khi trạng thái, việc đang chạy hoặc thông báo đổi.
/// </summary>
internal sealed partial class MainViewModel : ObservableObject, IDisposable, INetworkProfileHost
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(30);
    private static readonly HttpClient UpdateHttp = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly HttpClient UpdateDownloadHttp = new() { Timeout = TimeSpan.FromMinutes(10) };
    private static readonly HttpClient DomainListHttp = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly TimeSpan StatusInterval = TimeSpan.FromSeconds(2);

    /// <summary>B11: cửa sổ ẩn thì chỉ icon thanh menu/khay cần trạng thái, hỏi thưa hơn.</summary>
    private static readonly TimeSpan HiddenStatusInterval = TimeSpan.FromSeconds(15);

    /// <summary>Tự kiểm cập nhật sau khi khởi động xong, để không tranh mạng với lần kiểm kết nối đầu.</summary>
    private static readonly TimeSpan UpdateStartupDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromHours(24);

    private readonly AppServices _services;
    private readonly IUserPrompts _prompts;
    private readonly ISystemShell _shell;
    private readonly Maintenance _maintenance;
    private readonly Func<Task> _quit;
    private readonly ILogger _logger;
    private readonly DispatcherTimer _timer;
    private readonly Func<Task<ServiceInstallResult>>? _installService;
    /// <summary>Spec 0.15.0: null ⇒ bản portable, nút "Tải" mở trang Release. Task 6 nối vào dải báo.</summary>
    private readonly UpdateFolder _updateFolder;
    private (bool Dns, bool Proxy, ControllerAvailability Availability, bool Outdated) _shown;
    private bool _polling;
    private ProbeSummary? _summary;
    /// <summary>D7: lượt Kiểm tra gần nhất có host không vào được và mạng chưa thông (captive portal hoặc ngoại tuyến).</summary>
    private bool _networkDown;
    private string _probeStatus = Strings.NotCheckedYet;
    private string _probeHint = string.Empty;
    private string _message = string.Empty;
    /// <summary>File báo cáo vừa lưu: thanh thông báo có nút Hiện trong Finder/Explorer (U2). Thông báo khác thì mất.</summary>
    private string? _revealPath;
    private Tone _messageTone;
    private bool _canApplyRecommended;
    private bool _anyOn;
    private int _busyCount;
    private OverallState _overall;
    private DomainSelection _domains = new();
    private EffectiveCatalog _catalog = EffectiveCatalog.Builtin;
    private readonly DomainListUpdater _domainListUpdater;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TuningCoalescer _tuningCoalescer;
    private bool _disposed;
    private bool _applyingDomains;
    private bool _daemonNeedsUpdate;
    private bool _showProbeCustomHint;
    private static readonly TimeSpan ResumeWaitStep = TimeSpan.FromMilliseconds(500);
    private const int ResumeWaitSteps = 20;
    private WantedFeatures _carried = WantedFeatures.None;
    private WantedFeatures? _dismissedResume;
    private ResumeNotice? _resumeNotice;
    private (bool Show, bool On) _autoResumeShown;
    /// <summary>Windows: chưa chạy xong tự bật lúc mở app, nên chưa hiện banner U1 (tránh hiện rồi tắt ngay).</summary>
    private bool _startupResumePending;
    /// <summary>Cửa sổ đang hiện và không thu nhỏ (App báo qua SetWindowShown; mở thu nhỏ thì App báo false ngay).</summary>
    private bool _windowShown = true;
    /// <summary>Hồ sơ theo mạng; null khi không có INetworkIdentity (test) hoặc không mở được profiles.json.</summary>
    private readonly NetworkProfileCoordinator? _profiles;
    private readonly NetworkWatcher? _watcher;
    /// <summary>K1: kiểm tra đường đi qua LunaDNS, chạy theo sự kiện (không theo timer 2 giây).</summary>
    private readonly RouteMonitor _route;
    /// <summary>"Kiểm tra" đang chạy (thẻ Kết luận ghi "Đang kiểm tra…").</summary>
    private bool _checking;
    private VerdictCard _verdict;
    private bool _isStillStuckOpen;
    private IReadOnlyList<StillStuckItem> _stillStuckItems = [];
    private readonly FeatureEnabler _enabler;
    private readonly StillStuckCommands _stillStuckCommands;
    private readonly IHostsOverrideReader _hostsReader = PlatformInfo.CreateHostsOverrideReader();
    private string? _hostsWarning;

    /// <param name="installService">macOS: cài dịch vụ nền (osascript). null trên Windows.</param>
    /// <param name="networkIdentity">Nhận diện mạng cho hồ sơ theo mạng; null thì tắt tính năng (test).</param>
    public MainViewModel(AppServices services, IUserPrompts prompts, ISystemShell shell, Func<Task> quit,
        Func<Task<ServiceInstallResult>>? installService = null, INetworkIdentity? networkIdentity = null, IAutostart? autostart = null,
        AppNotifications? notifications = null, Updates.IUpdateInstaller? updateInstaller = null)
    {
        _installService = installService;
        _notifications = notifications;
        _services = services;
        _route = new RouteMonitor((features, token) => Task.Run(() => _services.CheckRouteAsync(features, token), token));
        _route.Changed += (_, _) =>
        {
            ShowSummary(); // dòng Steam trong Chi tiết theo kết quả K1
            RefreshVerdict();
        };
        _verdict = VerdictCard.From(null, null, new VerdictStatus(services.Features.Status, []), null);
        _prompts = prompts;
        _shell = shell;
        _enabler = new FeatureEnabler(EnableViaServiceAsync, prompts.ConfirmAsync);
        _maintenance = new Maintenance(prompts, shell, autostart);
        _updateFolder = PlatformInfo.CreateUpdateFolder(services.Paths);
        UpdateBanner = new UpdateBannerViewModel(shell, AppInfo.Version, OnError,
            () => _services.Settings.SkippedUpdateVersion, version => SaveSettings(s => s with { SkippedUpdateVersion = version }), Banners,
            updateInstaller is null ? null : DownloadUpdateAsync, updateInstaller, updateInstaller is null ? null : prompts);
        SteamHint = new SteamRestartHintViewModel(shell, Banners, () => _services.Settings.SteamRestartHintShown,
            () => SaveSettings(s => s with { SteamRestartHintShown = true }), OnError);
        Banners.Changed += (_, _) => RaiseBannerProperties();
        _quit = quit;
        Autostart = new AutostartViewModel(autostart, OnError, services.LoggerFactory.CreateLogger<AutostartViewModel>());
        _tuningCoalescer = new TuningCoalescer(TimeSpan.FromMilliseconds(800), TimeProvider.System, ShouldApplyTuning, ApplyTuningLiveAsync);
        _logger = services.LoggerFactory.CreateLogger<MainViewModel>();
        // KH6 U0: PUBG ra khỏi v1, giao diện chỉ còn hai công tắc.
        Features =
        [
            new FeatureViewModel(Feature.DnsRouting, ToggleAsync, OnError),
            new FeatureViewModel(Feature.SniProxy, ToggleAsync, OnError),
        ];
        CheckCommand = new AsyncCommand(CheckAsync, OnError, () => !_isTuning);
        ApplyRecommendedCommand = new AsyncCommand(ApplyRecommendedAsync, OnError, () => !_isTuning);
        DisableAllCommand = new AsyncCommand(DisableAllAsync, OnError, () => _anyOn || HasAttention);
        DiagnosticsCommand = new AsyncCommand(DiagnosticsAsync, OnError);
        CopySummaryCommand = new AsyncCommand(CopySummaryAsync, OnError);
        OpenLogFolderCommand = new AsyncCommand(OpenLogFolderAsync, OnError);
        RevealReportCommand = new AsyncCommand(RevealReportAsync, OnError);
        CheckUpdateCommand = new AsyncCommand(CheckUpdateAsync, OnError);
        UninstallAppCommand = new AsyncCommand(UninstallAppAsync, OnError);
        DismissMessageCommand = new AsyncCommand(DismissMessageAsync, OnError);
        _pages.PropertyChanged += OnPageChanged;
        QuitCommand = new AsyncCommand(quit, OnError);
        InstallServiceCommand = new AsyncCommand(InstallServiceAsync, OnError);
        ResumeCommand = new AsyncCommand(ResumeMissingAsync, OnError);
        DismissResumeCommand = new AsyncCommand(DismissResumeAsync, OnError);
        ToggleAutoResumeCommand = new AsyncCommand(ToggleAutoResumeAsync, OnError);
        MeasureDohCommand = new AsyncCommand(MeasureDohAsync, OnError, () => !_isSavingCustomDoh && !_isTuning);
        // Không dò khi việc khác đang chạy: Đo/Lưu Tự nhập/thẻ/Kiểm tra có thể ghi settings giữa lúc áp cấu hình dò được.
        TuneCommand = new AsyncCommand(TuneAsync, OnError, () => !_isTuning && !_isMeasuringDoh && !_isSavingCustomDoh && _busyCount == 0);
        StopTuneCommand = new AsyncCommand(StopTuneAsync, OnError, () => _isTuning && !_applyingTune);
        SaveCustomDohCommand = new AsyncCommand(SaveCustomDohAsync, OnError, () => !_isMeasuringDoh);
        ForgetNetworkCommand = new AsyncCommand(ForgetNetworkAsync, OnError);
        DismissNetworkBlockedCommand = new AsyncCommand(DismissNetworkBlockedAsync, OnError);
        EnableNeededCommand = new AsyncCommand(EnableNeededAsync, OnError);
        ToggleRememberPerNetworkCommand = new AsyncCommand(ToggleRememberPerNetworkAsync, OnError);
        ClearNetworkProfilesCommand = new AsyncCommand(ClearNetworkProfilesAsync, OnError);
        VerdictActionCommand = new AsyncCommand(RunVerdictActionAsync, OnError);
        EnableBothCommand = new AsyncCommand(EnableBothAsync, OnError);
        OpenHostsFolderCommand = new AsyncCommand(OpenHostsFolderAsync, OnError);
        _stillStuckCommands = new StillStuckCommands(EnableBothCommand, TuneCommand, OpenHostsFolderCommand, DiagnosticsCommand);
        if (networkIdentity is not null)
        {
            if (OpenProfiles(_services.Paths.ProfilesFile) is { } store)
            {
                _profiles = new NetworkProfileCoordinator(store, this, TimeProvider.System,
                    _services.LoggerFactory.CreateLogger<NetworkProfileCoordinator>());
                _profiles.Changed += RaiseNetworkProperties;
                _profiles.Retuned += tuning => ShowMessage(Strings.Format(nameof(Strings.RetunedFormat), tuning), Tone.Info);
                RefreshSavedNetworks();
            }
            // Theo dõi đổi mạng cả khi không mở được profiles.json: kết quả Kiểm tra/K1 cũ vẫn phải bỏ khi sang mạng khác.
            _watcher = new NetworkWatcher(networkIdentity, TimeProvider.System);
            _watcher.Changed += s => Dispatcher.UIThread.Post(() =>
            {
                OnNetworkChanged();
                RunProfiles(p => p.OnNetworkChangedAsync(s));
            });
        }
        _customDohUrl = _services.Settings.CustomDoh?.Endpoint ?? string.Empty;
        _customDohAddresses = string.Join(", ", _services.Settings.CustomDoh?.ManualAddresses ?? []);
        RefreshCustomDohStatus();
        _domainListUpdater = new DomainListUpdater(DomainListHttp, DomainListUpdater.DefaultUrl(AppInfo.Repository), _services.Features,
            TimeProvider.System, _services.LoggerFactory.CreateLogger<DomainListUpdater>());
        DomainList = new DomainListRowViewModel(_services.GetDomainListAsync, _services.SetDomainListEnabledAsync, _domainListUpdater.CheckNowAsync,
            () => _domainListUpdater.LastCheck, () => _domainListUpdater.IsChecking, () => _domainListUpdater.ReapplyFailures,
            () => _busyCount > 0 || _applyingDomains, TimeProvider.System, a => Dispatcher.UIThread.Post(a), OnError);
        DomainList.CatalogChanged += async (_, _) =>
        {
            try
            {
                await ReloadCatalogAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                OnError(ex);
            }
        };
        _domainListUpdater.Changed += (_, _) => Dispatcher.UIThread.Post(() => DomainList.OnBackgroundCheckAsync().ContinueWith(
            t => OnError(t.Exception!.GetBaseException()), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default));
        _services.Features.FeatureStopped += OnFeatureStopped;
        _timer = new DispatcherTimer(StatusInterval, DispatcherPriority.Background, async (_, _) => await PollAsync());
        _overall = OverallState.From(_services.Features.Status, busy: false, attention: false);
        _startupResumePending = _services.Features.Availability == ControllerAvailability.Local;
        Refresh();
    }

    public IReadOnlyList<FeatureViewModel> Features { get; }

    public ObservableCollection<ProbeLineViewModel> ProbeLines { get; } = [];

    /// <summary>Khu "Tên miền" (spec KH8 5.1): ba nhóm dựng sẵn rồi Tuỳ chỉnh.</summary>
    public ObservableCollection<DomainGroupViewModel> DomainGroups { get; } = [];

    /// <summary>Dòng "Tự cập nhật danh sách tên miền" dưới ba nhóm dựng sẵn (spec D4); tự ẩn khi dịch vụ nền là bản cũ.</summary>
    public DomainListRowViewModel DomainList { get; }

    public string RoutedCountText => Strings.Format(nameof(Strings.DomainsRoutedCountFormat), FeatureDomains.Routed(_domains, _catalog).Count);

    /// <summary>Huy hiệu "MỚI" và viền vàng cho tới lần đầu bấm Xem/Sửa hoặc bật/tắt một nhóm.</summary>
    public bool ShowDomainsIntro => !_services.Settings.DomainsIntroSeen;

    /// <summary>Dưới kết quả Kiểm tra: Tuỳ chỉnh chỉ được kiểm vài tên miền đầu (mockup 1.2).</summary>
    public bool ShowProbeCustomHint
    {
        get => _showProbeCustomHint;
        private set => SetProperty(ref _showProbeCustomHint, value);
    }

    private readonly PageNavigator _pages = new();

    /// <summary>L1 (spec 2026-12-06): Màn chính hoặc trang Cài đặt, cùng cửa sổ.</summary>
    public AppPage Page => _pages.Page;

    public bool IsHomePage => _pages.IsHome;

    public bool IsSettingsPage => _pages.IsSettings;

    public AsyncCommand OpenSettingsCommand => _openSettings ??= new AsyncCommand(() =>
    {
        _pages.OpenSettings();
        return Task.CompletedTask;
    }, OnError);

    public AsyncCommand BackCommand => _back ??= new AsyncCommand(() =>
    {
        _pages.Back();
        return Task.CompletedTask;
    }, OnError);

    private AsyncCommand? _openSettings;
    private AsyncCommand? _back;

    /// <summary>Khay "Mở LunaDNS" luôn mở màn chính.</summary>
    public void ShowHomePage() => _pages.Back();

    /// <summary>Esc trong cửa sổ chính: true nếu đã dùng (đang ở Cài đặt, quay về màn chính).</summary>
    public bool HandleEscape() => _pages.HandleEscape();

    private void OnPageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PageNavigator.Page): OnPropertyChanged(nameof(Page)); break;
            case nameof(PageNavigator.IsHome): OnPropertyChanged(nameof(IsHomePage)); break;
            case nameof(PageNavigator.IsSettings): OnPropertyChanged(nameof(IsSettingsPage)); break;
        }
    }

    public AsyncCommand CheckCommand { get; }

    public AsyncCommand ApplyRecommendedCommand { get; }

    public AsyncCommand DisableAllCommand { get; }

    public AsyncCommand DiagnosticsCommand { get; }

    /// <summary>Chép bản tóm tắt ngắn (không IP) vào clipboard để dán cho người hỗ trợ.</summary>
    public AsyncCommand CopySummaryCommand { get; }

    /// <summary>U2: thư mục log của giao diện (~/Library/Application Support/LunaDNS/logs, %ProgramData%\LunaDNS\logs).</summary>
    public AsyncCommand OpenLogFolderCommand { get; }

    public AsyncCommand RevealReportCommand { get; }

    public AsyncCommand CheckUpdateCommand { get; }

    public AsyncCommand UninstallAppCommand { get; }

    public AsyncCommand DismissMessageCommand { get; }

    public AsyncCommand QuitCommand { get; }

    public AsyncCommand InstallServiceCommand { get; }

    /// <summary>U1: bật lại các tính năng lần trước để bật mà đang tắt (đường bật tay, có hộp thoại ghi đè proxy).</summary>
    public AsyncCommand ResumeCommand { get; }

    public AsyncCommand DismissResumeCommand { get; }

    public AsyncCommand ToggleAutoResumeCommand { get; }

    public bool ShowResumeNotice => _resumeNotice is not null;

    public string ResumeNoticeText => _resumeNotice?.Text ?? string.Empty;

    /// <summary>F1: ô "Tự bật lại"; ẩn khi không biết trạng thái (daemon cũ hoặc không trả lời).</summary>
    public bool ShowAutoResume => _services.Features.Resume is not null;

    public bool AutoResume => _services.Features.Resume?.Enabled ?? true;

    public UpdateBannerViewModel UpdateBanner { get; }

    /// <summary>L3: nhắc thoát hẳn Steam rồi mở lại, một lần sau lần bật đầu.</summary>
    public SteamRestartHintViewModel SteamHint { get; }

    public bool ShowSteamHintBanner => SteamHint.IsVisible && Banners.IsShown(BannerKind.SteamHint);

    private readonly AppNotifications? _notifications;

    /// <summary>Mọi đường bật tính năng đi qua đây; bật thành công thì (lần đầu) hiện nhắc Steam. Tiếp tục trên luồng UI vì FeatureEnabler được gọi từ đó.</summary>
    private async Task<FeatureResult> EnableViaServiceAsync(Feature feature, bool allowOverride)
    {
        var result = await Task.Run(() => _services.Features.EnableAsync(feature, allowOverride));
        if (result.Outcome == FeatureOutcome.Enabled) SteamHint.OnFeatureEnabled();
        return result;
    }

    /// <summary>K3: mỗi lúc một banner; còn lại gộp thành "+N thông báo".</summary>
    internal BannerQueue Banners { get; } = new();

    public bool ShowResumeBanner => ShowResumeNotice && Banners.IsShown(BannerKind.Resume);

    public bool ShowNetworkBlockedBanner => ShowNetworkBlocked && Banners.IsShown(BannerKind.NetworkBlocked);

    public bool ShowNetworkNeedsFeaturesBanner => NetworkNeedsFeaturesText is not null && Banners.IsShown(BannerKind.NetworkNeedsFeatures);

    public bool ShowUpdateBanner => UpdateBanner.IsVisible && Banners.IsShown(BannerKind.Update);

    /// <summary>Thanh thông báo chung (lỗi, báo cáo chẩn đoán, thông tin): chỉ hiện khi đang ở khe hiển thị hoặc là báo cáo (ghim).</summary>
    public bool ShowMessageBanner => HasMessage && Banners.IsShown(MessageKind);

    public bool HasOverflow => Banners.OverflowCount > 0;

    public string OverflowText => Strings.Format(nameof(Strings.BannerOverflowFormat), Banners.OverflowCount);

    public bool IsOverflowOpen
    {
        get => _overflowOpen && HasOverflow;
        set
        {
            if (_overflowOpen == value) return;
            _overflowOpen = value;
            OnPropertyChanged();
        }
    }

    public ObservableCollection<BannerOverflowItemViewModel> OverflowItems { get; } = [];

    public AsyncCommand ToggleOverflowCommand => _toggleOverflow ??= new AsyncCommand(() =>
    {
        IsOverflowOpen = !IsOverflowOpen;
        return Task.CompletedTask;
    }, OnError);

    private AsyncCommand? _toggleOverflow;
    private bool _overflowOpen;

    private BannerKind MessageKind => _revealPath is not null ? BannerKind.Report : _messageTone == Tone.Error ? BannerKind.Error : BannerKind.Info;

    private void PromoteBanner(BannerKind kind)
    {
        IsOverflowOpen = false;
        Banners.Promote(kind);
    }

    private void RaiseBannerProperties()
    {
        OverflowItems.Clear();
        foreach (var entry in Banners.Overflow) OverflowItems.Add(new BannerOverflowItemViewModel(entry, PromoteBanner, OnError));
        if (!HasOverflow) _overflowOpen = false;
        OnPropertyChanged(nameof(ShowResumeBanner));
        OnPropertyChanged(nameof(ShowNetworkBlockedBanner));
        OnPropertyChanged(nameof(ShowNetworkNeedsFeaturesBanner));
        OnPropertyChanged(nameof(ShowUpdateBanner));
        OnPropertyChanged(nameof(ShowSteamHintBanner));
        if (_windowShown && ShowSteamHintBanner) SteamHint.MarkSeen();
        OnPropertyChanged(nameof(ShowMessageBanner));
        OnPropertyChanged(nameof(HasOverflow));
        OnPropertyChanged(nameof(OverflowText));
        OnPropertyChanged(nameof(IsOverflowOpen));
    }

    /// <summary>F1 (spec 2026-11-29): công tắc "Tự chạy khi đăng nhập" ở khu Gỡ &amp; dọn.</summary>
    public AutostartViewModel Autostart { get; }

    /// <summary>Chỉ bản Windows do Setup cài có nút gỡ; bản portable và macOS gỡ theo guide.</summary>
    public bool CanUninstall { get; } = PlatformInfo.CanUninstall();

    /// <summary>Khu Cập nhật (spec D5).</summary>
    public string VersionText { get; } = Maintenance.VersionText(AppInfo.Version);

    /// <summary>macOS ẩn mục Nâng cao: dịch vụ nền chưa nhận settings từ giao diện.</summary>
    public bool HasAdvancedSettings { get; } = PlatformInfo.HasAdvancedSettings();

    /// <summary>
    /// macOS: banner "dịch vụ nền chưa cài / không trả lời / bản cũ không biết set-domains / tài khoản khác đang dùng"
    /// (mockup 1.4), kèm nút cài trừ khi tài khoản khác đang ngồi trước máy (B4).
    /// </summary>
    public bool ShowServiceSetup => ServiceSetup is not null;

    public string ServiceSetupText => ServiceSetup?.Text ?? string.Empty;

    public bool ShowInstallServiceButton => ServiceSetup?.ButtonText is not null;

    public string InstallServiceText => ServiceSetup?.ButtonText ?? Strings.InstallServiceButton;

    private ServiceBanner? ServiceSetup =>
        ServiceBanner.From(_services.Features.Availability, _daemonNeedsUpdate || _services.Features.ServiceOutdated);

    internal static TimeSpan PollInterval(bool windowShown) => windowShown ? StatusInterval : HiddenStatusInterval;

    /// <summary>Cửa sổ hiện/ẩn (kể cả thu nhỏ): đổi nhịp hỏi trạng thái; hiện lại thì hỏi ngay (B11).</summary>
    public void SetWindowShown(bool shown)
    {
        _windowShown = shown;
        if (shown && ShowSteamHintBanner) SteamHint.MarkSeen();
        var interval = PollInterval(shown);
        if (_timer.Interval == interval) return;
        _timer.Interval = interval;
        if (shown && _timer.IsEnabled) _ = PollAsync();
    }

    public string ProbeStatus
    {
        get => _probeStatus;
        private set => SetProperty(ref _probeStatus, value);
    }

    /// <summary>Một câu dưới các dòng kết quả: "không thấy bị chặn" hoặc gợi ý khi có máy chủ không vào được.</summary>
    public string ProbeHint
    {
        get => _probeHint;
        private set
        {
            if (SetProperty(ref _probeHint, value)) OnPropertyChanged(nameof(HasProbeHint));
        }
    }

    public bool HasProbeHint => _probeHint.Length > 0;

    public bool CanApplyRecommended
    {
        get => _canApplyRecommended;
        private set => SetProperty(ref _canApplyRecommended, value);
    }

    public string Message => _message;

    public Tone MessageTone => _messageTone;

    public bool HasMessage => _message.Length > 0;

    public bool CanRevealReport => _revealPath is not null;

    /// <summary>K2: thẻ Kết luận (một câu về Steam, một nút chính). Icon khay vẫn theo <see cref="Overall"/>.</summary>
    public VerdictCard Verdict
    {
        get => _verdict;
        private set => SetProperty(ref _verdict, value);
    }

    /// <summary>Nút chính của thẻ Kết luận: chạy lệnh ứng với <see cref="VerdictCard.Action"/>.</summary>
    public AsyncCommand VerdictActionCommand { get; }

    /// <summary>K4: bảng "Vẫn không vào được?" đang mở dưới thẻ Kết luận.</summary>
    public bool IsStillStuckOpen
    {
        get => _isStillStuckOpen;
        private set
        {
            if (value) RefreshStillStuck();
            SetProperty(ref _isStillStuckOpen, value);
        }
    }

    /// <summary>K4: các dòng của bảng "Vẫn không vào được?" (thoát Steam, Bật cả hai, dò cấu hình, file hosts, chẩn đoán).</summary>
    public IReadOnlyList<StillStuckItem> StillStuckItems
    {
        get => _stillStuckItems;
        private set => SetProperty(ref _stillStuckItems, value);
    }

    /// <summary>K5: dòng hosts lạ đè tên miền đang định tuyến; rỗng khi không có hoặc không đọc được file.</summary>
    public string? HostsWarningText
    {
        get => _hostsWarning;
        private set
        {
            if (SetProperty(ref _hostsWarning, value)) OnPropertyChanged(nameof(HasHostsWarning));
        }
    }

    public bool HasHostsWarning => !string.IsNullOrEmpty(_hostsWarning);

    /// <summary>K4 (2): bật cả Định tuyến DNS và Proxy SNI qua đúng đường của công tắc.</summary>
    public AsyncCommand EnableBothCommand { get; }

    /// <summary>K5: mở thư mục chứa file hosts để người dùng tự sửa; LunaDNS không động vào dòng của người khác.</summary>
    public AsyncCommand OpenHostsFolderCommand { get; }

    public OverallState Overall
    {
        get => _overall;
        private set => SetProperty(ref _overall, value);
    }

    // Mục Nâng cao: ghi settings.json ngay; tính năng đang chạy thì sau 800 ms yên lặng áp nóng (D1), tắt thì chỉ lưu.
    public int SplitModeIndex
    {
        get => _services.Settings.SplitMode == SplitMode.MidSni ? 1 : 0;
        set => SaveSettings(s => s with { SplitMode = value == 1 ? SplitMode.MidSni : SplitMode.FirstByte });
    }

    public bool SplitRecords
    {
        get => _services.Settings.SplitRecords;
        set => SaveSettings(s => s with { SplitRecords = value });
    }

    public decimal? SplitDelayMs
    {
        get => _services.Settings.SplitDelayMs;
        set => SaveSettings(s => s with { SplitDelayMs = (int)Math.Clamp(value ?? 0, 0, AppSettings.MaxSplitDelayMs) });
    }

    /// <summary>Thứ tự mục trong combobox "Máy chủ DoH" (D2).</summary>
    private static readonly DohProvider[] DohOrder = PlatformInfo.SupportsCustomDoh()
        ? [DohProvider.Cloudflare, DohProvider.Google, DohProvider.Quad9, DohProvider.AdGuard, DohProvider.Custom]
        : [DohProvider.Cloudflare, DohProvider.Google, DohProvider.Quad9, DohProvider.AdGuard];

    private static readonly TimeSpan DohMeasureTimeout = TimeSpan.FromSeconds(30);

    private IReadOnlyDictionary<DohProvider, DohLatency> _dohLatencies = new Dictionary<DohProvider, DohLatency>();
    private IReadOnlyList<string> _dohItems = BuildDohItems(new Dictionary<DohProvider, DohLatency>());
    private bool _isMeasuringDoh;
    private bool _isSavingCustomDoh;
    private string _customDohUrl = string.Empty;
    private string _customDohAddresses = string.Empty;
    private string _customDohStatus = string.Empty;
    private static readonly TimeSpan TuneTimeout = TimeSpan.FromSeconds(60);

    private Action? _cancelTune; // huỷ lượt dò đang chạy; như _cancelDoh, không giữ CTS
    private bool _isTuning;
    private bool _applyingTune;
    private string _tuneStatus = string.Empty;

    public AsyncCommand TuneCommand { get; }

    public AsyncCommand StopTuneCommand { get; }

    public bool IsTuning
    {
        get => _isTuning;
        private set
        {
            if (!SetProperty(ref _isTuning, value)) return;
            RaiseTuneCommands();
            RefreshVerdict();
        }
    }

    public string TuneStatus
    {
        get => _tuneStatus;
        private set
        {
            if (!SetProperty(ref _tuneStatus, value)) return;
            OnPropertyChanged(nameof(HasTuneStatus));
            if (_isTuning) RefreshVerdict();
        }
    }

    public bool HasTuneStatus => TuneStatus.Length > 0;

    private Action? _cancelDoh; // huỷ lượt đo đang chạy; không giữ CTS để khỏi phải làm VM thành IDisposable

    public IReadOnlyList<string> DohItems
    {
        get => _dohItems;
        private set => SetProperty(ref _dohItems, value);
    }

    public int DohIndex
    {
        get => Array.IndexOf(DohOrder, _services.Settings.EffectiveDoh());
        set
        {
            // ComboBox đặt -1 khi ItemsSource đổi: bỏ qua, không phải lựa chọn của người dùng.
            if (value < 0 || value >= DohOrder.Length) return;
            SaveSettings(s => s.WithDoh(DohOrder[value]));
        }
    }

    public bool IsCustomDoh => _services.Settings.EffectiveDoh() == DohProvider.Custom;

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

    private static IReadOnlyList<string> BuildDohItems(IReadOnlyDictionary<DohProvider, DohLatency> latencies) =>
        [.. DohOrder.Select(p => latencies.TryGetValue(p, out var l)
            ? l.Median is { } median
                ? Strings.Format(nameof(Strings.DohLatencyFormat), TuneText.DohName(p), (int)Math.Round(median.TotalMilliseconds))
                : Strings.Format(nameof(Strings.DohLatencyFailedFormat), TuneText.DohName(p))
            : TuneText.DohName(p))];

    /// <summary>Dòng trạng thái khối Tự nhập: IP đang dùng, hoặc "đang dùng Cloudflare".</summary>
    private void RefreshCustomDohStatus() =>
        CustomDohStatus = CustomDohParser.ToServer(_services.Settings.CustomDoh) is { } server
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
        TuneCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(DohMeasureLabel));
        // CTS chỉ để Stop() huỷ; hết giờ do meter tự lo, giữ kết quả từng phần.
        using var cts = new CancellationTokenSource();
        _cancelDoh = cts.Cancel;
        try
        {
            var token = cts.Token;
            var measurement = await Task.Run(() => _services.MeasureDohAsync(DohMeasureTimeout, token));
            var results = measurement.Results;
            // Ghi settings chỉ ở luồng UI; bỏ qua nếu URL Tự nhập đã đổi trong lúc đo.
            if (measurement.Resolved is { } resolvedCustom)
                SaveSettings(s => s.CustomDoh?.Endpoint == resolvedCustom.Endpoint ? s with { CustomDoh = resolvedCustom } : s);
            _dohLatencies = results.ToDictionary(r => r.Provider);
            DohItems = BuildDohItems(_dohLatencies);
            if (results.FirstOrDefault(r => r.Median is not null) is { Median: { } median } best)
            {
                SaveSettings(s => s.WithDoh(best.Provider));
                ShowMessage(Strings.Format(nameof(Strings.DohMeasureChosenFormat), TuneText.DohName(best.Provider), (int)Math.Round(median.TotalMilliseconds)), Tone.Good);
            }
            else
            {
                OnPropertyChanged(nameof(DohIndex)); // ItemsSource vừa đổi: combobox cần đọc lại lựa chọn cũ
                ShowMessage(Strings.DohMeasureAllFailed, Tone.Error);
            }
            if (IsCustomDoh) RefreshCustomDohStatus();
        }
        catch (OperationCanceledException)
        {
            ShowMessage(Strings.DohMeasureAllFailed, Tone.Error);
        }
        finally
        {
            _cancelDoh = null;
            _isMeasuringDoh = false;
            SaveCustomDohCommand.RaiseCanExecuteChanged();
            TuneCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(DohMeasureLabel));
            OnBusyEnded();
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
        var old = _services.Settings.CustomDoh;
        var draft = CustomDohBootstrap.Draft(old, endpoint, [.. manual.Select(a => a.ToString())]);
        CustomDohStatus = Strings.DohCustomResolving;
        _isSavingCustomDoh = true;
        MeasureDohCommand.RaiseCanExecuteChanged();
        TuneCommand.RaiseCanExecuteChanged();
        using var timeout = new CancellationTokenSource(DohMeasureTimeout);
        try
        {
            var resolved = await Task.Run(() => _services.ResolveCustomDohAsync(draft, timeout.Token));
            SaveSettings(s => s with { CustomDoh = resolved });
            RefreshCustomDohStatus();
        }
        catch (Exception ex) when (ex is DohException or OperationCanceledException)
        {
            // URL mới không có IP thì không ghi: máy Tự nhập cũ vẫn dùng tiếp.
            if (CustomDohBootstrap.AfterFailedResolve(old, draft) is { } keep)
                SaveSettings(s => s with { CustomDoh = keep });
            CustomDohStatus = Strings.DohCustomResolveFailed;
        }
        finally
        {
            _isSavingCustomDoh = false;
            MeasureDohCommand.RaiseCanExecuteChanged();
            TuneCommand.RaiseCanExecuteChanged();
            OnBusyEnded();
        }
    }

    private bool HasAttention => _messageTone == Tone.Error || Features.Any(f => f.HasError);

    /// <summary>Gọi sau khi cửa sổ hiện: báo kết quả hoàn tác lúc khởi động, bật timer, tự chạy "Kiểm tra" (spec 5).</summary>
    public void Start()
    {
        var startup = _services.StartupRollback;
        if (!startup.Success) ShowMessage(Strings.StartupRestoreFailed, Tone.Error);
        else if (startup.Reverted > 0) ShowMessage(Strings.Format(nameof(Strings.StartupRestoredFormat), startup.Reverted), Tone.Info);
        if (startup.Success) ShowPreviousUpdateFailure();
        _timer.Start();
        _ = PollAsync();
        _ = LoadDomainsSafeAsync();
        _ = StartDomainListAsync();
        _ = ResumeThenCheckAsync();
        _ = Task.Run(_updateFolder.TryClear);
        _ = new UpdateSchedule(TimeProvider.System, UpdateStartupDelay, UpdateInterval).RunAsync(CheckUpdateSilentlyAsync, _lifetime.Token);
    }

    /// <summary>0.15.2: Setup im lặng lần trước không đưa app lên bản đích ⇒ báo một lần, nút "Hiện trong Explorer" chỉ nhật ký Setup.</summary>
    private void ShowPreviousUpdateFailure()
    {
        var paths = _services.Paths;
        if (UpdateAttempt.TakeFailed(Path.Combine(paths.DataDirectory, UpdateAttempt.FileName), AppInfo.Version) is not { } target) return;
        var log = Path.Combine(paths.LogDirectory, UpdateAttempt.SetupLogName);
        ShowMessage(Strings.Format(nameof(Strings.UpdatePreviousFailedFormat), target), Tone.Error, File.Exists(log) ? log : null);
    }

    /// <summary>
    /// Windows: tự bật lại wanted (F1) rồi mới "Kiểm tra", để kết quả kiểm phản ánh trạng thái sau khi bật. macOS: daemon tự bật,
    /// kiểm ngay như trước.
    /// </summary>
    private async Task ResumeThenCheckAsync()
    {
        try
        {
            if (_services.Features.Availability == ControllerAvailability.Local)
                await RunBusyAsync(Features, () => Task.Run(_services.Features.ResumeAsync));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            OnError(ex);
        }
        _startupResumePending = false;
        UpdateResume();
        CheckCommand.Execute(null);
        await StartNetworkWatchAsync();
    }

    /// <summary>
    /// Đọc mạng hiện tại ở luồng nền (SendARP/route có thể chậm) rồi báo coordinator. Chạy sau khi Kiểm tra lúc mở app đã bắt đầu,
    /// nên kết quả Kiểm tra đó được tính cho mạng này thay vì Kiểm tra ngầm thêm lần nữa.
    /// </summary>
    private async Task StartNetworkWatchAsync()
    {
        if (_watcher is null) return;
        try
        {
            await Task.Run(_watcher.Start);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogNetworkWatchFailed(_logger, ex.GetType().Name);
            return;
        }
        if (!_disposed) RunProfiles(p => p.OnNetworkChangedAsync(_watcher.Current));
    }

    private NetworkProfileStore? OpenProfiles(string path)
    {
        try
        {
            return new NetworkProfileStore(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogProfilesOpenFailed(_logger, ex.GetType().Name);
            return null;
        }
    }

    /// <summary>Việc nền của hồ sơ theo mạng: lỗi chỉ ghi log, không làm hỏng thao tác của người dùng đang chạy.</summary>
    private void RunProfiles(Func<NetworkProfileCoordinator, Task> step) => _ = ProfileStepAsync(step);

    private async Task ProfileStepAsync(Func<NetworkProfileCoordinator, Task> step)
    {
        if (_profiles is null || _disposed) return;
        try
        {
            await step(_profiles);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogNetworkProfileFailed(_logger, ex.GetType().Name);
        }
    }

    /// <summary>Hết mọi việc bận: coordinator chạy lại mạng bị bỏ lượt (nếu có).</summary>
    private void OnBusyEnded()
    {
        if (!((INetworkProfileHost)this).IsBusy) RunProfiles(p => p.OnBusyEndedAsync());
    }

    public AsyncCommand ForgetNetworkCommand { get; }

    public AsyncCommand DismissNetworkBlockedCommand { get; }

    public AsyncCommand ToggleRememberPerNetworkCommand { get; }

    public AsyncCommand ClearNetworkProfilesCommand { get; }

    /// <summary>Dòng "Mạng: … — có cấu hình đã lưu (dd/MM)" ở khu Trạng thái; rỗng khi chưa biết mạng.</summary>
    public string NetworkLine => _profiles?.StatusLine ?? string.Empty;

    public bool ShowNetworkLine => NetworkLine.Length > 0;

    public bool ShowNetworkBlocked => _profiles?.ShowBlocked ?? false;

    public AsyncCommand EnableNeededCommand { get; }

    /// <summary>"Mạng này cần Proxy SNI." khi Kiểm tra cho thấy mạng chỉ cần bật thêm công tắc; null khi không cần.</summary>
    public string? NetworkNeedsFeaturesText =>
        _profiles?.NeedsFeatures is { } needs && needs != ProbeRemedies.None
            ? Strings.Format(nameof(Strings.NetworkNeedsFeaturesFormat), Strings.Remedies(needs))
            : null;

    /// <summary>Thẻ Kết luận: lượt tự dò lại không tìm được cấu hình, kèm lý do ngắn; null khi không có.</summary>
    public string? RetuneFailureText =>
        _profiles?.LastRetuneFailure is { } reason ? Strings.Format(nameof(Strings.RetuneFailedFormat), reason) : null;

    public bool ShowRetuneFailure => RetuneFailureText is not null;

    private void UpdateNetworkNeedsFeatures()
    {
        Banners.Set(BannerKind.NetworkNeedsFeatures, NetworkNeedsFeaturesText);
        OnPropertyChanged(nameof(NetworkNeedsFeaturesText));
        OnPropertyChanged(nameof(ShowNetworkNeedsFeaturesBanner));
    }

    public bool CanForgetNetwork => _profiles?.HasProfile ?? false;

    public bool RememberPerNetwork => _services.Settings.RememberPerNetwork;

    /// <summary>D4: danh sách mạng đã lưu ở khu Gỡ &amp; dọn, mỗi dòng có nút Quên.</summary>
    public ObservableCollection<SavedNetworkRowViewModel> SavedNetworks { get; } = [];

    public bool HasSavedNetworks => SavedNetworks.Count > 0;

    private void RefreshSavedNetworks()
    {
        if (_profiles is null) return;
        SavedNetworks.Clear();
        foreach (var profile in _profiles.SavedNetworks)
            SavedNetworks.Add(new SavedNetworkRowViewModel(profile, _profiles.ForgetSaved, OnError));
        OnPropertyChanged(nameof(HasSavedNetworks));
    }

    private void RaiseNetworkProperties()
    {
        RefreshSavedNetworks();
        OnPropertyChanged(nameof(NetworkLine));
        OnPropertyChanged(nameof(ShowNetworkLine));
        OnPropertyChanged(nameof(ShowNetworkBlocked));
        Banners.Set(BannerKind.NetworkBlocked, ShowNetworkBlocked ? Strings.NetworkBlockedBanner : null);
        _notifications?.NetworkBlockedQueued(ShowNetworkBlocked);
        UpdateNetworkNeedsFeatures();
        OnPropertyChanged(nameof(RetuneFailureText));
        OnPropertyChanged(nameof(ShowRetuneFailure));
        OnPropertyChanged(nameof(CanForgetNetwork));
    }

    private Task EnableNeededAsync() => _profiles?.EnableNeededAsync() ?? Task.CompletedTask;

    private Task ForgetNetworkAsync()
    {
        _profiles?.Forget();
        return Task.CompletedTask;
    }

    private Task DismissNetworkBlockedAsync()
    {
        _profiles?.DismissBlocked();
        return Task.CompletedTask;
    }

    private Task ToggleRememberPerNetworkAsync()
    {
        SaveSettings(s => s with { RememberPerNetwork = !s.RememberPerNetwork });
        OnPropertyChanged(nameof(RememberPerNetwork)); // lưu lỗi: CheckBox đã tự đảo, phải kéo về giá trị thật
        if (RememberPerNetwork) OnBusyEnded(); // vừa bật: xử lý mạng hiện tại nếu chưa làm
        else _profiles?.DismissBlocked();
        return Task.CompletedTask;
    }

    private async Task ClearNetworkProfilesAsync()
    {
        if (await _prompts.ConfirmAsync(Strings.ClearNetworkProfilesTitle, Strings.ClearNetworkProfilesText))
            _profiles?.ClearAll();
    }

    bool INetworkProfileHost.RememberPerNetwork => _services.Settings.RememberPerNetwork;

    FeatureStatus INetworkProfileHost.Status => _services.Features.Status;

    bool INetworkProfileHost.IsBusy => _busyCount > 0 || _isTuning || _isMeasuringDoh || _isSavingCustomDoh || _applyingDomains;

    Task<TuningState?> INetworkProfileHost.GetTuningAsync() => Task.Run(_services.Features.GetTuningAsync);

    async Task<TuningApplyResult> INetworkProfileHost.ApplyTuningAsync(DohProvider doh, TuneCandidate candidate)
    {
        var result = await Task.Run(() => _services.ApplyTuningAsync(doh, candidate));
        NotifyTuningSettingsChanged();
        if (result.Message == Strings.DaemonNeedsUpdate) SetDaemonNeedsUpdate(true);
        if (result.Success) RequestRoute(); // coordinator vừa áp hồ sơ của mạng này
        return result;
    }

    Task<IReadOnlyList<ProbeResult>> INetworkProfileHost.ProbeSteamAsync(CancellationToken cancellationToken) =>
        Task.Run(() => _services.ProbeSteamAsync(cancellationToken), cancellationToken);

    Task<ConnectivityState> INetworkProfileHost.CheckConnectivityAsync(CancellationToken cancellationToken) =>
        _services.Connectivity.CheckAsync(cancellationToken);

    Task INetworkProfileHost.RunBusyAsync(Func<Task> work) => RunBusyAsync(Features, work);

    void INetworkProfileHost.ShowError(string message) => ShowMessage(message, Tone.Error);

    /// <summary>
    /// Tự dò lại của hồ sơ mạng (0.16 mục 4): như nút Tìm cấu hình (Dừng được, tối đa 60 giây) nhưng không tự áp;
    /// coordinator áp và lưu hồ sơ. Đang bận thì trả null.
    /// </summary>
    async Task<TuneResult?> INetworkProfileHost.TuneSilentlyAsync(CancellationToken cancellationToken)
    {
        if (_disposed || ((INetworkProfileHost)this).IsBusy) return null;
        TuneResult? result = null;
        await RunBusyAsync([], async () =>
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TuneTimeout);
            _cancelTune = cts.Cancel;
            IsTuning = true;
            TuneStatus = Strings.TuneMeasuringDoh;
            try
            {
                var progress = new Progress<TuneProgress>(p =>
                {
                    if (_isTuning && !_applyingTune) TuneStatus = TuneText.Progress(p);
                });
                var token = cts.Token;
                TuneRun run;
                try
                {
                    run = await Task.Run(() => _services.TuneAsync(progress, token));
                }
                catch (OperationCanceledException)
                {
                    TuneStatus = Strings.TuneCancelled;
                    throw;
                }
                if (token.IsCancellationRequested)
                {
                    TuneStatus = Strings.TuneCancelled;
                    throw new OperationCanceledException(token);
                }
                if (run.ResolvedCustom is { } resolved)
                    SaveSettings(s => s.CustomDoh?.Endpoint == resolved.Endpoint ? s with { CustomDoh = resolved } : s);
                if (run.Summary is not null) _summary = run.Summary; // RunBusyAsync gọi ShowSummary khi xong
                TuneStatus = run.Result switch
                {
                    { Doh: { } doh, Candidate: { } candidate } => TuneText.Chosen(doh, candidate),
                    { Outcome: TuneOutcome.DohFailed } => Strings.TuneDohFailed,
                    var r => Strings.Format(nameof(Strings.TuneNothingWorkedFormat), string.Join(", ", r.FailingHosts)),
                };
                result = run.Result;
            }
            finally
            {
                _cancelTune = null;
                IsTuning = false;
            }
        });
        return result;
    }

    /// <summary>Nút "Bật" của banner "Mạng này cần …": đường bật như Áp dụng đề xuất (DNS trước, proxy sau).</summary>
    Task INetworkProfileHost.EnableFeaturesAsync(ProbeRemedies remedies) => RunBusyAsync(Features, async () =>
    {
        foreach (var card in Features) card.SetError(string.Empty);
        var enabled = await _enabler.EnableMissingAsync(remedies, _services.Features.Status);
        ShowFailures(enabled.Select(Failure));
        RequestRoute();
    });

    /// <summary>Dựng bốn dòng của khu Tên miền theo lựa chọn của nơi giữ thật (macOS: dịch vụ nền), hỏi không được thì theo settings.json.</summary>
    public async Task LoadDomainsAsync()
    {
        _domains = await Task.Run(_services.GetDomainsAsync) ?? _services.Settings.Domains;
        DomainGroups.Clear();
        foreach (var group in DomainCatalog.Selectable.Append(DomainGroup.Custom))
            DomainGroups.Add(new DomainGroupViewModel(group, () => _domains, () => _catalog, ApplyDomainsAsync, ShowDomainError, OpenGroupAsync, OnError));
        if (_summary is not null) ShowGroupProbes(_summary); // "Kiểm tra" lúc mở app có thể xong trước
        OnPropertyChanged(nameof(RoutedCountText));
    }

    /// <summary>Nạp catalog đang có hiệu lực (lớp 1 ∪ lớp 2) rồi vẽ lại số đếm của các nhóm.</summary>
    private async Task ReloadCatalogAsync()
    {
        _catalog = await Task.Run(_services.CatalogAsync);
        RefreshDomainRows();
    }

    /// <summary>Lúc mở app: nạp catalog và trạng thái dòng cập nhật, rồi chạy vòng hẹn giờ tải (30 giây đầu, 24 giờ/lần).</summary>
    private async Task StartDomainListAsync()
    {
        try
        {
            await ReloadCatalogAsync();
            await DomainList.RefreshAsync();
            await _domainListUpdater.RunAsync(_lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            // Đóng app: vòng hẹn giờ dừng.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            OnError(ex);
        }
    }

    /// <summary>Nhóm dựng sẵn: cửa sổ chỉ đọc. Tuỳ chỉnh: hộp thoại sửa; chỉ nút Lưu mới áp.</summary>
    public async Task OpenGroupAsync(DomainGroupViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        MarkDomainsIntroSeen();
        if (!row.IsCustom)
        {
            await _prompts.ShowDomainListAsync(row.Title, _catalog.Entries(row.Group), _catalog.Issued);
            return;
        }
        using var vm = new CustomDomainsViewModel(_domains, _catalog, ApplyDomainsAsync, _services.ProbeDomainsAsync, TimeProvider.System, a => Dispatcher.UIThread.Post(a));
        await _prompts.EditCustomDomainsAsync(vm);
        RefreshDomainRows();
    }

    public void ShowUnexpectedError()
    {
        ShowMessage(Strings.UnexpectedError, Tone.Error);
        Refresh();
    }

    /// <summary>Gọi khi thoát: dừng timer, bỏ đăng ký FeatureStopped.</summary>
    public void Stop()
    {
        if (_disposed) return;
        _timer.Stop();
        _lifetime.Cancel();
        _cancelDoh?.Invoke();
        _cancelTune?.Invoke();
        _route.Cancel();
        _tuningCoalescer.Dispose();
        _services.Features.FeatureStopped -= OnFeatureStopped;
        _watcher?.Dispose();
        _profiles?.Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Dispose();
        DomainList.Dispose();
        _profiles?.Dispose();
    }

    private void RaiseTuneCommands()
    {
        TuneCommand.RaiseCanExecuteChanged();
        StopTuneCommand.RaiseCanExecuteChanged();
        CheckCommand.RaiseCanExecuteChanged();
        ApplyRecommendedCommand.RaiseCanExecuteChanged();
        MeasureDohCommand.RaiseCanExecuteChanged();
    }

    private Task StopTuneAsync()
    {
        _profiles?.OnTuneStopped(); // người dùng không muốn dò trên mạng này: không tự dò lại trong lần chạy app
        _cancelTune?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>
    /// "Tìm cấu hình hợp mạng" (D3). Dò ở luồng nền tối đa 60 giây; huỷ (Dừng, đóng cửa sổ, hết giờ) thì không đổi gì.
    /// Có kết quả thì áp ở luồng UI, lúc này không huỷ được nữa.
    /// </summary>
    private async Task TuneAsync()
    {
        using var cts = new CancellationTokenSource(TuneTimeout);
        _cancelTune = cts.Cancel;
        IsTuning = true;
        TuneStatus = Strings.TuneMeasuringDoh;
        try
        {
            // Progress<T> chuyển về luồng UI; bỏ báo muộn sau khi đã sang bước áp.
            var progress = new Progress<TuneProgress>(p =>
            {
                if (_isTuning && !_applyingTune) TuneStatus = TuneText.Progress(p);
            });
            var token = cts.Token;
            TuneRun run;
            try
            {
                run = await Task.Run(() => _services.TuneAsync(progress, token));
            }
            catch (OperationCanceledException)
            {
                TuneStatus = Strings.TuneCancelled;
                return;
            }
            // Dừng (hoặc hết giờ) đúng lúc dò vừa xong mà chưa sang bước áp: vẫn coi là huỷ, không đổi gì.
            if (token.IsCancellationRequested)
            {
                TuneStatus = Strings.TuneCancelled;
                return;
            }
            _applyingTune = true;
            RaiseTuneCommands();
            RefreshVerdict();
            await ApplyTuneRunAsync(run);
        }
        finally
        {
            _cancelTune = null;
            _applyingTune = false;
            IsTuning = false;
            OnBusyEnded();
        }
    }

    private Task ApplyTuneRunAsync(TuneRun run) => RunBusyAsync(Features, async () =>
    {
        if (run.ResolvedCustom is { } resolved)
            SaveSettings(s => s.CustomDoh?.Endpoint == resolved.Endpoint ? s with { CustomDoh = resolved } : s);
        if (run.Summary is not null) _summary = run.Summary; // RunBusyAsync gọi ShowSummary khi xong
        var result = run.Result;
        if (result.Outcome == TuneOutcome.DohFailed)
        {
            TuneStatus = Strings.TuneDohFailed;
            return;
        }
        if (result.Outcome == TuneOutcome.NothingWorked)
        {
            TuneStatus = Strings.Format(nameof(Strings.TuneNothingWorkedFormat), string.Join(", ", result.FailingHosts));
            return;
        }
        var doh = result.Doh!.Value;
        var candidate = result.Candidate!;
        var unchanged = run.Current is { } current && current.Doh == doh && current.Candidate == candidate;
        if (!unchanged)
        {
            var applied = await Task.Run(() => _services.ApplyTuningAsync(doh, candidate));
            NotifyTuningSettingsChanged();
            if (!applied.Success)
            {
                TuneStatus = Strings.Format(nameof(Strings.TuneFoundNotAppliedFormat), TuneText.Chosen(doh, candidate),
                    applied.Message ?? Strings.UnexpectedError);
                return;
            }
        }
        foreach (var card in Features) card.SetError(string.Empty);
        _profiles?.OnTuneSucceeded(doh, candidate);
        var enabled = await _enabler.EnableMissingAsync(result.Remedies, _services.Features.Status);
        ShowFailures(enabled.Select(Failure));
        TuneStatus = TuneText.WithSkipped(unchanged ? Strings.TuneNoChange : TuneText.Chosen(doh, candidate), result.SkippedHosts);
        RequestRoute();
    });

    private Task ToggleAsync(FeatureViewModel item) => RunBusyAsync([item], async () =>
    {
        item.SetError(string.Empty);
        _carried = WantedFeatures.None;
        var feature = item.Feature;
        var result = IsEnabled(_services.Features.Status, feature)
            ? await Task.Run(() => _services.Features.DisableAsync(feature))
            : await EnableAsync(feature);
        ShowFailures([Failure(result)]);
        RequestRoute();
    });

    /// <summary>NeedsProxyOverride: hỏi người dùng rồi bật lại với allowProxyOverride (xem <see cref="FeatureEnabler"/>).</summary>
    private Task<FeatureResult> EnableAsync(Feature feature) => _enabler.EnableAsync(feature);

    private async Task CheckAsync()
    {
        _checking = true;
        try
        {
            await RunBusyAsync([], ProbeAsync);
        }
        finally
        {
            _checking = false;
            RefreshVerdict();
        }
        RequestRoute(); // K1 sau mỗi lần Kiểm tra khi có tính năng đang bật (không bật gì thì chỉ xoá kết quả cũ)
        await RefreshHostsAsync();
    }

    /// <summary>K5: đọc lại file hosts (chỉ đọc) tìm dòng đè tên miền đang định tuyến; gọi khi Kiểm tra và khi mở bảng K4.</summary>
    private async Task RefreshHostsAsync()
    {
        var domains = FeatureDomains.Routed(_domains, _catalog);
        var found = await Task.Run(() => _hostsReader.Read(domains));
        HostsWarningText = HostsWarning.Text(found);
        if (IsStillStuckOpen) RefreshStillStuck();
    }

    private async Task ProbeAsync()
    {
        ProbeStatus = Strings.CheckingStatus;
        ProbeLines.Clear();
        ProbeHint = string.Empty;
        ShowProbeCustomHint = false;
        CanApplyRecommended = false;
        _summary = null;
        _networkDown = false;
        using var timeout = new CancellationTokenSource(ProbeTimeout);
        try
        {
            _summary = await Task.Run(() => _services.ProbeAsync(timeout.Token));
            // D7: có host Steam không Ok (hoặc không vào được) thì xem mạng đã thông chưa; chưa thì dòng kết quả nói "Mạng chưa thông" thay vì "Không vào được".
            if (_summary.AnyLooksOffline) _networkDown = await _services.Connectivity.CheckAsync(timeout.Token) != ConnectivityState.Online;
            ShowGroupProbes(_summary);
            if (_services.LastProbe is { } probe) await ProfileStepAsync(p => p.OnCheckCompletedAsync(probe));
        }
        catch (OperationCanceledException)
        {
            ProbeStatus = Strings.CheckFailed;
        }
    }

    private void ShowSummary()
    {
        if (_summary is null) return;
        var status = _services.Features.Status;
        ProbeStatus = Strings.Format(nameof(Strings.CheckedAtFormat), _summary.CheckedAt);
        ProbeLines.Clear();
        foreach (var group in _summary.Groups)
            ProbeLines.Add(_networkDown && group.LooksOffline ? ProbeLineViewModel.NetworkDown(group)
                : ProbeLineViewModel.From(group, status, _route.For(status)?.Verdict));
        ProbeHint = _networkDown && _summary.AnyLooksOffline ? Strings.NetworkDownLine
            : _summary.AnyUnreachable ? Strings.UnreachableHint
            : _summary.Groups.All(g => g.Worst == ProbeVerdict.Ok) ? Strings.AllOk
            : string.Empty;
        CanApplyRecommended = _summary.PendingSteamRemedies(status) != ProbeRemedies.None;
        ShowProbeCustomHint = _summary.Groups.Any(g => g.Group == DomainGroup.Custom);
        RefreshVerdict();
    }

    /// <summary>Kết luận nặng nhất của mỗi nhóm lên dòng của nó; dòng không được kiểm (nhóm tắt) xoá kết quả cũ.</summary>
    private void ShowGroupProbes(ProbeSummary summary)
    {
        foreach (var row in DomainGroups)
        {
            var group = summary.Groups.FirstOrDefault(g => g.Group == row.Group);
            if (group is null) row.ShowProbe(null, null);
            else if (_networkDown && group.LooksOffline) row.ShowProbe(Strings.NetworkDownLine, Tone.Warning);
            else if (group.Group == DomainGroup.Custom && group.Results.Count(r => r.Verdict == ProbeVerdict.Unreachable) is > 0 and var unhelped)
                row.ShowProbe(Strings.Format(nameof(Strings.DomainRowProbeUnhelpedFormat), unhelped), Tone.Error);
            else if (group.Worst == ProbeVerdict.Ok) row.ShowProbe(Strings.DomainRowProbeOk, Tone.Good);
            else row.ShowProbe(DomainProbeText.For(group.Worst), DomainProbeText.ToneFor(group.Worst));
        }
    }

    /// <summary>
    /// Mọi lần áp danh sách (công tắc nhóm và nút Lưu) đi qua đây: khoá hai thẻ trong lúc dịch vụ khởi động lại,
    /// mỗi lúc chỉ một lần áp; thành công thì nhận lựa chọn mới và xoá trạng thái tạm của mọi dòng.
    /// </summary>
    private async Task<DomainApplyResult> ApplyDomainsAsync(DomainSelection selection)
    {
        MarkDomainsIntroSeen();
        if (_applyingDomains) return new DomainApplyResult(false, null);
        _applyingDomains = true;
        var result = new DomainApplyResult(false, null);
        try
        {
            await RunBusyAsync(Features, async () => result = await Task.Run(() => _services.ApplyDomainsAsync(selection)));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Ranh giới của công tắc nhóm và nút Lưu: log rồi trả câu chung, hộp thoại/dòng tự hiện câu đó.
            LogCommandFailed(_logger, ex);
            result = new DomainApplyResult(false, Strings.UnexpectedError);
        }
        finally
        {
            _applyingDomains = false;
            OnBusyEnded();
        }
        if (result.Success)
        {
            _domains = selection;
            SetDaemonNeedsUpdate(false);
            foreach (var row in DomainGroups) row.ClearTemporary();
            RefreshDomainRows();
        }
        else if (result.Message == Strings.DaemonNeedsUpdate)
        {
            SetDaemonNeedsUpdate(true);
        }
        return result;
    }

    /// <summary>Câu lỗi của công tắc nhóm lên thanh thông báo; dịch vụ nền cũ thì đã có banner mời cài lại.</summary>
    private void ShowDomainError(string message)
    {
        if (message != Strings.DaemonNeedsUpdate) ShowMessage(message, Tone.Error);
    }

    private void RefreshDomainRows()
    {
        foreach (var row in DomainGroups) row.Refresh();
        OnPropertyChanged(nameof(RoutedCountText));
    }

    private void MarkDomainsIntroSeen()
    {
        if (_services.Settings.DomainsIntroSeen) return;
        SaveSettings(s => s with { DomainsIntroSeen = true });
        OnPropertyChanged(nameof(ShowDomainsIntro));
    }

    private void SetDaemonNeedsUpdate(bool value)
    {
        if (_daemonNeedsUpdate == value) return;
        _daemonNeedsUpdate = value;
        RaiseServiceSetup();
    }

    private void RaiseServiceSetup()
    {
        OnPropertyChanged(nameof(ShowServiceSetup));
        OnPropertyChanged(nameof(ServiceSetupText));
        OnPropertyChanged(nameof(ShowInstallServiceButton));
        OnPropertyChanged(nameof(InstallServiceText));
        Banners.Set(BannerKind.Service, ServiceSetup?.Text);
    }

    private async Task LoadDomainsSafeAsync()
    {
        try
        {
            await LoadDomainsAsync();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            LogPollFailed(_logger, ex);
        }
    }

    /// <summary>Chỉ bật biện pháp cho Steam. DNS trước, proxy sau.</summary>
    private Task ApplyRecommendedAsync() => RunBusyAsync(Features, async () =>
    {
        if (_summary is null) return;
        var pending = _summary.PendingSteamRemedies(_services.Features.Status);
        if (pending == ProbeRemedies.None)
        {
            ShowMessage(Strings.NothingToApply, Tone.Info);
            return;
        }
        foreach (var card in Features) card.SetError(string.Empty);
        var enabled = await _enabler.EnableMissingAsync(pending, _services.Features.Status);
        ShowFailures(enabled.Select(Failure));
        RequestRoute();
    });

    /// <summary>K4 (2) "Bật cả hai": Steam có thể bị chặn ở chỗ Kiểm tra không đo, nên bật cả hai dù Kiểm tra báo thông.</summary>
    private Task EnableBothAsync() => RunBusyAsync(Features, async () =>
    {
        foreach (var card in Features) card.SetError(string.Empty);
        _carried = WantedFeatures.None;
        var enabled = await _enabler.EnableMissingAsync(ProbeRemedies.DnsRouting | ProbeRemedies.SniProxy, _services.Features.Status);
        ShowFailures(enabled.Select(Failure));
        RequestRoute();
    });

    private Task OpenHostsFolderAsync()
    {
        try
        {
            _shell.OpenFolder(PlatformInfo.HostsFolder());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ShowMessage(Strings.Format(nameof(Strings.OpenFolderFailedFormat), ex.Message), Tone.Error);
        }
        return Task.CompletedTask;
    }

    /// <summary>"Tắt hết &amp; khôi phục" (spec 4.8): tắt mọi tính năng, app vẫn chạy.</summary>
    private Task DisableAllAsync() => RunBusyAsync(Features, async () =>
    {
        var result = await Task.Run(_services.Features.DisableAllAsync);
        _carried = WantedFeatures.None;
        if (!result.Success)
        {
            ShowMessage(Strings.RestoreFailed, Tone.Error);
            return;
        }
        foreach (var card in Features) card.SetError(string.Empty);
        ShowMessage(Strings.DisableAllDone, Tone.Good);
        RequestRoute();
    });

    private async Task DiagnosticsAsync()
    {
        ShowMessage(Strings.DiagnosticsRunning, Tone.Info);
        try
        {
            var domainList = await Task.Run(_services.GetDomainListAsync);
            var serviceLog = await Task.Run(() => PlatformInfo.ServiceLogAsync(_services));
            var path = await Task.Run(() => ReportWriter.Write(_services.Paths, _services.LastProbe, PlatformInfo.CreateDiagnostics(_services),
                domainList: domainList, serviceLog: serviceLog,
                settings: DiagnosticSettings.From(_services.Settings, _services.Features.Status, _profiles?.Network is null ? null : _profiles.HasProfile, _profiles?.Network?.Id.Weak),
                domains: _services.Settings.Domains, tune: _services.LastTune, logger: _logger));
            // Daemon cũ trả "Lệnh lạ:" cho get-log: ServiceOutdated bật, lần poll sau hiện nút Cài lại dịch vụ nền.
            ShowMessage(Strings.Format(nameof(Strings.ReportSavedFormat), path), Tone.Info, reveal: path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogReportFailed(_logger, ex);
            ShowMessage(Strings.Format(nameof(Strings.ReportFailedFormat), ex.Message), Tone.Error);
        }
    }

    /// <summary>Cấu hình đang lưu, một dòng phụ ở header mục Nâng cao khi thu gọn ("FirstByte · 0 ms · Cloudflare").</summary>
    public string AdvancedSummary => TuningText.Summary(_services.Settings.EffectiveDoh(), _services.Settings.CurrentCandidate());

    private async Task CopySummaryAsync()
    {
        var status = _services.Features.Status;
        var text = DiagnosticSummary.Build(new DiagnosticSummaryInput(
            AppInfo.Version.ToString(), PlatformInfo.CreateDiagnostics(_services).OsVersion(), AdvancedSummary,
            status.DnsRouting, status.SniProxy, _services.LastProbe, _services.LastTune));
        var (message, tone) = SummaryCopyNotice.For(await _shell.SetClipboardTextAsync(text));
        ShowMessage(message, tone);
    }

    private Task OpenLogFolderAsync()
    {
        var folder = _services.Paths.LogDirectory;
        try
        {
            Directory.CreateDirectory(folder);
            _shell.OpenFolder(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ShowMessage(Strings.Format(nameof(Strings.OpenFolderFailedFormat), ex.Message), Tone.Error);
        }
        return Task.CompletedTask;
    }

    private Task RevealReportAsync()
    {
        if (_revealPath is not { } path) return Task.CompletedTask;
        try
        {
            _shell.Reveal(path);
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            ShowMessage(Strings.Format(nameof(Strings.OpenFolderFailedFormat), ex.Message), Tone.Error);
        }
        return Task.CompletedTask;
    }

    /// <summary>macOS: hộp thoại mật khẩu của hệ thống, rồi hỏi lại dịch vụ nền. Bấm Huỷ thì im lặng.</summary>
    private Task InstallServiceAsync() => RunBusyAsync(Features, async () =>
    {
        // Tài khoản khác đang ngồi trước máy: cài lại sẽ tắt định tuyến của người kia (B4). Banner không có nút này.
        if (_installService is null || _services.Features.Availability == ControllerAvailability.DaemonOtherUser) return;
        // Daemon cũ (≤ 0.10.0) chưa nhớ wanted: chụp trước những gì đang bật, vì cài lại sẽ tắt hết (U1).
        var before = WantedFeatures.From(_services.Features.Status).Union(_services.Features.Resume?.Wanted ?? WantedFeatures.None);
        var result = await _installService();
        if (result.Success)
        {
            ShowMessage(Strings.ServiceInstalled, Tone.Good);
            SetDaemonNeedsUpdate(false);
        }
        else if (!result.Cancelled)
        {
            ShowMessage(Strings.Format(nameof(Strings.ServiceInstallFailedFormat), result.Output), Tone.Error);
        }
        await Task.Run(() => _services.Features.RefreshAsync());
        if (!result.Success) return;
        await LoadDomainsAsync();
        await RestoreAfterInstallAsync(before);
    });

    /// <summary>
    /// Chờ daemon mới tự bật xong (tối đa ~10 giây). Còn thiếu gì đã bật trước khi cài: công tắc Tự bật lại bật thì bật luôn
    /// (đường bật tay), tắt thì để banner U1 đề nghị.
    /// </summary>
    private async Task RestoreAfterInstallAsync(WantedFeatures before)
    {
        for (var i = 0; i < ResumeWaitSteps && _services.Features.Resume?.Restoring == true; i++)
        {
            await Task.Delay(ResumeWaitStep);
            await Task.Run(() => _services.Features.RefreshAsync());
        }
        var missing = before.Missing(_services.Features.Status);
        if (missing.IsEmpty()) return;
        if (_services.Features.Resume is { Enabled: false } or { Restoring: true })
        {
            _carried = missing;
            return;
        }
        var failures = new List<string?>();
        foreach (var feature in missing.List()) failures.Add(Failure(await EnableAsync(feature)));
        if (failures.Any(f => f is not null)) ShowFailures(failures);
    }

    private Task ResumeMissingAsync() => RunBusyAsync(Features, async () =>
    {
        if (_resumeNotice is not { } notice) return;
        _carried = WantedFeatures.None;
        var failures = new List<string?>();
        foreach (var feature in notice.Missing.List()) failures.Add(Failure(await EnableAsync(feature)));
        ShowFailures(failures);
    });

    private Task DismissResumeAsync()
    {
        _dismissedResume = _resumeNotice?.Missing;
        _carried = WantedFeatures.None;
        UpdateResume();
        return Task.CompletedTask;
    }

    private async Task ToggleAutoResumeAsync()
    {
        var error = await Task.Run(() => _services.Features.SetAutoResumeAsync(!AutoResume));
        if (error is not null)
        {
            if (error == Strings.DaemonNeedsUpdate) SetDaemonNeedsUpdate(true);
            ShowMessage(error, Tone.Error);
        }
        await Task.Run(() => _services.Features.RefreshAsync());
        UpdateResume();
        OnPropertyChanged(nameof(AutoResume)); // lưu lỗi: CheckBox đã tự đảo, phải kéo về giá trị thật
    }

    /// <summary>Tính lại banner U1 và ô Tự bật lại; chỉ báo binding khi có đổi.</summary>
    private void UpdateResume()
    {
        var controller = _services.Features;
        // L2: tự bật lại thất bại (Windows FeatureResumer, macOS daemon) cũng là "tự tắt vì lỗi", kể cả khi banner U1 đã bị đóng.
        var resume = controller.Resume;
        _notifications?.ResumeFailed(resume is { Restoring: false, Failure: { } failure }
            && resume.Wanted.Missing(controller.Status).Contains(failure.Feature) ? failure : null);
        var notice = _startupResumePending
            ? null
            : ResumeNotice.From(controller.Availability, controller.Resume, controller.Status, _carried, _dismissedResume);
        if (notice != _resumeNotice)
        {
            _resumeNotice = notice;
            OnPropertyChanged(nameof(ShowResumeNotice));
            OnPropertyChanged(nameof(ResumeNoticeText));
            Banners.Set(BannerKind.Resume, notice?.Text);
        }
        var autoResume = (ShowAutoResume, AutoResume);
        if (autoResume != _autoResumeShown)
        {
            _autoResumeShown = autoResume;
            OnPropertyChanged(nameof(ShowAutoResume));
            OnPropertyChanged(nameof(AutoResume));
        }
    }

    private async Task CheckUpdateAsync() =>
        UpdateBanner.Show(await _maintenance.CheckForUpdateAsync(FetchUpdateAsync, AppInfo.Version, CancellationToken.None).ConfigureAwait(true));

    /// <summary>D5: UpdateSchedule gọi lúc mở app rồi mỗi 24 giờ; CheckSilentlyAsync không ném. Bản đã "Bỏ qua" thì không hiện lại.</summary>
    private async Task CheckUpdateSilentlyAsync(CancellationToken cancellationToken)
    {
        if (await Maintenance.CheckSilentlyAsync(FetchUpdateAsync, cancellationToken).ConfigureAwait(true) is { } update)
            UpdateBanner.Show(update, respectSkip: true);
    }

    /// <summary>
    /// 0.15.2: Windows ARM chạy bản x64 qua giả lập (Setup khai x64compatible) ⇒ theo tiến trình, không theo OS; trước đây ra
    /// NoPackage và báo nhầm lỗi chữ ký. macOS giữ theo OS để máy Apple chip lên bản arm64.
    /// </summary>
    private static System.Runtime.InteropServices.Architecture UpdateArchitecture => OperatingSystem.IsMacOS()
        ? System.Runtime.InteropServices.RuntimeInformation.OSArchitecture
        : System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture;

    private Task<DownloadResult> DownloadUpdateAsync(Version latest, IProgress<int> progress, CancellationToken cancellationToken)
    {
        var onUi = new Progress<int>(progress.Report);
        return Task.Run(() => new UpdateDownloader(UpdateDownloadHttp, AppInfo.Repository, AppInfo.Version, ReleaseKeys.Production, _updateFolder,
                v => UpdatePackage.AssetName(v, OperatingSystem.IsMacOS(), UpdateArchitecture))
            .DownloadAsync(latest, onUi, cancellationToken), cancellationToken);
    }

    private static Task<UpdateCheckResult> FetchUpdateAsync(CancellationToken cancellationToken) =>
        new UpdateChecker(UpdateHttp, AppInfo.Repository, AppInfo.Version).CheckAsync(cancellationToken);

    private async Task UninstallAppAsync()
    {
        var service = PlatformInfo.ServiceUninstaller();
        var done = service is null
            ? await _maintenance.UninstallAsync(Path.Combine(AppContext.BaseDirectory, "unins000.exe")).ConfigureAwait(true)
            : await _maintenance.UninstallServiceAsync(service).ConfigureAwait(true);
        if (!done) return;
        // macOS: dịch vụ nền đã gỡ và tự hoàn tác; thoát không hỏi lại nó. Windows: thoát vẫn hoàn tác như thường.
        if (service is not null) _services.MarkServiceRemoved();
        if (service is not null) ReportWriter.DeleteAll(_services.Paths);
        await _quit().ConfigureAwait(true);
    }

    private Task DismissMessageAsync()
    {
        ShowMessage(string.Empty, Tone.Neutral);
        return Task.CompletedTask;
    }

    /// <summary>Khoá thẻ liên quan và đặt Overall = Đang xử lý trong lúc chạy; xong thì làm mới thẻ và kết quả Kiểm tra.</summary>
    private async Task RunBusyAsync(IReadOnlyList<FeatureViewModel> cards, Func<Task> work)
    {
        _busyCount++;
        TuneCommand.RaiseCanExecuteChanged();
        foreach (var card in cards) card.IsBusy = true;
        UpdateOverall();
        try
        {
            await work();
        }
        finally
        {
            foreach (var card in cards) card.IsBusy = false;
            _busyCount--;
            TuneCommand.RaiseCanExecuteChanged();
            Refresh();
            ShowSummary();
            OnBusyEnded();
        }
    }

    /// <summary>Câu lỗi cho thanh thông báo (null nếu không lỗi); đồng thời ghi lý do ngắn lên thẻ của tính năng.</summary>
    private string? Failure(FeatureResult result)
    {
        var message = ErrorMessages.For(result);
        if (message is not null) Card(result.Feature)?.SetError(ErrorMessages.Reason(result));
        return message;
    }

    /// <summary>Không có lỗi thì xoá thông báo cũ (như trước KH6); có thì gộp thành một thông báo mức Lỗi.</summary>
    private void ShowFailures(IEnumerable<string?> failures) =>
        ShowMessage(string.Join(" ", failures.OfType<string>()), Tone.Error);

    private FeatureViewModel? Card(Feature feature) => Features.FirstOrDefault(f => f.Feature == feature);

    /// <summary>Chuỗi rỗng luôn hạ mức về Neutral (ẩn thanh thông báo, hết Cần xử lý).</summary>
    private void ShowMessage(string text, Tone tone, string? reveal = null)
    {
        _message = text;
        _revealPath = text.Length == 0 ? null : reveal;
        Banners.Clear(BannerKind.Error);
        Banners.Clear(BannerKind.Info);
        Banners.Clear(BannerKind.Report);
        OnPropertyChanged(nameof(CanRevealReport));
        _messageTone = text.Length == 0 ? Tone.Neutral : tone;
        OnPropertyChanged(nameof(Message));
        OnPropertyChanged(nameof(MessageTone));
        OnPropertyChanged(nameof(HasMessage));
        Banners.Set(MessageKind, text);
        RaiseBannerProperties();
        UpdateOverall();
    }

    private void SaveSettings(Func<AppSettings, AppSettings> change)
    {
        try
        {
            var (before, after) = _services.UpdateSettings(change);
            if (TuningSignature(before) != TuningSignature(after))
            {
                _tuningCoalescer.Request();
                _profiles?.OnManualTuningChanged(after.EffectiveDoh(), after.CurrentCandidate());
            }
            if (ShouldRefreshCustomDohStatus(before, after, _isSavingCustomDoh)) RefreshCustomDohStatus();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Setter của binding: Avalonia nuốt exception, nên ranh giới phải nằm ở đây.
            LogSettingsSaveFailed(_logger, ex);
            ShowMessage(Strings.UnexpectedError, Tone.Error);
        }
        NotifyTuningSettingsChanged();
    }

    /// <summary>Phần settings ảnh hưởng dịch vụ đang chạy: điểm cắt, độ trễ và máy DoH (kể cả Tự nhập).</summary>
    private static string TuningSignature(AppSettings s) =>
        $"{s.EffectiveDoh()}|{s.CurrentCandidate()}|{string.Join(',', s.DohServers().Select(d => $"{d.Endpoint}={string.Join('/', d.BootstrapAddresses)}"))}";

    private bool ShouldApplyTuning() => ShouldApplyTuning(_services.Features.Availability, _services.Features.Status);

    /// <summary>
    /// Windows: tính năng tắt thì chỉ lưu, lần bật sau FeatureSet đọc settings. macOS: dịch vụ nền giữ settings riêng nên
    /// phải gửi set-tuning ngay khi nó đang chạy, kể cả lúc cả hai tính năng tắt.
    /// </summary>
    internal static bool ShouldApplyTuning(ControllerAvailability availability, FeatureStatus status) =>
        availability == ControllerAvailability.Local ? status.DnsRouting || status.SniProxy : availability == ControllerAvailability.DaemonRunning;

    /// <summary>
    /// D1: chạy sau khi bộ gộp hết 800 ms yên lặng. Chỉ áp bản đã lưu, không ghi ngược settings (xem
    /// <see cref="AppServices.ApplySavedTuningAsync"/>). Lỗi áp thì báo, settings vẫn đã lưu.
    /// </summary>
    private async Task ApplyTuningLiveAsync(CancellationToken cancellationToken)
    {
        var result = await Task.Run(_services.ApplySavedTuningAsync, cancellationToken).ConfigureAwait(false);
        Dispatcher.UIThread.Post(() =>
        {
            NotifyTuningSettingsChanged();
            if (!result.Success) ShowMessage(result.Message ?? Strings.UnexpectedError, Tone.Error);
            else RequestRoute(); // cách cắt gói/DoH mới: kiểm lại đường đi qua LunaDNS
        });
    }

    private void NotifyTuningSettingsChanged()
    {
        OnPropertyChanged(nameof(SplitModeIndex));
        OnPropertyChanged(nameof(SplitRecords));
        OnPropertyChanged(nameof(SplitDelayMs));
        OnPropertyChanged(nameof(AdvancedSummary));
        OnPropertyChanged(nameof(DohIndex));
        OnPropertyChanged(nameof(IsCustomDoh));
    }

    private void OnFeatureStopped(object? sender, FeatureStoppedEventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            _notifications?.FeatureStopped(e);
            Card(e.Feature)?.SetError(Strings.FeatureStoppedShort);
            ShowMessage(ErrorMessages.Stopped(e), Tone.Error);
            Refresh();
            ShowSummary();
        });

    private void OnError(Exception ex)
    {
        LogCommandFailed(_logger, ex);
        ShowUnexpectedError();
    }

    private void Refresh()
    {
        var status = _services.Features.Status;
        var availability = _services.Features.Availability;
        var available = availability is ControllerAvailability.Local or ControllerAvailability.DaemonRunning;
        foreach (var feature in Features)
        {
            feature.IsAvailable = available;
            feature.Update(status);
        }
        _anyOn = status.DnsRouting || status.SniProxy || status.PubgMode;
        var outdated = _services.Features.ServiceOutdated;
        if (_shown.Availability != availability || _shown.Outdated != outdated || _shown == default)
        {
            RaiseServiceSetup();
        }
        _shown = (status.DnsRouting, status.SniProxy, availability, outdated);
        UpdateOverall(status);
        UpdateResume();
        UpdateNetworkNeedsFeatures(); // người dùng tự bật công tắc còn thiếu: banner "Mạng này cần …" tự gọn lại
    }

    /// <summary>
    /// Timer: hỏi lại trạng thái (bản Windows không tốn gì). Bật/tắt từ ngoài giao diện (macOS: "lunadns on/off") thì làm mới cả thẻ;
    /// không đổi gì thì chỉ đổi dòng trạng thái như trước. Thẻ đang bật/tắt thì chờ (ToggleSwitch đang chờ kết quả);
    /// "Kiểm tra" đang chạy thì không chờ, để banner dịch vụ nền hiện ngay lúc mở app.
    /// </summary>
    private async Task PollAsync()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            await Task.Run(() => _services.Features.RefreshAsync());
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            LogPollFailed(_logger, ex);
        }
        finally
        {
            _polling = false;
        }
        var status = _services.Features.Status;
        if (!Features.Any(f => f.IsBusy) && (status.DnsRouting, status.SniProxy, _services.Features.Availability) != (_shown.Dns, _shown.Proxy, _shown.Availability))
        {
            var toggled = (status.DnsRouting, status.SniProxy) != (_shown.Dns, _shown.Proxy);
            Refresh();
            ShowSummary();
            if (toggled && _busyCount == 0) RequestRoute(); // bật/tắt từ ngoài giao diện (macOS: "lunadns on/off")
        }
        else
        {
            if (_services.Features.ServiceOutdated != _shown.Outdated) Refresh();
            RefreshStatusText();
            if (!Features.Any(f => f.IsBusy)) UpdateResume(); // daemon tự bật xong hoặc lỗi: banner U1 đổi mà trạng thái chưa chắc đổi
        }
    }

    private static bool IsEnabled(FeatureStatus status, Feature feature) => feature switch
    {
        Feature.DnsRouting => status.DnsRouting,
        Feature.SniProxy => status.SniProxy,
        _ => status.PubgMode,
    };

    private void UpdateOverall(FeatureStatus? status = null)
    {
        Overall = OverallState.From(status ?? _services.Features.Status, _busyCount > 0, HasAttention);
        DisableAllCommand.RaiseCanExecuteChanged();
        RefreshVerdict();
    }

    /// <summary>Tính lại thẻ Kết luận từ lần Kiểm tra gần nhất, kết quả K1 cho tổ hợp tính năng đang bật và việc đang chạy.</summary>
    private void RefreshVerdict()
    {
        var status = _services.Features.Status;
        var probe = _summary is null ? null : new VerdictProbe(_summary, _networkDown);
        var failed = Features.Where(f => f.HasError).Select(f => f.Feature).ToList();
        Verdict = VerdictCard.From(probe, _route.For(status), new VerdictStatus(status, failed), CurrentBusy());
        if (Verdict.Action != VerdictAction.StillStuck) IsStillStuckOpen = false;
        else if (IsStillStuckOpen) RefreshStillStuck();
    }

    private void RefreshStillStuck() =>
        StillStuckItems = StillStuckChecklist.Build(_services.Features.Status, _hostsWarning, _stillStuckCommands);

    private VerdictBusy? CurrentBusy()
    {
        if (_isTuning) return new VerdictBusy(TuneStatus.Length > 0 ? TuneStatus : Strings.TuneMeasuringDoh, CanStop: !_applyingTune);
        if (_checking) return new VerdictBusy(Strings.CheckingStatus, CanStop: false);
        if (_busyCount > 0) return new VerdictBusy(Strings.OverallBusy, CanStop: false);
        if (_route.IsChecking) return new VerdictBusy(Strings.VerdictRouteChecking, CanStop: false);
        return null;
    }

    /// <summary>K1 theo sự kiện: lượt mới huỷ lượt cũ; lỗi chỉ ghi log (thẻ giữ "Chưa kiểm tra").</summary>
    private void RequestRoute()
    {
        if (_disposed) return;
        _ = RunRouteAsync(_services.Features.Status);
    }

    private async Task RunRouteAsync(FeatureStatus status)
    {
        try
        {
            await _route.RunAsync(status);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogRouteFailed(_logger, ex);
        }
    }

    /// <summary>Đổi mạng thật (NetworkWatcher): kết quả Kiểm tra và K1 cũ thuộc mạng trước, nên bỏ rồi kiểm đường đi lại.</summary>
    private void OnNetworkChanged()
    {
        if (_disposed || _checking) return;
        _summary = null;
        _networkDown = false;
        ProbeStatus = Strings.NotCheckedYet;
        ProbeLines.Clear();
        ProbeHint = string.Empty;
        ShowProbeCustomHint = false;
        CanApplyRecommended = false;
        foreach (var row in DomainGroups) row.ShowProbe(null, null);
        _route.Forget();
        RequestRoute();
    }

    private async Task RunVerdictActionAsync()
    {
        switch (Verdict.Action)
        {
            case VerdictAction.Check:
                await CheckCommand.ExecuteAsync();
                break;
            case VerdictAction.Stop:
                await StopTuneCommand.ExecuteAsync();
                break;
            case VerdictAction.ApplyRecommended:
                await ApplyRecommendedCommand.ExecuteAsync();
                break;
            case VerdictAction.Tune:
                await TuneCommand.ExecuteAsync();
                break;
            case VerdictAction.Reenable:
            case VerdictAction.Retry:
                await RetryFailedAsync();
                break;
            case VerdictAction.EnableSniProxy:
                await EnableBothCommand.ExecuteAsync(); // chỉ bật phần còn thiếu: Proxy SNI
                break;
            case VerdictAction.StillStuck:
                IsStillStuckOpen = !IsStillStuckOpen;
                if (IsStillStuckOpen) await RefreshHostsAsync();
                break;
        }
    }

    /// <summary>
    /// "Bật lại"/"Thử lại" trên thẻ Kết luận: làm lại thao tác vừa lỗi của từng thẻ báo lỗi qua đúng đường của công tắc (cùng xác nhận,
    /// cùng báo lỗi). ToggleAsync chọn theo trạng thái thật: tính năng đang tắt (bật lỗi, bị dừng) thì bật, còn bật (tắt lỗi) thì tắt.
    /// </summary>
    private async Task RetryFailedAsync()
    {
        foreach (var card in Features.Where(f => f.HasError).ToList())
            await ToggleAsync(card);
    }

    private void RefreshStatusText()
    {
        var status = _services.Features.Status;
        foreach (var feature in Features) feature.UpdateStatusText(status);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Lệnh trên giao diện lỗi.")]
    private static partial void LogCommandFailed(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Kiểm tra đường đi qua LunaDNS lỗi.")]
    private static partial void LogRouteFailed(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Không ghi được báo cáo chẩn đoán.")]
    private static partial void LogReportFailed(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Không hỏi được trạng thái.")]
    private static partial void LogPollFailed(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Không lưu được settings.json.")]
    private static partial void LogSettingsSaveFailed(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Không mở được profiles.json ({Error}); tắt hồ sơ theo mạng lần chạy này.")]
    private static partial void LogProfilesOpenFailed(ILogger logger, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Không theo dõi được mạng ({Error}).")]
    private static partial void LogNetworkWatchFailed(ILogger logger, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hồ sơ theo mạng lỗi ({Error}).")]
    private static partial void LogNetworkProfileFailed(ILogger logger, string error);
}
