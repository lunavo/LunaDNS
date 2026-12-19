using System.Net;
using LunaDns.Core.Dns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LunaDns.Core.Probing;

/// <summary>
/// K1: kiểm tra đường đi qua LunaDNS thật. Trước hết <see cref="IConnectivityCheck"/> (Portal/Offline ⇒ <see cref="RouteVerdict.NotOnline"/>,
/// không chạm DNS hay proxy). Rồi từng host, song song, và trong mỗi host bước DNS và bước proxy cũng song song:
/// <list type="bullet">
/// <item>Định tuyến DNS bật: DNS hệ thống phải không phải IP chặn. Lệch IP DoH (CDN xoay) chỉ là <see cref="RouteVerdict.DnsNotRouted"/>
/// khi bắt tay TLS có cắt gói tới IP DoH được mà tới IP hệ thống thì không; DoH lỗi thì không đối chiếu được nên không kết luận.</item>
/// <item>Proxy SNI tắt: thêm một bắt tay TLS thường tới IP hệ thống; hỏng ⇒ <see cref="RouteVerdict.NeedsSniProxy"/>.</item>
/// <item>Proxy SNI bật: CONNECT qua proxy cục bộ; không biết cổng ⇒ <see cref="RouteVerdict.ProxyUnverified"/>.</item>
/// </list>
/// Hết <see cref="DefaultBudget"/> thì bước đang dở coi như lỗi.
/// </summary>
public sealed partial class RouteCheck : IRouteCheck
{
    public static readonly TimeSpan DefaultBudget = TimeSpan.FromSeconds(8);

    /// <summary>Hạn cho một lần bắt tay TLS thử và cho phân giải DoH đối chiếu (mạng lọc SNI thường bỏ gói, không trả RST).</summary>
    public static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(3);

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
        if ((!features.DnsRouting && !features.SniProxy) || hosts.Count == 0) return Stamp(RouteVerdict.NotApplicable, []);

        using var budget = new CancellationTokenSource(_budget, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        try
        {
            var state = await _connectivity.CheckAsync(linked.Token).ConfigureAwait(false);
            if (state != ConnectivityState.Online)
            {
                LogNotOnline(_logger, state);
                return Stamp(RouteVerdict.NotOnline, [.. hosts.Select(h => new RouteHostResult(h, RouteVerdict.NotOnline, state.ToString()))]);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Hết ngân sách ngay ở bước đối chứng: mạng không trả lời kịp.
            LogNotOnline(_logger, ConnectivityState.Offline);
            return Stamp(RouteVerdict.NotOnline, [.. hosts.Select(h => new RouteHostResult(h, RouteVerdict.NotOnline, "Hết hạn"))]);
        }

        var results = await Task.WhenAll(hosts.Select(h => CheckHostAsync(h, features, linked.Token, cancellationToken))).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var overall = Aggregate(results);
        LogVerdict(_logger, overall, results.Length);
        return Stamp(overall, results);
    }

    private RouteReport Stamp(RouteVerdict verdict, IReadOnlyList<RouteHostResult> hosts) =>
        new(verdict, hosts) { CheckedAt = _time.GetUtcNow() };

    private static RouteVerdict Aggregate(IReadOnlyList<RouteHostResult> results)
    {
        foreach (var v in new[] { RouteVerdict.ProxyFailed, RouteVerdict.DnsNotRouted, RouteVerdict.NeedsSniProxy, RouteVerdict.ProxyBusy,
                     RouteVerdict.ProxyUnverified })
            if (results.Any(r => r.Verdict == v)) return v;
        return RouteVerdict.Through;
    }

    private async Task<RouteHostResult> CheckHostAsync(string host, RouteFeatures features, CancellationToken token, CancellationToken caller)
    {
        using var proxyCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        var proxy = features.SniProxy && features.ProxyPort is > 0 and <= 65535
            ? CheckProxyAsync(host, features.ProxyPort.Value, proxyCts.Token, caller)
            : null;
        RouteHostResult? dns;
        try
        {
            dns = features.DnsRouting ? await CheckDnsStepAsync(host, features.SniProxy, token, caller).ConfigureAwait(false) : null;
        }
        catch
        {
            await proxyCts.CancelAsync().ConfigureAwait(false);
            if (proxy is not null) await ((Task)proxy).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw;
        }
        if (dns is { Verdict: not RouteVerdict.Through })
        {
            // DNS đã hỏng thì kết luận theo DNS; không chờ proxy.
            await proxyCts.CancelAsync().ConfigureAwait(false);
            if (proxy is not null) await ((Task)proxy).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            return dns;
        }
        if (proxy is not null) return await proxy.ConfigureAwait(false);
        if (features.SniProxy)
        {
            const string detail = "Không biết cổng proxy: không xác minh được";
            LogHost(_logger, host, RouteVerdict.ProxyUnverified, detail);
            return new RouteHostResult(host, RouteVerdict.ProxyUnverified, detail);
        }
        return dns ?? new RouteHostResult(host, RouteVerdict.Through);
    }

    /// <summary>Bước DNS (Định tuyến DNS bật); khi Proxy SNI tắt thêm bắt tay TLS thường. Through khi qua.</summary>
    private async Task<RouteHostResult> CheckDnsStepAsync(string host, bool sniProxy, CancellationToken token, CancellationToken caller)
    {
        var step = RouteVerdict.DnsNotRouted;
        try
        {
            var (failure, system) = await CheckDnsAsync(host, token).ConfigureAwait(false);
            if (failure is not null)
            {
                LogHost(_logger, host, RouteVerdict.DnsNotRouted, failure);
                return new RouteHostResult(host, RouteVerdict.DnsNotRouted, failure);
            }
            if (sniProxy) return new RouteHostResult(host, RouteVerdict.Through);

            // Chỉ Định tuyến DNS: Steam đi thẳng tới IP này không cắt gói, nên mạng lọc SNI vẫn chặn.
            step = RouteVerdict.NeedsSniProxy;
            if (await AnyHandshakeAsync(system.Take(2), host, false, token).ConfigureAwait(false))
                return new RouteHostResult(host, RouteVerdict.Through);
            const string detail = "Bắt tay TLS thường tới IP hệ thống hỏng (lọc SNI)";
            LogHost(_logger, host, RouteVerdict.NeedsSniProxy, detail);
            return new RouteHostResult(host, RouteVerdict.NeedsSniProxy, detail);
        }
        catch (OperationCanceledException) when (!caller.IsCancellationRequested)
        {
            LogHost(_logger, host, step, "hết hạn");
            return new RouteHostResult(host, step, "Hết hạn");
        }
    }

    private async Task<RouteHostResult> CheckProxyAsync(string host, int port, CancellationToken token, CancellationToken caller)
    {
        try
        {
            var tunnel = await _tunnel.ProbeAsync(port, host, token).ConfigureAwait(false);
            var verdict = tunnel.Outcome switch
            {
                ProxyTunnelOutcome.Established => RouteVerdict.Through,
                ProxyTunnelOutcome.Busy => RouteVerdict.ProxyBusy,
                _ => RouteVerdict.ProxyFailed,
            };
            if (verdict != RouteVerdict.Through) LogHost(_logger, host, verdict, tunnel.Reason ?? "");
            return new RouteHostResult(host, verdict, tunnel.Reason);
        }
        catch (OperationCanceledException) when (!caller.IsCancellationRequested)
        {
            // Đã nhận CONNECT mà hết ngân sách giữa chừng: proxy không làm được việc, không phải "bận" (chỉ 503 là bận).
            LogHost(_logger, host, RouteVerdict.ProxyFailed, "hết hạn");
            return new RouteHostResult(host, RouteVerdict.ProxyFailed, "Hết hạn");
        }
    }

    /// <summary>
    /// Lỗi khi DNS hệ thống không đi qua LunaDNS (null khi qua) và các IP hệ thống trả. Lệch IP DoH thì so bắt tay TLS có cắt gói
    /// (không bị lọc SNI làm sai): chỉ kết luận khi IP DoH bắt tay được mà IP hệ thống thì không. DoH lỗi ⇒ không đối chiếu được.
    /// </summary>
    private async Task<(string? Failure, IReadOnlyList<IPAddress> System)> CheckDnsAsync(string host, CancellationToken token)
    {
        var systemTask = ResolveAsync(_system, host, token);
        var dohTask = ResolveDohAsync(host, token);
        var system = await systemTask.ConfigureAwait(false);
        var doh = await dohTask.ConfigureAwait(false);
        if (system.Count == 0) return ("DNS hệ thống không trả địa chỉ", system);
        if (system.Any(KnownBlockIps.IsBlockAddress)) return ("DNS hệ thống trả IP chặn", system);
        if (doh.Count == 0 || system.Intersect(doh).Any()) return (null, system);
        var systemOk = AnyHandshakeAsync(system.Take(2), host, true, token);
        var dohOk = AnyHandshakeAsync(doh.Take(1), host, true, token);
        await Task.WhenAll(systemOk, dohOk).ConfigureAwait(false);
        if (systemOk.Result || !dohOk.Result) return (null, system);
        return ("IP hệ thống không khớp DoH và không bắt tay TLS được, IP DoH thì được", system);
    }

    private async Task<IReadOnlyList<IPAddress>> ResolveDohAsync(string host, CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(StepTimeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        try
        {
            return await ResolveAsync(_doh, host, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return [];
        }
    }

    private async Task<bool> AnyHandshakeAsync(IEnumerable<IPAddress> addresses, string host, bool split, CancellationToken token)
    {
        var attempts = addresses.Select(a => HandshakeAsync(a, host, split, token)).ToList();
        if (attempts.Count == 0) return false;
        var results = await Task.WhenAll(attempts).ConfigureAwait(false);
        return results.Any(ok => ok);
    }

    private async Task<bool> HandshakeAsync(IPAddress address, string host, bool split, CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(StepTimeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        try
        {
            return (await _tls.HandshakeAsync(address, host, split, linked.Token).ConfigureAwait(false)).Success;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return false;
        }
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
