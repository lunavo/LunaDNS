using LunaDns.App.ViewModels;
using LunaDns.Core.Domains;
using LunaDns.Core.Features;
using LunaDns.Core.Probing;

namespace LunaDns.App.Tests.ViewModels;

/// <summary>K2 (spec 2026-12-05): bảng tám trạng thái của thẻ Kết luận. Tone/VerdictAction là kiểu internal nên so bằng tên.</summary>
public sealed class VerdictCardTests
{
    private static readonly FeatureStatus Off = new(false, false, false, null, 0);
    private static readonly FeatureStatus DnsOnly = new(true, false, false, null, 0);
    private static readonly FeatureStatus BothOn = new(true, true, false, 18080, 0);
    private static readonly FeatureStatus BothOnNoPort = new(true, true, false, null, 0);

    private static VerdictProbe Probe(ProbeVerdict verdict, bool networkDown = false) =>
        new(new ProbeSummary([new ProbeGroupSummary(DomainGroup.Steam, [new ProbeResult("store.steampowered.com", verdict, [], [], false)])],
            DateTimeOffset.UnixEpoch), networkDown);

    private static RouteReport Route(RouteVerdict verdict) =>
        new(verdict, [new RouteHostResult("store.steampowered.com", verdict)]);

    private static VerdictCard From(VerdictProbe? probe = null, RouteReport? route = null, FeatureStatus? status = null,
        IReadOnlyList<Feature>? failed = null, VerdictBusy? busy = null) =>
        VerdictCard.From(probe, route, new VerdictStatus(status ?? Off, failed ?? []), busy);

    [Fact]
    public void Not_checked_offers_check()
    {
        var card = From();

        Assert.Equal("NotChecked", card.Kind.ToString());
        Assert.Equal("Chưa kiểm tra mạng này", card.Text);
        Assert.Equal("Check", card.Action.ToString());
        Assert.Equal("Kiểm tra", card.ActionText);
    }

    [Fact]
    public void Checking_has_no_button()
    {
        var card = From(busy: new VerdictBusy("Đang kiểm tra…", CanStop: false));

        Assert.Equal("Busy", card.Kind.ToString());
        Assert.Equal("Đang kiểm tra…", card.Text);
        Assert.Equal("None", card.Action.ToString());
        Assert.False(card.HasAction);
        Assert.Equal("Busy", card.Tone.ToString());
    }

    [Fact]
    public void Tuning_offers_stop()
    {
        var card = From(Probe(ProbeVerdict.SniFiltered), busy: new VerdictBusy("Đang thử 3/12…", CanStop: true));

        Assert.Equal("Busy", card.Kind.ToString());
        Assert.Equal("Đang thử 3/12…", card.Text);
        Assert.Equal("Stop", card.Action.ToString());
        Assert.Equal("Dừng", card.ActionText);
    }

    [Fact]
    public void Network_down_from_probe_asks_to_log_in()
    {
        var card = From(Probe(ProbeVerdict.Unreachable, networkDown: true));

        Assert.Equal("NetworkDown", card.Kind.ToString());
        Assert.Equal("Mạng chưa thông. Đăng nhập Wi-Fi rồi kiểm lại", card.Text);
        Assert.Equal("Check", card.Action.ToString());
        Assert.Equal("Warning", card.Tone.ToString());
    }

    [Fact]
    public void Network_down_from_route_check_asks_to_log_in()
    {
        var card = From(Probe(ProbeVerdict.SniFiltered), Route(RouteVerdict.NotOnline), BothOn);

        Assert.Equal("NetworkDown", card.Kind.ToString());
    }

    [Fact]
    public void Not_blocked_and_nothing_on_offers_still_stuck()
    {
        var card = From(Probe(ProbeVerdict.Ok));

        Assert.Equal("NotBlocked", card.Kind.ToString());
        Assert.Equal("Steam không bị chặn trên mạng này", card.Text);
        Assert.Equal("StillStuck", card.Action.ToString());
        Assert.Equal("Vẫn không vào được?", card.ActionText);
        Assert.True(card.ActionIsPrimary);
        Assert.Equal("Good", card.Tone.ToString());
    }

    [Theory]
    [InlineData(ProbeVerdict.SniFiltered, "Steam bị chặn (lọc SNI)")]
    [InlineData(ProbeVerdict.DnsPoisoned, "Steam bị chặn (DNS)")]
    public void Blocked_and_not_enough_on_offers_apply_recommended(ProbeVerdict verdict, string text)
    {
        var card = From(Probe(verdict));

        Assert.Equal("Blocked", card.Kind.ToString());
        Assert.Equal(text, card.Text);
        Assert.Equal("ApplyRecommended", card.Action.ToString());
        Assert.Equal("Áp dụng đề xuất", card.ActionText);
    }

    [Fact]
    public void Blocked_wins_over_a_through_route_when_a_remedy_is_still_off()
    {
        var card = From(Probe(ProbeVerdict.SniFiltered), Route(RouteVerdict.Through), DnsOnly);

        Assert.Equal("Blocked", card.Kind.ToString());
    }

    [Fact]
    public void Through_says_steam_passes_via_lunadns_with_secondary_still_stuck()
    {
        var card = From(Probe(ProbeVerdict.SniFiltered), Route(RouteVerdict.Through), BothOn);

        Assert.Equal("Through", card.Kind.ToString());
        Assert.Equal("Đã thử qua LunaDNS: Steam thông", card.Text);
        Assert.Equal("StillStuck", card.Action.ToString());
        Assert.False(card.ActionIsPrimary);
        Assert.Equal("Good", card.Tone.ToString());
    }

    [Fact]
    public void Through_no_longer_mentions_sni_filtering()
    {
        var card = From(Probe(ProbeVerdict.SniFiltered), Route(RouteVerdict.Through), BothOn);

        Assert.DoesNotContain(Strings.Verdict(ProbeVerdict.SniFiltered), card.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("lọc SNI", card.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Through_without_a_probe_still_reports_the_route()
    {
        var card = From(route: Route(RouteVerdict.Through), status: BothOn);

        Assert.Equal("Through", card.Kind.ToString());
    }

    [Theory]
    [InlineData(RouteVerdict.DnsNotRouted, "Đã bật nhưng Steam còn kẹt: DNS chưa đi qua LunaDNS (VPN, Tailscale hoặc file hosts đang đè)")]
    [InlineData(RouteVerdict.ProxyFailed, "Đã bật nhưng Steam còn kẹt: không nối được Steam qua Proxy SNI")]
    [InlineData(RouteVerdict.ProxyBusy, "Đã bật nhưng Steam còn kẹt: Proxy SNI đang quá tải")]
    public void Stuck_route_gives_reason_and_offers_tune(RouteVerdict verdict, string text)
    {
        var card = From(Probe(ProbeVerdict.SniFiltered), Route(verdict), BothOn);

        Assert.Equal("Stuck", card.Kind.ToString());
        Assert.Equal(text, card.Text);
        Assert.Equal("Tune", card.Action.ToString());
        Assert.Equal("Tìm cấu hình hợp mạng", card.ActionText);
        Assert.Equal("Error", card.Tone.ToString());
    }

    [Fact]
    public void Feature_error_offers_turn_back_on()
    {
        var card = From(Probe(ProbeVerdict.SniFiltered), Route(RouteVerdict.Through), DnsOnly, failed: [Feature.SniProxy]);

        Assert.Equal("FeatureError", card.Kind.ToString());
        Assert.Equal("Cần xử lý: Proxy SNI lỗi", card.Text);
        Assert.Equal("Reenable", card.Action.ToString());
        Assert.Equal("Bật lại", card.ActionText);
        Assert.Equal("Error", card.Tone.ToString());
    }

    [Fact]
    public void Busy_wins_over_everything()
    {
        var card = From(Probe(ProbeVerdict.Ok, networkDown: true), failed: [Feature.DnsRouting], busy: new VerdictBusy("x", false));

        Assert.Equal("Busy", card.Kind.ToString());
    }

    [Fact]
    public void Features_on_without_route_result_is_not_checked_yet()
    {
        var card = From(Probe(ProbeVerdict.Ok), route: null, status: BothOn);

        Assert.Equal("NotChecked", card.Kind.ToString());
    }

    [Fact]
    public void Unreachable_with_nothing_to_apply_offers_still_stuck()
    {
        var card = From(Probe(ProbeVerdict.Unreachable));

        Assert.Equal("Unreachable", card.Kind.ToString());
        Assert.Equal("StillStuck", card.Action.ToString());
    }

    [Fact]
    public void Feature_that_failed_to_turn_off_offers_retry_not_turn_back_on()
    {
        // Tắt lỗi: tính năng vẫn bật. "Bật lại" sẽ không làm gì, nên nút là "Thử lại" (làm lại đúng thao tác).
        var card = From(route: Route(RouteVerdict.Through), status: BothOn, failed: [Feature.SniProxy]);

        Assert.Equal("FeatureError", card.Kind.ToString());
        Assert.Equal("Retry", card.Action.ToString());
        Assert.Equal("Thử lại", card.ActionText);
    }

    [Fact]
    public void Dns_only_on_sni_filtered_network_asks_to_turn_on_sni_proxy()
    {
        var card = From(route: Route(RouteVerdict.NeedsSniProxy), status: DnsOnly);

        Assert.Equal("Stuck", card.Kind.ToString());
        Assert.Equal("Đã bật nhưng Steam còn kẹt: mạng lọc SNI, cần bật thêm Proxy SNI", card.Text);
        Assert.Equal("EnableSniProxy", card.Action.ToString());
        Assert.Equal("Bật Proxy SNI", card.ActionText);
        Assert.True(card.ActionIsPrimary);
    }

    [Fact]
    public void Proxy_without_port_is_unverified_not_stuck_on_not_checked()
    {
        var card = From(route: Route(RouteVerdict.ProxyUnverified), status: BothOnNoPort);

        Assert.Equal("Unverified", card.Kind.ToString());
        Assert.Equal("Đã bật; chưa xác minh được đường qua Proxy SNI (dịch vụ nền không báo cổng proxy)", card.Text);
        Assert.Equal("StillStuck", card.Action.ToString());
        Assert.Equal("Neutral", card.Tone.ToString());
    }

    [Fact]
    public void Steam_group_off_says_so_instead_of_not_checked()
    {
        var card = From(route: new RouteReport(RouteVerdict.NotApplicable, []), status: DnsOnly);

        Assert.Equal("SteamGroupOff", card.Kind.ToString());
        Assert.Equal("Nhóm Steam đang tắt trong Tên miền: LunaDNS không định tuyến Steam", card.Text);
        Assert.Equal("Warning", card.Tone.ToString());
    }

    [Fact]
    public void Newer_route_result_beats_an_older_network_down_probe()
    {
        var route = Route(RouteVerdict.Through) with { CheckedAt = DateTimeOffset.UnixEpoch.AddMinutes(1) };

        var card = From(Probe(ProbeVerdict.Unreachable, networkDown: true), route, BothOn);

        Assert.Equal("Through", card.Kind.ToString());
    }

    [Fact]
    public void Network_down_probe_newer_than_the_route_result_still_wins()
    {
        var route = Route(RouteVerdict.Through) with { CheckedAt = DateTimeOffset.UnixEpoch.AddMinutes(-1) };

        var card = From(Probe(ProbeVerdict.Unreachable, networkDown: true), route, BothOn);

        Assert.Equal("NetworkDown", card.Kind.ToString());
    }
}
