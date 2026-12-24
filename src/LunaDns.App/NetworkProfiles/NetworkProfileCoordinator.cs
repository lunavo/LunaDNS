using System.Globalization;
using LunaDns.App.Features;
using LunaDns.Core.Dns;
using LunaDns.Core.Net;
using LunaDns.Core.Probing;
using LunaDns.Core.Settings;
using Microsoft.Extensions.Logging;

namespace LunaDns.App.NetworkProfiles;

/// <summary>
/// Hồ sơ theo mạng (spec 2026-11-28). Chạy trên luồng UI. Mạng có hồ sơ: áp tổ hợp đã lưu. Mạng mới hoặc hồ sơ cũ (Stale):
/// Kiểm tra ngầm nhóm Steam (<see cref="NetworkCheck"/>): đạt thì lưu; chỉ cần bật công tắc thì hiện banner "Mạng này cần …"
/// và giữ hồ sơ; bị chặn thì đánh dấu hồ sơ cũ, hiện banner và tự dò lại một lần. Đang bận thì bỏ lượt, chạy lại khi hết bận.
/// <see cref="Dispose"/> (khi thoát app) huỷ hẹn giờ kiểm lại và lượt kiểm tra kết nối đang chạy.
/// </summary>
internal sealed partial class NetworkProfileCoordinator(NetworkProfileStore store, INetworkProfileHost host, TimeProvider time, ILogger logger)
    : IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _connectivity;
    private bool _disposed;
    private CancellationTokenSource? _run;
    private NetworkId? _handled;
    private bool _applied;
    private CancellationTokenSource? _recheck;
    private int _recheckAttempt;
    private static readonly TimeSpan FirstRecheck = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxRecheck = TimeSpan.FromMinutes(10);
    private ProbeRemedies _needs;
    // Mạng (NetworkId.Value) đã tự dò lại, hoặc người dùng đã bấm Dừng dò, trong lần chạy app này: không tự dò lại nữa.
    private readonly HashSet<string> _retuned = new(StringComparer.Ordinal);
    private NetworkId? _retunePending;
    private CancellationTokenSource? _retune;

    public NetworkSnapshot? Network { get; private set; }

    public bool ShowBlocked { get; private set; }

    /// <summary>Công tắc mạng hiện tại cần bật thêm (Kiểm tra gần nhất là NeedsFeatures), trừ những gì đã bật; None ⇒ không banner.</summary>
    public ProbeRemedies NeedsFeatures => _needs & ~host.Status.Remedies;

    /// <summary>Lý do ngắn khi lượt tự dò lại không tìm được cấu hình ("host: lý do"), cho thẻ Kết luận; null nếu không có.</summary>
    public string? LastRetuneFailure { get; private set; }

    public event Action? Changed;

    /// <summary>Tự dò lại tìm được và đã áp: chữ tổ hợp mới (<see cref="TuningText.Summary"/>) cho banner thông tin.</summary>
    public event Action<string>? Retuned;

    /// <summary>Mạng hiện tại đã có hồ sơ: hiện nút Quên mạng này.</summary>
    public bool HasProfile => Network is { } net && store.Find(net.Id.Value) is not null;

    public string StatusLine
    {
        get
        {
            if (Network is not { } net) return string.Empty;
            var profile = store.Find(net.Id.Value);
            if (profile is null) return Strings.Format(nameof(Strings.NetworkNotSavedFormat), net.Label);
            var date = profile.SavedAt.ToLocalTime().ToString("dd/MM", CultureInfo.InvariantCulture);
            return Strings.Format(_applied ? nameof(Strings.NetworkAppliedFormat) : nameof(Strings.NetworkSavedFormat), net.Label, date);
        }
    }

    public Task OnNetworkChangedAsync(NetworkSnapshot? snapshot)
    {
        if (_disposed) return Task.CompletedTask;
        _run?.Cancel();
        CancelRecheck();
        CancelConnectivity();
        CancelRetune();
        _handled = null;
        Network = snapshot;
        _applied = false;
        ShowBlocked = false;
        _needs = ProbeRemedies.None;
        LastRetuneFailure = null;
        Changed?.Invoke();
        return HandleAsync();
    }

    public Task OnBusyEndedAsync()
    {
        if (_retunePending is { } pending && pending == Network?.Id) return RetuneIfPendingAsync();
        return Network?.Id == _handled || _recheck is not null ? Task.CompletedTask : HandleAsync();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _run?.Cancel();
        CancelRecheck();
        CancelConnectivity();
        CancelRetune();
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    private async Task HandleAsync()
    {
        if (_disposed || Network is not { } net || !host.RememberPerNetwork || !(host.Status.DnsRouting || host.Status.SniProxy)) return;
        if (host.IsBusy) return; // OnBusyEndedAsync chạy lại
        // Đánh dấu trước khi chạy: MainViewModel gọi OnBusyEndedAsync ngay khi RunBusyAsync xong, trước khi lượt này chạy tiếp.
        // Lượt bị huỷ thì OnNetworkChangedAsync đã xoá _handled; lượt lỗi thì chờ lần đổi mạng sau, không thử lại liên tục.
        _handled = net.Id;
        using var run = new CancellationTokenSource();
        _run = run;
        try
        {
            await host.RunBusyAsync(async () =>
            {
                var profile = store.Find(net.Id.Value);
                if (profile is { Stale: false }) await ApplyAsync(net, profile, run.Token);
                else await ProbeAndSaveAsync(net, run.Token);
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogRunFailed(logger, net.Id.Short, ex.GetType().Name);
        }
        finally
        {
            if (ReferenceEquals(_run, run)) _run = null;
        }
        Changed?.Invoke();
        await RetuneIfPendingAsync(); // thường đã chạy từ OnBusyEndedAsync khi RunBusyAsync xong; còn hẹn thì chạy ở đây
    }

    private async Task ApplyAsync(NetworkSnapshot net, NetworkProfile profile, CancellationToken token)
    {
        var current = await host.GetTuningAsync();
        if (token.IsCancellationRequested || Network?.Id != net.Id) return;
        Guard(net, () => store.Touch(profile.Id, time.GetUtcNow()));
        if (current is { } c && c.Doh == profile.Doh && c.Candidate == profile.Candidate) return;
        var result = await host.ApplyTuningAsync(profile.Doh, profile.Candidate);
        if (!result.Success)
        {
            LogApplyFailed(logger, net.Id.Short);
            host.ShowError(result.Message ?? Strings.UnexpectedError);
            return;
        }
        _applied = Network?.Id == net.Id;
        LogApplied(logger, net.Id.Short);
    }

    private async Task ProbeAndSaveAsync(NetworkSnapshot net, CancellationToken token)
    {
        IReadOnlyList<ProbeResult> results;
        try
        {
            results = await host.ProbeSteamAsync(token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (token.IsCancellationRequested || Network?.Id != net.Id) return;
        await RecordAsync(net, results);
    }

    public async Task OnCheckCompletedAsync(IReadOnlyList<ProbeResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        if (_disposed || Network is not { } net || !host.RememberPerNetwork) return;
        // Người dùng bỏ nhóm Steam ở khu Tên miền: lần Kiểm tra này không nói gì về Steam, không được coi là bị chặn.
        if (!results.Any(r => ProbeTargets.Steam.Contains(r.Host, StringComparer.OrdinalIgnoreCase))) return;
        // Kiểm tra của người dùng đã trả lời cho mạng này: hết bận thì không Kiểm tra ngầm lại (lúc mở app hai việc trùng nhau).
        _handled = net.Id;
        await RecordAsync(net, results);
        Changed?.Invoke();
        await RetuneIfPendingAsync(); // Kiểm tra của người dùng còn trong RunBusyAsync: hẹn đến OnBusyEndedAsync
    }

    private async Task RecordAsync(NetworkSnapshot net, IReadOnlyList<ProbeResult> results)
    {
        var check = NetworkCheck.Classify(results, host.Status);
        switch (check.Kind)
        {
            case NetworkCheckKind.NotApplicable:
                return;
            case NetworkCheckKind.Passes:
                if (await host.GetTuningAsync() is { } tuning) Save(net, tuning.Doh, tuning.Candidate);
                ShowBlocked = false;
                _needs = ProbeRemedies.None;
                LastRetuneFailure = null;
                CancelRecheck();
                LogSaved(logger, net.Id.Short);
                return;
            case NetworkCheckKind.NeedsFeatures:
                // L1: chỉ cần bật công tắc, hồ sơ vẫn đúng; không cần bước kiểm tra kết nối D7 vì đã có host Steam vào được.
                _needs = check.Missing;
                ShowBlocked = false;
                CancelRecheck();
                LogNeedsFeatures(logger, net.Id.Short, check.Missing.ToString());
                return;
        }
        _needs = ProbeRemedies.None;
        // D7: chưa ra được Internet (captive portal, Wi-Fi chưa đăng nhập) thì không kết luận "bị chặn Steam".
        // Đổi mạng hoặc thoát app thì huỷ lượt kiểm tra kết nối, không kết luận gì.
        if (await CheckConnectivityAsync() is not { } connectivity || Network?.Id != net.Id) return;
        if (connectivity != ConnectivityState.Online)
        {
            ShowBlocked = false;
            _handled = null; // lượt này chưa trả lời được gì; lượt kiểm lại phải được chạy
            LogNotConnected(logger, net.Id.Short);
            ScheduleRecheck(net);
            return;
        }
        CancelRecheck();
        if (store.Find(net.Id.Value) is not null)
        {
            Guard(net, () => store.MarkStale(net.Id.Value));
            _retunePending = net.Id; // tự dò lại một lần, khi hết bận
        }
        ShowBlocked = true;
        LogBlocked(logger, net.Id.Short);
    }

    /// <summary>
    /// Tự dò lại một lần (0.16 mục 4) cho mạng có hồ sơ vừa bị đánh dấu cũ: Nhớ theo mạng bật, có công tắc bật, chưa dò lại
    /// hay bấm Dừng dò trên mạng này trong lần chạy app, không bận. Đang bận thì giữ hẹn đến <see cref="OnBusyEndedAsync"/>.
    /// </summary>
    private async Task RetuneIfPendingAsync()
    {
        if (_disposed || _retunePending is not { } id) return;
        if (Network is not { } net || net.Id != id || !host.RememberPerNetwork || host.Status.Remedies == ProbeRemedies.None
            || _retuned.Contains(id.Value) || store.Find(id.Value) is not { Stale: true })
        {
            _retunePending = null;
            return;
        }
        if (host.IsBusy) return;
        _retunePending = null;
        _retuned.Add(id.Value);
        var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        Interlocked.Exchange(ref _retune, source)?.Cancel();
        TuneResult? result;
        bool cancelled;
        try
        {
            result = await host.TuneSilentlyAsync(source.Token);
            cancelled = source.IsCancellationRequested;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogRunFailed(logger, net.Id.Short, ex.GetType().Name);
            return;
        }
        finally
        {
            Interlocked.CompareExchange(ref _retune, null, source);
            source.Dispose();
        }
        if (cancelled || _disposed || Network?.Id != id) return;
        if (result is null)
        {
            // Host bận (việc khác chen vào): chưa dò được, hẹn lại đến lúc hết bận.
            _retuned.Remove(id.Value);
            _retunePending = id;
            return;
        }
        if (result.Doh is { } doh && result.Candidate is { } candidate)
        {
            await host.RunBusyAsync(() => ApplyRetuneAsync(net, doh, candidate));
        }
        else
        {
            LastRetuneFailure = RetuneFailure(result);
            LogRetuneFailed(logger, net.Id.Short, result.Outcome.ToString());
        }
        Changed?.Invoke();
    }

    private async Task ApplyRetuneAsync(NetworkSnapshot net, DohProvider doh, TuneCandidate candidate)
    {
        var current = await host.GetTuningAsync();
        if (_disposed || Network?.Id != net.Id) return;
        if (current is not { } c || c.Doh != doh || c.Candidate != candidate)
        {
            var applied = await host.ApplyTuningAsync(doh, candidate);
            if (!applied.Success)
            {
                LogApplyFailed(logger, net.Id.Short);
                host.ShowError(applied.Message ?? Strings.UnexpectedError);
                return;
            }
        }
        Save(net, doh, candidate);
        if (Network?.Id != net.Id) return;
        _applied = true;
        ShowBlocked = false;
        LastRetuneFailure = null;
        LogRetuned(logger, net.Id.Short);
        Retuned?.Invoke(TuningText.Summary(doh, candidate));
    }

    /// <summary>"host: lý do" của host đầu tiên còn lỗi, theo lần thử gần nhất của host đó.</summary>
    private static string RetuneFailure(TuneResult result)
    {
        if (result.Outcome == TuneOutcome.DohFailed) return Strings.TuneDohFailed;
        var attempts = result.Attempts ?? [];
        var host = (result.FailingHosts.Count > 0 ? result.FailingHosts[0] : null)
            ?? attempts.SelectMany(a => a.Hosts).FirstOrDefault(h => !h.Outcome.Success)?.Host;
        if (host is null) return Strings.HandshakeOther;
        var failure = attempts.Reverse().SelectMany(a => a.Hosts)
            .FirstOrDefault(h => !h.Outcome.Success && string.Equals(h.Host, host, StringComparison.OrdinalIgnoreCase))?.Outcome.Failure
            ?? HandshakeFailure.Other;
        return $"{host}: {Reason(failure)}";
    }

    private static string Reason(HandshakeFailure failure) => failure switch
    {
        HandshakeFailure.ConnectTimeout => Strings.HandshakeConnectTimeout,
        HandshakeFailure.ConnectRefused => Strings.HandshakeConnectRefused,
        HandshakeFailure.ConnectReset or HandshakeFailure.TlsReset => Strings.HandshakeReset,
        HandshakeFailure.TlsTimeout => Strings.HandshakeTlsTimeout,
        HandshakeFailure.CertInvalid => Strings.HandshakeCertInvalid,
        HandshakeFailure.NoAddress => Strings.HandshakeNoAddress,
        _ => Strings.HandshakeOther,
    };

    private void CancelRetune()
    {
        _retunePending = null;
        try
        {
            Interlocked.Exchange(ref _retune, null)?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Lượt dò vừa xong và đã dọn nguồn huỷ.
        }
    }

    /// <summary>Người dùng bấm Dừng dò: mạng hiện tại không tự dò lại trong lần chạy app này.</summary>
    public void OnTuneStopped()
    {
        if (Network is not { } net) return;
        _retuned.Add(net.Id.Value);
        if (_retunePending == net.Id) _retunePending = null;
    }

    /// <summary>
    /// Nút "Bật" của banner "Mạng này cần …": mạng có hồ sơ thì áp tổ hợp của hồ sơ, rồi bật đúng các công tắc còn thiếu.
    /// Không tự bật khi người dùng chưa bấm. Once they are on, one silent check records the result (saves the profile when it passes).
    /// </summary>
    public async Task EnableNeededAsync()
    {
        var needed = NeedsFeatures;
        if (_disposed || Network is not { } net || needed == ProbeRemedies.None) return;
        await host.RunBusyAsync(async () =>
        {
            if (store.Find(net.Id.Value) is { } profile) await ApplyAsync(net, profile, CancellationToken.None);
            if (_disposed || Network?.Id != net.Id) return;
            await host.EnableFeaturesAsync(needed);
            // Switches are on: check once so a network without a profile gets one now, not at the user's next manual check.
            if (_disposed || NeedsFeatures != ProbeRemedies.None) return;
            try
            {
                await ProbeAndSaveAsync(net, _lifetime.Token);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // The switches are already on; a failed recheck only means the profile is saved at the next check.
                LogRunFailed(logger, net.Id.Short, ex.GetType().Name);
            }
        });
        Changed?.Invoke(); // NeedsFeatures tự trừ công tắc đã bật; bật lỗi thì banner còn
    }

    /// <summary>Null khi lượt kiểm tra bị huỷ (đổi mạng, thoát app).</summary>
    private async Task<ConnectivityState?> CheckConnectivityAsync()
    {
        if (_disposed) return null;
        var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var previous = Interlocked.Exchange(ref _connectivity, source);
        previous?.Cancel();
        try
        {
            return await host.CheckConnectivityAsync(source.Token);
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            Interlocked.CompareExchange(ref _connectivity, null, source);
            source.Dispose();
        }
    }

    private void CancelConnectivity()
    {
        try
        {
            Interlocked.Exchange(ref _connectivity, null)?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Lượt kiểm tra vừa xong và đã dọn nguồn huỷ: không còn gì để huỷ.
        }
    }

    private void CancelRecheck()
    {
        var recheck = Interlocked.Exchange(ref _recheck, null);
        recheck?.Cancel();
        _recheckAttempt = 0;
    }

    /// <summary>D7: kiểm lại sau 30 s, 60 s, 120 s ... tối đa 10 phút mỗi lần; huỷ khi đổi mạng hoặc khi đã trả lời được.</summary>
    private void ScheduleRecheck(NetworkSnapshot net)
    {
        var previous = Interlocked.Exchange(ref _recheck, null);
        previous?.Cancel();
        var delay = TimeSpan.FromTicks(Math.Min(FirstRecheck.Ticks << Math.Min(_recheckAttempt, 10), MaxRecheck.Ticks));
        _recheckAttempt++;
        var source = new CancellationTokenSource();
        _recheck = source;
        _ = RecheckAsync(net, delay, source);
    }

    private async Task RecheckAsync(NetworkSnapshot net, TimeSpan delay, CancellationTokenSource source)
    {
        try
        {
            await Task.Delay(delay, time, source.Token);
            if (!ReferenceEquals(_recheck, source) || Network?.Id != net.Id) return;
            _recheck = null; // để OnBusyEndedAsync chạy lại được nếu lượt này gặp lúc bận
            _handled = null;
            await HandleAsync();
        }
        catch (OperationCanceledException)
        {
            // Đổi mạng hoặc đã có câu trả lời: thôi kiểm lại.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogRunFailed(logger, net.Id.Short, ex.GetType().Name);
        }
    }

    public void OnTuneSucceeded(DohProvider doh, TuneCandidate candidate)
    {
        if (Network is not { } net || !host.RememberPerNetwork) return;
        Save(net, doh, candidate);
        ShowBlocked = false;
        LastRetuneFailure = null;
        Changed?.Invoke();
    }

    /// <summary>
    /// D2: người dùng chỉnh tay Nâng cao. Mạng hiện tại đã có hồ sơ thì hồ sơ theo giá trị mới, để đổi mạng qua lại
    /// không áp lại cấu hình cũ. Chưa có hồ sơ thì không tạo: hồ sơ chỉ ra đời sau Kiểm tra đạt hoặc Tìm cấu hình.
    /// </summary>
    public void OnManualTuningChanged(DohProvider doh, TuneCandidate candidate)
    {
        if (Network is not { } net || !host.RememberPerNetwork || store.Find(net.Id.Value) is not { } profile) return;
        var now = time.GetUtcNow();
        Guard(net, () => store.Upsert(profile with { Doh = doh, Candidate = candidate, Stale = false, LastSeen = now }));
        LogManualUpdated(logger, net.Id.Short);
        Changed?.Invoke();
    }

    /// <summary>D4: mọi mạng đã lưu, mới dùng trước, cho danh sách ở mục Bảo trì.</summary>
    public IReadOnlyList<NetworkProfile> SavedNetworks => [.. store.All.OrderByDescending(p => p.LastSeen)];

    /// <summary>D4: quên một mạng trong danh sách (không nhất thiết là mạng hiện tại).</summary>
    public void ForgetSaved(string id)
    {
        Guard(Network, () => store.Remove(id));
        if (Network?.Id.Value == id) _applied = false;
        Changed?.Invoke();
    }

    public void Forget()
    {
        if (Network is { } net) Guard(net, () => store.Remove(net.Id.Value));
        _applied = false;
        Changed?.Invoke();
    }

    public void ClearAll()
    {
        Guard(Network, store.Clear);
        _applied = false;
        Changed?.Invoke();
    }

    public void DismissBlocked()
    {
        ShowBlocked = false;
        Changed?.Invoke();
    }

    private void Save(NetworkSnapshot net, DohProvider doh, TuneCandidate candidate)
    {
        var now = time.GetUtcNow();
        Guard(net, () => store.Upsert(new NetworkProfile(net.Id.Value, net.Id.Weak, net.Label, doh, candidate, now, now)));
    }

    /// <summary>Ghi hồ sơ lỗi (đĩa đầy, file bị khoá) không được làm hỏng luồng áp/Kiểm tra: chỉ ghi log, không lộ MAC/IP.</summary>
    private void Guard(NetworkSnapshot? net, Action write)
    {
        try
        {
            write();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogStoreFailed(logger, net?.Id.Short ?? "-", ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hồ sơ mạng {Network}: không ghi được profiles.json ({Error})")]
    private static partial void LogStoreFailed(ILogger logger, string network, string error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hồ sơ mạng {Network}: đã áp tổ hợp đã lưu")]
    private static partial void LogApplied(ILogger logger, string network);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hồ sơ mạng {Network}: áp tổ hợp đã lưu lỗi")]
    private static partial void LogApplyFailed(ILogger logger, string network);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hồ sơ mạng {Network}: lượt chạy lỗi ({Error})")]
    private static partial void LogRunFailed(ILogger logger, string network, string error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hồ sơ mạng {Network}: Kiểm tra đạt, đã lưu")]
    private static partial void LogSaved(ILogger logger, string network);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hồ sơ mạng {Network}: chưa thông mạng, kiểm lại sau")]
    private static partial void LogNotConnected(ILogger logger, string network);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hồ sơ mạng {Network}: đã cập nhật theo chỉnh tay ở Nâng cao")]
    private static partial void LogManualUpdated(ILogger logger, string network);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hồ sơ mạng {Network}: Kiểm tra bị chặn")]
    private static partial void LogBlocked(ILogger logger, string network);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hồ sơ mạng {Network}: cần bật thêm {Remedies}, hồ sơ giữ nguyên")]
    private static partial void LogNeedsFeatures(ILogger logger, string network, string remedies);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hồ sơ mạng {Network}: tự dò lại đã tìm được và áp cấu hình mới")]
    private static partial void LogRetuned(ILogger logger, string network);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hồ sơ mạng {Network}: tự dò lại không tìm được ({Outcome})")]
    private static partial void LogRetuneFailed(ILogger logger, string network, string outcome);
}
