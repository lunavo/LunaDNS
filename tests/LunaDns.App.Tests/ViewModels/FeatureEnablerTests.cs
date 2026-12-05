using LunaDns.App.ViewModels;
using LunaDns.Core.Features;
using LunaDns.Core.Probing;

namespace LunaDns.App.Tests.ViewModels;

/// <summary>
/// Một đường bật tính năng cho công tắc, "Áp dụng đề xuất", cấu hình dò được và "Bật cả hai" (K4): cùng hộp xác nhận
/// ghi đè proxy, cùng thứ tự DNS trước proxy sau.
/// </summary>
public sealed class FeatureEnablerTests
{
    private static readonly FeatureStatus Off = new(false, false, false, null, 0);
    private static readonly FeatureStatus DnsOnly = new(true, false, false, null, 0);

    private readonly List<(Feature Feature, bool Override)> _calls = [];
    private readonly List<string> _prompts = [];
    private bool _confirm = true;
    private FeatureOutcome _firstProxyOutcome = FeatureOutcome.Enabled;

    private FeatureEnabler Create() => new(
        (feature, allowOverride) =>
        {
            _calls.Add((feature, allowOverride));
            var outcome = feature == Feature.SniProxy && !allowOverride ? _firstProxyOutcome : FeatureOutcome.Enabled;
            return Task.FromResult(new FeatureResult(feature, outcome));
        },
        (title, _) =>
        {
            _prompts.Add(title);
            return Task.FromResult(_confirm);
        });

    [Fact]
    public async Task Both_turns_on_dns_first_then_proxy()
    {
        var results = await Create().EnableMissingAsync(ProbeRemedies.DnsRouting | ProbeRemedies.SniProxy, Off);

        Assert.Equal([(Feature.DnsRouting, false), (Feature.SniProxy, false)], _calls);
        Assert.Equal(2, results.Count);
    }

    [Fact]
    public async Task Already_on_is_skipped()
    {
        await Create().EnableMissingAsync(ProbeRemedies.DnsRouting | ProbeRemedies.SniProxy, DnsOnly);

        Assert.Equal([(Feature.SniProxy, false)], _calls);
    }

    [Fact]
    public async Task Nothing_missing_calls_nothing()
    {
        var results = await Create().EnableMissingAsync(ProbeRemedies.DnsRouting, DnsOnly);

        Assert.Empty(_calls);
        Assert.Empty(results);
    }

    [Fact]
    public async Task Proxy_override_asks_then_retries_with_override()
    {
        _firstProxyOutcome = FeatureOutcome.NeedsProxyOverride;

        var result = await Create().EnableAsync(Feature.SniProxy);

        Assert.Equal([Strings.ProxyOverrideTitle], _prompts);
        Assert.Equal([(Feature.SniProxy, false), (Feature.SniProxy, true)], _calls);
        Assert.Equal(FeatureOutcome.Enabled, result.Outcome);
    }

    [Fact]
    public async Task Proxy_override_cancelled_is_unchanged()
    {
        _firstProxyOutcome = FeatureOutcome.NeedsProxyOverride;
        _confirm = false;

        var results = await Create().EnableMissingAsync(ProbeRemedies.DnsRouting | ProbeRemedies.SniProxy, Off);

        Assert.Equal(FeatureOutcome.Unchanged, results[1].Outcome);
        Assert.Equal(2, _calls.Count);
    }
}
