using LunaDns.Core.Logging;
using LunaDns.Platform.Windows.Diagnostics;
using LunaDns.Platform.Windows.Hosts;
using LunaDns.Platform.Windows.Proxy;

namespace LunaDns.App.Tests;

public sealed class ReportWriterTests : IDisposable
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];
    private static readonly DateTimeOffset Time = new(2026, 11, 13, 8, 9, 10, TimeSpan.FromHours(7));
    private readonly TestApp _app = new();
    private readonly WindowsDiagnostics _diagnostics;

    public ReportWriterTests()
    {
        var hosts = Path.Combine(_app.Paths.DataDirectory, "hosts");
        File.WriteAllText(hosts, "127.0.0.1 localhost\r\n");
        // Khoá test không tồn tại: ReadCurrent trả null, báo cáo ghi "(trống)". Không đụng Internet Settings thật.
        _diagnostics = new WindowsDiagnostics(new EmptyNrptStore(),
            new AutoProxyRegistry($@"Software\LunaDNS.Tests\{Guid.NewGuid():N}"), new HostsFileStore(hosts));
    }

    public void Dispose() => _app.Dispose();

    [Fact]
    public void Keeps_only_the_ten_newest_reports()
    {
        for (var i = 0; i < 12; i++) ReportWriter.Write(_app.Paths, probe: null, _diagnostics, Time.AddSeconds(i));

        var names = Directory.GetFiles(_app.Paths.ReportDirectory).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(ReportWriter.KeepReports, names.Length);
        Assert.Equal("LunaDNS-report-20261113-080912.txt", names[0]);   // 080910 and 080911 were pruned
        Assert.Equal("LunaDNS-report-20261113-080921.txt", names[^1]);
    }

    [Fact]
    public void Prune_leaves_files_it_did_not_create()
    {
        Directory.CreateDirectory(_app.Paths.ReportDirectory);
        var foreign = Path.Combine(_app.Paths.ReportDirectory, "notes.txt");
        var lookalike = Path.Combine(_app.Paths.ReportDirectory, "LunaDNS-report-old.log");
        File.WriteAllText(foreign, "mine");
        File.WriteAllText(lookalike, "mine");

        for (var i = 0; i < 12; i++) ReportWriter.Write(_app.Paths, probe: null, _diagnostics, Time.AddSeconds(i));

        Assert.True(File.Exists(foreign));
        Assert.True(File.Exists(lookalike));
    }

    [Fact]
    public void A_report_that_cannot_be_pruned_does_not_fail_the_write()
    {
        for (var i = 0; i < 10; i++) ReportWriter.Write(_app.Paths, probe: null, _diagnostics, Time.AddSeconds(i));
        var oldest = Path.Combine(_app.Paths.ReportDirectory, "LunaDNS-report-20261113-080910.txt");
        using (new FileStream(oldest, FileMode.Open, FileAccess.Read, FileShare.None)) // Windows: delete throws IOException
        {
            var path = ReportWriter.Write(_app.Paths, probe: null, _diagnostics, Time.AddSeconds(10));
            Assert.True(File.Exists(path));
        }
        Assert.True(File.Exists(oldest));
    }

    [Fact]
    public void DeleteAll_removes_the_reports_folder()
    {
        ReportWriter.Write(_app.Paths, probe: null, _diagnostics, Time);
        ReportWriter.DeleteAll(_app.Paths);
        Assert.False(Directory.Exists(_app.Paths.ReportDirectory));
    }

    [Fact]
    public void Writes_named_utf8_bom_file_to_report_directory()
    {
        var path = ReportWriter.Write(_app.Paths, probe: null, _diagnostics, Time);

        Assert.Equal(Path.Combine(_app.Paths.ReportDirectory, "LunaDNS-report-20261113-080910.txt"), path);
        Assert.Equal(Bom, File.ReadAllBytes(path)[..3]);
        var text = File.ReadAllText(path);
        Assert.Contains("== Journal (0 mục) ==", text, StringComparison.Ordinal);
        Assert.Contains("(chưa chạy)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Report_lists_foreign_hosts_lines_for_routed_domains()
    {
        File.WriteAllText(Path.Combine(_app.Paths.DataDirectory, "hosts"), "127.0.0.1 localhost\r\n23.1.2.3 steamcommunity.com\r\n");

        var text = File.ReadAllText(ReportWriter.Write(_app.Paths, probe: null, _diagnostics, Time));

        Assert.Contains("== Dòng hosts lạ cho tên miền đang định tuyến ==", text, StringComparison.Ordinal);
        Assert.Contains("23.1.2.3 steamcommunity.com", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Report_checks_hosts_only_for_enabled_groups_and_custom_domains()
    {
        File.WriteAllText(Path.Combine(_app.Paths.DataDirectory, "hosts"),
            "127.0.0.1 localhost\r\n23.1.2.3 steamcommunity.com\r\n5.6.7.8 reddit.com\r\n9.9.9.1 my.example.org\r\n");
        var domains = new LunaDns.Core.Domains.DomainSelection
        {
            EnabledGroups = [LunaDns.Core.Domains.DomainGroup.Steam, LunaDns.Core.Domains.DomainGroup.Custom],
            Custom = [new LunaDns.Core.Domains.CustomDomain("my.example.org")],
        };

        var text = File.ReadAllText(ReportWriter.Write(_app.Paths, probe: null, _diagnostics, Time, domains));

        Assert.Contains("23.1.2.3 steamcommunity.com", text, StringComparison.Ordinal);
        Assert.Contains("9.9.9.1 my.example.org", text, StringComparison.Ordinal);
        Assert.DoesNotContain("reddit.com", text, StringComparison.Ordinal); // nhóm Reddit đang tắt
    }

    [Fact]
    public void Report_says_no_foreign_hosts_lines_when_clean()
    {
        var text = File.ReadAllText(ReportWriter.Write(_app.Paths, probe: null, _diagnostics, Time));

        Assert.Contains("hosts lạ cho tên miền đang định tuyến ==" + Environment.NewLine + "(không có)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Log_tail_is_redacted()
    {
        File.WriteAllText(Path.Combine(_app.Paths.LogDirectory, RollingFileLoggerProvider.FileName),
            $"chạy bởi {Environment.UserName} trên {Environment.MachineName}{Environment.NewLine}");

        var text = File.ReadAllText(ReportWriter.Write(_app.Paths, probe: null, _diagnostics, Time));

        Assert.Contains("chạy bởi <user> trên <host>", text, StringComparison.Ordinal);
    }
}
