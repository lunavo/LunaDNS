using System.Net;
using LunaDns.Core.Dns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LunaDns.Core.Probing;

/// <summary>
/// K1: kiểm tra đường đi qua LunaDNS thật. Trước hết <see cref="IConnectivityCheck"/> (Portal/Offline ⇒ <see cref="RouteVerdict.NotOnline"/>,
/// không chạm DNS hay proxy). Rồi từng host, song song: DNS hệ thống (khi Định tuyến DNS bật) phải không phải IP chặn và giao với DoH
/// hoặc bắt tay TLS được; CONNECT qua proxy cục bộ (khi Proxy SNI bật). Hết <see cref="DefaultBudget"/> thì bước đang dở coi như lỗi.
/// </summary>
public sealed partial class RouteCheck : IRouteCheck
{
    public static readonly TimeSpan DefaultBudget = TimeSpan.FromSeconds(8);

    private readonly IConnectivityCheck _connectivity;
    private readonly IHostResolver _system;
    private readonly IHostResolver _doh;
    private readonly ITlsProbe _tls;
    private readonly IProxyTunnel _tunnel;
    private readonly TimeProvider _time;
    private readonly TimeSpan _budget;
    private readonly ILogger _logger;

    public RouteCheck(IConnectivityCheck connectivity, IHostResolver systemResolver, IHostResolver dohResolver, ITlsProbe tls,
        IProxyTunnel tunnel, TimeProvider? time = null, TimeSpan? budget = null, ILogger<RouteCheck>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(connectivity);
        ArgumentNullException.ThrowIfNull(systemResolver);
        ArgumentNullException.ThrowIfNull(dohResolver);
        ArgumentNullException.ThrowIfNull(tls);
        ArgumentNullException.ThrowIfNull(tunnel);
        _connectivity = connectivity;
        _system = systemResolver;
        _doh = dohResolver;
        _tls = tls;
        _tunnel = tunnel;
        _time = time ?? TimeProvider.System;
        _budget = budget ?? DefaultBudget;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public async Task<RouteReport> CheckAsync(RouteFeatures features, IReadOnlyList<string> hosts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        cancellationToken.ThrowIfCancellationRequested();
        var proxyOn = features.SniProxy && features.ProxyPort is > 0 and <= 65535;
        if ((!features.DnsRouting && !proxyOn) || hosts.Count == 0) return new RouteReport(RouteVerdict.NotApplicable, []);

        using var budget = new CancellationTokenSource(_budget, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        try
        {
            var state = await _connectivity.CheckAsync(linked.Token).ConfigureAwait(false);
            if (state != ConnectivityState.Online)
            {
                LogNotOnline(_logger, state);
                return new RouteReport(RouteVerdict.NotOnline, [.. hosts.Select(h => new RouteHostResult(h, RouteVerdict.NotOnline, state.ToString()))]);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Hết ngân sách ngay ở bước đối chứng: mạng không trả lời kịp.
            LogNotOnline(_logger, ConnectivityState.Offline);
            return new RouteReport(RouteVerdict.NotOnline, [.. hosts.Select(h => new RouteHostResult(h, RouteVerdict.NotOnline, "Hết hạn"))]);
        }

        var results = await Task.WhenAll(hosts.Select(h => CheckHostAsync(h, features, proxyOn, linked.Token, cancellationToken))).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var overall = Aggregate(results);
        LogVerdict(_logger, overall, results.Length);
        return new RouteReport(overall, results);
    }

    private static RouteVerdict Aggregate(IReadOnlyList<RouteHostResult> results)
    {
        foreach (var v in new[] { RouteVerdict.ProxyFailed, RouteVerdict.DnsNotRouted, RouteVerdict.ProxyBusy })
            if (results.Any(r => r.Verdict == v)) return v;
        return RouteVerdict.Through;
    }

    private async Task<RouteHostResult> CheckHostAsync(string host, RouteFeatures features, bool proxyOn, CancellationToken token,
        CancellationToken caller)
    {
        var step = RouteVerdict.DnsNotRouted;
        try
        {
            if (features.DnsRouting)
            {
                var detail = await CheckDnsAsync(host, token).ConfigureAwait(false);
                if (detail is not null)
                {
                    LogHost(_logger, host, RouteVerdict.DnsNotRouted, detail);
                    return new RouteHostResult(host, RouteVerdict.DnsNotRouted, detail);
                }
            }
            if (proxyOn)
            {
                step = RouteVerdict.ProxyBusy;
                var tunnel = await _tunnel.ProbeAsync(features.ProxyPort!.Value, host, token).ConfigureAwait(false);
                var verdict = tunnel.Outcome switch
                {
                    ProxyTunnelOutcome.Established => RouteVerdict.Through,
                    ProxyTunnelOutcome.Busy => RouteVerdict.ProxyBusy,
                    _ => RouteVerdict.ProxyFailed,
                };
                if (verdict != RouteVerdict.Through) LogHost(_logger, host, verdict, tunnel.Reason ?? "");
                return new RouteHostResult(host, verdict, tunnel.Reason);
            }
            return new RouteHostResult(host, RouteVerdict.Through);
        }
        catch (OperationCanceledException) when (!caller.IsCancellationRequested)
        {
            LogHost(_logger, host, step, "hết hạn");
            return new RouteHostResult(host, step, "Hết hạn");
        }
    }

    /// <summary>Null khi DNS hệ thống đi qua LunaDNS; ngược lại là lý do.</summary>
    private async Task<string?> CheckDnsAsync(string host, CancellationToken token)
    {
        var systemTask = ResolveAsync(_system, host, token);
        var dohTask = ResolveAsync(_doh, host, token);
        var system = await systemTask.ConfigureAwait(false);
        var doh = await dohTask.ConfigureAwait(false);
        if (system.Count == 0) return "DNS hệ thống không trả địa chỉ";
        if (system.Any(KnownBlockIps.IsBlockAddress)) return "DNS hệ thống trả IP chặn";
        if (system.Intersect(doh).Any()) return null;
        // Lệch CDN cho phép: IP khác DoH nhưng bắt tay TLS được thì vẫn là máy chủ thật.
        foreach (var address in system.Take(2))
            if (await _tls.HandshakeAsync(address, host, false, token).ConfigureAwait(false)) return null;
        return "IP hệ thống không khớp DoH và không bắt tay TLS được";
    }

    private static async Task<IReadOnlyList<IPAddress>> ResolveAsync(IHostResolver resolver, string host, CancellationToken token)
    {
        try
        {
            return await resolver.ResolveAsync(host, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and (DnsStubException or DohException or HttpRequestException
            or System.Net.Sockets.SocketException or IOException))
        {
            return [];
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Kiểm tra đường đi: mạng chưa thông ({State}), bỏ qua DNS và proxy")]
    private static partial void LogNotOnline(ILogger logger, ConnectivityState state);

    [LoggerMessage(Level = LogLevel.Information, Message = "Kiểm tra đường đi {Host}: {Verdict} ({Detail})")]
    private static partial void LogHost(ILogger logger, string host, RouteVerdict verdict, string detail);

    [LoggerMessage(Level = LogLevel.Information, Message = "Kiểm tra đường đi: {Verdict} ({Count} host)")]
    private static partial void LogVerdict(ILogger logger, RouteVerdict verdict, int count);
}
