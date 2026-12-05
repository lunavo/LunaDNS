using LunaDns.Core.Features;
using LunaDns.Core.Probing;

namespace LunaDns.App.ViewModels;

/// <summary>
/// Đường bật tính năng duy nhất của giao diện: công tắc, "Bật lại", "Áp dụng đề xuất", cấu hình dò được và "Bật cả hai" (K4).
/// NeedsProxyOverride: hỏi người dùng rồi bật lại với allowProxyOverride; bấm Huỷ thì coi như Unchanged.
/// </summary>
/// <param name="enable">Bật một tính năng (MainViewModel: qua Task.Run vì Configurator Windows chặn luồng).</param>
/// <param name="confirm">Hộp xác nhận (tiêu đề, nội dung).</param>
internal sealed class FeatureEnabler(Func<Feature, bool, Task<FeatureResult>> enable, Func<string, string, Task<bool>> confirm)
{
    public async Task<FeatureResult> EnableAsync(Feature feature)
    {
        var result = await enable(feature, false);
        if (result.Outcome != FeatureOutcome.NeedsProxyOverride) return result;
        if (!await confirm(Strings.ProxyOverrideTitle, Strings.ProxyOverrideText))
            return result with { Outcome = FeatureOutcome.Unchanged };
        return await enable(feature, true);
    }

    /// <summary>Bật các biện pháp trong <paramref name="wanted"/> còn tắt: Định tuyến DNS trước, Proxy SNI sau.</summary>
    public async Task<IReadOnlyList<FeatureResult>> EnableMissingAsync(ProbeRemedies wanted, FeatureStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        var pending = wanted & ~status.Remedies;
        var results = new List<FeatureResult>(2);
        if (pending.HasFlag(ProbeRemedies.DnsRouting)) results.Add(await EnableAsync(Feature.DnsRouting));
        if (pending.HasFlag(ProbeRemedies.SniProxy)) results.Add(await EnableAsync(Feature.SniProxy));
        return results;
    }
}
