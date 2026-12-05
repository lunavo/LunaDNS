using LunaDns.App.ViewModels;
using LunaDns.Core.Hosts;

namespace LunaDns.App.Tests.ViewModels;

/// <summary>K5 (spec 2026-12-05): cảnh báo dòng hosts lạ đè tên miền đang định tuyến. Chỉ báo, không sửa file hosts.</summary>
public sealed class HostsWarningTests
{
    private static HostsOverrides Found(params string[] hosts) =>
        new(true, [.. hosts.Select((h, i) => new HostsOverride(h, $"10.0.0.{i + 1}"))]);

    [Fact]
    public void Nothing_to_say_without_lines_or_when_unreadable()
    {
        Assert.Null(HostsWarning.Text(null));
        Assert.Null(HostsWarning.Text(HostsOverrides.None));
        Assert.Null(HostsWarning.Text(HostsOverrides.Unreadable));
    }

    [Fact]
    public void Names_host_and_address_and_says_lunadns_does_not_edit_it()
    {
        var text = HostsWarning.Text(Found("steamcommunity.com"));

        Assert.NotNull(text);
        Assert.Contains("1 dòng", text, StringComparison.Ordinal);
        Assert.Contains("steamcommunity.com → 10.0.0.1", text, StringComparison.Ordinal);
        Assert.Contains("không sửa", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Lists_at_most_three_hosts()
    {
        var text = HostsWarning.Text(Found("a.com", "b.com", "c.com", "d.com"))!;

        Assert.Contains("4 dòng", text, StringComparison.Ordinal);
        Assert.Contains("c.com → 10.0.0.3, …", text, StringComparison.Ordinal);
        Assert.DoesNotContain("d.com", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Platform_reader_and_folder_exist()
    {
        Assert.NotNull(PlatformInfo.CreateHostsOverrideReader());
        Assert.False(string.IsNullOrEmpty(PlatformInfo.HostsFolder()));
        Assert.EndsWith("etc", PlatformInfo.HostsFolder(), StringComparison.OrdinalIgnoreCase);
    }
}
