using LunaDns.App.Features;
using LunaDns.Core.Dns;
using LunaDns.Core.Domains;
using LunaDns.Core.Features;
using LunaDns.Core.Probing;
using LunaDns.Core.Tls;
using LunaDns.Core.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace LunaDns.App.Tests;

public sealed class AppServicesTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Leftover_journal_is_rolled_back_on_start()
    {
        _app.SeedJournal();

        await using var services = new AppServices(_app.Paths, _app.Configurator, NullLoggerFactory.Instance);

        Assert.Equal(1, services.StartupRollback.Reverted);
        Assert.True(services.StartupRollback.Success);
        Assert.Empty(((LunaDns.App.Features.LocalFeatureController)services.Features).Journal.Entries);
        Assert.Equal(1, _app.Configurator.Reverts);
    }

    [Fact]
    public async Task Setting_settings_saves_file()
    {
        await using var services = new AppServices(_app.Paths, _app.Configurator, NullLoggerFactory.Instance);

        services.Settings = services.Settings with { CheckPubg = true, PubgWarningAccepted = true };

        var saved = new JsonFileSettingsStore(_app.Paths.SettingsFile).Load();
        Assert.True(saved.CheckPubg);
        Assert.True(saved.PubgWarningAccepted);
    }

    [Fact]
    public async Task Concurrent_settings_updates_are_not_lost()
    {
        await using var services = new AppServices(_app.Paths, _app.Configurator, NullLoggerFactory.Instance);
        services.Settings = services.Settings with { SplitDelayMs = 0 };
        using var start = new ManualResetEventSlim();

        var writers = Enumerable.Range(0, AppSettings.MaxSplitDelayMs).Select(_ => Task.Run(() =>
        {
            start.Wait();
            services.UpdateSettings(s => s with { SplitDelayMs = s.SplitDelayMs + 1 });
        })).ToArray();
        start.Set();
        await Task.WhenAll(writers);

        Assert.Equal(AppSettings.MaxSplitDelayMs, services.Settings.SplitDelayMs);
        Assert.Equal(AppSettings.MaxSplitDelayMs, new JsonFileSettingsStore(_app.Paths.SettingsFile).Load().SplitDelayMs);
    }

    [Fact]
    public async Task Resumer_record_keeps_fields_changed_by_the_ui()
    {
        await using var services = new AppServices(_app.Paths, _app.Configurator, NullLoggerFactory.Instance);
        var resumer = ((LocalFeatureController)services.Features).Resumer;

        services.UpdateSettings(s => s with { SkippedUpdateVersion = "9.9.9" });
        resumer.Record(Feature.DnsRouting, on: true);

        var saved = new JsonFileSettingsStore(_app.Paths.SettingsFile).Load();
        Assert.Equal("9.9.9", saved.SkippedUpdateVersion);
        Assert.True(saved.Wanted!.DnsRouting);
    }

    [Fact]
    public void Restore_tuning_undoes_every_field_with_tuning_writes_and_keeps_the_rest()
    {
        var previous = new AppSettings { SplitDelayMs = 4, Wanted = WantedFeatures.None };
        var applied = previous.WithTuning(DohProvider.Google, new TuneCandidate(new HelloSplit(SplitMode.MidSni, true), 9));

        // WithTuning thêm trường mới mà RestoreTuning quên thì phép so bằng này hỏng.
        Assert.Equal(previous, AppServices.RestoreTuning(applied, previous));

        var changedMeanwhile = applied with { Wanted = new WantedFeatures(DnsRouting: true) };
        var restored = AppServices.RestoreTuning(changedMeanwhile, previous);
        Assert.True(restored.Wanted!.DnsRouting);
        Assert.Equal(previous.CurrentCandidate(), restored.CurrentCandidate());
        Assert.Equal(previous.EffectiveDoh(), restored.EffectiveDoh());
    }

    [Fact]
    public async Task Apply_domains_saves_settings_when_local()
    {
        await using var services = new AppServices(_app.Paths, _app.Configurator, NullLoggerFactory.Instance);
        var selection = new DomainSelection { EnabledGroups = [DomainGroup.Reddit, DomainGroup.Custom], Custom = [new("example.org")] };

        var result = await services.ApplyDomainsAsync(selection);

        Assert.True(result.Success);
        Assert.True(services.Settings.Domains.SameAs(selection));
        Assert.True(new JsonFileSettingsStore(services.Paths.SettingsFile).Load().Domains.SameAs(selection));
        Assert.True((await services.GetDomainsAsync())!.SameAs(selection));
    }

    /// <summary>Brief dùng DnsRouting; ở đây dùng SniProxy (cổng cao) để test không cần cổng 53 trên máy chạy test.</summary>
    [Fact]
    public async Task Apply_domains_failure_keeps_old_settings()
    {
        await using var services = new AppServices(_app.Paths, _app.Configurator, NullLoggerFactory.Instance);
        var enabled = await services.Features.EnableAsync(Feature.SniProxy, allowProxyOverride: true);
        Assert.Equal(FeatureOutcome.Enabled, enabled.Outcome);
        var before = services.Settings.Domains;

        var result = await services.ApplyDomainsAsync(new DomainSelection { EnabledGroups = [] });

        Assert.False(result.Success);
        Assert.Equal(ErrorMessages.For(FeatureError.NoDomains), result.Message);
        Assert.True(services.Settings.Domains.SameAs(before));
        Assert.True(new JsonFileSettingsStore(services.Paths.SettingsFile).Load().Domains.SameAs(before));
    }

    [Fact]
    public async Task Apply_domains_mentions_changes_left_behind_when_old_list_not_restored()
    {
        await using var services = new AppServices(_app.Paths, _app.Configurator, NullLoggerFactory.Instance);
        await services.Features.EnableAsync(Feature.SniProxy, allowProxyOverride: true);
        _app.Configurator.FailRevert = true;

        var result = await services.ApplyDomainsAsync(new DomainSelection { EnabledGroups = [DomainGroup.Reddit] });
        _app.Configurator.FailRevert = false;

        Assert.False(result.Success);
        Assert.EndsWith(Strings.ChangesLeftBehind, result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Route_check_is_not_applicable_when_the_steam_group_is_off()
    {
        var controller = new SelectionOnlyController { Selection = new DomainSelection { EnabledGroups = [DomainGroup.Reddit] } };
        await using var services = new AppServices(_app.Paths, _ => controller, NullLoggerFactory.Instance);

        var report = await services.CheckRouteAsync(new RouteFeatures(true, true, 18080), CancellationToken.None);

        Assert.Equal(RouteVerdict.NotApplicable, report.Verdict);
        Assert.Empty(report.Hosts);
    }

    [Fact]
    public async Task Probe_uses_controller_selection_and_falls_back_to_settings()
    {
        var daemonSide = new DomainSelection { EnabledGroups = [DomainGroup.Reddit] };
        var controller = new SelectionOnlyController { Selection = daemonSide };
        await using var services = new AppServices(_app.Paths, _ => controller, NullLoggerFactory.Instance);

        Assert.True((await services.ProbeSelectionAsync()).SameAs(daemonSide));

        controller.Selection = null;
        Assert.True((await services.ProbeSelectionAsync()).SameAs(services.Settings.Domains));
    }

    [Fact]
    public async Task Apply_tuning_locally_saves_settings_and_reports_current_tuning()
    {
        await using var services = new AppServices(_app.Paths, _app.Configurator, NullLoggerFactory.Instance);
        var candidate = new TuneCandidate(new HelloSplit(SplitMode.MidSni, true), 10);

        var result = await services.ApplyTuningAsync(DohProvider.Quad9, candidate);

        Assert.True(result.Success);
        Assert.Equal(DohProvider.Quad9, services.Settings.EffectiveDoh());
        Assert.Equal(candidate, services.Settings.CurrentCandidate());
        Assert.Equal(new TuningState(DohProvider.Quad9, candidate), await services.Features.GetTuningAsync());
    }

    /// <summary>Thay settings.json bằng thư mục cùng tên: lần ghi sau ném IOException/UnauthorizedAccessException.</summary>
    private static void MakeSettingsUnwritable(AppServices services)
    {
        File.Delete(services.Paths.SettingsFile);
        Directory.CreateDirectory(services.Paths.SettingsFile);
    }

    [Fact]
    public async Task Apply_tuning_locally_reports_unwritable_settings_without_changing_anything()
    {
        await using var services = new AppServices(_app.Paths, _app.Configurator, NullLoggerFactory.Instance);
        services.Settings = services.Settings; // tạo file để thay bằng thư mục
        MakeSettingsUnwritable(services);
        var before = services.Settings;

        var result = await services.ApplyTuningAsync(DohProvider.Quad9, new TuneCandidate(new HelloSplit(SplitMode.MidSni, true), 10));

        Assert.False(result.Success);
        Assert.Contains("settings.json", result.Message, StringComparison.Ordinal);
        Assert.Same(before, services.Settings);
    }

    [Fact]
    public async Task Apply_tuning_through_daemon_keeps_success_when_app_copy_cannot_be_saved()
    {
        var controller = new SelectionOnlyController { TuningResult = new TuningApplyResult(true, null) };
        await using var services = new AppServices(_app.Paths, _ => controller, NullLoggerFactory.Instance);
        services.Settings = services.Settings;
        MakeSettingsUnwritable(services);
        var candidate = new TuneCandidate(new HelloSplit(SplitMode.MidSni, true), 10);

        var result = await services.ApplyTuningAsync(DohProvider.Quad9, candidate);

        Assert.True(result.Success);
        Assert.Equal(DohProvider.Quad9, services.Settings.EffectiveDoh());
        Assert.Equal(candidate, services.Settings.CurrentCandidate());
    }

    /// <summary>D1 áp nóng: 5 → 15 ms trong lúc daemon đang trả lời lần áp 5; câu trả lời đến muộn không được ghi 5 đè 15.</summary>
    [Fact]
    public async Task Live_tuning_through_daemon_does_not_write_back_over_a_newer_edit()
    {
        var answer = new TaskCompletionSource<TuningApplyResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var controller = new SelectionOnlyController { PendingTuning = answer.Task };
        await using var services = new AppServices(_app.Paths, _ => controller, NullLoggerFactory.Instance);
        services.Settings = services.Settings with { SplitDelayMs = 5 };
        var sent = services.Settings.CurrentCandidate();

        var apply = services.ApplySavedTuningAsync();
        services.Settings = services.Settings with { SplitDelayMs = 15 };
        answer.SetResult(new TuningApplyResult(true, null));

        Assert.True((await apply).Success);
        Assert.Equal(sent, controller.AppliedCandidate);
        Assert.Equal(15, services.Settings.SplitDelayMs);
        Assert.Equal(15, new JsonFileSettingsStore(services.Paths.SettingsFile).Load().SplitDelayMs);
    }

    /// <summary>Áp nóng không ghi settings.json (đã lưu lúc chỉnh), nên file không ghi được cũng không làm lần áp lỗi.</summary>
    [Fact]
    public async Task Live_tuning_locally_does_not_write_settings()
    {
        await using var services = new AppServices(_app.Paths, _app.Configurator, NullLoggerFactory.Instance);
        services.Settings = services.Settings with { SplitDelayMs = 12 };
        MakeSettingsUnwritable(services);

        var result = await services.ApplySavedTuningAsync();

        Assert.True(result.Success);
        Assert.Equal(12, services.Settings.SplitDelayMs);
    }

    /// <summary>macOS: gỡ dịch vụ nền qua osascript xong thì thoát không gửi disable-all tới daemon đã gỡ (không hiện "không chắc").</summary>
    [Fact]
    public async Task Shutdown_after_the_service_was_removed_does_not_contact_it()
    {
        var controller = new SelectionOnlyController();
        await using var services = new AppServices(_app.Paths, _ => controller, NullLoggerFactory.Instance);

        services.MarkServiceRemoved();

        Assert.Equal(0, await services.ShutdownAsync(ShutdownReason.UserQuit));
        Assert.Equal(0, controller.Shutdowns);
    }

    /// <summary>
    /// macOS, review I2: picking "Tự nhập" before a server is saved must not send Custom (the service refuses it and an
    /// error shows). The service gets Cloudflare, the chain AppSettings.DohServers falls back to, as on Windows.
    /// </summary>
    [Fact]
    public async Task Live_tuning_through_daemon_sends_the_fallback_while_custom_has_no_usable_server()
    {
        var controller = new SelectionOnlyController { TuningResult = new TuningApplyResult(true, null) };
        await using var services = new AppServices(_app.Paths, _ => controller, NullLoggerFactory.Instance);
        services.Settings = services.Settings.WithDoh(DohProvider.Google);
        services.Settings = services.Settings.WithDoh(DohProvider.Custom) with { CustomDoh = new CustomDoh { Endpoint = "https://doh.example/dns-query" } };

        var result = await services.ApplySavedTuningAsync();

        Assert.True(result.Success);
        Assert.Equal(DohProvider.Cloudflare, controller.AppliedDoh);
        Assert.Equal(DohProvider.Custom, services.Settings.EffectiveDoh()); // the app keeps the user's choice
    }

    [Fact]
    public async Task Live_tuning_through_daemon_sends_custom_once_a_usable_server_is_saved()
    {
        var controller = new SelectionOnlyController { TuningResult = new TuningApplyResult(true, null) };
        await using var services = new AppServices(_app.Paths, _ => controller, NullLoggerFactory.Instance);
        services.Settings = services.Settings.WithDoh(DohProvider.Custom) with
        {
            CustomDoh = new CustomDoh { Endpoint = "https://doh.example/dns-query", ManualAddresses = ["192.0.2.1"] },
        };

        await services.ApplySavedTuningAsync();

        Assert.Equal(DohProvider.Custom, controller.AppliedDoh);
    }

    private static readonly CustomDoh ServerA = new() { Endpoint = "https://a.example/dns-query", ResolvedAddresses = ["192.0.2.1"] };

    /// <summary>Review I3: a re-resolve of A that ends after the user saved B must not push A to the owner.</summary>
    [Fact]
    public async Task Re_resolve_drops_its_result_when_the_user_saved_another_server_meanwhile()
    {
        var controller = new SelectionOnlyController();
        await using var services = new AppServices(_app.Paths, _ => controller, NullLoggerFactory.Instance);
        services.Settings = services.Settings with { CustomDoh = ServerA };
        var serverB = new CustomDoh { Endpoint = "https://b.example/dns-query", ResolvedAddresses = ["192.0.2.2"] };

        var resolved = await services.RefreshCustomDohAsync(TimeSpan.FromSeconds(5), CancellationToken.None, (custom, _) =>
        {
            services.Settings = services.Settings with { CustomDoh = serverB }; // Save of B finished first
            return Task.FromResult(custom with { ResolvedAddresses = ["198.51.100.1"] });
        });

        Assert.Null(resolved);
        Assert.Empty(controller.StoredCustomDoh);
        Assert.Same(serverB, services.Settings.CustomDoh);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Re_resolve_pushes_new_addresses_while_the_server_is_unchanged(bool onlyResolvedAddressesChanged)
    {
        var controller = new SelectionOnlyController();
        await using var services = new AppServices(_app.Paths, _ => controller, NullLoggerFactory.Instance);
        services.Settings = services.Settings with { CustomDoh = ServerA };

        var resolved = await services.RefreshCustomDohAsync(TimeSpan.FromSeconds(5), CancellationToken.None, (custom, _) =>
        {
            // Measure wrote other resolved addresses for the same URL: still the same server.
            if (onlyResolvedAddressesChanged) services.Settings = services.Settings with { CustomDoh = custom with { ResolvedAddresses = ["203.0.113.9"] } };
            return Task.FromResult(custom with { ResolvedAddresses = ["198.51.100.1"] });
        });

        Assert.Equal(["198.51.100.1"], resolved!.ResolvedAddresses);
        Assert.Single(controller.StoredCustomDoh);
    }

    [Fact]
    public async Task Re_resolve_sends_the_server_it_started_from_as_expected()
    {
        var controller = new SelectionOnlyController();
        await using var services = new AppServices(_app.Paths, _ => controller, NullLoggerFactory.Instance);
        services.Settings = services.Settings with { CustomDoh = ServerA };

        await services.RefreshCustomDohAsync(TimeSpan.FromSeconds(5), CancellationToken.None,
            (custom, _) => Task.FromResult(custom with { ResolvedAddresses = ["198.51.100.1"] }));

        Assert.Same(ServerA, Assert.Single(controller.ExpectedCustomDoh));
    }

    [Fact]
    public async Task Save_sends_no_expected_server()
    {
        var controller = new SelectionOnlyController();
        await using var services = new AppServices(_app.Paths, _ => controller, NullLoggerFactory.Instance);
        services.Settings = services.Settings with { CustomDoh = ServerA };

        await services.SetCustomDohAsync(ServerA with { Endpoint = "https://b.example/dns-query" });

        Assert.Null(Assert.Single(controller.ExpectedCustomDoh));
    }

    [Fact]
    public async Task Re_resolve_treats_a_changed_server_refusal_as_not_re_resolved()
    {
        var controller = new SelectionOnlyController { ServerChanged = true };
        await using var services = new AppServices(_app.Paths, _ => controller, NullLoggerFactory.Instance);
        services.Settings = services.Settings with { CustomDoh = ServerA };

        var resolved = await services.RefreshCustomDohAsync(TimeSpan.FromSeconds(5), CancellationToken.None,
            (custom, _) => Task.FromResult(custom with { ResolvedAddresses = ["198.51.100.1"] }));

        Assert.Null(resolved);
        Assert.Same(ServerA, services.Settings.CustomDoh);
    }

    [Fact]
    public void Live_doh_on_windows_sends_custom_unchanged()
    {
        var settings = new AppSettings().WithDoh(DohProvider.Custom);

        Assert.Equal(DohProvider.Custom, AppServices.LiveDoh(settings, ControllerAvailability.Local));
        Assert.Equal(DohProvider.Cloudflare, AppServices.LiveDoh(settings, ControllerAvailability.DaemonRunning));
    }

    [Fact]
    public void Tune_choices_include_a_usable_custom_doh_on_every_platform()
    {
        var custom = new CustomDoh { Endpoint = "https://doh.example/dns-query", ManualAddresses = ["192.0.2.1"] };

        Assert.Contains(AppServices.TuneChoices(custom), c => c.Provider == DohProvider.Custom);
        Assert.DoesNotContain(AppServices.TuneChoices(null), c => c.Provider == DohProvider.Custom);
        Assert.DoesNotContain(AppServices.TuneChoices(new CustomDoh { Endpoint = "https://doh.example/dns-query" }), c => c.Provider == DohProvider.Custom);
    }

    /// <summary>Chỉ trả lựa chọn tên miền; các lệnh khác không dùng tới trong test này.</summary>
    private sealed class SelectionOnlyController : IFeatureController
    {
        public DomainSelection? Selection { get; set; }

        public event EventHandler<FeatureStoppedEventArgs>? FeatureStopped { add { } remove { } }

        public ControllerAvailability Availability => ControllerAvailability.DaemonRunning;

        public FeatureStatus Status { get; } = new(false, false, false, null, 0);

        public LunaDns.Core.Journal.RollbackResult StartupRollback { get; } = new(0, []);

        public int? JournalEntries => 0;

        public bool ServiceOutdated => false;

        public Task<DomainSelection?> GetDomainsAsync() => Task.FromResult(Selection);

        public Task<DomainApplyResult> ApplyDomainsAsync(DomainSelection selection) => throw new NotSupportedException();

        public Task<TuningState?> GetTuningAsync() => Task.FromResult<TuningState?>(null);

        public TuningApplyResult? TuningResult { get; set; }

        /// <summary>Câu trả lời đến sau (giả lập daemon đang xử lý).</summary>
        public Task<TuningApplyResult>? PendingTuning { get; set; }

        public TuneCandidate? AppliedCandidate { get; private set; }

        public DohProvider? AppliedDoh { get; private set; }

        public Task<TuningApplyResult> ApplyTuningAsync(DohProvider doh, TuneCandidate candidate, Action? restore = null)
        {
            AppliedCandidate = candidate;
            AppliedDoh = doh;
            return PendingTuning ?? (TuningResult is { } result ? Task.FromResult(result) : throw new NotSupportedException());
        }

        public List<CustomDoh> StoredCustomDoh { get; } = [];

        public List<CustomDoh?> ExpectedCustomDoh { get; } = [];

        /// <summary>Simulates the service refusing because its server is no longer the expected one.</summary>
        public bool ServerChanged { get; set; }

        public Task<CustomDohApplyResult> SetCustomDohAsync(CustomDoh custom, CustomDoh? expected = null)
        {
            StoredCustomDoh.Add(custom);
            ExpectedCustomDoh.Add(expected);
            return Task.FromResult(ServerChanged
                ? new CustomDohApplyResult(false, null, custom, ServerChanged: true)
                : new CustomDohApplyResult(true, null, custom));
        }

        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<FeatureResult> EnableAsync(Feature feature, bool allowProxyOverride = false) => throw new NotSupportedException();

        public Task<FeatureResult> DisableAsync(Feature feature) => throw new NotSupportedException();

        public Task<DisableAllResult> DisableAllAsync() => throw new NotSupportedException();

        public Task<DomainListState?> GetDomainListAsync() => Task.FromResult<DomainListState?>(DomainListState.Empty(true));

        public Task<DomainListOfferResult> OfferDomainListAsync(byte[] file) => Task.FromResult(new DomainListOfferResult(DomainListOutcome.Accepted));

        public Task<DomainListOfferResult> SetDomainListEnabledAsync(bool enabled) => Task.FromResult(new DomainListOfferResult(DomainListOutcome.Accepted));

        public ResumeState? Resume => null;

        public Task ResumeAsync() => Task.CompletedTask;

        public Task<string?> SetAutoResumeAsync(bool enabled) => Task.FromResult<string?>(null);

        public int Shutdowns { get; private set; }

        /// <summary>Như daemon đã gỡ: không trả lời được, nên kết quả là "không chắc đã khôi phục".</summary>
        public Task<int> ShutdownAsync(ShutdownReason reason)
        {
            Shutdowns++;
            return Task.FromResult(ShutdownOutcome.Unknown);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
