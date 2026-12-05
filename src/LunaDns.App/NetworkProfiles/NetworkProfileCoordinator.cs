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
/// Kiểm tra ngầm nhóm Steam, đạt thì lưu, bị chặn thì hiện banner. Đang bận thì bỏ lượt, chạy lại khi hết bận.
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

    public NetworkSnapshot? Network { get; private set; }

    public bool ShowBlocked { get; private set; }

    public event Action? Changed;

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

    public static bool Passes(IReadOnlyList<ProbeResult> results, bool sniProxyOn)
    {
        ArgumentNullException.ThrowIfNull(results);
        var steam = results.Where(r => ProbeTargets.Steam.Contains(r.Host, StringComparer.OrdinalIgnoreCase)).ToList();
        return steam.Count > 0 && steam.All(r => r.Verdict == ProbeVerdict.Ok || (sniProxyOn && r.Verdict == ProbeVerdict.SniFiltered));
    }

    public Task OnNetworkChangedAsync(NetworkSnapshot? snapshot)
    {
        if (_disposed) return Task.CompletedTask;
        _run?.Cancel();
        CancelRecheck();
        CancelConnectivity();
        _handled = null;
        Network = snapshot;
        _applied = false;
        ShowBlocked = false;
        Changed?.Invoke();
        return HandleAsync();
    }

    public Task OnBusyEndedAsync() => Network?.Id == _handled || _recheck is not null ? Task.CompletedTask : HandleAsync();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _run?.Cancel();
        CancelRecheck();
        CancelConnectivity();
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
    }

    private async Task RecordAsync(NetworkSnapshot net, IReadOnlyList<ProbeResult> results)
    {
        if (Passes(results, host.Status.SniProxy))
        {
            if (await host.GetTuningAsync() is { } tuning) Save(net, tuning.Doh, tuning.Candidate);
            ShowBlocked = false;
            CancelRecheck();
            LogSaved(logger, net.Id.Short);
            return;
        }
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
        if (store.Find(net.Id.Value) is not null) Guard(net, () => store.MarkStale(net.Id.Value));
        ShowBlocked = true;
        LogBlocked(logger, net.Id.Short);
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
}
