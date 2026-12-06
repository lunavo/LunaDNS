using LunaDns.App.ViewModels;
using LunaDns.Core.Dns;
using LunaDns.Core.Features;

namespace LunaDns.App.Tests.ViewModels;

/// <summary>F4: thẻ Định tuyến DNS hiện máy DoH đang trả lời.</summary>
public sealed class FeatureViewModelTests
{
    private static FeatureViewModel Card(Feature feature) => new(feature, _ => Task.CompletedTask, _ => { });

    private static FeatureStatus Dns(DohActivity? doh) => new(true, false, false, null, 0, doh);

    [Fact]
    public void Skipped_warning_lists_names_without_leading_dot()
    {
        Assert.Equal("Bỏ qua 2 tên miền vì đã có luật DNS của phần mềm khác: steampowered.com, steamcommunity.com",
            FeatureViewModel.SkippedWarning([".steampowered.com", ".steamcommunity.com"]));
        Assert.Equal(string.Empty, FeatureViewModel.SkippedWarning([]));
        Assert.Equal(string.Empty, FeatureViewModel.SkippedWarning(null));
    }

    [Fact]
    public void Skipped_warning_truncates_long_lists()
    {
        var text = FeatureViewModel.SkippedWarning([.. Enumerable.Range(1, 9).Select(i => $".d{i}.com")]);

        Assert.StartsWith("Bỏ qua 9 tên miền", text, StringComparison.Ordinal);
        Assert.EndsWith("d6.com…", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Dns_card_shows_warning_only_while_on_with_skipped_namespaces()
    {
        var card = Card(Feature.DnsRouting);

        card.Update(new FeatureStatus(true, false, false, null, 0, null, [".steampowered.com"]));
        Assert.True(card.HasWarning);
        Assert.Contains("steampowered.com", card.WarningText, StringComparison.Ordinal);

        card.Update(new FeatureStatus(false, false, false, null, 0, null, [".steampowered.com"]));
        Assert.False(card.HasWarning);
    }

    [Fact]
    public void Sni_card_never_shows_the_dns_warning()
    {
        var card = Card(Feature.SniProxy);

        card.Update(new FeatureStatus(true, true, false, 18080, 0, null, [".steampowered.com"]));

        Assert.False(card.HasWarning);
    }

    private static FeatureStatus Sni(int rejections, bool on = true) =>
        new(false, on, false, on ? 18080 : null, 0, ProxyRejectionsLastMinute: rejections);

    [Fact]
    public void Sni_card_warns_about_overload_only_while_on_and_rejecting()
    {
        var card = Card(Feature.SniProxy);

        card.Update(Sni(0));
        Assert.False(card.HasWarning);

        card.Update(Sni(3));
        Assert.True(card.HasWarning);
        Assert.Equal(Strings.ProxyOverloadWarning, card.WarningText);

        card.Update(Sni(3, on: false));
        Assert.False(card.HasWarning);
    }

    [Fact]
    public void Sni_overload_warning_follows_the_status_timer_and_hides_itself()
    {
        var card = Card(Feature.SniProxy);
        card.Update(Sni(0));

        card.UpdateStatusText(Sni(2));
        Assert.True(card.HasWarning);

        card.UpdateStatusText(Sni(0));
        Assert.False(card.HasWarning);
    }

    [Fact]
    public void Dns_card_ignores_proxy_rejections()
    {
        var card = Card(Feature.DnsRouting);

        card.Update(new FeatureStatus(true, true, false, 18080, 0, ProxyRejectionsLastMinute: 4));

        Assert.False(card.HasWarning);
    }

    [Fact]
    public void Dns_card_shows_primary_doh_server()
    {
        var card = Card(Feature.DnsRouting);

        card.Update(Dns(new DohActivity("Cloudflare", Fallback: false)));

        Assert.Equal("Đang bật · DoH: Cloudflare", card.StatusText);
    }

    [Fact]
    public void Dns_card_marks_fallback_server()
    {
        var card = Card(Feature.DnsRouting);

        card.Update(Dns(new DohActivity("Google", Fallback: true)));

        Assert.Equal("Đang bật · DoH: Google (dự phòng)", card.StatusText);
    }

    [Fact]
    public void Dns_card_without_answer_yet_says_on()
    {
        var card = Card(Feature.DnsRouting);

        card.Update(Dns(null));

        Assert.Equal(Strings.StatusOn, card.StatusText);
    }

    [Fact]
    public void Dns_card_off_ignores_doh()
    {
        var card = Card(Feature.DnsRouting);

        card.Update(new FeatureStatus(false, false, false, null, 0, new DohActivity("Google", Fallback: true)));

        Assert.Equal(Strings.StatusOff, card.StatusText);
    }

    [Fact]
    public void Timer_refresh_picks_up_server_change()
    {
        var card = Card(Feature.DnsRouting);
        card.Update(Dns(new DohActivity("Cloudflare", Fallback: false)));

        card.UpdateStatusText(Dns(new DohActivity("Google", Fallback: true)));

        Assert.Equal("Đang bật · DoH: Google (dự phòng)", card.StatusText);
    }
}
