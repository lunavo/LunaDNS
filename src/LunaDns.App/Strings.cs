using System.Globalization;
using System.Resources;
using LunaDns.Core.Domains;
using LunaDns.Core.Features;
using LunaDns.Core.Probing;

[assembly: NeutralResourcesLanguage("vi")]

namespace LunaDns.App;

/// <summary>
/// Chuỗi giao diện trong Strings.resx (bản trung tính là tiếng Việt, KH5 quyết định 7).
/// Khoá thiếu thì trả "[khoá]" để giao diện không sập; StringsTests bắt các khoá thiếu.
/// </summary>
internal static class Strings
{
    private static readonly ResourceManager Resources = new("LunaDns.App.Strings", typeof(Strings).Assembly);

    public static string AppTitle => Get(nameof(AppTitle));
    public static string HeaderPromise => Get(nameof(HeaderPromise));
    public static string HeaderSubtitle => Get(nameof(HeaderSubtitle));
    public static string CheckButton => Get(nameof(CheckButton));
    public static string CheckingStatus => Get(nameof(CheckingStatus));
    public static string NotCheckedYet => Get(nameof(NotCheckedYet));
    public static string CheckedAtFormat => Get(nameof(CheckedAtFormat));
    public static string CheckFailed => Get(nameof(CheckFailed));
    public static string ProbeDetailFormat => Get(nameof(ProbeDetailFormat));
    public static string ProbeCoveredFormat => Get(nameof(ProbeCoveredFormat));
    public static string ProbeMissingFormat => Get(nameof(ProbeMissingFormat));
    public static string DomainRowProbeOk => Get(nameof(DomainRowProbeOk));
    public static string DomainRowProbeUnhelpedFormat => Get(nameof(DomainRowProbeUnhelpedFormat));
    public static string DomainProbeOk => Get(nameof(DomainProbeOk));
    public static string DomainProbeNeedsDns => Get(nameof(DomainProbeNeedsDns));
    public static string DomainProbeNeedsSni => Get(nameof(DomainProbeNeedsSni));
    public static string DomainProbeUnreachable => Get(nameof(DomainProbeUnreachable));
    public static string DomainProbeFailed => Get(nameof(DomainProbeFailed));
    public static string CustomDeletedFormat => Get(nameof(CustomDeletedFormat));
    public static string CustomUndoSecondsFormat => Get(nameof(CustomUndoSecondsFormat));
    public static string CustomCountFormat => Get(nameof(CustomCountFormat));
    public static string CustomImportReportFormat => Get(nameof(CustomImportReportFormat));
    public static string CustomProbeDetailFormat => Get(nameof(CustomProbeDetailFormat));
    public static string DomainRejectSyntax => Get(nameof(DomainRejectSyntax));
    public static string DomainRejectPublicSuffixFormat => Get(nameof(DomainRejectPublicSuffixFormat));
    public static string DomainRejectLocal => Get(nameof(DomainRejectLocal));
    public static string DomainRejectDeniedFormat => Get(nameof(DomainRejectDeniedFormat));
    public static string DomainRejectDuplicateFormat => Get(nameof(DomainRejectDuplicateFormat));
    public static string DomainRejectLimitFormat => Get(nameof(DomainRejectLimitFormat));
    public static string AllOk => Get(nameof(AllOk));
    public static string NetworkDownLine => Get(nameof(NetworkDownLine));
    public static string DnsSkippedWarningFormat => Get(nameof(DnsSkippedWarningFormat));
    public static string ProxyOverloadWarning => Get(nameof(ProxyOverloadWarning));
    public static string UnreachableHint => Get(nameof(UnreachableHint));
    public static string ApplyRecommendedButton => Get(nameof(ApplyRecommendedButton));
    public static string TuneButton => Get(nameof(TuneButton));
    public static string TuneStop => Get(nameof(TuneStop));
    public static string TuneMeasuringDoh => Get(nameof(TuneMeasuringDoh));
    public static string TuneClassifying => Get(nameof(TuneClassifying));
    public static string TuneTryingFormat => Get(nameof(TuneTryingFormat));
    public static string TuneCandidateFormat => Get(nameof(TuneCandidateFormat));
    public static string TuneSplitFirstByte => Get(nameof(TuneSplitFirstByte));
    public static string TuneSplitMidSni => Get(nameof(TuneSplitMidSni));
    public static string TuneRecordsOn => Get(nameof(TuneRecordsOn));
    public static string TuneRecordsOff => Get(nameof(TuneRecordsOff));
    public static string TuneChosenFormat => Get(nameof(TuneChosenFormat));
    public static string TuneNoChange => Get(nameof(TuneNoChange));
    public static string TuneDohFailed => Get(nameof(TuneDohFailed));
    public static string TuneNothingWorkedFormat => Get(nameof(TuneNothingWorkedFormat));
    public static string NetworkSavedFormat => Get(nameof(NetworkSavedFormat));
    public static string NetworkNotSavedFormat => Get(nameof(NetworkNotSavedFormat));
    public static string NetworkAppliedFormat => Get(nameof(NetworkAppliedFormat));
    public static string NetworkBlockedBanner => Get(nameof(NetworkBlockedBanner));
    public static string NetworkNeedsFeaturesFormat => Get(nameof(NetworkNeedsFeaturesFormat));
    public static string RemedyDns => Get(nameof(RemedyDns));
    public static string RemedySni => Get(nameof(RemedySni));
    public static string RemedyBoth => Get(nameof(RemedyBoth));
    public static string EnableNeededButton => Get(nameof(EnableNeededButton));
    public static string RetunedFormat => Get(nameof(RetunedFormat));
    public static string RetuneFailedFormat => Get(nameof(RetuneFailedFormat));
    public static string RetuneButton => Get(nameof(RetuneButton));
    public static string HandshakeConnectTimeout => Get(nameof(HandshakeConnectTimeout));
    public static string HandshakeConnectRefused => Get(nameof(HandshakeConnectRefused));
    public static string HandshakeReset => Get(nameof(HandshakeReset));
    public static string HandshakeTlsTimeout => Get(nameof(HandshakeTlsTimeout));
    public static string HandshakeCertInvalid => Get(nameof(HandshakeCertInvalid));
    public static string HandshakeOther => Get(nameof(HandshakeOther));
    public static string HandshakeNoAddress => Get(nameof(HandshakeNoAddress));

    /// <summary>"Định tuyến DNS" / "Proxy SNI" / "Định tuyến DNS và Proxy SNI" cho banner "Mạng này cần …".</summary>
    public static string Remedies(ProbeRemedies remedies) => remedies switch
    {
        ProbeRemedies.DnsRouting => RemedyDns,
        ProbeRemedies.SniProxy => RemedySni,
        _ => RemedyBoth,
    };
    public static string ForgetNetwork => Get(nameof(ForgetNetwork));
    public static string RememberPerNetworkSwitch => Get(nameof(RememberPerNetworkSwitch));
    public static string RememberPerNetworkHint => Get(nameof(RememberPerNetworkHint));
    public static string SavedNetworksTitle => Get(nameof(SavedNetworksTitle));
    public static string SavedNetworkDetailFormat => Get(nameof(SavedNetworkDetailFormat));
    public static string SavedNetworkStale => Get(nameof(SavedNetworkStale));
    public static string ForgetSavedNetwork => Get(nameof(ForgetSavedNetwork));
    public static string ClearNetworkProfiles => Get(nameof(ClearNetworkProfiles));
    public static string ClearNetworkProfilesTitle => Get(nameof(ClearNetworkProfilesTitle));
    public static string ClearNetworkProfilesText => Get(nameof(ClearNetworkProfilesText));
    public static string TuneSkippedFormat => Get(nameof(TuneSkippedFormat));
    public static string TuneCancelled => Get(nameof(TuneCancelled));
    public static string TuneFoundNotAppliedFormat => Get(nameof(TuneFoundNotAppliedFormat));
    public static string SettingsSaveFailedFormat => Get(nameof(SettingsSaveFailedFormat));
    public static string NothingToApply => Get(nameof(NothingToApply));
    public static string StatusOff => Get(nameof(StatusOff));
    public static string StatusOn => Get(nameof(StatusOn));
    public static string StatusProxyFormat => Get(nameof(StatusProxyFormat));
    public static string StatusDnsDohFormat => Get(nameof(StatusDnsDohFormat));
    public static string StatusDnsDohFallbackFormat => Get(nameof(StatusDnsDohFallbackFormat));
    public static string OverallOff => Get(nameof(OverallOff));
    public static string OverallOnFormat => Get(nameof(OverallOnFormat));
    public static string OverallBusy => Get(nameof(OverallBusy));
    public static string OverallAttention => Get(nameof(OverallAttention));
    public static string FeatureBusy => Get(nameof(FeatureBusy));
    public static string FeatureStoppedShort => Get(nameof(FeatureStoppedShort));
    public static string DismissMessage => Get(nameof(DismissMessage));
    public static string DiagnosticsButton => Get(nameof(DiagnosticsButton));
    public static string CheckUpdateButton => Get(nameof(CheckUpdateButton));
    public static string UpToDateTitle => Get(nameof(UpToDateTitle));
    public static string UpToDateFormat => Get(nameof(UpToDateFormat));
    public static string UpdateCheckFailed => Get(nameof(UpdateCheckFailed));
    public static string UpdateBannerFormat => Get(nameof(UpdateBannerFormat));
    public static string UpdateRestoreFailed => Get(nameof(UpdateRestoreFailed));
    public static string UpdateInstallButton => Get(nameof(UpdateInstallButton));
    public static string UpdateConfirm => Get(nameof(UpdateConfirm));
    public static string UpdateDownloadingFormat => Get(nameof(UpdateDownloadingFormat));
    public static string UpdateCancelButton => Get(nameof(UpdateCancelButton));
    public static string UpdateDownloadFailed => Get(nameof(UpdateDownloadFailed));
    public static string UpdateVerifyFailed => Get(nameof(UpdateVerifyFailed));
    public static string UpdatePreviousFailedFormat => Get(nameof(UpdatePreviousFailedFormat));
    public static string UpdateMacDragHint => Get(nameof(UpdateMacDragHint));
    public static string UpdateDownloadButton => Get(nameof(UpdateDownloadButton));
    public static string UpdateReleaseNotesButton => Get(nameof(UpdateReleaseNotesButton));
    public static string UpdateSkipButton => Get(nameof(UpdateSkipButton));
    public static string UpdateDismissTooltip => Get(nameof(UpdateDismissTooltip));
    public static string UninstallButton => Get(nameof(UninstallButton));
    public static string ZoneCheck => Get(nameof(ZoneCheck));
    public static string ZoneStatus => Get(nameof(ZoneStatus));
    public static string ZoneUpdate => Get(nameof(ZoneUpdate));
    public static string ZoneCleanup => Get(nameof(ZoneCleanup));
    public static string ZoneAutomatic => Get(nameof(ZoneAutomatic));
    public static string ZoneDiagnostics => Get(nameof(ZoneDiagnostics));
    public static string SettingsTitle => Get(nameof(SettingsTitle));
    public static string BackButton => Get(nameof(BackButton));
    public static string CopySummaryButton => Get(nameof(CopySummaryButton));
    public static string SummaryCopied => Get(nameof(SummaryCopied));
    public static string SummaryCopyFailed => Get(nameof(SummaryCopyFailed));
    public static string DiagnosticsReportButton => Get(nameof(DiagnosticsReportButton));
    public static string VersionFormat => Get(nameof(VersionFormat));
    public static string UninstallHint => Get(nameof(UninstallHint));
    public static string UninstallConfirmTitle => Get(nameof(UninstallConfirmTitle));
    public static string UninstallConfirmMessage => Get(nameof(UninstallConfirmMessage));
    public static string UninstallFailedFormat => Get(nameof(UninstallFailedFormat));
    public static string DiagnosticsRunning => Get(nameof(DiagnosticsRunning));
    public static string ReportSavedFormat => Get(nameof(ReportSavedFormat));
    public static string ReportFailedFormat => Get(nameof(ReportFailedFormat));
    public static string DisableAllButton => Get(nameof(DisableAllButton));
    public static string DisableAllDone => Get(nameof(DisableAllDone));
    public static string AdvancedHeader => Get(nameof(AdvancedHeader));
    public static string SplitModeLabel => Get(nameof(SplitModeLabel));
    public static string SplitModeFirstByte => Get(nameof(SplitModeFirstByte));
    public static string SplitModeMidSni => Get(nameof(SplitModeMidSni));
    public static string SplitRecordsLabel => Get(nameof(SplitRecordsLabel));
    public static string SplitRecordsHint => Get(nameof(SplitRecordsHint));
    public static string SplitDelayLabel => Get(nameof(SplitDelayLabel));
    public static string DohLabel => Get(nameof(DohLabel));
    public static string DohCustom => Get(nameof(DohCustom));
    public static string DohMeasureButton => Get(nameof(DohMeasureButton));
    public static string DohMeasuring => Get(nameof(DohMeasuring));
    public static string DohMeasureChosenFormat => Get(nameof(DohMeasureChosenFormat));
    public static string DohMeasureAllFailed => Get(nameof(DohMeasureAllFailed));
    public static string DohLatencyFormat => Get(nameof(DohLatencyFormat));
    public static string DohLatencyFailedFormat => Get(nameof(DohLatencyFailedFormat));
    public static string DohCustomUrlLabel => Get(nameof(DohCustomUrlLabel));
    public static string DohCustomAddressesLabel => Get(nameof(DohCustomAddressesLabel));
    public static string DohCustomSave => Get(nameof(DohCustomSave));
    public static string DohCustomResolving => Get(nameof(DohCustomResolving));
    public static string DohCustomUsingFormat => Get(nameof(DohCustomUsingFormat));
    public static string DohCustomNotSaved => Get(nameof(DohCustomNotSaved));
    public static string DohCustomInvalidUrl => Get(nameof(DohCustomInvalidUrl));
    public static string DohCustomInvalidAddresses => Get(nameof(DohCustomInvalidAddresses));
    public static string DohCustomResolveFailed => Get(nameof(DohCustomResolveFailed));
    public static string TrayTooltipOff => Get(nameof(TrayTooltipOff));
    public static string TrayTooltipOnFormat => Get(nameof(TrayTooltipOnFormat));
    public static string TrayTooltipBusy => Get(nameof(TrayTooltipBusy));
    public static string TrayTooltipAttention => Get(nameof(TrayTooltipAttention));
    public static string TrayOpen => Get(nameof(TrayOpen));
    public static string AutostartSwitch => Get(nameof(AutostartSwitch));
    public static string AutostartHint => Get(nameof(AutostartHint));
    public static string AutostartStale => Get(nameof(AutostartStale));
    public static string AutostartRepair => Get(nameof(AutostartRepair));
    public static string AutostartMoveToApplications => Get(nameof(AutostartMoveToApplications));
    public static string TrayQuit => Get(nameof(TrayQuit));
    public static string TrayStatusFormat => Get(nameof(TrayStatusFormat));
    public static string TrayStateOn => Get(nameof(TrayStateOn));
    public static string TrayStateOff => Get(nameof(TrayStateOff));
    public static string ConfirmYes => Get(nameof(ConfirmYes));
    public static string ConfirmNo => Get(nameof(ConfirmNo));
    public static string ProxyOverrideTitle => Get(nameof(ProxyOverrideTitle));
    public static string ProxyOverrideText => Get(nameof(ProxyOverrideText));
    public static string FeatureFailedFormat => Get(nameof(FeatureFailedFormat));
    public static string ChangesLeftBehind => Get(nameof(ChangesLeftBehind));
    public static string FeatureStoppedFormat => Get(nameof(FeatureStoppedFormat));
    public static string FeatureStoppedLeftBehindFormat => Get(nameof(FeatureStoppedLeftBehindFormat));
    public static string RestoreFailed => Get(nameof(RestoreFailed));
    public static string RestoreUnknown => Get(nameof(RestoreUnknown));
    public static string StartupRestoredFormat => Get(nameof(StartupRestoredFormat));
    public static string StartupRestoreFailed => Get(nameof(StartupRestoreFailed));
    public static string UnexpectedError => Get(nameof(UnexpectedError));

    public static string ServiceNotInstalled => Get(nameof(ServiceNotInstalled));
    public static string ServiceNotResponding => Get(nameof(ServiceNotResponding));
    public static string ServiceOtherUser => Get(nameof(ServiceOtherUser));
    public static string InstallServiceButton => Get(nameof(InstallServiceButton));
    public static string ReinstallServiceButton => Get(nameof(ReinstallServiceButton));
    public static string ServiceInstalled => Get(nameof(ServiceInstalled));
    public static string ServiceInstallFailedFormat => Get(nameof(ServiceInstallFailedFormat));
    public static string ServiceCliMissing => Get(nameof(ServiceCliMissing));
    public static string DaemonNeedsUpdate => Get(nameof(DaemonNeedsUpdate));
    public static string OpenLogFolderButton => Get(nameof(OpenLogFolderButton));
    public static string BannerOverflowFormat => Get(nameof(BannerOverflowFormat));
    public static string RevealReport => Get(nameof(RevealReport));
    public static string OpenFolderFailedFormat => Get(nameof(OpenFolderFailedFormat));
    public static string ServiceLogOutdated => Get(nameof(ServiceLogOutdated));
    public static string ServiceLogUnavailable => Get(nameof(ServiceLogUnavailable));
    public static string ServiceLogRefusedFormat => Get(nameof(ServiceLogRefusedFormat));
    public static string DaemonNeedsUpdateTuning => Get(nameof(DaemonNeedsUpdateTuning));

    // F1 + U1: Tự bật lại (spec 2026-11-22)
    public static string AutoResumeSwitch => Get(nameof(AutoResumeSwitch));
    public static string AutoResumeHint => Get(nameof(AutoResumeHint));
    public static string AutoResumeSaveFailed => Get(nameof(AutoResumeSaveFailed));
    public static string ResumeNoticeFormat => Get(nameof(ResumeNoticeFormat));
    public static string ResumeNoticeSwitchOff => Get(nameof(ResumeNoticeSwitchOff));
    public static string ResumeNoticeProxy => Get(nameof(ResumeNoticeProxy));
    public static string ResumeBothFormat => Get(nameof(ResumeBothFormat));
    public static string ResumeButton => Get(nameof(ResumeButton));

    public static string DomainsSectionTitle => Get(nameof(DomainsSectionTitle));
    public static string GroupSteam => Get(nameof(GroupSteam));
    public static string GroupOtherGames => Get(nameof(GroupOtherGames));
    public static string GroupReddit => Get(nameof(GroupReddit));
    public static string GroupCustom => Get(nameof(GroupCustom));
    public static string GroupCountFormat => Get(nameof(GroupCountFormat));
    public static string DomainListSwitch => Get(nameof(DomainListSwitch));
    public static string DomainListCheckNow => Get(nameof(DomainListCheckNow));
    public static string DomainListOff => Get(nameof(DomainListOff));
    public static string DomainListNone => Get(nameof(DomainListNone));
    public static string DomainListChecking => Get(nameof(DomainListChecking));
    public static string DomainListOkFormat => Get(nameof(DomainListOkFormat));
    public static string DomainListFailedKeepFormat => Get(nameof(DomainListFailedKeepFormat));
    public static string DomainListFailedBuiltinFormat => Get(nameof(DomainListFailedBuiltinFormat));
    public static string DomainListReapplyFailedFormat => Get(nameof(DomainListReapplyFailedFormat));
    public static string DomainListAddedFormat => Get(nameof(DomainListAddedFormat));
    public static string DomainListUpToDate => Get(nameof(DomainListUpToDate));
    public static string DomainListBadSignature => Get(nameof(DomainListBadSignature));
    public static string DomainListNeedsNewerApp => Get(nameof(DomainListNeedsNewerApp));
    public static string DomainListDownloadFailed => Get(nameof(DomainListDownloadFailed));
    public static string DomainListSaveFailed => Get(nameof(DomainListSaveFailed));
    public static string GroupCountWithUpdateFormat => Get(nameof(GroupCountWithUpdateFormat));
    public static string DomainSourceBuiltin => Get(nameof(DomainSourceBuiltin));
    public static string DomainSourceUpdateFormat => Get(nameof(DomainSourceUpdateFormat));
    public static string CustomAlsoInGroupFormat => Get(nameof(CustomAlsoInGroupFormat));
    public static string GroupCustomCountFormat => Get(nameof(GroupCustomCountFormat));
    public static string GroupViewButton => Get(nameof(GroupViewButton));
    public static string GroupEditButton => Get(nameof(GroupEditButton));
    public static string CustomDialogTitle => Get(nameof(CustomDialogTitle));
    public static string CustomAddWatermark => Get(nameof(CustomAddWatermark));
    public static string CustomAddButton => Get(nameof(CustomAddButton));
    public static string CustomProbeSelected => Get(nameof(CustomProbeSelected));
    public static string CustomProbeAll => Get(nameof(CustomProbeAll));
    public static string CustomImport => Get(nameof(CustomImport));
    public static string CustomExport => Get(nameof(CustomExport));
    public static string CustomUndo => Get(nameof(CustomUndo));
    public static string CustomSave => Get(nameof(CustomSave));
    public static string CustomCancel => Get(nameof(CustomCancel));
    public static string CustomApplying => Get(nameof(CustomApplying));
    public static string CustomDiscardQuestion => Get(nameof(CustomDiscardQuestion));
    public static string CustomNotChecked => Get(nameof(CustomNotChecked));
    public static string DomainsNewBadge => Get(nameof(DomainsNewBadge));
    public static string DomainsRoutedCountFormat => Get(nameof(DomainsRoutedCountFormat));
    public static string DomainsFootnote => Get(nameof(DomainsFootnote));
    public static string GroupNotChecked => Get(nameof(GroupNotChecked));
    public static string GroupCustomEmpty => Get(nameof(GroupCustomEmpty));
    public static string GroupKeptBack => Get(nameof(GroupKeptBack));
    public static string GroupNotApplied => Get(nameof(GroupNotApplied));
    public static string CustomAddLabel => Get(nameof(CustomAddLabel));
    public static string CustomAddHint => Get(nameof(CustomAddHint));
    public static string CustomAddedFormat => Get(nameof(CustomAddedFormat));
    public static string CustomAddedAllFormat => Get(nameof(CustomAddedAllFormat));
    public static string CustomEmptyTitle => Get(nameof(CustomEmptyTitle));
    public static string CustomEmptyBody => Get(nameof(CustomEmptyBody));
    public static string CustomApplyingDetailFormat => Get(nameof(CustomApplyingDetailFormat));
    public static string CustomSaveFailedTitle => Get(nameof(CustomSaveFailedTitle));
    public static string CustomSaveFailedSuffix => Get(nameof(CustomSaveFailedSuffix));
    public static string CustomDiscardBody => Get(nameof(CustomDiscardBody));
    public static string CustomDiscardKeepEditing => Get(nameof(CustomDiscardKeepEditing));
    public static string CustomDiscardConfirm => Get(nameof(CustomDiscardConfirm));
    public static string CustomEditLabel => Get(nameof(CustomEditLabel));
    public static string CustomEditHintFormat => Get(nameof(CustomEditHintFormat));
    public static string CustomProbeSelectedFormat => Get(nameof(CustomProbeSelectedFormat));
    public static string CustomDeleteFormat => Get(nameof(CustomDeleteFormat));
    public static string CustomFileFailedFormat => Get(nameof(CustomFileFailedFormat));
    public static string GroupListTitleFormat => Get(nameof(GroupListTitleFormat));
    public static string GroupListHeaderFormat => Get(nameof(GroupListHeaderFormat));
    public static string GroupListSubtitle => Get(nameof(GroupListSubtitle));
    public static string GroupListNote => Get(nameof(GroupListNote));
    public static string CloseButton => Get(nameof(CloseButton));
    public static string ProbeCustomSummaryFormat => Get(nameof(ProbeCustomSummaryFormat));
    public static string ProbeCustomHint => Get(nameof(ProbeCustomHint));
    public static string VerdictNotChecked => Get(nameof(VerdictNotChecked));
    public static string VerdictNetworkDown => Get(nameof(VerdictNetworkDown));
    public static string VerdictNotBlocked => Get(nameof(VerdictNotBlocked));
    public static string VerdictBlockedFormat => Get(nameof(VerdictBlockedFormat));
    public static string VerdictBlockDns => Get(nameof(VerdictBlockDns));
    public static string VerdictBlockSni => Get(nameof(VerdictBlockSni));
    public static string VerdictThrough => Get(nameof(VerdictThrough));
    public static string VerdictProxyUnverified => Get(nameof(VerdictProxyUnverified));
    public static string VerdictSteamGroupOff => Get(nameof(VerdictSteamGroupOff));
    public static string EnableSniProxyButton => Get(nameof(EnableSniProxyButton));
    public static string RetryButton => Get(nameof(RetryButton));
    public static string VerdictStuckFormat => Get(nameof(VerdictStuckFormat));
    public static string VerdictFeatureErrorFormat => Get(nameof(VerdictFeatureErrorFormat));
    public static string VerdictUnreachable => Get(nameof(VerdictUnreachable));
    public static string VerdictRouteChecking => Get(nameof(VerdictRouteChecking));
    public static string VerdictMore => Get(nameof(VerdictMore));
    public static string VerdictRecheck => Get(nameof(VerdictRecheck));
    public static string DetailsHeader => Get(nameof(DetailsHeader));
    public static string StillStuckButton => Get(nameof(StillStuckButton));
    public static string ProbeRouteThrough => Get(nameof(ProbeRouteThrough));
    public static string StillStuckTitle => Get(nameof(StillStuckTitle));
    public static string StillStuckQuitSteam => Get(nameof(StillStuckQuitSteam));
    public static string StillStuckEnableBoth => Get(nameof(StillStuckEnableBoth));
    public static string StillStuckEnableBothButton => Get(nameof(StillStuckEnableBothButton));
    public static string StillStuckTune => Get(nameof(StillStuckTune));
    public static string StillStuckDiagnostics => Get(nameof(StillStuckDiagnostics));
    public static string OpenHostsFolder => Get(nameof(OpenHostsFolder));
    public static string HostsOverridesFormat => Get(nameof(HostsOverridesFormat));
    public static string NotifyFeatureStoppedTitle => Get(nameof(NotifyFeatureStoppedTitle));
    public static string NotifyResumeFailedTitle => Get(nameof(NotifyResumeFailedTitle));
    public static string NotifyNetworkBlockedTitle => Get(nameof(NotifyNetworkBlockedTitle));
    public static string NotifyNetworkBlockedBody => Get(nameof(NotifyNetworkBlockedBody));
    public static string SteamRestartHint => Get(nameof(SteamRestartHint));
    public static string SteamRestartOpenButton => Get(nameof(SteamRestartOpenButton));
    public static string OpenFromTrayHint => Get(nameof(OpenFromTrayHint));

    /// <summary>Hậu tố khoá cho câu riêng của macOS (vd. "RestoreFailed_Mac"): có thì dùng thay câu chung.</summary>
    public const string MacSuffix = "_Mac";

    public static string Get(string key) => Lookup(key, OperatingSystem.IsMacOS());

    /// <summary>Tách ra để test kiểm cả câu Windows lẫn câu macOS trên một máy.</summary>
    internal static string Lookup(string key, bool macOS) =>
        (macOS ? Find(key + MacSuffix) : null) ?? Find(key) ?? $"[{key}]";

    private static string? Find(string key) =>
        Resources.GetString(key, CultureInfo.CurrentUICulture) is { Length: > 0 } value ? value : null;

    public static string Format(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);

    public static string Error(FeatureError error) => Get("Error_" + error);

    public static string Verdict(ProbeVerdict verdict) => Get("Verdict_" + verdict);

    /// <summary>K2: lý do "Steam còn kẹt" theo kết quả kiểm tra đường đi (K1).</summary>
    public static string RouteReason(RouteVerdict verdict) => Get("RouteReason_" + verdict);

    public static string FeatureTitle(Feature feature) => Get("Feature_" + feature);

    public static string FeatureDescription(Feature feature) => Get("FeatureDesc_" + feature);

    public static string GroupName(DomainGroup group) => group switch
    {
        DomainGroup.Steam => GroupSteam,
        DomainGroup.OtherGames => GroupOtherGames,
        DomainGroup.Reddit => GroupReddit,
        DomainGroup.Custom => GroupCustom,
        _ => Get("Group_" + group),
    };
}
