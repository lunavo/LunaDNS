using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using LunaDns.Core.Diagnostics;
using LunaDns.Core.Domains;
using LunaDns.Core.Features;
using LunaDns.Core.Logging;
using LunaDns.Core.Probing;

namespace LunaDns.App;

/// <summary>
/// Ghi LunaDNS-report-&lt;ts&gt;.txt (spec 4.9) dạng UTF-8 có BOM để Notepad cũ đọc đúng tiếng Việt.
/// <paramref name="serviceLog"/>: đuôi log của dịch vụ nền macOS (F3); null trên Windows.
/// <paramref name="settings"/>: cấu hình đang dùng (D6), đã rút gọn, không có URL DoH tự nhập đầy đủ.
/// <paramref name="domains"/>: lựa chọn tên miền trong settings, để mục hosts lạ (K5) chỉ xét nhóm đang bật và tên miền tự thêm;
/// null thì dùng lựa chọn mặc định.
/// Bản Windows đọc journal bằng JsonFileJournalStore: file hỏng sẽ bị đổi tên .corrupt-&lt;ts&gt; (KH5 quyết định 15).
/// </summary>
internal static partial class ReportWriter
{
    public static string Write(AppPaths paths, IReadOnlyList<ProbeResult>? probe, IPlatformDiagnostics diagnostics, DateTimeOffset? time = null,
        DomainListState? domainList = null, IReadOnlyList<string>? serviceLog = null, DiagnosticSettings? settings = null,
        DomainSelection? domains = null, TuneResult? tune = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(diagnostics);
        var now = time ?? DateTimeOffset.Now;
        var input = new DiagnosticInput(
            typeof(ReportWriter).Assembly.GetName().Version?.ToString() ?? "?",
            diagnostics.OsVersion(),
            now,
            probe,
            diagnostics.Journal(),
            diagnostics.DnsRouteLines(),
            diagnostics.ProxyLine(),
            diagnostics.MarkedHostsLines(),
            RollingFileLoggerProvider.ReadTail(paths.LogDirectory, DiagnosticReport.LogLines),
            diagnostics.Labels,
            domainList,
            serviceLog,
            settings,
            diagnostics.HostsOverrides(RoutedDomains(domains, domainList)),
            tune);
        var text = DiagnosticReport.Build(input, new Redactor(Environment.UserName, Environment.MachineName));

        Directory.CreateDirectory(paths.ReportDirectory);
        var path = Path.Combine(paths.ReportDirectory, string.Create(CultureInfo.InvariantCulture, $"LunaDNS-report-{now:yyyyMMdd-HHmmss}.txt"));
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Prune(paths.ReportDirectory, logger);
        return path;
    }

    internal const int KeepReports = 10;

    /// <summary>Xoá báo cáo cũ, chỉ file LunaDNS-report-*.txt; tên file có ngày giờ nên xếp theo tên là xếp theo thời gian.</summary>
    private static void Prune(string directory, ILogger? logger)
    {
        try
        {
            var old = Directory.EnumerateFiles(directory, "LunaDNS-report-*.txt")
                .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
                .Skip(KeepReports)
                .ToList();
            foreach (var file in old) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (logger is not null) LogPruneFailed(logger, ex);
        }
    }

    /// <summary>Gỡ khỏi máy trên macOS: thư mục của user không thuộc lunadns uninstall. Lỗi thì bỏ qua.</summary>
    internal static void DeleteAll(AppPaths paths)
    {
        try
        {
            if (Directory.Exists(paths.ReportDirectory)) Directory.Delete(paths.ReportDirectory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // best effort: the app is quitting
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Không dọn được báo cáo cũ.")]
    private static partial void LogPruneFailed(ILogger logger, Exception ex);

    /// <summary>Tên miền đang định tuyến: nhóm đang bật (lớp 1 cộng lớp 2 đang có) và tên miền tự thêm đang bật.</summary>
    private static IReadOnlyList<string> RoutedDomains(DomainSelection? domains, DomainListState? domainList) =>
        FeatureDomains.Routed(domains ?? new DomainSelection(),
            domainList is null ? EffectiveCatalog.Builtin : EffectiveCatalog.From(domainList.Added, domainList.Issued));
}
