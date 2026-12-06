using LunaDns.App.ViewModels;

namespace LunaDns.App.Tests.ViewModels;

/// <summary>L1 (spec 2026-12-06): cửa sổ chính có hai trang, Màn chính và Cài đặt; Esc trên Cài đặt = Quay lại.</summary>
public sealed class PageNavigatorTests
{
    [Fact]
    public void Starts_on_home()
    {
        var pages = new PageNavigator();

        Assert.Equal(AppPage.Home, pages.Page);
        Assert.True(pages.IsHome);
        Assert.False(pages.IsSettings);
    }

    [Fact]
    public void Open_settings_then_back_returns_home()
    {
        var pages = new PageNavigator();

        pages.OpenSettings();
        Assert.Equal(AppPage.Settings, pages.Page);
        Assert.True(pages.IsSettings);
        Assert.False(pages.IsHome);

        pages.Back();
        Assert.Equal(AppPage.Home, pages.Page);
    }

    [Fact]
    public void Page_change_notifies_page_and_both_flags_once()
    {
        var pages = new PageNavigator();
        var changed = new List<string?>();
        pages.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        pages.OpenSettings();
        pages.OpenSettings();

        Assert.Equal([nameof(PageNavigator.Page), nameof(PageNavigator.IsHome), nameof(PageNavigator.IsSettings)], changed);
    }

    [Fact]
    public void Escape_on_settings_goes_back_and_is_consumed()
    {
        var pages = new PageNavigator();
        pages.OpenSettings();

        Assert.True(pages.HandleEscape());
        Assert.Equal(AppPage.Home, pages.Page);
    }

    [Fact]
    public void Escape_on_home_is_left_to_others()
    {
        var pages = new PageNavigator();

        Assert.False(pages.HandleEscape());
        Assert.Equal(AppPage.Home, pages.Page);
    }

    [Fact]
    public void Back_on_home_stays_home_without_noise()
    {
        var pages = new PageNavigator();
        var changed = 0;
        pages.PropertyChanged += (_, _) => changed++;

        pages.Back();

        Assert.Equal(AppPage.Home, pages.Page);
        Assert.Equal(0, changed);
    }
}
