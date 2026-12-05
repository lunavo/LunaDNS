using System.Xml.Linq;

namespace LunaDns.App.Tests;

public sealed class LaunchAgentPlistTests
{
    private const string Binary = "/Applications/LunaDNS.app/Contents/MacOS/LunaDNS";

    [Fact]
    public void Plist_runs_the_binary_minimized_at_load()
    {
        var dict = XDocument.Parse(LaunchAgentPlist.Build(Binary)).Root!.Element("dict")!;
        var pairs = dict.Elements().Chunk(2).ToDictionary(p => p[0].Value, p => p[1]);

        Assert.Equal("vn.lunavo.lunadns.app", pairs["Label"].Value);
        Assert.Equal("true", pairs["RunAtLoad"].Name.LocalName);
        Assert.Equal([Binary, "--minimized"], pairs["ProgramArguments"].Elements("string").Select(e => e.Value));
    }

    [Fact]
    public void Plist_escapes_special_characters_in_the_path()
    {
        var plist = LaunchAgentPlist.Build("/Apps/A&B <x>/LunaDNS");

        Assert.Equal("/Apps/A&B <x>/LunaDNS", LaunchAgentPlist.BinaryFrom(plist));
    }

    [Fact]
    public void Binary_round_trips_and_unreadable_plist_is_null()
    {
        Assert.Equal(Binary, LaunchAgentPlist.BinaryFrom(LaunchAgentPlist.Build(Binary)));
        Assert.Null(LaunchAgentPlist.BinaryFrom("garbage"));
        Assert.Null(LaunchAgentPlist.BinaryFrom("<plist version=\"1.0\"><dict/></plist>"));
    }

    [Fact]
    public void File_autostart_writes_reads_and_removes_the_plist_without_root()
    {
        using var temp = new TempDirectory();
        var plist = Path.Combine(temp.Path, "LaunchAgents", "vn.lunavo.lunadns.app.plist");
        var autostart = new LaunchAgentAutostart(plist, Binary);

        Assert.Equal(AutostartState.Off, autostart.Get());
        autostart.Enable();
        Assert.Equal(AutostartState.On, autostart.Get());
        Assert.Equal(Binary, LaunchAgentPlist.BinaryFrom(File.ReadAllText(plist)));
        autostart.Disable();
        Assert.False(File.Exists(plist));
        autostart.Disable(); // không có thì không làm gì
        Assert.Equal(AutostartState.Off, autostart.Get());
    }

    [Fact]
    public void File_autostart_reports_stale_path_when_plist_points_elsewhere()
    {
        using var temp = new TempDirectory();
        var plist = Path.Combine(temp.Path, "a.plist");
        new LaunchAgentAutostart(plist, "/old/LunaDNS").Enable();
        var autostart = new LaunchAgentAutostart(plist, Binary);

        Assert.Equal(AutostartState.StalePath, autostart.Get());
        autostart.Enable();
        Assert.Equal(AutostartState.On, autostart.Get());
    }

    /// <summary>App Translocation / chạy thẳng từ DMG: đường dẫn sẽ mất sau khi khởi động lại, không ghi LaunchAgent trỏ vào đó.</summary>
    [Theory]
    [InlineData("/private/var/folders/xy/abc/T/AppTranslocation/1234-ABCD/d/LunaDNS.app/Contents/MacOS/LunaDNS")]
    [InlineData("/Volumes/LunaDNS/LunaDNS.app/Contents/MacOS/LunaDNS")]
    public void Transient_location_blocks_enable_with_a_hint(string binary)
    {
        using var temp = new TempDirectory();
        var plist = Path.Combine(temp.Path, "a.plist");
        var autostart = new LaunchAgentAutostart(plist, binary);

        Assert.Equal(Strings.AutostartMoveToApplications, ((IAutostart)autostart).EnableBlockedReason);
        Assert.Throws<InvalidOperationException>(autostart.Enable);
        Assert.False(File.Exists(plist));
    }

    [Theory]
    [InlineData(Binary)]
    [InlineData("/Users/luna/Applications/LunaDNS.app/Contents/MacOS/LunaDNS")]
    public void Installed_location_does_not_block_enable(string binary)
    {
        Assert.Null(((IAutostart)new LaunchAgentAutostart("/tmp/a.plist", binary)).EnableBlockedReason);
    }
}
