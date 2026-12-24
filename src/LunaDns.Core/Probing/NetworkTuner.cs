using System.Net.Sockets;
using LunaDns.Core.Dns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LunaDns.Core.Probing;

/// <summary>
/// D3 "Tìm cấu hình hợp mạng": chọn máy DoH nhanh nhất, phân loại các host bằng Prober, rồi thử lần lượt các tổ hợp cắt gói
/// (TuneCandidates) tới khi mọi host bắt tay được. Không tự lưu hay bật gì: người gọi áp TuneResult.
/// </summary>
public sealed partial class NetworkTuner
{
    private readonly Func<IReadOnlyList<DohChoice>, CancellationToken, Task<IReadOnlyList<DohLatency>>> _measureDoh;
    private readonly IHostResolver _system;
    private readonly Func<DohServer, IHostResolver> _dohResolver;
    private readonly Func<TuneCandidate, ITlsProbe> _tls;
    private readonly TimeSpan _checkTimeout;
    private readonly ILoggerFactory _loggers;
    private readonly ILogger _logger;

    /// <param name="dohResolver">Resolver chỉ gồm một máy DoH (không rơi sang máy dự phòng); người gọi giữ và giải phóng.</param>
    public NetworkTuner(
        Func<IReadOnlyList<DohChoice>, CancellationToken, Task<IReadOnlyList<DohLatency>>> measureDoh,
        IHostResolver systemResolver,
        Func<DohServer, IHostResolver> dohResolver,
        Func<TuneCandidate, ITlsProbe> tls,
        TimeSpan? checkTimeout = null,
        ILoggerFactory? loggers = null)
    {
        ArgumentNullException.ThrowIfNull(measureDoh);
        ArgumentNullException.ThrowIfNull(systemResolver);
        ArgumentNullException.ThrowIfNull(dohResolver);
        ArgumentNullException.ThrowIfNull(tls);
        _measureDoh = measureDoh;
        _system = systemResolver;
        _dohResolver = dohResolver;
        _tls = tls;
        _checkTimeout = checkTimeout ?? Prober.DefaultCheckTimeout;
        _loggers = loggers ?? NullLoggerFactory.Instance;
        _logger = _loggers.CreateLogger<NetworkTuner>();
    }

    public async Task<TuneResult> RunAsync(
        IReadOnlyList<string> hosts, IReadOnlyList<DohChoice> choices, TuneCandidate current,
        IProgress<TuneProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(current);

        progress?.Report(new TuneProgress(TuneStage.MeasuringDoh, 0, 0, null));
        var latencies = await _measureDoh(choices, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var best = latencies.FirstOrDefault(l => l.Median is not null);
        var choice = best is null ? null : choices.FirstOrDefault(c => c.Provider == best.Provider);
        if (choice is null)
        {
            LogDohFailed(_logger);
            return new TuneResult(TuneOutcome.DohFailed, null, null, ProbeRemedies.None, [], [], []);
        }
        LogDohChosen(_logger, choice.Provider);

        progress?.Report(new TuneProgress(TuneStage.Classifying, 0, 0, current));
        var prober = new Prober(_system, _dohResolver(choice.Server), _tls(current), _checkTimeout, _loggers.CreateLogger<Prober>());
        var probe = await prober.RunAsync(hosts, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        // Host ngoài nhóm Steam mà cả hai lần dò cơ sở đều hỏng thì không chặn kết luận: nếu Steam đạt, bỏ qua và báo.
        var optional = OptionalHosts(probe);
        var critical = probe.Where(r => !optional.Contains(r.Host)).ToList();
        if (critical.All(r => r.Verdict is ProbeVerdict.Ok or ProbeVerdict.DnsPoisoned))
            return new TuneResult(TuneOutcome.SplitNotNeeded, choice.Provider, current, ProbeAdvisor.Recommend(critical), probe, [],
                [.. probe.Where(r => optional.Contains(r.Host)).Select(r => r.Host)]);

        var candidates = TuneCandidates.Ordered(current);
        List<string> fewest = [.. critical.Select(r => r.Host)];
        List<TuneAttempt> attempts = [];
        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            progress?.Report(new TuneProgress(TuneStage.TryingSplit, i + 1, candidates.Count, candidate));
            var (failing, hostOutcomes) = await FailingHostsAsync(probe, candidate, cancellationToken).ConfigureAwait(false);
            attempts.Add(new TuneAttempt(candidate, hostOutcomes));
            // Bắt tay có thể đổi huỷ thành "lỗi" (IOException → false): kiểm lại để báo Huỷ, không báo NothingWorked.
            cancellationToken.ThrowIfCancellationRequested();
            var criticalFailing = failing.Where(h => !optional.Contains(h)).ToList();
            LogCandidate(_logger, candidate, criticalFailing.Count);
            if (criticalFailing.Count == 0)
            {
                var skipped = failing;
                return new TuneResult(TuneOutcome.Found, choice.Provider, candidate,
                    ProbeRemedies.DnsRouting | ProbeRemedies.SniProxy,
                    [.. probe.Select(r => skipped.Contains(r.Host) ? r : Helped(r))], [], skipped, attempts);
            }
            if (criticalFailing.Count < fewest.Count) fewest = criticalFailing;
        }
        return new TuneResult(TuneOutcome.NothingWorked, choice.Provider, null, ProbeRemedies.None, probe, fewest, [], attempts);
    }

    /// <summary>
    /// Host Unreachable ở lần dò cơ sở (kể cả không có IP DoH) và không thuộc nhóm Steam. Nếu danh sách không có host Steam
    /// nào thì không loại host nào (không có gì làm chuẩn).
    /// </summary>
    private static HashSet<string> OptionalHosts(IReadOnlyList<ProbeResult> probe)
    {
        var steam = probe.Where(r => IsSteam(r.Host)).ToList();
        if (steam.Count == 0) return [];
        return [.. probe.Where(r => r.Verdict == ProbeVerdict.Unreachable && !IsSteam(r.Host)).Select(r => r.Host)];
    }

    private static bool IsSteam(string host) =>
        ProbeTargets.Steam.Contains(host, StringComparer.OrdinalIgnoreCase);

    private async Task<(IReadOnlyList<string> Failing, IReadOnlyList<TuneHostOutcome> Outcomes)> FailingHostsAsync(
        IReadOnlyList<ProbeResult> probe, TuneCandidate candidate, CancellationToken cancellationToken)
    {
        var tls = _tls(candidate);
        var outcomes = await Task.WhenAll(probe.Select(r => PassesAsync(tls, r, cancellationToken))).ConfigureAwait(false);
        return ([.. probe.Where((_, i) => !outcomes[i].Success).Select(r => r.Host)],
            [.. probe.Select((r, i) => new TuneHostOutcome(r.Host, outcomes[i]))]);
    }

    private async Task<HandshakeOutcome> PassesAsync(ITlsProbe tls, ProbeResult result, CancellationToken cancellationToken)
    {
        // Đạt nếu một trong tối đa 3 IP DoH bắt tay được (mỗi IP có hạn riêng); không đạt thì giữ lần thử cuối.
        var last = new HandshakeOutcome(HandshakeFailure.NoAddress, AddressFamily.InterNetwork, TimeSpan.Zero);
        foreach (var address in result.DohAddresses.Take(Prober.MaxAddresses))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_checkTimeout);
            try
            {
                last = await tls.HandshakeAsync(address, result.Host, split: true, timeout.Token).ConfigureAwait(false);
                if (last.Success) return last;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // quá hạn: thử IP kế
                last = new HandshakeOutcome(HandshakeFailure.TlsTimeout, address.AddressFamily, _checkTimeout);
            }
        }
        return last;
    }

    /// <summary>Bắt tay nguyên vẹn lỗi nhưng tổ hợp tìm được qua: đó là lọc SNI, không phải "không vào được".</summary>
    private static ProbeResult Helped(ProbeResult result) =>
        result.Verdict == ProbeVerdict.Unreachable && result.DohAddresses.Count > 0
            ? result with { Verdict = ProbeVerdict.SniFiltered }
            : result;

    [LoggerMessage(Level = LogLevel.Information, Message = "Dò cấu hình: không máy DoH nào trả lời")]
    private static partial void LogDohFailed(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Dò cấu hình: dùng DoH {Provider}")]
    private static partial void LogDohChosen(ILogger logger, DohProvider provider);

    [LoggerMessage(Level = LogLevel.Information, Message = "Dò cấu hình: {Candidate} còn {Failing} host lỗi")]
    private static partial void LogCandidate(ILogger logger, TuneCandidate candidate, int failing);
}
