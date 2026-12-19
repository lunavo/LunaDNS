using System.Globalization;
using System.Text;
using LunaDns.Core.Probing;

namespace LunaDns.Core.Diagnostics;

/// <param name="Tuning">Cấu hình đang dùng đã mô tả (<see cref="TuningText.Summary"/>); null nếu chưa biết.</param>
public sealed record DiagnosticSummaryInput(string AppVersion, string OsVersion, string? Tuning, bool DnsRouting, bool SniProxy,
    IReadOnlyList<ProbeResult>? Probe, TuneResult? Tune);

/// <summary>Bản tóm tắt ngắn (≤ 15 dòng) để dán vào tin nhắn hỗ trợ. Không chứa địa chỉ IP, đường dẫn hay tên người dùng.</summary>
public static class DiagnosticSummary
{
    public const int MaxLines = 15;

    private const int FixedLines = 5;

    public static string Build(DiagnosticSummaryInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"LunaDNS {input.AppVersion} · {input.OsVersion}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Cấu hình: {input.Tuning ?? "(chưa biết)"}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Định tuyến DNS: {OnOff(input.DnsRouting)} · Proxy SNI: {OnOff(input.SniProxy)}");
        if (input.Probe is null)
        {
            sb.AppendLine("Kiểm tra: chưa chạy");
        }
        else
        {
            sb.AppendLine("Kiểm tra:");
            foreach (var r in input.Probe.Take(MaxLines - FixedLines)) sb.AppendLine(HostLine(r));
        }
        sb.AppendLine(TuneLine(input.Tune));
        return sb.ToString().TrimEnd();
    }

    private static string HostLine(ProbeResult r)
    {
        var detail = new List<string>(2);
        if (r.Plain is { } plain) detail.Add($"thường: {TuningText.Describe(plain)}");
        if (r.Split is { } split) detail.Add($"cắt gói: {TuningText.Describe(split)}");
        return string.Create(CultureInfo.InvariantCulture,
            $"- {r.Host}: {r.Verdict}{(detail.Count == 0 ? string.Empty : $" ({string.Join(", ", detail)})")}");
    }

    private static string TuneLine(TuneResult? tune)
    {
        if (tune is null) return "Tìm cấu hình: chưa chạy";
        var found = tune.Doh is { } doh && tune.Candidate is { } candidate ? $" · {TuningText.Summary(doh, candidate)}" : string.Empty;
        return string.Create(CultureInfo.InvariantCulture, $"Tìm cấu hình: {tune.Outcome}{found} · đã thử {tune.Attempts?.Count ?? 0} tổ hợp");
    }

    private static string OnOff(bool value) => value ? "bật" : "tắt";
}
