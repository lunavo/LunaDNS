using System.Globalization;
using System.Net;
using System.Text;
using LunaDns.Core.Domains;

namespace LunaDns.Core.Diagnostics;

/// <summary>Nội dung LunaDNS-report-&lt;ts&gt;.txt (spec 4.9). Toàn bộ văn bản đi qua <see cref="Redactor"/> trước khi trả.</summary>
public static class DiagnosticReport
{
    public const int LogLines = 200;

    public static string Build(DiagnosticInput input, Redactor redactor)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(redactor);
        var labels = input.Labels ?? new DiagnosticLabels();
        var sb = new StringBuilder();
        sb.AppendLine("LunaDNS — báo cáo chẩn đoán");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Thời điểm: {input.GeneratedAt:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Phiên bản LunaDNS: {input.AppVersion}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"{labels.Os}: {input.OsVersion}");

        if (input.Settings is { } settings) AppendSettings(sb, settings);

        Section(sb, "Kết quả kiểm tra");
        if (input.Probe is null)
        {
            sb.AppendLine("(chưa chạy)");
        }
        else
        {
            foreach (var r in input.Probe)
            {
                var blocked = r.SystemAddressBlocked ? " (IP chặn)" : string.Empty;
                sb.AppendLine(CultureInfo.InvariantCulture,
                    $"{r.Host}: {r.Verdict} | DNS hệ thống: {Addresses(r.SystemAddresses)}{blocked} | DoH: {Addresses(r.DohAddresses)}");
            }
        }

        Section(sb, "Danh sách tên miền cập nhật");
        if (input.DomainList is not { } list)
        {
            sb.AppendLine("(không có)");
        }
        else
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"Công tắc: {(list.Enabled ? "bật" : "tắt")} | serial: {list.Serial} | bản: {list.Issued:O} | kiểm: {list.CheckedAt:O}");
            foreach (var (group, domains) in list.Added) sb.AppendLine(CultureInfo.InvariantCulture, $"{group}: {domains.Count} tên miền lớp 2");
        }

        Section(sb, string.Create(CultureInfo.InvariantCulture, $"Journal ({input.Journal.Count} mục)"));
        if (input.Journal.Count == 0) sb.AppendLine("(trống)");
        foreach (var e in input.Journal)
            sb.AppendLine(CultureInfo.InvariantCulture, $"{e.AppliedAt:O} {e.Feature} {e.Op} {e.Id} {e.Snapshot.GetRawText()}");

        Section(sb, labels.DnsRoutes);
        Lines(sb, input.NrptRules);
        Section(sb, labels.Proxy);
        sb.AppendLine(input.AutoConfig);
        Section(sb, "Dòng hosts có # LunaDNS");
        Lines(sb, input.HostsLines);
        if (input.HostsOverrides is { } overrides)
        {
            Section(sb, "Dòng hosts lạ cho tên miền đang định tuyến");
            if (!overrides.Readable) sb.AppendLine("(không đọc được file hosts)");
            else if (overrides.Entries.Count == 0) sb.AppendLine("(không có)");
            else
            {
                sb.AppendLine(CultureInfo.InvariantCulture,
                    $"File hosts có {overrides.Entries.Count} dòng do phần mềm khác thêm; LunaDNS không vượt được chúng:");
                foreach (var e in overrides.Entries) sb.AppendLine(CultureInfo.InvariantCulture, $"{e.Address} {e.Host}");
            }
        }
        Section(sb, string.Create(CultureInfo.InvariantCulture, $"{LogLines} dòng log cuối"));
        Lines(sb, [.. input.LogTail.TakeLast(LogLines)]);
        if (input.ServiceLog is { } serviceLog)
        {
            Section(sb, string.Create(CultureInfo.InvariantCulture, $"{LogLines} dòng log cuối của dịch vụ nền"));
            Lines(sb, [.. serviceLog.TakeLast(LogLines)]);
        }

        return redactor.Redact(sb.ToString());
    }

    private static void AppendSettings(StringBuilder sb, DiagnosticSettings s)
    {
        Section(sb, "Cấu hình");
        sb.AppendLine(CultureInfo.InvariantCulture, $"DoH: {s.Doh}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Điểm cắt: {s.SplitMode} | cắt record: {OnOff(s.SplitRecords)} | độ trễ: {s.SplitDelayMs} ms");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Nhóm tên miền bật: {List(s.Groups)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Tên miền tuỳ chỉnh: {s.CustomDomainCount}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Tính năng đang chạy: {List(s.Running)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Muốn bật (Wanted): {List(s.Wanted)} | Tự bật lại: {OnOff(s.AutoResume)}");
        var profile = s.NetworkHasProfile is { } has ? (has ? "có hồ sơ" : "chưa có hồ sơ") : "chưa biết mạng";
        var id = s.NetworkIdWeak is { } weak ? (weak ? "id yếu" : "id mạnh") : "-";
        sb.AppendLine(CultureInfo.InvariantCulture, $"Nhớ cấu hình theo mạng: {OnOff(s.RememberPerNetwork)} | mạng hiện tại: {profile} | {id}");
    }

    private static string OnOff(bool value) => value ? "bật" : "tắt";

    private static string List(IReadOnlyList<string> items) => items.Count == 0 ? "(không)" : string.Join(", ", items);

    /// <summary>Chỉ ghi URL PAC loopback (của LunaDNS); PAC công ty hay giá trị lạ không ra khỏi máy (KH5 quyết định 9).</summary>
    public static string DescribeAutoConfig(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "(trống)";
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.IsLoopback
            ? value
            : "(có giá trị khác của người dùng, không ghi vào báo cáo)";
    }

    private static void Section(StringBuilder sb, string title) =>
        sb.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"== {title} ==");

    private static void Lines(StringBuilder sb, IReadOnlyList<string> lines)
    {
        if (lines.Count == 0) sb.AppendLine("(không có)");
        foreach (var line in lines) sb.AppendLine(line);
    }

    private static string Addresses(IReadOnlyList<IPAddress> addresses) =>
        addresses.Count == 0 ? "(không có)" : string.Join(", ", addresses);
}
