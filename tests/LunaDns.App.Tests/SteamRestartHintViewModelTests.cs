using LunaDns.App.ViewModels;

namespace LunaDns.App.Tests;

public sealed class SteamRestartHintViewModelTests
{
    private sealed class FakeShell : ISystemShell
    {
        public List<string> Urls { get; } = [];

        public void OpenUrl(string url) => Urls.Add(url);

        public void StartProcess(string path) => throw new NotSupportedException();

        public void OpenFolder(string path) => throw new NotSupportedException();

        public void Reveal(string file) => throw new NotSupportedException();

        public List<string> Clipboard { get; } = [];

        public Task<bool> SetClipboardTextAsync(string text)
        {
            Clipboard.Add(text);
            return Task.FromResult(true);
        }
    }

    private readonly FakeShell _shell = new();
    private readonly BannerQueue _queue = new();
    private readonly List<Exception> _errors = [];
    private bool _flag;
    private int _saves;

    private SteamRestartHintViewModel Create() => new(_shell, _queue, () => _flag, () =>
    {
        _flag = true;
        _saves++;
    }, _errors.Add);

    [Fact]
    public void Seen_banner_saves_the_flag_once_and_stays_until_closed()
    {
        var hint = Create();
        hint.MarkSeen();
        Assert.Equal(0, _saves);

        hint.OnFeatureEnabled();
        hint.MarkSeen();
        hint.MarkSeen();

        Assert.True(hint.IsVisible);
        Assert.Equal(1, _saves);
        hint.DismissCommand.Execute(null);
        Assert.False(hint.IsVisible);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void Hidden_until_a_feature_is_enabled()
    {
        var hint = Create();

        Assert.False(hint.IsVisible);
        Assert.Null(_queue.Current);
    }

    [Fact]
    public void First_enable_queues_the_info_banner_without_opening_steam_or_saving()
    {
        var hint = Create();

        hint.OnFeatureEnabled();

        Assert.True(hint.IsVisible);
        Assert.Equal(BannerKind.SteamHint, _queue.Current!.Kind);
        Assert.Equal("Thoát hẳn Steam (khay Steam → Exit) rồi mở lại để Steam dùng đường mới.", _queue.Current.Text);
        Assert.Empty(_shell.Urls);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void Dismiss_clears_banner_and_sets_the_flag_once()
    {
        var hint = Create();
        hint.OnFeatureEnabled();

        hint.DismissCommand.Execute(null);
        hint.DismissCommand.Execute(null);

        Assert.False(hint.IsVisible);
        Assert.Null(_queue.Current);
        Assert.True(_flag);
        Assert.Equal(1, _saves);
        Assert.Empty(_shell.Urls);
    }

    [Fact]
    public void OpenSteam_opens_the_steam_url_and_sets_the_flag()
    {
        var hint = Create();
        hint.OnFeatureEnabled();

        hint.OpenSteamCommand.Execute(null);

        Assert.Equal(["steam://open/main"], _shell.Urls);
        Assert.Null(_queue.Current);
        Assert.True(_flag);
        Assert.Empty(_errors);
    }

    [Fact]
    public void Never_shows_again_after_the_flag_is_set()
    {
        _flag = true;
        var hint = Create();

        hint.OnFeatureEnabled();

        Assert.False(hint.IsVisible);
        Assert.Null(_queue.Current);
    }

    [Fact]
    public void Second_enable_while_visible_does_not_requeue_after_dismiss_in_same_session()
    {
        var hint = Create();
        hint.OnFeatureEnabled();
        hint.DismissCommand.Execute(null);

        hint.OnFeatureEnabled();

        Assert.Null(_queue.Current);
    }
}
