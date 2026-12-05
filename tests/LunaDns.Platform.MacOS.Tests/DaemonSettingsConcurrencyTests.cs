using LunaDns.Core.Dns;
using LunaDns.Core.Features;
using LunaDns.Core.Journal;
using LunaDns.Core.Platform;
using LunaDns.Core.Settings;
using LunaDns.Core.Tls;
using LunaDns.Platform.MacOS.Daemon;
using LunaDns.Platform.MacOS.Hosts;
using LunaDns.Platform.MacOS.Proxy;
using LunaDns.Platform.MacOS.Resolver;

namespace LunaDns.Platform.MacOS.Tests;

/// <summary>
/// E4: daemon phục vụ song song. set-tuning đặt tạm tuning mới rồi chờ dịch vụ áp; lệnh ghi settings khác chạy cùng lúc
/// (set-auto-resume, bật/tắt ghi wanted) không được làm mất trường của nhau.
/// </summary>
public sealed class DaemonSettingsConcurrencyTests : IAsyncLifetime
{
    private readonly TempDirectory _tmp = new();
    private readonly FakeNetworkSetup _ns = new();
    private readonly GatedServices _services = new();
    private FeatureSet _features = null!;
    private SettingsHolder _settings = null!;
    private DaemonCommands _commands = null!;

    public async Task InitializeAsync()
    {
        File.WriteAllText(_tmp.Combine("hosts"), "127.0.0.1 localhost\n");
        var cfg = new MacNetworkConfigurator(new ResolverDnsRouter(15353, _tmp.Combine("resolver")), new NetworkSetupAutoProxy(_ns),
            new UnixHostsFileStore(_tmp.Combine("hosts")), _ns);
        var journal = new ChangeJournal(new JsonFileJournalStore(_tmp.Combine("journal.json")), SystemChanges.Reverters(cfg));
        _settings = new SettingsHolder(new JsonFileSettingsStore(_tmp.Combine("settings.json")));
        _features = new FeatureSet(journal, new SystemChanges(journal, cfg), _services, () => _settings.Current.Tuning());
        var resumer = new FeatureResumer(_features, () => _settings.Current, _settings.Update, [TimeSpan.Zero]);
        _commands = new DaemonCommands(_features, journal, "1.2.3", _settings, DaemonHarness.Idle(_features, _tmp.Path), resumer: resumer);
        Assert.Equal(FeatureOutcome.Enabled, (await _features.EnableAsync(Feature.SniProxy, allowProxyOverride: true)).Outcome);
    }

    public async Task DisposeAsync()
    {
        _services.Release.Set();
        await _features.DisposeAsync();
        _tmp.Dispose();
    }

    private Task<DaemonResponse> Send(DaemonRequest request) => Task.Run(() => _commands.HandleAsync(request, CancellationToken.None));

    [Fact]
    public async Task Set_tuning_and_set_auto_resume_in_parallel_keep_both_fields()
    {
        var tuning = Send(new DaemonRequest(DaemonProtocol.SetTuning,
            Tuning: new DaemonTuning(DohProvider.Quad9, SplitMode.MidSni, true, 10)));
        Assert.True(_services.Entered.Wait(TimeSpan.FromSeconds(5)), "set-tuning chưa tới bước áp");
        var autoResume = Send(new DaemonRequest(DaemonProtocol.SetAutoResume, Enabled: false));
        await Task.Delay(100);
        _services.Release.Set();

        Assert.True((await tuning).Ok);
        Assert.True((await autoResume).Ok);
        var saved = new JsonFileSettingsStore(_tmp.Combine("settings.json")).Load();
        Assert.False(saved.AutoResume);
        Assert.Equal(10, saved.SplitDelayMs);
        Assert.Equal(DohProvider.Quad9, saved.EffectiveDoh());
    }

    [Fact]
    public async Task Set_tuning_and_enable_in_parallel_keep_wanted()
    {
        var tuning = Send(new DaemonRequest(DaemonProtocol.SetTuning,
            Tuning: new DaemonTuning(DohProvider.Quad9, SplitMode.MidSni, true, 10)));
        Assert.True(_services.Entered.Wait(TimeSpan.FromSeconds(5)), "set-tuning chưa tới bước áp");
        // Proxy SNI đã bật: lệnh bật trả Unchanged nhưng vẫn ghi wanted (như người dùng bấm lại).
        var enable = Send(new DaemonRequest(DaemonProtocol.Enable, FeatureKeys.SniProxy));
        await Task.Delay(100);
        _services.Release.Set();

        Assert.True((await tuning).Ok);
        Assert.True((await enable).Ok);
        var saved = new JsonFileSettingsStore(_tmp.Combine("settings.json")).Load();
        Assert.Equal(new WantedFeatures(false, true), saved.Wanted);
        Assert.Equal(10, saved.SplitDelayMs);
    }

    /// <summary>Dịch vụ giả: áp tuning nóng thì báo đã vào và chờ tới khi test cho đi tiếp.</summary>
    private sealed class GatedServices : IFeatureServices
    {
        public ManualResetEventSlim Entered { get; } = new();

        public ManualResetEventSlim Release { get; } = new();

        public IRunningService StartDnsStub(IReadOnlyList<string> domains) => new Gated(this);

        public IRunningProxy StartSniProxy(IReadOnlyList<string> domains, int? port, FeatureTuning tuning) => new Gated(this);

        public IRunningService StartPubgForwarder(IReadOnlyList<string> domains, FeatureTuning tuning) => new Gated(this);
    }

    private sealed class Gated(GatedServices owner) : IRunningProxy
    {
        private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Completion => _done.Task;

        public Uri PacUrl => new("http://127.0.0.1:18080/proxy.pac");

        public int Port => 18080;

        public int ActiveConnections => 0;

        public bool TryApplyTuning(FeatureTuning tuning)
        {
            owner.Entered.Set();
            return owner.Release.Wait(TimeSpan.FromSeconds(10));
        }

        public ValueTask DisposeAsync()
        {
            _done.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }
}
