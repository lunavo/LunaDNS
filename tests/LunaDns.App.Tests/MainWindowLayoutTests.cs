using System.Xml.Linq;

namespace LunaDns.App.Tests;

/// <summary>
/// Spec D5 + L1 (2026-12-06): Màn chính chỉ còn Kiểm tra → Trạng thái và nút Tắt hết; các mục cài đặt dời sang trang Cài đặt
/// cùng cửa sổ. Đọc axaml như XML, không cần Avalonia.
/// </summary>
public sealed class MainWindowLayoutTests
{
    private static List<XElement> Load(string file) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Layout", file)).Descendants().ToList();

    private static readonly List<XElement> Window = Load("MainWindow.axaml");
    private static readonly List<XElement> Home = Load("HomeView.axaml");
    private static readonly List<XElement> Settings = Load("SettingsView.axaml");
    private static readonly List<XElement> Banners = Load("BannersView.axaml");

    private static List<XElement> View(string name) => name switch
    {
        "Window" => Window,
        "Home" => Home,
        "Settings" => Settings,
        "Banners" => Banners,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private static int Find(List<XElement> elements, string text) =>
        elements.FindIndex(e => e.Attributes().Any(a => a.Value.Contains(text, StringComparison.Ordinal)));

    private static int IndexOf(string view, string text)
    {
        var index = Find(View(view), text);
        Assert.True(index >= 0, $"Không thấy {text} trong {view}");
        return index;
    }

    private static int ElementIndex(string view, string localName)
    {
        var index = View(view).FindIndex(e => e.Name.LocalName == localName);
        Assert.True(index >= 0, $"Không thấy <{localName}> trong {view}");
        return index;
    }

    private static int Zone(string view, string key) => IndexOf(view, $"Strings.{key}}}");

    private static bool Contains(string view, string text) => Find(View(view), text) >= 0;

    [Fact]
    public void Window_switches_between_home_and_settings()
    {
        Assert.Equal("{Binding IsHomePage}", Window[ElementIndex("Window", "HomeView")].Attribute("IsVisible")?.Value);
        Assert.Equal("{Binding IsSettingsPage}", Window[ElementIndex("Window", "SettingsView")].Attribute("IsVisible")?.Value);
    }

    [Fact]
    public void Home_zones_are_in_order() => Assert.True(Zone("Home", "ZoneCheck") < Zone("Home", "ZoneStatus"));

    [Fact]
    public void Settings_sections_are_in_order()
    {
        Assert.True(IndexOf("Settings", "{Binding BackCommand}") < IndexOf("Settings", "{Binding HasAdvancedSettings}"));
        Assert.True(IndexOf("Settings", "{Binding HasAdvancedSettings}") < Zone("Settings", "ZoneAutomatic"));
        Assert.True(Zone("Settings", "ZoneAutomatic") < Zone("Settings", "ZoneUpdate"));
        Assert.True(Zone("Settings", "ZoneUpdate") < Zone("Settings", "ZoneCleanup"));
        Assert.True(Zone("Settings", "ZoneCleanup") < Zone("Settings", "ZoneDiagnostics"));
    }

    /// <summary>Banner (K3) và thông báo kết quả (Kiểm tra cập nhật, Chẩn đoán…) phải thấy được ở cả hai trang.</summary>
    [Theory]
    [InlineData("Home", "{Binding OpenSettingsCommand}", "ZoneCheck")]
    [InlineData("Settings", "{Binding BackCommand}", "ZoneAutomatic")]
    public void Banners_sit_under_the_header_on_both_pages(string view, string header, string firstZone)
    {
        var banners = ElementIndex(view, "BannersView");

        Assert.True(IndexOf(view, header) < banners, $"{view}: banner phải nằm dưới header");
        Assert.True(banners < Zone(view, firstZone), $"{view}: banner phải nằm trên {firstZone}");
    }

    [Theory]
    [InlineData("{Binding ShowServiceSetup}")]
    [InlineData("{Binding ShowResumeBanner}")]
    [InlineData("{Binding ShowNetworkBlockedBanner}")]
    [InlineData("{Binding ShowNetworkNeedsFeaturesBanner}")]
    [InlineData("{Binding EnableNeededCommand}")]
    [InlineData("{Binding ShowMessageBanner}")]
    [InlineData("{Binding ShowUpdateBanner}")]
    [InlineData("{Binding UpdateBanner.ReleaseNotesCommand}")]
    [InlineData("{Binding HasOverflow}")]
    public void Banner_lives_in_the_shared_banner_view(string binding)
    {
        Assert.True(Contains("Banners", binding), $"{binding} phải nằm trong BannersView");
        Assert.False(Contains("Home", binding) || Contains("Settings", binding), $"{binding} không được lặp lại ở trang");
    }

    [Theory]
    [InlineData("Home", "{Binding CheckCommand}", "ZoneCheck", "ZoneStatus")]
    [InlineData("Home", "{Binding VerdictActionCommand}", "ZoneCheck", "ZoneStatus")] // K2: nút chính của thẻ Kết luận (Dừng dò cũng ở đây)
    [InlineData("Home", "{Binding StillStuckItems}", "ZoneCheck", "ZoneStatus")]
    [InlineData("Home", "{Binding RetuneFailureText}", "ZoneCheck", "ZoneStatus")] // 0.16: lý do tự dò lại + nút Dò lại ở thẻ Kết luận
    [InlineData("Home", "{Binding ProbeLines}", "ZoneCheck", "ZoneStatus")]
    [InlineData("Home", "{Binding Diagnostics.OpenLogFolderCommand}", "ZoneCheck", "ZoneStatus")] // menu "…" của thẻ Kết luận
    [InlineData("Home", "{Binding Diagnostics.DiagnosticsCommand}", "ZoneCheck", "ZoneStatus")]
    [InlineData("Home", "{Binding NetworkLine}", "ZoneStatus", null)]
    [InlineData("Home", "{Binding Features}", "ZoneStatus", null)]
    [InlineData("Home", "{Binding DomainGroups}", "ZoneStatus", null)]
    [InlineData("Home", "{Binding DisableAllCommand}", "ZoneStatus", null)]
    [InlineData("Settings", "{Binding ToggleAutoResumeCommand}", "ZoneAutomatic", "ZoneUpdate")]
    [InlineData("Settings", "{Binding ToggleRememberPerNetworkCommand}", "ZoneAutomatic", "ZoneUpdate")]
    [InlineData("Settings", "{Binding SavedNetworks}", "ZoneAutomatic", "ZoneUpdate")]
    [InlineData("Settings", "{Binding VersionText}", "ZoneUpdate", "ZoneCleanup")]
    [InlineData("Settings", "{Binding CheckUpdateCommand}", "ZoneUpdate", "ZoneCleanup")]
    [InlineData("Settings", "{Binding DomainList.ToggleCommand}", "ZoneUpdate", "ZoneCleanup")]
    [InlineData("Settings", "{Binding Autostart.ToggleCommand}", "ZoneAutomatic", "ZoneUpdate")]
    [InlineData("Settings", "{Binding UninstallAppCommand}", "ZoneCleanup", "ZoneDiagnostics")]
    [InlineData("Settings", "{Binding ClearNetworkProfilesCommand}", "ZoneCleanup", "ZoneDiagnostics")]
    [InlineData("Settings", "Strings.UninstallHint}", "ZoneCleanup", "ZoneDiagnostics")]
    [InlineData("Settings", "{Binding Diagnostics.DiagnosticsCommand}", "ZoneDiagnostics", null)]
    [InlineData("Settings", "{Binding Diagnostics.OpenLogFolderCommand}", "ZoneDiagnostics", null)]
    [InlineData("Settings", "{Binding Diagnostics.CopySummaryCommand}", "ZoneDiagnostics", null)]
    public void Control_sits_in_its_zone(string view, string binding, string zone, string? nextZone)
    {
        var index = IndexOf(view, binding);

        Assert.True(index > Zone(view, zone), $"{view}: {binding} phải nằm sau {zone}");
        if (nextZone is not null) Assert.True(index < Zone(view, nextZone), $"{view}: {binding} phải nằm trước {nextZone}");
    }

    /// <summary>Tắt hết &amp; khôi phục luôn thấy: nằm ngoài vùng cuộn của Màn chính.</summary>
    [Fact]
    public void Disable_all_stays_outside_the_home_scroll()
    {
        var button = Home[IndexOf("Home", "{Binding DisableAllCommand}")];

        Assert.DoesNotContain(button.Ancestors(), a => a.Name.LocalName == "ScrollViewer");
        Assert.False(Contains("Settings", "{Binding DisableAllCommand}"));
    }

    [Fact]
    public void Gear_in_home_header_uses_the_settings_icon()
    {
        var gear = Home[IndexOf("Home", "{Binding OpenSettingsCommand}")];

        Assert.True(IndexOf("Home", "{Binding OpenSettingsCommand}") < Zone("Home", "ZoneCheck"));
        Assert.Contains(gear.Descendants(), e => e.Attributes().Any(a => a.Value.Contains("Icon.Settings", StringComparison.Ordinal)));
        Assert.Contains(gear.Attributes(), a => a.Value.Contains("Strings.SettingsTitle}", StringComparison.Ordinal));
    }

    /// <summary>Các mục đã dời sang Cài đặt không còn ở Màn chính.</summary>
    [Theory]
    [InlineData("{Binding HasAdvancedSettings}")]
    [InlineData("{Binding ToggleAutoResumeCommand}")]
    [InlineData("{Binding ToggleRememberPerNetworkCommand}")]
    [InlineData("{Binding SavedNetworks}")]
    [InlineData("{Binding VersionText}")]
    [InlineData("{Binding CheckUpdateCommand}")]
    [InlineData("{Binding DomainList.ToggleCommand}")]
    [InlineData("{Binding Autostart.ToggleCommand}")]
    [InlineData("{Binding UninstallAppCommand}")]
    [InlineData("{Binding ClearNetworkProfilesCommand}")]
    [InlineData("Strings.ZoneUpdate}")]
    [InlineData("Strings.ZoneCleanup}")]
    public void Settings_items_left_home(string binding) => Assert.False(Contains("Home", binding), $"{binding} phải nằm ở trang Cài đặt");

    [Theory]
    [InlineData("Window")]
    [InlineData("Home")]
    [InlineData("Settings")]
    [InlineData("Banners")]
    public void Check_card_title_is_gone(string view) => Assert.False(Contains(view, "CheckSectionTitle"));

    /// <summary>K2: viên trạng thái ở header đã thay bằng thẻ Kết luận; icon khay vẫn theo Overall (không nằm trong axaml).</summary>
    [Theory]
    [InlineData("Window")]
    [InlineData("Home")]
    [InlineData("Settings")]
    [InlineData("Banners")]
    public void Header_status_pill_is_gone(string view) => Assert.False(Contains(view, "Overall."));
}
