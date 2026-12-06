using LunaDns.Core.Dns;
using LunaDns.Core.Probing;

namespace LunaDns.Core.Features;

/// <summary>
/// Khu vực trạng thái (spec 4.8): đang bật gì, cổng proxy, số kết nối. <paramref name="Doh"/>: máy DoH trả lời gần nhất của
/// stub DNS (F4), null khi DNS tắt hoặc chưa có câu trả lời. <paramref name="SkippedDnsNamespaces"/> (D3): tên miền Định tuyến DNS
/// bỏ qua vì đã có luật của phần mềm khác; null/rỗng khi không có. <paramref name="ProxyRejectionsLastMinute"/>/<paramref name="ProxyLastRejection"/> (L4):
/// kết nối bị proxy từ chối 503 vì hết slot trong 60 s gần nhất và mốc lần cuối; 0/null khi không có.
/// </summary>
public sealed record FeatureStatus(bool DnsRouting, bool SniProxy, bool PubgMode, int? ProxyPort, int ProxyConnections, DohActivity? Doh = null,
    IReadOnlyList<string>? SkippedDnsNamespaces = null, int ProxyRejectionsLastMinute = 0, DateTimeOffset? ProxyLastRejection = null)
{
    /// <summary>Biện pháp của bảng spec 4.1 đang bật. Chế độ PUBG không thuộc bảng này.</summary>
    public ProbeRemedies Remedies =>
        (DnsRouting ? ProbeRemedies.DnsRouting : ProbeRemedies.None) | (SniProxy ? ProbeRemedies.SniProxy : ProbeRemedies.None);
}
