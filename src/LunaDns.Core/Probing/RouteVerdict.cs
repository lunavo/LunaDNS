namespace LunaDns.Core.Probing;

/// <summary>K1: kết luận "đã đi qua LunaDNS thật chưa" cho một nhóm host.</summary>
public enum RouteVerdict
{
    /// <summary>Đường qua stub DNS và/hoặc proxy đang bật hoạt động (chỉ chứng minh đường qua LunaDNS, không cam kết vào được Steam).</summary>
    Through,

    /// <summary>DNS hệ thống không đi qua LunaDNS (VPN/Tailscale đè luật, file hosts): IP trả về là IP chặn hoặc không khớp DoH.</summary>
    DnsNotRouted,

    /// <summary>Proxy đang chạy nhưng CONNECT/bắt tay TLS qua nó lỗi.</summary>
    ProxyFailed,

    /// <summary>Proxy báo bận (503).</summary>
    ProxyBusy,

    /// <summary>Chỉ Định tuyến DNS bật: DNS đi qua LunaDNS nhưng bắt tay TLS thường tới IP đó hỏng (mạng lọc SNI) ⇒ cần bật Proxy SNI.</summary>
    NeedsSniProxy,

    /// <summary>Proxy SNI bật nhưng không biết cổng (dịch vụ nền macOS cũ): phần DNS (nếu bật) đã qua, phần proxy không xác minh được.</summary>
    ProxyUnverified,

    /// <summary>Mạng chưa thông (captive portal hoặc offline): bỏ qua mọi bước còn lại.</summary>
    NotOnline,

    /// <summary>Không có tính năng nào (Định tuyến DNS, Proxy SNI) đang bật, hoặc không có host để thử (vd. nhóm Steam tắt trong danh sách định tuyến).</summary>
    NotApplicable,
}

/// <summary>Kết quả một host. <paramref name="Detail"/> là lý do kỹ thuật ngắn (chỉ cho log/chẩn đoán).</summary>
public sealed record RouteHostResult(string Host, RouteVerdict Verdict, string? Detail = null);

/// <summary>Kết quả cả nhóm: <paramref name="Verdict"/> là kết luận gộp, <paramref name="Hosts"/> là từng host.</summary>
public sealed record RouteReport(RouteVerdict Verdict, IReadOnlyList<RouteHostResult> Hosts)
{
    /// <summary>Lúc có kết quả (để so với lần Kiểm tra: kết quả mới hơn thắng). Mặc định MinValue: coi như cũ hơn mọi lần Kiểm tra.</summary>
    public DateTimeOffset CheckedAt { get; init; }
}

/// <summary>Tính năng đang bật: Định tuyến DNS, Proxy SNI và cổng proxy (<c>FeatureStatus.ProxyPort</c>).</summary>
public readonly record struct RouteFeatures(bool DnsRouting, bool SniProxy, int? ProxyPort);

public enum ProxyTunnelOutcome
{
    /// <summary>CONNECT được chấp nhận và bắt tay TLS với chứng chỉ đúng host thành công.</summary>
    Established,

    /// <summary>Proxy trả 503.</summary>
    Busy,

    /// <summary>Không nối được proxy, không trả lời kịp, mã khác 200/503, hoặc bắt tay TLS/chứng chỉ lỗi.</summary>
    Failed,
}

public sealed record ProxyTunnelResult(ProxyTunnelOutcome Outcome, string? Reason = null);

/// <summary>CONNECT <c>host:443</c> qua proxy cục bộ <c>127.0.0.1:port</c> rồi bắt tay TLS với SNI thật.</summary>
public interface IProxyTunnel
{
    Task<ProxyTunnelResult> ProbeAsync(int proxyPort, string host, CancellationToken cancellationToken);
}

public interface IRouteCheck
{
    /// <summary>Chạy trong hạn <see cref="RouteCheck.DefaultBudget"/>, các host song song. Ném OperationCanceledException khi <paramref name="cancellationToken"/> bị huỷ.</summary>
    Task<RouteReport> CheckAsync(RouteFeatures features, IReadOnlyList<string> hosts, CancellationToken cancellationToken);
}
