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
    public void Up_to_date_and_failure_do_not_show_or_hide()
    {
        var banner = Create();
        banner.Show(new UpdateCheckResult(UpdateStatus.UpToDate, null, null));
        banner.Show(UpdateCheckResult.Failed);
        Assert.False(banner.IsVisible);

        banner.Show(Newer());
        banner.Show(UpdateCheckResult.Failed);
        Assert.True(banner.IsVisible);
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

    private sealed class FakeShell : ISystemShell
    {
        public List<string> Urls { get; } = [];

        public void OpenUrl(string url) => Urls.Add(url);

        public void StartProcess(string path) { }

        public void OpenFolder(string path) { }

        public void Reveal(string file) { }
    }
}
