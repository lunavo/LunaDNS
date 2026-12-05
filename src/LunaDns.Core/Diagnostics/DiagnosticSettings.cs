using System.Globalization;
using LunaDns.Core.Dns;
using LunaDns.Core.Domains;
using LunaDns.Core.Features;
using LunaDns.Core.Settings;

namespace LunaDns.Core.Diagnostics;

/// <summary>
/// D6: cấu hình đang dùng ghi vào báo cáo chẩn đoán. Chỉ giá trị đã rút gọn: DoH tự nhập chỉ có host (không đường dẫn, không query),
/// tên miền tuỳ chỉnh chỉ có số lượng, mạng chỉ có "có hồ sơ" và "id yếu/mạnh" (không MAC, không IP).
/// <paramref name="NetworkHasProfile"/>/<paramref name="NetworkIdWeak"/> null: chưa biết mạng hiện tại.
/// </summary>
public sealed record DiagnosticSettings(
    string Doh,
    string SplitMode,
    bool SplitRecords,
    int SplitDelayMs,
    IReadOnlyList<string> Groups,
    int CustomDomainCount,
    IReadOnlyList<string> Running,
    IReadOnlyList<string> Wanted,
    bool AutoResume,
    bool RememberPerNetwork,
    bool? NetworkHasProfile,
    bool? NetworkIdWeak)
{
    public static DiagnosticSettings From(AppSettings settings, FeatureStatus status, bool? networkHasProfile = null, bool? networkIdWeak = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(status);
        var running = new List<string>();
        if (status.DnsRouting) running.Add(nameof(Feature.DnsRouting));
        if (status.SniProxy) running.Add(nameof(Feature.SniProxy));
        if (status.PubgMode) running.Add(nameof(Feature.PubgMode));
        var domains = settings.Domains ?? new DomainSelection();
        return new DiagnosticSettings(
            DescribeDoh(settings),
            settings.SplitMode.ToString(),
            settings.SplitRecords,
            Math.Clamp(settings.SplitDelayMs, 0, AppSettings.MaxSplitDelayMs),
            [.. (domains.EnabledGroups ?? []).Select(g => g.ToString())],
            domains.Custom?.Count ?? 0,
            running,
            [.. (settings.Wanted ?? WantedFeatures.None).List().Select(f => f.ToString())],
            settings.AutoResume,
            settings.RememberPerNetwork,
            networkHasProfile,
            networkIdWeak);
    }

    /// <summary>Máy dựng sẵn thì tên; Tự nhập thì "Custom (host)" và không bao giờ ghi URL đầy đủ.</summary>
    public static string DescribeDoh(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var provider = settings.EffectiveDoh();
        if (provider != DohProvider.Custom) return provider.ToString();
        return CustomDohParser.TryParseEndpoint(settings.CustomDoh?.Endpoint, out var endpoint)
            ? string.Create(CultureInfo.InvariantCulture, $"Custom ({endpoint.Host})")
            : "Custom (URL chưa hợp lệ)";
    }
}
