using System.Net;
using System.Text.Json;
using LunaDns.Core.Diagnostics;
using LunaDns.Core.Dns;
using LunaDns.Core.Domains;
using LunaDns.Core.Hosts;
using LunaDns.Core.Journal;
using LunaDns.Core.Platform;
using LunaDns.Core.Probing;
using LunaDns.Core.Settings;

namespace LunaDns.Core.Tests.Diagnostics;

public sealed class DiagnosticReportTests
{
    private static readonly string[] Sections =
    [
        "== Kết quả kiểm tra ==", "== Danh sách tên miền cập nhật ==", "== Journal (", "== Luật NRPT của LunaDNS ==", "== AutoConfigURL ==",
        "== Dòng hosts có # LunaDNS ==", "== 200 dòng log cuối ==",
    ];

    private static readonly Redactor Redactor = new("lunav", "DESKTOP-42");

    private static DiagnosticInput Input(
        IReadOnlyList<ProbeResult>? probe = null,
        IReadOnlyList<JournalEntry>? journal = null,
        IReadOnlyList<string>? logTail = null) =>
        new("0.5.0", "Windows 10 Pro", new DateTimeOffset(2026, 11, 13, 8, 0, 0, TimeSpan.Zero), probe,
            journal ?? [], ["{abc} | LunaDNS 1 | .steampowered.com → 127.0.0.1"], "(trống)",
            ["127.0.0.1 prod-live-front.playbattlegrounds.com # LunaDNS"], logTail ?? []);

    private static HandshakeOutcome Fail(int ms) => new(HandshakeFailure.TlsTimeout, System.Net.Sockets.AddressFamily.InterNetwork, TimeSpan.FromMilliseconds(ms));

    private static HandshakeOutcome Pass(int ms) => HandshakeOutcome.Ok(System.Net.Sockets.AddressFamily.InterNetwork, TimeSpan.FromMilliseconds(ms));

    [Fact]
    public void Last_tune_section_lists_each_attempt_with_host_reasons()
    {
        var tune = new TuneResult(TuneOutcome.NothingWorked, DohProvider.Cloudflare, null, ProbeRemedies.None, [], [], [],
            [new TuneAttempt(TuneCandidate.Default, [new("store.steampowered.com", Fail(3000)), new("steamcommunity.com", Pass(41))])]);

        var report = DiagnosticReport.Build(Input() with { Tune = tune }, Redactor);

        Assert.Contains("== Lượt dò gần nhất ==", report, StringComparison.Ordinal);
        Assert.Contains("FirstByte · 0 ms: store.steampowered.com TlsTimeout 3000 ms v4; steamcommunity.com Ok 41 ms v4", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_tune_says_it_was_not_run()
    {
        Assert.Contains("Chưa chạy Tìm cấu hình", DiagnosticReport.Build(Input(), Redactor), StringComparison.Ordinal);
    }

    [Fact]
    public void Probe_line_adds_plain_and_split_handshakes()
    {
        var probe = new ProbeResult("store.steampowered.com", ProbeVerdict.SniFiltered, [], [IPAddress.Parse("23.1.2.3")], false, Fail(3000), Pass(41));

        var report = DiagnosticReport.Build(Input(probe: [probe]), Redactor);

        Assert.Contains("(thường: TlsTimeout 3000 ms v4, cắt gói: Ok 41 ms v4)", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Lists_every_section_in_order()
    {
        var report = DiagnosticReport.Build(Input(), Redactor);

        var positions = Sections.Select(s => report.IndexOf(s, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order(), positions);
        Assert.StartsWith("LunaDNS — báo cáo chẩn đoán", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Platform_labels_replace_windows_section_titles()
    {
        var report = DiagnosticReport.Build(
            Input() with { OsVersion = "macOS 26.0", Labels = new DiagnosticLabels("Hệ điều hành", "File /etc/resolver của LunaDNS", "PAC (networksetup)") },
            Redactor);

        Assert.Contains("Hệ điều hành: macOS 26.0", report, StringComparison.Ordinal);
        Assert.Contains("== File /etc/resolver của LunaDNS ==", report, StringComparison.Ordinal);
        Assert.Contains("== PAC (networksetup) ==", report, StringComparison.Ordinal);
        Assert.DoesNotContain("NRPT", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Windows:", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Service_log_section_follows_app_log_and_is_redacted()
    {
        var report = DiagnosticReport.Build(Input() with { ServiceLog = ["2026-11-22 WARN networksetup lỗi trên DESKTOP-42 cho lunav"] }, Redactor);

        var app = report.IndexOf("== 200 dòng log cuối ==", StringComparison.Ordinal);
        var service = report.IndexOf("== 200 dòng log cuối của dịch vụ nền ==", StringComparison.Ordinal);
        Assert.True(app >= 0 && service > app);
        Assert.Contains("networksetup lỗi trên <host> cho <user>", report, StringComparison.Ordinal);
    }

    [Fact]
    public void No_service_log_means_no_section() =>
        Assert.DoesNotContain("dịch vụ nền ==", DiagnosticReport.Build(Input(), Redactor), StringComparison.Ordinal);

    [Fact]
    public void Settings_section_lists_tuning_groups_features_and_network()
    {
        var settings = new AppSettings
        {
            SplitMode = LunaDns.Core.Tls.SplitMode.MidSni,
            SplitRecords = true,
            SplitDelayMs = 7,
            Doh = LunaDns.Core.Dns.DohProvider.Google,
            Domains = new DomainSelection { EnabledGroups = [DomainGroup.Steam, DomainGroup.Custom], Custom = [new CustomDomain("a.example.org"), new CustomDomain("b.example.org")] },
            Wanted = new LunaDns.Core.Features.WantedFeatures(DnsRouting: true),
        };
        var status = new LunaDns.Core.Features.FeatureStatus(true, false, false, null, 0);

        var report = DiagnosticReport.Build(
            Input() with { Settings = DiagnosticSettings.From(settings, status, networkHasProfile: true, networkIdWeak: false) }, Redactor);

        Assert.Contains("== Cấu hình ==", report, StringComparison.Ordinal);
        Assert.Contains("DoH: Google", report, StringComparison.Ordinal);
        Assert.Contains("Điểm cắt: MidSni | cắt record: bật | độ trễ: 7 ms", report, StringComparison.Ordinal);
        Assert.Contains("Nhóm tên miền bật: Steam, Custom", report, StringComparison.Ordinal);
        Assert.Contains("Tên miền tuỳ chỉnh: 2", report, StringComparison.Ordinal);
        Assert.DoesNotContain("a.example.org", report, StringComparison.Ordinal);
        Assert.Contains("Tính năng đang chạy: DnsRouting", report, StringComparison.Ordinal);
        Assert.Contains("Muốn bật (Wanted): DnsRouting | Tự bật lại: bật", report, StringComparison.Ordinal);
        Assert.Contains("Nhớ cấu hình theo mạng: bật | mạng hiện tại: có hồ sơ | id mạnh", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Custom_doh_shows_only_the_host_never_path_or_query()
    {
        var settings = new AppSettings
        {
            Doh = LunaDns.Core.Dns.DohProvider.Custom,
            CustomDoh = new LunaDns.Core.Dns.CustomDoh { Endpoint = "https://dns.example.org/secret-token-123/dns-query?key=abc" },
        };

        var report = DiagnosticReport.Build(
            Input() with { Settings = DiagnosticSettings.From(settings, new LunaDns.Core.Features.FeatureStatus(false, false, false, null, 0)) }, Redactor);

        Assert.Contains("DoH: Custom (example.org)", report, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-token-123", report, StringComparison.Ordinal);
        Assert.DoesNotContain("key=abc", report, StringComparison.Ordinal);
        Assert.Contains("mạng hiện tại: chưa biết mạng", report, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://abc123.dns.nextdns.io/dns-query", "Custom (nextdns.io)")] // nhãn con chứa ID tài khoản
    [InlineData("https://a1b2c3d4.d.adguard-dns.com/dns-query/x", "Custom (adguard-dns.com)")]
    [InlineData("https://dns.google/dns-query", "Custom (dns.google)")]
    [InlineData("https://doh.example./dns-query", "Custom (doh.example)")]
    [InlineData("https://203.0.113.9/dns-query", "Custom (IP)")]
    [InlineData("https://[2001:db8::1]/dns-query", "Custom (IP)")]
    public void Custom_doh_shows_only_the_last_two_labels_of_the_host(string endpoint, string expected)
    {
        var settings = new AppSettings
        {
            Doh = LunaDns.Core.Dns.DohProvider.Custom,
            CustomDoh = new LunaDns.Core.Dns.CustomDoh { Endpoint = endpoint },
        };

        Assert.Equal(expected, DiagnosticSettings.DescribeDoh(settings));
    }

    [Fact]
    public void Settings_section_is_absent_when_not_provided() =>
        Assert.DoesNotContain("== Cấu hình ==", DiagnosticReport.Build(Input(), Redactor), StringComparison.Ordinal);

    [Fact]
    public void Hosts_overrides_section_lists_foreign_lines_before_the_log()
    {
        var overrides = new HostsOverrides(true, [new HostsOverride("steamcommunity.com", "1.2.3.4")]);
        var report = DiagnosticReport.Build(Input() with { HostsOverrides = overrides }, Redactor);

        var section = report.IndexOf("== Dòng hosts lạ cho tên miền đang định tuyến ==", StringComparison.Ordinal);
        Assert.True(section > report.IndexOf("== Dòng hosts có # LunaDNS ==", StringComparison.Ordinal));
        Assert.True(section < report.IndexOf("== 200 dòng log cuối ==", StringComparison.Ordinal));
        Assert.Contains("File hosts có 1 dòng do phần mềm khác thêm", report, StringComparison.Ordinal);
        Assert.Contains("1.2.3.4 steamcommunity.com", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Hosts_overrides_section_says_none_or_unreadable()
    {
        var none = DiagnosticReport.Build(Input() with { HostsOverrides = HostsOverrides.None }, Redactor);
        var bad = DiagnosticReport.Build(Input() with { HostsOverrides = HostsOverrides.Unreadable }, Redactor);

        Assert.Contains("hosts lạ cho tên miền đang định tuyến ==" + Environment.NewLine + "(không có)", none, StringComparison.Ordinal);
        Assert.Contains("(không đọc được file hosts)", bad, StringComparison.Ordinal);
    }

    [Fact]
    public void No_hosts_overrides_means_no_section() =>
        Assert.DoesNotContain("hosts lạ", DiagnosticReport.Build(Input(), Redactor), StringComparison.Ordinal);

    [Fact]
    public void Missing_probe_says_not_run() =>
        Assert.Contains("(chưa chạy)", DiagnosticReport.Build(Input(), Redactor), StringComparison.Ordinal);

    [Fact]
    public void Domain_list_section_shows_serial_and_layer_two_counts()
    {
        var state = new DomainListState(true, 5, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), null,
            new Dictionary<DomainGroup, IReadOnlyList<string>> { [DomainGroup.Steam] = ["cdn.example.net"] });

        var report = DiagnosticReport.Build(Input() with { DomainList = state }, Redactor);

        Assert.Contains("serial: 5", report, StringComparison.Ordinal);
        Assert.Contains("Steam: 1 tên miền lớp 2", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Domain_list_section_without_state_says_none() =>
        Assert.Contains("(không có)", DiagnosticReport.Build(Input(), Redactor), StringComparison.Ordinal);

    [Fact]
    public void Probe_line_shows_verdict_and_both_address_lists()
    {
        var result = new ProbeResult("store.steampowered.com", ProbeVerdict.DnsPoisoned, [IPAddress.Loopback], [IPAddress.Parse("23.1.2.3")], true);

        var report = DiagnosticReport.Build(Input(probe: [result]), Redactor);

        Assert.Contains("store.steampowered.com: DnsPoisoned | DNS hệ thống: 127.0.0.1 (IP chặn) | DoH: 23.1.2.3", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Journal_snapshot_sid_is_masked()
    {
        var snapshot = JsonSerializer.SerializeToElement(new AutoProxySnapshot("S-1-5-21-1-2-3-1001", false, null, false, "http://127.0.0.1:18080/proxy.pac"));
        var entry = new JournalEntry(Guid.NewGuid(), "sni-proxy", ChangeOps.AutoProxy, snapshot, DateTimeOffset.UnixEpoch);

        var report = DiagnosticReport.Build(Input(journal: [entry]), Redactor);

        Assert.Contains("== Journal (1 mục) ==", report, StringComparison.Ordinal);
        Assert.Contains("<sid>", report, StringComparison.Ordinal);
        Assert.DoesNotContain("S-1-5-21-1-2-3-1001", report, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "(trống)")]
    [InlineData("http://127.0.0.1:18080/proxy.pac", "http://127.0.0.1:18080/proxy.pac")]
    [InlineData("http://wpad.corp.local/proxy.pac", "(có giá trị khác của người dùng, không ghi vào báo cáo)")]
    public void Auto_config_is_shown_only_when_it_is_ours(string? value, string expected) =>
        Assert.Equal(expected, DiagnosticReport.DescribeAutoConfig(value));

    [Fact]
    public void Keeps_only_last_200_log_lines()
    {
        var lines = Enumerable.Range(0, 250).Select(i => $"log {i}").ToList();

        var report = DiagnosticReport.Build(Input(logTail: lines), Redactor);

        Assert.Contains("log 249", report, StringComparison.Ordinal);
        Assert.Contains("log 50" + Environment.NewLine, report, StringComparison.Ordinal);
        Assert.DoesNotContain("log 49" + Environment.NewLine, report, StringComparison.Ordinal);
    }

    [Fact]
    public void Log_lines_are_redacted()
    {
        var report = DiagnosticReport.Build(Input(logTail: [@"mở C:\Users\lunav\a.txt từ 192.168.1.9"]), Redactor);

        Assert.Contains(@"mở C:\Users\<user>\a.txt từ 192.168.x.x", report, StringComparison.Ordinal);
    }
}
