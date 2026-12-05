using LunaDns.Core.Domains;
using LunaDns.Core.Features;
using LunaDns.Core.Probing;

namespace LunaDns.App.ViewModels;

/// <summary>Tám dòng của bảng K2 (spec 2026-12-05), thêm Unreachable cho Steam không vào được mà không có gì để bật.</summary>
internal enum VerdictKind
{
    NotChecked,
    Busy,
    NetworkDown,
    NotBlocked,
    Blocked,
    Through,
    Stuck,
    FeatureError,
    Unreachable,
    /// <summary>Proxy SNI bật nhưng không biết cổng (dịch vụ nền macOS cũ): không xác minh được đường qua proxy.</summary>
    Unverified,
    /// <summary>Tính năng bật nhưng nhóm Steam không nằm trong danh sách định tuyến: K1 không có gì để thử.</summary>
    SteamGroupOff,
}

/// <summary>Nút chính của thẻ Kết luận; giao diện chuyển nó sang lệnh tương ứng của MainViewModel.</summary>
internal enum VerdictAction
{
    None,
    Check,
    Stop,
    StillStuck,
    ApplyRecommended,
    Tune,
    Reenable,
    /// <summary>Làm lại thao tác vừa lỗi của các thẻ báo lỗi (vd. tắt lỗi thì tắt lại).</summary>
    Retry,
    /// <summary>K1 thấy mạng lọc SNI khi chỉ bật Định tuyến DNS: bật Proxy SNI.</summary>
    EnableSniProxy,
}

/// <summary>Lần Kiểm tra gần nhất và kết quả đối chứng mạng D7 của nó (true: mạng chưa thông).</summary>
internal sealed record VerdictProbe(ProbeSummary Summary, bool NetworkDown);

/// <summary>
/// Trạng thái tính năng và các thẻ đang báo lỗi (dòng lỗi riêng của thẻ, U6). Thẻ lỗi mà tính năng vẫn bật là tắt bị lỗi:
/// nút làm lại thao tác đó ("Thử lại") thay vì "Bật lại".
/// </summary>
internal sealed record VerdictStatus(FeatureStatus Features, IReadOnlyList<Feature> Failed);

/// <summary>Việc đang chạy: chữ hiện trên thẻ (vd. tiến độ dò) và có dừng được không (chỉ lượt dò).</summary>
internal sealed record VerdictBusy(string Text, bool CanStop);

/// <summary>
/// Thẻ Kết luận (K2): một câu về Steam và một nút chính, tính thuần từ kết quả Kiểm tra (đường gốc), kiểm tra đường đi qua
/// LunaDNS (K1), trạng thái tính năng và việc đang chạy. Không viết "vào được Steam" tuyệt đối: K1 chỉ chứng minh đường qua
/// stub/proxy. Nhóm ngoài Steam có trạng thái riêng ở khu Tên miền, không gộp vào đây.
/// </summary>
internal sealed record VerdictCard(VerdictKind Kind, string Text, Tone Tone, VerdictAction Action, string ActionText, bool ActionIsPrimary)
{
    public bool HasAction => Action != VerdictAction.None;

    /// <summary>Ưu tiên: đang chạy &gt; tính năng lỗi &gt; mạng chưa thông &gt; còn biện pháp chưa bật &gt; kết quả K1 &gt; kết quả đường gốc.</summary>
    public static VerdictCard From(VerdictProbe? probe, RouteReport? route, VerdictStatus status, VerdictBusy? busy)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (busy is not null)
            return busy.CanStop
                ? new(VerdictKind.Busy, busy.Text, Tone.Busy, VerdictAction.Stop, Strings.TuneStop, true)
                : new(VerdictKind.Busy, busy.Text, Tone.Busy, VerdictAction.None, string.Empty, false);
        if (status.Failed.Count > 0)
        {
            var stillOn = status.Failed.Any(f => IsOn(status.Features, f));
            return new(VerdictKind.FeatureError,
                Strings.Format(nameof(Strings.VerdictFeatureErrorFormat), string.Join(", ", status.Failed.Select(Strings.FeatureTitle))),
                Tone.Error, stillOn ? VerdictAction.Retry : VerdictAction.Reenable, stillOn ? Strings.RetryButton : Strings.ResumeButton, true);
        }
        // Mạng chưa thông theo lần Kiểm tra chỉ thắng khi lần Kiểm tra đó mới hơn kết quả K1 (K1 tự đối chứng mạng).
        var probeDown = probe?.NetworkDown == true && !(route is not null && route.CheckedAt > probe.Summary.CheckedAt);
        if (probeDown || route?.Verdict == RouteVerdict.NotOnline)
            return new(VerdictKind.NetworkDown, Strings.VerdictNetworkDown, Tone.Warning, VerdictAction.Check, Strings.CheckButton, true);

        var steam = probe?.Summary.Groups.FirstOrDefault(g => g.Group == DomainGroup.Steam);
        var features = status.Features;
        if (probe is not null && probe.Summary.PendingSteamRemedies(features) != ProbeRemedies.None && steam is not null)
            return new(VerdictKind.Blocked,
                Strings.Format(nameof(Strings.VerdictBlockedFormat),
                    steam.Worst == ProbeVerdict.DnsPoisoned ? Strings.VerdictBlockDns : Strings.VerdictBlockSni),
                Tone.Warning, VerdictAction.ApplyRecommended, Strings.ApplyRecommendedButton, true);

        if (features.DnsRouting || features.SniProxy)
        {
            return route?.Verdict switch
            {
                RouteVerdict.Through => new(VerdictKind.Through, Strings.VerdictThrough, Tone.Good, VerdictAction.StillStuck,
                    Strings.StillStuckButton, false),
                RouteVerdict.DnsNotRouted or RouteVerdict.ProxyFailed or RouteVerdict.ProxyBusy => new(VerdictKind.Stuck,
                    Strings.Format(nameof(Strings.VerdictStuckFormat), Strings.RouteReason(route.Verdict)), Tone.Error,
                    VerdictAction.Tune, Strings.TuneButton, true),
                RouteVerdict.NeedsSniProxy => new(VerdictKind.Stuck,
                    Strings.Format(nameof(Strings.VerdictStuckFormat), Strings.RouteReason(route.Verdict)), Tone.Error,
                    VerdictAction.EnableSniProxy, Strings.EnableSniProxyButton, true),
                RouteVerdict.ProxyUnverified => new(VerdictKind.Unverified, Strings.VerdictProxyUnverified, Tone.Neutral,
                    VerdictAction.StillStuck, Strings.StillStuckButton, false),
                RouteVerdict.NotApplicable => new(VerdictKind.SteamGroupOff, Strings.VerdictSteamGroupOff, Tone.Warning,
                    VerdictAction.None, string.Empty, false),
                _ => NotChecked(),
            };
        }

        if (steam is null) return NotChecked();
        if (steam.Worst == ProbeVerdict.Unreachable)
            return new(VerdictKind.Unreachable, Strings.VerdictUnreachable, Tone.Error, VerdictAction.StillStuck, Strings.StillStuckButton, true);
        return new(VerdictKind.NotBlocked, Strings.VerdictNotBlocked, Tone.Good, VerdictAction.StillStuck, Strings.StillStuckButton, true);
    }

    private static bool IsOn(FeatureStatus status, Feature feature) => feature switch
    {
        Feature.DnsRouting => status.DnsRouting,
        Feature.SniProxy => status.SniProxy,
        _ => status.PubgMode,
    };

    private static VerdictCard NotChecked() =>
        new(VerdictKind.NotChecked, Strings.VerdictNotChecked, Tone.Neutral, VerdictAction.Check, Strings.CheckButton, true);
}
