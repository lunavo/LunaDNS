using LunaDns.App.Features;
using LunaDns.App.ViewModels;
using LunaDns.Core.Dns;
using LunaDns.Core.Settings;

namespace LunaDns.App.Tests;

public sealed class AdvancedSettingsViewModelTests
{
    private AppSettings _settings = new AppSettings().WithDoh(DohProvider.Cloudflare);
    private readonly List<(string Text, Tone Tone)> _messages = [];
    private bool _tuning;
    private int _busyChanged;
    private int _busyEnded;
    private AdvancedSettingsViewModel? _vm;
    private Func<TimeSpan, CancellationToken, Task<DohMeasurement>> _measure = (_, _) => Task.FromResult(new DohMeasurement([], null));
    private Func<CustomDoh, CancellationToken, Task<CustomDoh>> _resolve =
        (draft, _) => Task.FromResult(draft with { ResolvedAddresses = ["9.9.9.9"] });
    private Func<CustomDoh, Task<CustomDohApplyResult>> _store = c => Task.FromResult(new CustomDohApplyResult(true, null, c));

    private AdvancedSettingsViewModel Create(bool supportsCustomDoh = true) =>
        _vm = new AdvancedSettingsViewModel(() => _settings, Save, (t, c) => _measure(t, c), (d, c) => _resolve(d, c), c => _store(c),
            (text, tone) => _messages.Add((text, tone)), () => _tuning, () => _busyChanged++, () => _busyEnded++, _ => { }, supportsCustomDoh);

    // Same contract as MainViewModel.SaveSettings: write, then tell the view model.
    private void Save(Func<AppSettings, AppSettings> change)
    {
        var before = _settings;
        _settings = change(_settings);
        _vm!.OnSettingsSaved(before, _settings);
        _vm.NotifySettingsChanged();
    }

    [Fact]
    public void Custom_is_offered_only_where_supported()
    {
        Assert.Equal(5, Create(supportsCustomDoh: true).DohItems.Count);
        Assert.Equal(4, Create(supportsCustomDoh: false).DohItems.Count);
    }

    [Fact]
    public void Doh_index_minus_one_is_ignored()
    {
        var vm = Create();
        vm.DohIndex = -1;
        Assert.Equal(DohProvider.Cloudflare, _settings.EffectiveDoh());
    }

    [Fact]
    public void Doh_index_selects_the_provider()
    {
        var vm = Create();
        vm.DohIndex = 2;
        Assert.Equal(DohProvider.Quad9, _settings.EffectiveDoh());
        Assert.Equal(2, vm.DohIndex);
    }

    [Fact]
    public void Split_delay_is_clamped()
    {
        var vm = Create();
        vm.SplitDelayMs = AppSettings.MaxSplitDelayMs + 50;
        Assert.Equal(AppSettings.MaxSplitDelayMs, _settings.SplitDelayMs);
    }

    [Fact]
    public async Task Measure_and_save_lock_each_other_and_report_busy()
    {
        var gate = new TaskCompletionSource<DohMeasurement>();
        _measure = (_, _) => gate.Task;
        var vm = Create();

        var running = vm.MeasureDohCommand.ExecuteAsync();

        Assert.True(vm.IsBusy);
        Assert.False(vm.SaveCustomDohCommand.CanExecute(null));
        Assert.True(_busyChanged > 0);
        gate.SetResult(new DohMeasurement([], null));
        await running;
        Assert.False(vm.IsBusy);
        Assert.True(vm.SaveCustomDohCommand.CanExecute(null));
        Assert.Equal(1, _busyEnded);
    }

    [Fact]
    public void Tuning_blocks_measure()
    {
        var vm = Create();
        _tuning = true;
        vm.RaiseCommands();
        Assert.False(vm.MeasureDohCommand.CanExecute(null));
    }

    [Fact]
    public async Task Measure_with_no_working_server_rereads_the_selection_and_reports_an_error()
    {
        var vm = Create();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await vm.MeasureDohCommand.ExecuteAsync();

        Assert.Contains(nameof(AdvancedSettingsViewModel.DohIndex), raised);
        Assert.Equal((Strings.DohMeasureAllFailed, Tone.Error), _messages[^1]);
        Assert.Equal(1, _busyEnded);
    }

    [Fact]
    public async Task Stop_cancels_a_running_measure()
    {
        _measure = async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new DohMeasurement([], null);
        };
        var vm = Create();

        var running = vm.MeasureDohCommand.ExecuteAsync();
        vm.Stop();
        await running;

        Assert.Equal((Strings.DohMeasureAllFailed, Tone.Error), _messages[^1]);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Save_custom_rejects_a_bad_url_without_resolving()
    {
        var vm = Create();
        vm.CustomDohUrl = "http://not-https.example/dns-query";

        await vm.SaveCustomDohCommand.ExecuteAsync();

        Assert.Equal(Strings.DohCustomInvalidUrl, vm.CustomDohStatus);
        Assert.Null(_settings.CustomDoh);
        Assert.Equal(0, _busyEnded);
    }

    [Fact]
    public async Task Save_custom_rejects_bad_addresses()
    {
        var vm = Create();
        vm.CustomDohUrl = "https://doh.example/dns-query";
        vm.CustomDohAddresses = "1.2.3.4, nope";

        await vm.SaveCustomDohCommand.ExecuteAsync();

        Assert.Equal(Strings.DohCustomInvalidAddresses, vm.CustomDohStatus);
    }

    [Fact]
    public async Task Save_custom_stores_the_resolved_server_and_shows_its_addresses()
    {
        var vm = Create();
        vm.CustomDohUrl = "https://doh.example/dns-query";

        await vm.SaveCustomDohCommand.ExecuteAsync();

        Assert.Equal(["9.9.9.9"], _settings.CustomDoh!.ResolvedAddresses);
        Assert.Equal(Strings.Format(nameof(Strings.DohCustomUsingFormat), "9.9.9.9"), vm.CustomDohStatus);
        Assert.Equal(1, _busyEnded);
    }

    [Fact]
    public async Task Save_custom_sends_the_resolved_server_to_the_owner_before_saving_locally()
    {
        var sent = new List<CustomDoh>();
        var savedLocallyWhenSent = new List<CustomDoh?>();
        _store = c =>
        {
            sent.Add(c);
            // Recorded, not asserted here: an assert inside the callback would be swallowed by AsyncCommand's onError.
            savedLocallyWhenSent.Add(_settings.CustomDoh);
            return Task.FromResult(new CustomDohApplyResult(true, null, c));
        };
        var vm = Create();
        vm.CustomDohUrl = "https://doh.example/dns-query";

        await vm.SaveCustomDohCommand.ExecuteAsync();

        Assert.Equal(["9.9.9.9"], Assert.Single(sent).ResolvedAddresses);
        Assert.Null(Assert.Single(savedLocallyWhenSent)); // not saved locally yet when the owner got it
        Assert.True(sent[0].SameAs(_settings.CustomDoh));
    }

    [Fact]
    public async Task Save_custom_refused_by_the_owner_is_not_saved_and_shows_its_message()
    {
        _store = c => Task.FromResult(new CustomDohApplyResult(false, "Cài lại dịch vụ nền", c));
        var vm = Create();
        vm.CustomDohUrl = "https://doh.example/dns-query";

        await vm.SaveCustomDohCommand.ExecuteAsync();

        Assert.Null(_settings.CustomDoh);
        Assert.Equal("Cài lại dịch vụ nền", vm.CustomDohStatus);
        Assert.Equal(1, _busyEnded);
    }

    [Fact]
    public async Task Save_custom_failure_keeps_its_error_even_though_settings_were_written()
    {
        _settings = _settings.WithDoh(DohProvider.Custom);
        _resolve = (_, _) => throw new OperationCanceledException();
        var vm = Create();
        vm.CustomDohUrl = "https://doh.example/dns-query";

        await vm.SaveCustomDohCommand.ExecuteAsync();

        Assert.Equal(Strings.DohCustomResolveFailed, vm.CustomDohStatus);
        Assert.Equal(1, _busyEnded);
    }
}
