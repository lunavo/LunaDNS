using LunaDns.App.Features;
using LunaDns.App.NetworkProfiles;
using LunaDns.Core.Dns;
using LunaDns.Core.Features;
using LunaDns.Core.Net;
using LunaDns.Core.Probing;
using LunaDns.Core.Settings;
using LunaDns.Core.Tls;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LunaDns.App.Tests.NetworkProfiles;

public sealed class NetworkProfileCoordinatorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lunadns-coord-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero));
    private readonly FakeHost _host = new();
    private readonly NetworkProfileStore _store;
    private readonly NetworkProfileCoordinator _coordinator;

    private static readonly NetworkSnapshot Home = new(NetworkId.From("aa:bb:cc:01:02:03", "192.168.1.1", "Wireless80211", "Wi-Fi")!, "Wi-Fi · 192.168.1.1");
    private static readonly NetworkSnapshot Phone = new(NetworkId.From("aa:bb:cc:09:09:09", "172.20.10.1", "Wireless80211", "Wi-Fi")!, "Wi-Fi · 172.20.10.1");
    private static readonly TuneCandidate Mid = new(new HelloSplit(SplitMode.MidSni, Records: true), 10);

    public NetworkProfileCoordinatorTests()
    {
        Directory.CreateDirectory(_dir);
        _store = new NetworkProfileStore(Path.Combine(_dir, "profiles.json"));
        _coordinator = new NetworkProfileCoordinator(_store, _host, _time, NullLogger.Instance);
        _host.Coordinator = _coordinator;
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static IReadOnlyList<ProbeResult> All(ProbeVerdict verdict) =>
        [.. ProbeTargets.Steam.Select(h => new ProbeResult(h, verdict, [], [], false))];

    private void Save(NetworkSnapshot net, DohProvider doh, TuneCandidate candidate, bool stale = false) =>
        _store.Upsert(new NetworkProfile(net.Id.Value, net.Id.Weak, net.Label, doh, candidate, _time.GetUtcNow(), _time.GetUtcNow(), stale));

    [Fact]
    public async Task KnownNetwork_DifferentTuning_Applies()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        Assert.Equal((DohProvider.Google, Mid), Assert.Single(_host.Applied));
        Assert.Empty(_host.ProbeCalls);
        Assert.Contains("đã dùng cấu hình đã lưu", _coordinator.StatusLine, StringComparison.Ordinal);
    }

    [Fact]
    public async Task KnownNetwork_SameTuning_OnlyTouches()
    {
        Save(Home, DohProvider.Cloudflare, TuneCandidate.Default);
        _time.Advance(TimeSpan.FromHours(1));
        await _coordinator.OnNetworkChangedAsync(Home);
        Assert.Empty(_host.Applied);
        Assert.Equal(_time.GetUtcNow(), _store.Find(Home.Id.Value)!.LastSeen);
    }

    [Fact]
    public async Task NewNetwork_Passes_Saves()
    {
        _host.NextProbe = All(ProbeVerdict.Ok);
        await _coordinator.OnNetworkChangedAsync(Phone);
        var saved = _store.Find(Phone.Id.Value)!;
        Assert.Equal(DohProvider.Cloudflare, saved.Doh);
        Assert.Equal(TuneCandidate.Default, saved.Candidate);
        Assert.False(_coordinator.ShowBlocked);
    }

    [Fact]
    public async Task NewNetwork_Blocked_Banner_NoSave()
    {
        _host.NextProbe = All(ProbeVerdict.Unreachable);
        await _coordinator.OnNetworkChangedAsync(Phone);
        Assert.Null(_store.Find(Phone.Id.Value));
        Assert.True(_coordinator.ShowBlocked);
    }

    [Fact]
    public async Task Busy_SkipsThenRunsWhenBusyEnds()
    {
        _host.Busy = true;
        _host.NextProbe = All(ProbeVerdict.Ok);
        await _coordinator.OnNetworkChangedAsync(Phone);
        Assert.Empty(_host.ProbeCalls);
        _host.Busy = false;
        await _coordinator.OnBusyEndedAsync();
        Assert.Single(_host.ProbeCalls);
        await _coordinator.OnBusyEndedAsync();
        Assert.Single(_host.ProbeCalls); // cùng mạng, đã xử lý
    }

    [Fact]
    public async Task ChangeDuringProbe_CancelsOld_NoSave()
    {
        var hold = new TaskCompletionSource();
        _host.HoldProbe = hold;
        _host.NextProbe = All(ProbeVerdict.Ok);
        var first = _coordinator.OnNetworkChangedAsync(Phone);
        _host.Busy = true; // lượt đầu đang trong RunBusyAsync
        await _coordinator.OnNetworkChangedAsync(Home);
        hold.SetResult();
        await first;
        Assert.True(_host.ProbeCalls[0].IsCancellationRequested);
        Assert.Null(_store.Find(Phone.Id.Value));
    }

    [Fact]
    public async Task ApplyFails_ShowsError_KeepsProfile()
    {
        Save(Home, DohProvider.Google, Mid);
        _host.ApplyResult = new TuningApplyResult(false, Strings.DaemonNeedsUpdate);
        await _coordinator.OnNetworkChangedAsync(Home);
        Assert.Equal(Strings.DaemonNeedsUpdate, Assert.Single(_host.Errors));
        Assert.NotNull(_store.Find(Home.Id.Value));
    }

    [Fact]
    public async Task Off_OrNoFeature_DoesNothing()
    {
        Save(Home, DohProvider.Google, Mid);
        _host.Remember = false;
        await _coordinator.OnNetworkChangedAsync(Home);
        _host.Remember = true;
        _host.Status = new FeatureStatus(false, false, false, null, 0);
        await _coordinator.OnNetworkChangedAsync(Phone);
        Assert.Empty(_host.Applied);
        Assert.Empty(_host.ProbeCalls);
    }

    [Fact]
    public async Task ManualCheckBlocked_OnKnownNetwork_MarksStale_NextChangeProbes()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));
        Assert.True(_store.Find(Home.Id.Value)!.Stale);
        Assert.True(_coordinator.ShowBlocked);
        await _coordinator.OnNetworkChangedAsync(Phone);
        _host.NextProbe = All(ProbeVerdict.Ok);
        await _coordinator.OnNetworkChangedAsync(Home);
        Assert.Single(_host.ProbeCalls.Skip(1)); // Home stale: Kiểm tra thay vì áp
        Assert.False(_store.Find(Home.Id.Value)!.Stale);
    }

    [Fact]
    public async Task ChangeWhileUserCheckRuns_CheckResultCounts_NoSecondProbe()
    {
        _host.Busy = true;
        await _coordinator.OnNetworkChangedAsync(Phone); // lúc mở app: Kiểm tra đang chạy
        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));
        _host.Busy = false;
        await _coordinator.OnBusyEndedAsync();
        Assert.Empty(_host.ProbeCalls);
        Assert.True(_coordinator.ShowBlocked);
        Assert.False(_coordinator.HasProfile);
        _coordinator.OnTuneSucceeded(DohProvider.Quad9, Mid);
        Assert.True(_coordinator.HasProfile);
    }

    [Fact]
    public async Task ManualCheckWithoutSteam_IsIgnored()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        await _coordinator.OnCheckCompletedAsync([new ProbeResult("www.reddit.com", ProbeVerdict.Unreachable, [], [], false)]);
        Assert.False(_store.Find(Home.Id.Value)!.Stale);
        Assert.False(_coordinator.ShowBlocked);
    }

    [Fact]
    public async Task TuneSucceeded_SavesForCurrentNetwork_Forget_Clear()
    {
        await _coordinator.OnNetworkChangedAsync(null);
        _host.NextProbe = All(ProbeVerdict.Ok);
        await _coordinator.OnNetworkChangedAsync(Home);
        _coordinator.OnTuneSucceeded(DohProvider.Quad9, Mid);
        Assert.Equal(DohProvider.Quad9, _store.Find(Home.Id.Value)!.Doh);
        _coordinator.Forget();
        Assert.Null(_store.Find(Home.Id.Value));
        Save(Phone, DohProvider.Google, Mid);
        _coordinator.ClearAll();
        Assert.Empty(_store.All);
    }

    [Fact]
    public async Task ManualTuningChange_UpdatesProfileOfCurrentNetwork_SoSwitchingBackKeepsIt()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        Assert.Single(_host.Applied);

        _coordinator.OnManualTuningChanged(DohProvider.Quad9, TuneCandidate.Default);
        Assert.Equal((DohProvider.Quad9, TuneCandidate.Default), (_store.Find(Home.Id.Value)!.Doh, _store.Find(Home.Id.Value)!.Candidate));

        _host.Tuning = new TuningState(DohProvider.Quad9, TuneCandidate.Default); // người dùng đã chỉnh tay và đã áp nóng
        await _coordinator.OnNetworkChangedAsync(null);
        await _coordinator.OnNetworkChangedAsync(Home);

        Assert.Single(_host.Applied); // không áp lại cấu hình cũ (Google, Mid)
    }

    [Fact]
    public async Task ManualTuningChange_IgnoredWithoutProfileOrWhenRememberIsOff()
    {
        await _coordinator.OnNetworkChangedAsync(null);
        _coordinator.OnManualTuningChanged(DohProvider.Quad9, Mid);
        Assert.Empty(_store.All);

        _host.NextProbe = All(ProbeVerdict.Ok);
        await _coordinator.OnNetworkChangedAsync(Home); // Kiểm tra đạt: lưu
        var saved = _store.Find(Home.Id.Value)!;
        _host.Remember = false;
        _coordinator.OnManualTuningChanged(DohProvider.Google, Mid);
        Assert.Equal(saved, _store.Find(Home.Id.Value));
    }

    [Fact]
    public async Task ManualTuningChange_ClearsStaleFlag()
    {
        Save(Home, DohProvider.Google, Mid, stale: true);
        _host.Remember = false; // chỉ đặt mạng hiện tại, không chạy Kiểm tra ngầm
        await _coordinator.OnNetworkChangedAsync(Home);
        _host.Remember = true;

        _coordinator.OnManualTuningChanged(DohProvider.Quad9, Mid);

        Assert.False(_store.Find(Home.Id.Value)!.Stale);
    }

    [Fact]
    public void SavedNetworks_lists_newest_first_and_ForgetSaved_removes_only_that_one()
    {
        Save(Home, DohProvider.Google, Mid);
        _time.Advance(TimeSpan.FromDays(1));
        Save(Phone, DohProvider.Quad9, TuneCandidate.Default);
        var changed = 0;
        _coordinator.Changed += () => changed++;

        Assert.Equal([Phone.Id.Value, Home.Id.Value], _coordinator.SavedNetworks.Select(p => p.Id));

        _coordinator.ForgetSaved(Phone.Id.Value);

        Assert.Equal([Home.Id.Value], _coordinator.SavedNetworks.Select(p => p.Id));
        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task ForgetSaved_of_the_current_network_clears_its_status()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        Assert.True(_coordinator.HasProfile);

        _coordinator.ForgetSaved(Home.Id.Value);

        Assert.False(_coordinator.HasProfile);
        Assert.DoesNotContain("đã dùng cấu hình đã lưu", _coordinator.StatusLine, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StoreWriteFailure_DoesNotThrow()
    {
        var bad = Path.Combine(_dir, "bad");
        Directory.CreateDirectory(Path.Combine(bad, "profiles.json")); // đường dẫn file là một thư mục
        var coordinator = new NetworkProfileCoordinator(new NetworkProfileStore(Path.Combine(bad, "profiles.json")), _host, _time, NullLogger.Instance);
        _host.NextProbe = All(ProbeVerdict.Ok);
        await coordinator.OnNetworkChangedAsync(Phone);
        coordinator.OnTuneSucceeded(DohProvider.Quad9, Mid);
        coordinator.Forget();
        coordinator.ClearAll();
        await coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));
        Assert.Single(_host.ProbeCalls); // luồng vẫn chạy tiếp dù ghi file lỗi
        Assert.True(coordinator.ShowBlocked);
    }

    [Fact]
    public async Task BusyChangeAwayAndBack_RerunsOriginalNetwork()
    {
        var hold = new TaskCompletionSource();
        _host.HoldProbe = hold;
        _host.NextProbe = All(ProbeVerdict.Ok);
        var first = _coordinator.OnNetworkChangedAsync(Phone);
        _host.Busy = true;
        await _coordinator.OnNetworkChangedAsync(Home);
        await _coordinator.OnNetworkChangedAsync(Phone);
        hold.SetResult();
        await first; // lượt đầu bị huỷ; hết bận thì chạy lại Phone (như MainViewModel gọi OnBusyEndedAsync)
        Assert.True(_host.ProbeCalls[0].IsCancellationRequested);
        Assert.Equal(2, _host.ProbeCalls.Count);
        Assert.NotNull(_store.Find(Phone.Id.Value));
    }

    [Fact]
    public async Task ProbeThrows_DoesNotThrow_NextChangeWorks()
    {
        _host.ProbeException = new InvalidOperationException("boom");
        await _coordinator.OnNetworkChangedAsync(Phone);
        Assert.Null(_store.Find(Phone.Id.Value));
        _host.ProbeException = null;
        _host.NextProbe = All(ProbeVerdict.Ok);
        await _coordinator.OnNetworkChangedAsync(Home);
        Assert.Equal(2, _host.ProbeCalls.Count);
        Assert.NotNull(_store.Find(Home.Id.Value));
        _host.ProbeException = new InvalidOperationException("boom");
        await _coordinator.OnNetworkChangedAsync(Phone);
        _host.ProbeException = null;
        await _coordinator.OnBusyEndedAsync(); // lượt lỗi không thử lại liên tục; chờ lần đổi mạng sau
        Assert.Equal(3, _host.ProbeCalls.Count);
    }

    [Fact]
    public async Task BusyEndedDuringOwnRun_DoesNotRerun()
    {
        _host.NextProbe = All(ProbeVerdict.Ok);
        await _coordinator.OnNetworkChangedAsync(Phone);
        Assert.Single(_host.ProbeCalls);
    }

    [Fact]
    public async Task FailedRun_NotRetriedUntilNextChange()
    {
        _host.ProbeException = new InvalidOperationException("boom");
        await _coordinator.OnNetworkChangedAsync(Phone);
        await _coordinator.OnBusyEndedAsync();
        Assert.Single(_host.ProbeCalls);
    }

    // ---- D7: mạng chưa thông không phải "bị chặn Steam" ----

    private async Task WaitForProbesAsync(int count)
    {
        for (var i = 0; i < 200 && _host.ProbeCalls.Count < count; i++) await Task.Delay(5);
        Assert.Equal(count, _host.ProbeCalls.Count);
    }

    [Theory]
    [InlineData(ConnectivityState.Portal)]
    [InlineData(ConnectivityState.Offline)]
    public async Task NotConnected_NoBanner_NoStale(ConnectivityState state)
    {
        Save(Home, DohProvider.Google, Mid, stale: false);
        _host.Connectivity = state;
        _host.NextProbe = All(ProbeVerdict.Unreachable);
        await _coordinator.OnNetworkChangedAsync(Home);

        await _coordinator.OnCheckCompletedAsync(_host.NextProbe);

        Assert.False(_coordinator.ShowBlocked);
        Assert.False(_store.Find(Home.Id.Value)!.Stale);
        Assert.Equal(1, _host.ConnectivityCalls);
    }

    [Fact]
    public async Task NotConnected_OnNewNetwork_RechecksAfter30s_ThenSavesWhenSteamPasses()
    {
        _host.Connectivity = ConnectivityState.Portal;
        _host.NextProbe = All(ProbeVerdict.Unreachable);
        await _coordinator.OnNetworkChangedAsync(Phone);
        Assert.Single(_host.ProbeCalls); // OnBusyEnded không chạy lại ngay
        Assert.False(_coordinator.ShowBlocked);
        Assert.Null(_store.Find(Phone.Id.Value));

        _host.NextProbe = All(ProbeVerdict.Ok);
        _time.Advance(TimeSpan.FromSeconds(29));
        await Task.Delay(50);
        Assert.Single(_host.ProbeCalls);
        _time.Advance(TimeSpan.FromSeconds(1));
        await WaitForProbesAsync(2);

        for (var i = 0; i < 200 && _store.Find(Phone.Id.Value) is null; i++) await Task.Delay(5);
        Assert.NotNull(_store.Find(Phone.Id.Value));
        Assert.False(_coordinator.ShowBlocked);
    }

    [Fact]
    public async Task NotConnected_RecheckDelayDoubles_AndStopsWhenNetworkChanges()
    {
        _host.Connectivity = ConnectivityState.Offline;
        _host.NextProbe = All(ProbeVerdict.Unreachable);
        await _coordinator.OnNetworkChangedAsync(Phone);

        _time.Advance(TimeSpan.FromSeconds(30));
        await WaitForProbesAsync(2);
        _time.Advance(TimeSpan.FromSeconds(59));
        await Task.Delay(50);
        Assert.Equal(2, _host.ProbeCalls.Count); // lần sau cách 60 s
        _time.Advance(TimeSpan.FromSeconds(1));
        await WaitForProbesAsync(3);

        Save(Home, DohProvider.Cloudflare, TuneCandidate.Default);
        await _coordinator.OnNetworkChangedAsync(Home);
        _time.Advance(TimeSpan.FromMinutes(10));
        await Task.Delay(50);
        Assert.Equal(3, _host.ProbeCalls.Count);
    }

    [Fact]
    public async Task Dispose_CancelsPendingRecheck()
    {
        _host.Connectivity = ConnectivityState.Offline;
        _host.NextProbe = All(ProbeVerdict.Unreachable);
        await _coordinator.OnNetworkChangedAsync(Phone);
        Assert.Single(_host.ProbeCalls);

        _coordinator.Dispose();
        _time.Advance(TimeSpan.FromMinutes(10));
        await Task.Delay(50);

        Assert.Single(_host.ProbeCalls);
    }

    [Fact]
    public async Task NetworkChange_CancelsRunningConnectivityCheck_WithoutVerdict()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        _host.HoldConnectivity = new TaskCompletionSource();
        var check = _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));
        Assert.Single(_host.ConnectivityTokens);
        Assert.True(_host.ConnectivityTokens[0].CanBeCanceled);

        _host.HoldConnectivity = null;
        _host.NextProbe = All(ProbeVerdict.Ok);
        await _coordinator.OnNetworkChangedAsync(Phone);
        await check.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(_host.ConnectivityTokens[0].IsCancellationRequested);
        Assert.False(_coordinator.ShowBlocked);
        Assert.False(_store.Find(Home.Id.Value)!.Stale);
    }

    [Fact]
    public async Task Dispose_CancelsRunningConnectivityCheck()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        _host.HoldConnectivity = new TaskCompletionSource();
        var check = _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));

        _coordinator.Dispose();
        await check.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(_host.ConnectivityTokens.Single().IsCancellationRequested);
        Assert.False(_coordinator.ShowBlocked);
    }

    [Fact]
    public async Task StillBlockedWhenOnline_ShowsBanner_AndMarksStale()
    {
        Save(Home, DohProvider.Google, Mid);
        _host.Connectivity = ConnectivityState.Online;
        await _coordinator.OnNetworkChangedAsync(Home);

        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));

        Assert.True(_coordinator.ShowBlocked);
        Assert.True(_store.Find(Home.Id.Value)!.Stale);
    }

    // ---- 0.16 mục 4: "cần bật" khác "hồ sơ cũ" (L1) ----

    private static readonly FeatureStatus Off = new(false, false, false, null, 0);

    /// <summary>L1: công tắc tắt hết, store/community bị lọc SNI, api/cdn vào được.</summary>
    private static IReadOnlyList<ProbeResult> StoreAndCommunityFiltered() =>
        [.. ProbeTargets.Steam.Select((h, i) => new ProbeResult(h, i < 2 ? ProbeVerdict.SniFiltered : ProbeVerdict.Ok, [], [], false))];

    [Fact]
    public async Task L1_KnownNetwork_SwitchesOff_SniFiltered_NeedsFeatures_NotStale()
    {
        Save(Home, DohProvider.Google, Mid);
        _host.Status = Off;
        await _coordinator.OnNetworkChangedAsync(Home);

        await _coordinator.OnCheckCompletedAsync(StoreAndCommunityFiltered());

        Assert.False(_store.Find(Home.Id.Value)!.Stale);
        Assert.False(_coordinator.ShowBlocked);
        Assert.Equal(ProbeRemedies.DnsRouting | ProbeRemedies.SniProxy, _coordinator.NeedsFeatures);
        Assert.Equal(0, _host.ConnectivityCalls); // không cần bước kết nối D7
        Assert.Empty(_host.TuneCalls);
    }

    [Fact]
    public async Task L1_Unreachable_StillMarksStale_AndShowsBlocked()
    {
        Save(Home, DohProvider.Google, Mid);
        _host.Status = Off;
        await _coordinator.OnNetworkChangedAsync(Home);

        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));

        Assert.True(_store.Find(Home.Id.Value)!.Stale);
        Assert.True(_coordinator.ShowBlocked);
        Assert.Equal(ProbeRemedies.None, _coordinator.NeedsFeatures);
    }

    [Fact]
    public async Task NeedsFeatures_ClearedWhenCheckPasses_OrNetworkChanges()
    {
        _host.Status = Off;
        await _coordinator.OnNetworkChangedAsync(Home);
        await _coordinator.OnCheckCompletedAsync(StoreAndCommunityFiltered());
        Assert.NotEqual(ProbeRemedies.None, _coordinator.NeedsFeatures);

        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Ok));
        Assert.Equal(ProbeRemedies.None, _coordinator.NeedsFeatures);

        await _coordinator.OnCheckCompletedAsync(StoreAndCommunityFiltered());
        await _coordinator.OnNetworkChangedAsync(Phone);
        Assert.Equal(ProbeRemedies.None, _coordinator.NeedsFeatures);
    }

    [Fact]
    public async Task NeedsFeatures_ShrinksWhenUserTurnsASwitchOn()
    {
        _host.Status = Off;
        await _coordinator.OnNetworkChangedAsync(Home);
        await _coordinator.OnCheckCompletedAsync(StoreAndCommunityFiltered());

        _host.Status = new FeatureStatus(true, false, false, null, 0);

        Assert.Equal(ProbeRemedies.SniProxy, _coordinator.NeedsFeatures);
    }

    [Fact]
    public async Task EnableNeeded_AppliesProfileThenTurnsOnMissingSwitches()
    {
        Save(Home, DohProvider.Google, Mid);
        _host.Status = Off;
        await _coordinator.OnNetworkChangedAsync(Home);
        await _coordinator.OnCheckCompletedAsync(StoreAndCommunityFiltered());

        await _coordinator.EnableNeededAsync();

        Assert.Equal((DohProvider.Google, Mid), Assert.Single(_host.Applied));
        Assert.Equal(ProbeRemedies.DnsRouting | ProbeRemedies.SniProxy, Assert.Single(_host.Enabled));
        Assert.Equal(ProbeRemedies.None, _coordinator.NeedsFeatures);
        Assert.Equal(["apply", "enable"], _host.Order);
    }

    [Fact]
    public async Task EnableNeeded_WithoutProfile_TurnsOnSwitchesThenSavesProfileWhenRecheckPasses()
    {
        _host.Status = Off;
        await _coordinator.OnNetworkChangedAsync(Phone);
        await _coordinator.OnCheckCompletedAsync([new ProbeResult(ProbeTargets.Steam[0], ProbeVerdict.DnsPoisoned, [], [], false)]);
        var probesBefore = _host.ProbeCalls.Count;
        _host.NextProbe = All(ProbeVerdict.Ok);

        await _coordinator.EnableNeededAsync();

        Assert.Empty(_host.Applied);
        Assert.Equal(ProbeRemedies.DnsRouting, Assert.Single(_host.Enabled));
        Assert.Equal(probesBefore + 1, _host.ProbeCalls.Count);
        Assert.NotNull(_store.Find(Phone.Id.Value));
    }

    [Fact]
    public async Task EnableNeeded_WithoutProfile_DoesNotSaveWhenRecheckStillFails()
    {
        _host.Status = Off;
        await _coordinator.OnNetworkChangedAsync(Phone);
        await _coordinator.OnCheckCompletedAsync([new ProbeResult(ProbeTargets.Steam[0], ProbeVerdict.DnsPoisoned, [], [], false)]);
        _host.NextProbe = All(ProbeVerdict.Unreachable);

        await _coordinator.EnableNeededAsync();

        Assert.Null(_store.Find(Phone.Id.Value));
    }

    [Fact]
    public async Task EnableNeeded_KeepsSwitchesOnAndStaysQuietWhenRecheckThrows()
    {
        _host.Status = Off;
        await _coordinator.OnNetworkChangedAsync(Phone);
        await _coordinator.OnCheckCompletedAsync([new ProbeResult(ProbeTargets.Steam[0], ProbeVerdict.DnsPoisoned, [], [], false)]);
        _host.ProbeException = new InvalidOperationException("probe broke");

        await _coordinator.EnableNeededAsync();

        Assert.Equal(ProbeRemedies.DnsRouting, Assert.Single(_host.Enabled));
        Assert.Empty(_host.Errors);
        Assert.Null(_store.Find(Phone.Id.Value));
    }

    [Fact]
    public async Task EnableNeeded_WhenNothingNeeded_DoesNothing()
    {
        Save(Home, DohProvider.Google, Mid);
        _host.Status = Off;
        await _coordinator.OnNetworkChangedAsync(Home);

        await _coordinator.EnableNeededAsync();

        Assert.Empty(_host.Applied);
        Assert.Empty(_host.Enabled);
    }

    // ---- 0.16 mục 4: tự dò lại một lần ----

    private static readonly TuneCandidate Found = new(new HelloSplit(SplitMode.FirstByte, Records: false), 20);

    private static TuneResult FoundResult() =>
        new(TuneOutcome.Found, DohProvider.Quad9, Found, ProbeRemedies.None, [], [], []);

    private static TuneResult NothingWorked(HandshakeFailure failure) =>
        new(TuneOutcome.NothingWorked, DohProvider.Cloudflare, null, ProbeRemedies.None, [], ["steamcommunity.com"], [],
        [
            new TuneAttempt(Mid,
            [
                new TuneHostOutcome("store.steampowered.com", HandshakeOutcome.Ok(System.Net.Sockets.AddressFamily.InterNetwork, TimeSpan.FromMilliseconds(80))),
                new TuneHostOutcome("steamcommunity.com", new HandshakeOutcome(failure, System.Net.Sockets.AddressFamily.InterNetwork, TimeSpan.FromSeconds(3))),
            ]),
        ]);

    [Fact]
    public async Task Blocked_KnownNetwork_RetunesOnce_PerNetworkPerRun()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        _host.Tune = _ => Task.FromResult<TuneResult?>(NothingWorked(HandshakeFailure.ConnectTimeout));

        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));
        Assert.Single(_host.TuneCalls);

        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));
        await _coordinator.OnBusyEndedAsync();
        Assert.Single(_host.TuneCalls); // cùng mạng, cùng lần chạy

        await _coordinator.OnNetworkChangedAsync(null);
        await _coordinator.OnNetworkChangedAsync(Home);
        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));
        Assert.Single(_host.TuneCalls); // quay lại mạng cũ vẫn không dò lại
    }

    [Fact]
    public async Task Blocked_NewNetwork_DoesNotRetune()
    {
        await _coordinator.OnNetworkChangedAsync(null);
        _host.Tune = _ => Task.FromResult<TuneResult?>(FoundResult());
        _host.NextProbe = All(ProbeVerdict.Unreachable);
        await _coordinator.OnNetworkChangedAsync(Phone);

        Assert.True(_coordinator.ShowBlocked);
        Assert.Empty(_host.TuneCalls);
    }

    [Fact]
    public async Task StaleProfile_BackgroundCheckBlocked_RetunesAndSaves()
    {
        Save(Home, DohProvider.Google, Mid, stale: true);
        _host.NextProbe = All(ProbeVerdict.Unreachable);
        _host.Tune = _ => Task.FromResult<TuneResult?>(FoundResult());

        await _coordinator.OnNetworkChangedAsync(Home);

        Assert.Single(_host.TuneCalls);
        Assert.Contains((DohProvider.Quad9, Found), _host.Applied);
        var saved = _store.Find(Home.Id.Value)!;
        Assert.False(saved.Stale);
        Assert.Equal((DohProvider.Quad9, Found), (saved.Doh, saved.Candidate));
    }

    [Fact]
    public async Task Retune_NotWhenRememberOff_OrNoSwitchOn()
    {
        Save(Home, DohProvider.Google, Mid);
        _host.Tune = _ => Task.FromResult<TuneResult?>(FoundResult());
        _host.Status = Off;
        await _coordinator.OnNetworkChangedAsync(Home);
        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));
        Assert.True(_store.Find(Home.Id.Value)!.Stale);
        Assert.Empty(_host.TuneCalls);

        _host.Status = new FeatureStatus(true, true, false, 18080, 0);
        _host.Remember = false;
        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));
        await _coordinator.OnBusyEndedAsync();
        Assert.Empty(_host.TuneCalls);
    }

    [Fact]
    public async Task Retune_NotAfterUserStoppedATuneOnThatNetwork()
    {
        Save(Home, DohProvider.Google, Mid);
        Save(Phone, DohProvider.Google, Mid);
        _host.Tune = _ => Task.FromResult<TuneResult?>(NothingWorked(HandshakeFailure.Other));
        await _coordinator.OnNetworkChangedAsync(Home);
        _coordinator.OnTuneStopped();

        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));
        Assert.Empty(_host.TuneCalls);

        await _coordinator.OnNetworkChangedAsync(Phone);
        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));
        Assert.Single(_host.TuneCalls); // chỉ mạng đã bấm Dừng
    }

    [Fact]
    public async Task Retune_WaitsUntilBusyEnds()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        _host.Tune = _ => Task.FromResult<TuneResult?>(FoundResult());
        _host.Busy = true; // như MainViewModel: Kiểm tra của người dùng còn đang chạy

        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));
        Assert.Empty(_host.TuneCalls);

        _host.Busy = false;
        await _coordinator.OnBusyEndedAsync();
        Assert.Single(_host.TuneCalls);
        await _coordinator.OnBusyEndedAsync();
        Assert.Single(_host.TuneCalls);
    }

    [Fact]
    public async Task Retune_HostBusyReturnsNull_TriesAgainWhenBusyEnds()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        _host.Tune = _ => Task.FromResult<TuneResult?>(null);
        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));
        Assert.Single(_host.TuneCalls);

        _host.Tune = _ => Task.FromResult<TuneResult?>(FoundResult());
        await _coordinator.OnBusyEndedAsync();

        Assert.Equal(2, _host.TuneCalls.Count);
        Assert.False(_store.Find(Home.Id.Value)!.Stale);
    }

    [Fact]
    public async Task Retune_Found_AppliesSavesAndRaisesRetuned()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        _host.Tune = _ => Task.FromResult<TuneResult?>(FoundResult());
        var retuned = new List<string>();
        _coordinator.Retuned += retuned.Add;

        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));

        Assert.Equal((DohProvider.Quad9, Found), _host.Applied[^1]);
        Assert.False(_store.Find(Home.Id.Value)!.Stale);
        Assert.False(_coordinator.ShowBlocked);
        Assert.Null(_coordinator.LastRetuneFailure);
        Assert.Equal(TuningText.Summary(DohProvider.Quad9, Found), Assert.Single(retuned));
    }

    [Fact]
    public async Task Retune_FoundButApplyFails_KeepsStale_ShowsError()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        _host.Tune = _ => Task.FromResult<TuneResult?>(FoundResult());
        _host.ApplyResult = new TuningApplyResult(false, Strings.DaemonNeedsUpdate);
        var retuned = 0;
        _coordinator.Retuned += _ => retuned++;

        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));

        Assert.True(_store.Find(Home.Id.Value)!.Stale);
        Assert.Contains(Strings.DaemonNeedsUpdate, _host.Errors);
        Assert.Equal(0, retuned);
    }

    [Theory]
    [InlineData(HandshakeFailure.ConnectTimeout, "kết nối quá hạn")]
    [InlineData(HandshakeFailure.ConnectRefused, "bị từ chối")]
    [InlineData(HandshakeFailure.ConnectReset, "bị ngắt")]
    [InlineData(HandshakeFailure.TlsReset, "bị ngắt")]
    [InlineData(HandshakeFailure.TlsTimeout, "bắt tay TLS quá hạn")]
    [InlineData(HandshakeFailure.CertInvalid, "chứng chỉ sai")]
    [InlineData(HandshakeFailure.Other, "lỗi khác")]
    public async Task Retune_NotFound_KeepsReasonForVerdictCard(HandshakeFailure failure, string reason)
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        _host.Tune = _ => Task.FromResult<TuneResult?>(NothingWorked(failure));

        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));

        Assert.Equal($"steamcommunity.com: {reason}", _coordinator.LastRetuneFailure);
        Assert.True(_store.Find(Home.Id.Value)!.Stale);
        Assert.True(_coordinator.ShowBlocked);

        _coordinator.OnTuneSucceeded(DohProvider.Quad9, Found); // người dùng bấm Dò lại và tìm được
        Assert.Null(_coordinator.LastRetuneFailure);
    }

    [Fact]
    public async Task Retune_DohFailed_ReasonSaysNoDohAnswered()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        _host.Tune = _ => Task.FromResult<TuneResult?>(new TuneResult(TuneOutcome.DohFailed, null, null, ProbeRemedies.None, [], [], []));

        await _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));

        Assert.Equal(Strings.TuneDohFailed, _coordinator.LastRetuneFailure);
    }

    [Fact]
    public async Task Retune_NetworkChangesMidway_CancelsWithoutApplying()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        var hold = new TaskCompletionSource();
        _host.Tune = async ct =>
        {
            await hold.Task.WaitAsync(ct);
            return FoundResult();
        };
        var check = _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));
        Assert.Single(_host.TuneCalls);

        _host.NextProbe = All(ProbeVerdict.Ok);
        await _coordinator.OnNetworkChangedAsync(Phone);
        await check.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(_host.TuneCalls[0].IsCancellationRequested);
        Assert.DoesNotContain((DohProvider.Quad9, Found), _host.Applied);
        Assert.True(_store.Find(Home.Id.Value)!.Stale);
        Assert.Null(_coordinator.LastRetuneFailure);
    }

    [Fact]
    public async Task Dispose_CancelsRunningRetune()
    {
        Save(Home, DohProvider.Google, Mid);
        await _coordinator.OnNetworkChangedAsync(Home);
        _host.Tune = async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return FoundResult();
        };
        var check = _coordinator.OnCheckCompletedAsync(All(ProbeVerdict.Unreachable));

        _coordinator.Dispose();
        await check.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(_host.TuneCalls.Single().IsCancellationRequested);
    }

    private sealed class FakeHost : INetworkProfileHost
    {
        public NetworkProfileCoordinator? Coordinator { get; set; }
        public bool Remember { get; set; } = true;
        public bool Busy { get; set; }
        public FeatureStatus Status { get; set; } = new(true, true, false, 18080, 0);
        public TuningState Tuning { get; set; } = new(DohProvider.Cloudflare, TuneCandidate.Default);
        public TuningApplyResult ApplyResult { get; set; } = new(true, null);
        public IReadOnlyList<ProbeResult> NextProbe { get; set; } = [];
        public TaskCompletionSource? HoldProbe { get; set; }
        public Exception? ProbeException { get; set; }
        public List<(DohProvider, TuneCandidate)> Applied { get; } = [];
        public List<CancellationToken> ProbeCalls { get; } = [];
        public List<string> Errors { get; } = [];

        public ConnectivityState Connectivity { get; set; } = ConnectivityState.Online;
        public int ConnectivityCalls { get; private set; }

        public TaskCompletionSource? HoldConnectivity { get; set; }
        public List<CancellationToken> ConnectivityTokens { get; } = [];

        public async Task<ConnectivityState> CheckConnectivityAsync(CancellationToken cancellationToken)
        {
            ConnectivityCalls++;
            ConnectivityTokens.Add(cancellationToken);
            if (HoldConnectivity is { } hold) await hold.Task.WaitAsync(cancellationToken);
            return Connectivity;
        }

        public bool RememberPerNetwork => Remember;
        public bool IsBusy => Busy;
        public Task<TuningState?> GetTuningAsync() => Task.FromResult<TuningState?>(Tuning);

        public Task<TuningApplyResult> ApplyTuningAsync(DohProvider doh, TuneCandidate candidate)
        {
            Applied.Add((doh, candidate));
            Order.Add("apply");
            if (ApplyResult.Success) Tuning = new TuningState(doh, candidate);
            return Task.FromResult(ApplyResult);
        }

        public async Task<IReadOnlyList<ProbeResult>> ProbeSteamAsync(CancellationToken cancellationToken)
        {
            ProbeCalls.Add(cancellationToken);
            if (HoldProbe is { } hold) { HoldProbe = null; await hold.Task; }
            if (ProbeException is { } ex) throw ex;
            return NextProbe;
        }

        public async Task RunBusyAsync(Func<Task> work)
        {
            Busy = true;
            try { await work(); }
            finally { Busy = false; }
            if (Coordinator is { } c) await c.OnBusyEndedAsync(); // như MainViewModel: báo hết bận trước khi lượt chạy tiếp
        }

        public void ShowError(string message) => Errors.Add(message);

        /// <summary>Lượt dò ngầm; null (mặc định) như host đang bận.</summary>
        public Func<CancellationToken, Task<TuneResult?>>? Tune { get; set; }
        public List<CancellationToken> TuneCalls { get; } = [];
        public List<ProbeRemedies> Enabled { get; } = [];
        public List<string> Order { get; } = [];

        public Task<TuneResult?> TuneSilentlyAsync(CancellationToken cancellationToken)
        {
            TuneCalls.Add(cancellationToken);
            return Tune?.Invoke(cancellationToken) ?? Task.FromResult<TuneResult?>(null);
        }

        public Task EnableFeaturesAsync(ProbeRemedies remedies)
        {
            Order.Add("enable");
            Enabled.Add(remedies);
            Status = Status with
            {
                DnsRouting = Status.DnsRouting || remedies.HasFlag(ProbeRemedies.DnsRouting),
                SniProxy = Status.SniProxy || remedies.HasFlag(ProbeRemedies.SniProxy),
            };
            return Task.CompletedTask;
        }
    }
}
