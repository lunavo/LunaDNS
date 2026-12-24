using LunaDns.App.Updates;
using LunaDns.App.ViewModels;

namespace LunaDns.App.Tests;

public sealed class UpdateBannerViewModelTests
{
    private const string Url = "https://github.com/o/r/releases/tag/v0.9.1";

    private readonly FakeShell _shell = new();
    private readonly List<Exception> _errors = [];

    private string? _skipped;

    private UpdateBannerViewModel Create() =>
        new(_shell, new Version(0, 9, 0, 0), _errors.Add, () => _skipped, v => _skipped = v);

    private static UpdateCheckResult Newer() => new(UpdateStatus.NewerAvailable, new Version(0, 9, 1), Url);

    [Fact]
    public void Registers_in_BannerQueue_and_leaves_it_when_dismissed_or_skipped()
    {
        var queue = new BannerQueue();
        var banner = new UpdateBannerViewModel(_shell, new Version(0, 9, 0, 0), _errors.Add, () => _skipped, v => _skipped = v, queue);

        banner.Show(Newer());
        Assert.Equal(BannerKind.Update, queue.Current!.Kind);
        Assert.Equal(banner.Text, queue.Current.Text);

        banner.DismissCommand.Execute(null);
        Assert.Null(queue.Current);

        banner.Show(Newer());
        banner.SkipCommand.Execute(null);
        Assert.Null(queue.Current);
    }

    [Fact]
    public void Hidden_until_shown()
    {
        var banner = Create();

        Assert.False(banner.IsVisible);
        Assert.Equal(string.Empty, banner.Text);
    }

    [Fact]
    public void Newer_version_shows_text_with_both_versions()
    {
        var banner = Create();
        var changed = new List<string?>();
        banner.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        banner.Show(Newer());

        Assert.True(banner.IsVisible);
        Assert.Equal("Đã có LunaDNS 0.9.1 (bạn đang dùng 0.9.0).", banner.Text);
        Assert.Contains(nameof(UpdateBannerViewModel.IsVisible), changed);
        Assert.Contains(nameof(UpdateBannerViewModel.Text), changed);
    }

    [Fact]
    public void Up_to_date_and_failure_do_not_show_and_failure_does_not_hide()
    {
        var banner = Create();
        banner.Show(new UpdateCheckResult(UpdateStatus.UpToDate, null, null));
        banner.Show(UpdateCheckResult.Failed);
        Assert.False(banner.IsVisible);

        banner.Show(Newer());
        banner.Show(UpdateCheckResult.Failed);
        Assert.True(banner.IsVisible);
    }

    /// <summary>0.17 spec 4.3: the index was rolled back, so the shown version is withdrawn.</summary>
    [Fact]
    public void Up_to_date_after_newer_hides_the_banner()
    {
        var queue = new BannerQueue();
        var banner = new UpdateBannerViewModel(_shell, new Version(0, 9, 0, 0), _errors.Add, () => _skipped, v => _skipped = v, queue);
        banner.Show(Newer());

        banner.Show(new UpdateCheckResult(UpdateStatus.UpToDate, new Version(0, 9, 0), null), respectSkip: true);

        Assert.False(banner.IsVisible);
        Assert.Null(queue.Current);
        Assert.Null(_skipped); // withdrawn, not skipped: a later newer version still shows
    }

    [Fact]
    public async Task Up_to_date_during_a_download_cancels_it_and_installs_nothing()
    {
        var started = new TaskCompletionSource();
        var banner = new UpdateBannerViewModel(_shell, new Version(0, 9, 0, 0), _errors.Add, () => _skipped, v => _skipped = v, null,
            async (v, p, ct) =>
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return new DownloadResult(DownloadOutcome.Network);
            }, _installer, _prompts);
        banner.Show(Newer());
        var install = banner.OpenCommand.ExecuteAsync();
        await started.Task;

        banner.Show(new UpdateCheckResult(UpdateStatus.UpToDate, new Version(0, 9, 0), null));
        await install.WaitAsync(TimeSpan.FromSeconds(10)); // without the cancel the download never ends: fail, do not hang

        Assert.False(banner.IsVisible);
        Assert.False(banner.IsBusy);
        Assert.Null(_installer.Installed);
        Assert.Null(banner.Status);
    }

    [Fact]
    public void Open_opens_release_page_and_keeps_banner()
    {
        var banner = Create();
        banner.Show(Newer());

        banner.OpenCommand.Execute(null);

        Assert.Equal([Url], _shell.Urls);
        Assert.True(banner.IsVisible);
        Assert.Empty(_errors);
    }

    [Fact]
    public void Dismiss_hides_and_manual_check_can_show_again()
    {
        var banner = Create();
        banner.Show(Newer());

        banner.DismissCommand.Execute(null);
        Assert.False(banner.IsVisible);

        banner.Show(Newer());
        Assert.True(banner.IsVisible);
    }

    [Fact]
    public void ReleaseNotes_opens_release_page_and_keeps_banner()
    {
        var banner = Create();
        banner.Show(Newer());

        banner.ReleaseNotesCommand.Execute(null);

        Assert.Equal([Url], _shell.Urls);
        Assert.True(banner.IsVisible);
    }

    [Fact]
    public void Skip_hides_banner_and_remembers_the_version()
    {
        var banner = Create();
        banner.Show(Newer());

        banner.SkipCommand.Execute(null);

        Assert.False(banner.IsVisible);
        Assert.Equal("0.9.1", _skipped);
    }

    [Fact]
    public void Skipped_version_stays_hidden_on_silent_check_but_a_newer_one_shows()
    {
        _skipped = "0.9.1";
        var banner = Create();

        banner.Show(Newer(), respectSkip: true);
        Assert.False(banner.IsVisible);

        banner.Show(new UpdateCheckResult(UpdateStatus.NewerAvailable, new Version(0, 9, 2), Url), respectSkip: true);
        Assert.True(banner.IsVisible);
    }

    [Fact]
    public void Manual_check_shows_even_a_skipped_version()
    {
        _skipped = "0.9.1";
        var banner = Create();

        banner.Show(Newer());

        Assert.True(banner.IsVisible);
    }

    private readonly FakePrompts _prompts = new();
    private readonly FakeInstaller _installer = new();
    private DownloadResult _download = new(DownloadOutcome.Network);
    private readonly List<Version> _downloads = [];

    private UpdateBannerViewModel CreateSelf() =>
        new(_shell, new Version(0, 9, 0, 0), _errors.Add, () => _skipped, v => _skipped = v, null,
            (v, p, ct) => { _downloads.Add(v); p.Report(50); return Task.FromResult(_download); }, _installer, _prompts);

    [Fact]
    public void Button_text_depends_on_self_update()
    {
        Assert.Equal(Strings.UpdateDownloadButton, Create().PrimaryButtonText);
        Assert.Equal(Strings.UpdateInstallButton, CreateSelf().PrimaryButtonText);
    }

    [Fact]
    public async Task Declined_confirmation_downloads_nothing()
    {
        var banner = CreateSelf();
        banner.Show(Newer());
        _prompts.Answer = false;
        await banner.OpenCommand.ExecuteAsync();
        Assert.Empty(_downloads);
    }

    [Fact]
    public async Task Ready_update_goes_to_installer()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "s.exe");
        File.WriteAllText(path, "x");
        var update = new VerifiedUpdate(path, new Version(0, 9, 1), new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));
        _download = new(DownloadOutcome.Ready, update);
        var banner = CreateSelf();
        banner.Show(Newer());
        await banner.OpenCommand.ExecuteAsync();
        Assert.Equal([new Version(0, 9, 1)], _downloads);
        Assert.Same(update, _installer.Installed);
        update.Dispose();
    }

    [Fact]
    public async Task Mac_opened_shows_drag_hint()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "a.dmg");
        File.WriteAllText(path, "x");
        _download = new(DownloadOutcome.Ready, new VerifiedUpdate(path, new Version(0, 9, 1), new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)));
        _installer.Outcome = UpdateInstallOutcome.Opened;
        var banner = CreateSelf();
        banner.Show(Newer());
        await banner.OpenCommand.ExecuteAsync();
        Assert.Equal(Strings.UpdateMacDragHint, banner.Status);
        _installer.Installed!.Dispose();
    }

    /// <summary>0.15.2: NoPackage (vd. Windows ARM, manifest không có file cho máy này) không phải lỗi chữ ký.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task No_manifest_or_no_package_falls_back_to_release_page(bool noPackage)
    {
        _download = new(noPackage ? DownloadOutcome.NoPackage : DownloadOutcome.NoManifest);
        var banner = CreateSelf();
        banner.Show(Newer());
        await banner.OpenCommand.ExecuteAsync();
        Assert.Equal([Url], _shell.Urls);
        Assert.Null(banner.Status);
    }

    [Theory]
    [InlineData(3)] // Invalid
    [InlineData(4)] // HashMismatch; NoPackage (5) mở trang Release, xem No_manifest_or_no_package_falls_back_to_release_page
    public async Task Verification_failure_warns_and_installs_nothing(int outcome)
    {
        _download = new((DownloadOutcome)outcome);
        var banner = CreateSelf();
        banner.Show(Newer());
        await banner.OpenCommand.ExecuteAsync();
        Assert.Equal(Strings.Format(nameof(Strings.UpdateVerifyFailed), "0.9.1"), banner.Status);
        Assert.Null(_installer.Installed);
        Assert.Empty(_shell.Urls);
        Assert.False(banner.IsBusy);
    }

    [Fact]
    public async Task Network_failure_says_retry()
    {
        var banner = CreateSelf();
        banner.Show(Newer());
        await banner.OpenCommand.ExecuteAsync();
        Assert.Equal(Strings.UpdateDownloadFailed, banner.Status);
    }

    private sealed class FakePrompts : IUserPrompts
    {
        public bool Answer { get; set; } = true;
        public Task<bool> ConfirmAsync(string title, string message) => Task.FromResult(Answer);
        public Task InformAsync(string title, string message) => Task.CompletedTask;
        public Task ShowDomainListAsync(string title, IReadOnlyList<LunaDns.Core.Domains.CatalogEntry> entries, DateTimeOffset? issued) => throw new NotSupportedException();
        public Task<bool> EditCustomDomainsAsync(CustomDomainsViewModel vm) => throw new NotSupportedException();
    }

    private sealed class FakeInstaller : IUpdateInstaller
    {
        public VerifiedUpdate? Installed { get; private set; }
        public UpdateInstallOutcome Outcome { get; set; } = UpdateInstallOutcome.Quitting;
        public Task<UpdateInstallOutcome> InstallAsync(VerifiedUpdate update) { Installed = update; return Task.FromResult(Outcome); }
    }

    private sealed class FakeShell : ISystemShell
    {
        public List<string> Urls { get; } = [];

        public void OpenUrl(string url) => Urls.Add(url);

        public void StartProcess(string path) { }

        public void OpenFolder(string path) { }

        public void Reveal(string file) { }

        public List<string> Clipboard { get; } = [];

        public Task<bool> SetClipboardTextAsync(string text)
        {
            Clipboard.Add(text);
            return Task.FromResult(true);
        }
    }
}
