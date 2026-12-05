using LunaDns.Core.Features;
using LunaDns.Core.Journal;
using LunaDns.Core.Platform;
using LunaDns.Platform.MacOS.Hosts;
using LunaDns.Platform.MacOS.Proxy;
using LunaDns.Platform.MacOS.Resolver;

namespace LunaDns.Platform.MacOS.Tests;

/// <summary>E3: dịch vụ mạng cắm thêm khi Proxy SNI đang bật được đặt PAC và ghi journal; networksetup giả.</summary>
public sealed class AutoProxyServiceWatcherTests : IAsyncLifetime
{
    private const string Pac = "http://127.0.0.1:18080/proxy.pac";
    private readonly TempDirectory _tmp = new();
    private readonly FakeNetworkSetup _ns = new();
    private readonly NetworkSetupAutoProxy _proxy;
    private readonly ChangeJournal _journal;
    private readonly FeatureSet _features;
    private readonly AutoProxyServiceWatcher _watcher;

    public AutoProxyServiceWatcherTests()
    {
        File.WriteAllText(_tmp.Combine("hosts"), "127.0.0.1 localhost\n");
        _proxy = new NetworkSetupAutoProxy(_ns);
        var cfg = new MacNetworkConfigurator(new ResolverDnsRouter(15353, _tmp.Combine("resolver")), _proxy, new UnixHostsFileStore(_tmp.Combine("hosts")), _ns);
        _journal = new ChangeJournal(new JsonFileJournalStore(_tmp.Combine("journal.json")), SystemChanges.Reverters(cfg));
        _features = new FeatureSet(_journal, new SystemChanges(_journal, cfg), new DaemonCommandsTests.IdleServices());
        _watcher = new AutoProxyServiceWatcher(_features, _proxy);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _features.DisposeAsync();
        _tmp.Dispose();
    }

    private async Task EnableProxyAsync() =>
        Assert.Equal(FeatureOutcome.Enabled, (await _features.EnableAsync(Feature.SniProxy, allowProxyOverride: true)).Outcome);

    [Fact]
    public async Task New_service_while_proxy_is_on_gets_the_pac_and_a_journal_entry()
    {
        await EnableProxyAsync();
        Assert.Equal(0, await _watcher.ScanAsync());
        var before = _journal.Entries.Count;
        _ns.AddService("USB LAN", "en8");

        Assert.Equal(1, await _watcher.ScanAsync());

        Assert.Equal((Pac, true), _ns.Auto["USB LAN"]);
        Assert.Equal(before + 1, _journal.Entries.Count);
        Assert.Equal(0, await _watcher.ScanAsync()); // lần quét sau không đặt lại
    }

    [Fact]
    public async Task Disabling_the_proxy_reverts_the_late_service_too()
    {
        await EnableProxyAsync();
        await _watcher.ScanAsync();
        _ns.AddService("USB LAN", "en8");
        await _watcher.ScanAsync();

        await _features.DisableAsync(Feature.SniProxy);

        Assert.False(_ns.Auto["USB LAN"].Enabled);
        Assert.False(_ns.Auto["Luna Ethernet"].Enabled);
        Assert.Empty(_journal.Entries);
    }

    [Fact]
    public async Task Vpn_service_and_foreign_proxy_services_are_left_alone()
    {
        await EnableProxyAsync();
        await _watcher.ScanAsync();
        _ns.AddService("Tunnel", "");
        _ns.AddService("Corp LAN", "en9");
        _ns.Auto["Corp LAN"] = ("http://corp/wpad.pac", true);

        Assert.Equal(0, await _watcher.ScanAsync());

        Assert.False(_ns.Auto["Tunnel"].Enabled);
        Assert.Equal(("http://corp/wpad.pac", true), _ns.Auto["Corp LAN"]);
    }

    [Fact]
    public async Task Nothing_changes_while_the_proxy_is_off()
    {
        _ns.AddService("USB LAN", "en8");

        Assert.Equal(0, await _watcher.ScanAsync());

        Assert.False(_ns.Auto["USB LAN"].Enabled);
        Assert.Empty(_ns.Changes);
    }

    [Fact]
    public async Task Service_added_before_the_first_scan_after_enable_is_still_covered()
    {
        await EnableProxyAsync();
        _ns.AddService("USB LAN", "en8");

        Assert.Equal(1, await _watcher.ScanAsync());
        Assert.Equal((Pac, true), _ns.Auto["USB LAN"]);
    }

    [Fact]
    public async Task One_failing_service_does_not_block_the_others_and_is_not_retried_every_scan()
    {
        await EnableProxyAsync();
        await _watcher.ScanAsync();
        _ns.AddService("USB LAN", "en8");
        _ns.AddService("Dock LAN", "en9");
        _ns.FailGet.Add("USB LAN");
        var before = _journal.Entries.Count;

        Assert.Equal(1, await _watcher.ScanAsync());

        Assert.Equal((Pac, true), _ns.Auto["Dock LAN"]);
        Assert.Equal(before + 1, _journal.Entries.Count);
        Assert.Equal(0, await _watcher.ScanAsync());
        Assert.Equal(before + 1, _journal.Entries.Count);
    }

    /// <summary>Ghi journal rồi đặt PAC lỗi: lượt quét sau không ghi thêm mục journal mới (mỗi 30 giây một mục).</summary>
    [Fact]
    public async Task Apply_failure_is_not_journaled_again_on_every_scan()
    {
        await EnableProxyAsync();
        await _watcher.ScanAsync();
        _ns.AddService("USB LAN", "en8");
        _ns.FailNextSetUrl = "** Error: The parameters were not valid.";
        var before = _journal.Entries.Count;

        Assert.Equal(0, await _watcher.ScanAsync());
        var after = _journal.Entries.Count;
        Assert.Equal(0, await _watcher.ScanAsync());

        Assert.True(after <= before + 1);
        Assert.Equal(after, _journal.Entries.Count);
    }

    /// <summary>Daemon khởi động lại (watcher mới) sau khi người dùng tắt PAC LunaDNS trên một service: không bật lại.</summary>
    [Fact]
    public async Task Pac_the_user_turned_off_is_not_turned_back_on()
    {
        await EnableProxyAsync();
        Assert.Equal((Pac, true), _ns.Auto["Luna Ethernet"]);
        _ns.Auto["Luna Ethernet"] = (Pac, false);

        Assert.Equal(0, await new AutoProxyServiceWatcher(_features, _proxy).ScanAsync());

        Assert.Equal((Pac, false), _ns.Auto["Luna Ethernet"]);
    }
}
