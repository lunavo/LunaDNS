using LunaDns.Core.Features;
using LunaDns.Core.Journal;
using LunaDns.Core.Platform;
using LunaDns.Core.Tests.Journal;
using LunaDns.Core.Tests.Platform;
using LunaDns.Core.Tls;

namespace LunaDns.Core.Tests.Features;

public sealed class FeatureSetLiveTuningTests : IAsyncLifetime
{
    private readonly FakeFeatureServices _services = new();
    private readonly FeatureSet _features;
    private FeatureTuning _tuning = FeatureTuning.Default;

    public FeatureSetLiveTuningTests()
    {
        var journal = new ChangeJournal(new InMemoryJournalStore(), SystemChanges.Reverters(new FakeConfigurator()));
        _features = new FeatureSet(journal, new SystemChanges(journal, new FakeConfigurator()), _services, () => _tuning, routedDomains: ["steampowered.com"]);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _features.DisposeAsync();

    [Fact]
    public async Task Live_apply_pushes_new_tuning_to_running_services_without_restarting()
    {
        await _features.EnableAsync(Feature.DnsRouting);
        await _features.EnableAsync(Feature.SniProxy);
        _tuning = new FeatureTuning(new HelloSplit(SplitMode.MidSni, true), TimeSpan.FromMilliseconds(5));

        var result = await _features.ApplyTuningLiveAsync();

        Assert.True(result.Success);
        Assert.Equal(1, _services.Starts(Feature.DnsRouting));
        Assert.Equal(1, _services.Starts(Feature.SniProxy));
        Assert.Equal(_tuning, Assert.Single(_services.Latest(Feature.SniProxy).LiveTunings));
        Assert.Single(_services.Latest(Feature.DnsRouting).LiveTunings);
        Assert.False(_services.Latest(Feature.SniProxy).Disposed);
    }

    [Fact]
    public async Task Live_apply_with_nothing_running_is_a_noop()
    {
        var result = await _features.ApplyTuningLiveAsync();

        Assert.True(result.Success);
        Assert.Equal(0, _services.Starts(Feature.SniProxy));
    }

    [Fact]
    public async Task Service_without_live_support_falls_back_to_restart()
    {
        await _features.EnableAsync(Feature.SniProxy);
        _services.Latest(Feature.SniProxy).SupportsLive = false;

        var result = await _features.ApplyTuningLiveAsync();

        Assert.True(result.Success);
        Assert.Equal(2, _services.Starts(Feature.SniProxy));
        Assert.True(_features.IsEnabled(Feature.SniProxy));
    }
}
