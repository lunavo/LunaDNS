namespace LunaDns.App.Tests;

/// <summary>Spec đợt rà soát 29/11, mục Khay: mô hình menu khay dựng theo trạng thái, không phụ thuộc Avalonia.</summary>
public sealed class TrayMenuModelTests
{
    private static TrayMenuState State(bool dns = false, bool sni = false, bool canToggle = true, bool canDisableAll = false) =>
        new(dns, sni, canToggle, canToggle, canDisableAll, CanCheckUpdate: true);

    [Fact]
    public void Entries_follow_the_spec_order()
    {
        var entries = TrayMenuModel.Build(State());

        Assert.Equal(
            [TrayAction.None, TrayAction.ToggleDns, TrayAction.ToggleSni, TrayAction.Separator, TrayAction.Open, TrayAction.CheckUpdate,
                TrayAction.Separator, TrayAction.DisableAll, TrayAction.Quit],
            entries.Select(e => e.Action));
        Assert.Equal(
            ["DNS: tắt · Proxy SNI: tắt", "Định tuyến DNS", "Proxy SNI", "", "Mở LunaDNS", "Kiểm tra cập nhật", "", "Tắt hết & khôi phục", "Thoát & khôi phục"],
            entries.Select(e => e.Text));
    }

    [Fact]
    public void Status_line_is_not_clickable_and_reports_both_switches()
    {
        var status = TrayMenuModel.Build(State(dns: true, sni: false))[0];

        Assert.Equal("DNS: bật · Proxy SNI: tắt", status.Text);
        Assert.False(status.Enabled);
        Assert.Equal("DNS: tắt · Proxy SNI: bật", TrayMenuModel.Build(State(dns: false, sni: true))[0].Text);
    }

    [Fact]
    public void Feature_entries_are_checkmarks_that_mirror_the_status()
    {
        var entries = TrayMenuModel.Build(State(dns: true, sni: false));

        Assert.True(entries[1].Checkable);
        Assert.True(entries[1].Checked);
        Assert.True(entries[2].Checkable);
        Assert.False(entries[2].Checked);
    }

    [Fact]
    public void Feature_entries_are_disabled_while_busy_or_unavailable()
    {
        var entries = TrayMenuModel.Build(State(canToggle: false));

        Assert.False(entries[1].Enabled);
        Assert.False(entries[2].Enabled);
        Assert.True(entries.Single(e => e.Action == TrayAction.Open).Enabled);
        Assert.True(entries.Single(e => e.Action == TrayAction.Quit).Enabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Disable_all_follows_whether_there_is_anything_to_turn_off(bool canDisableAll)
    {
        var entries = TrayMenuModel.Build(State(canDisableAll: canDisableAll));

        Assert.Equal(canDisableAll, entries.Single(e => e.Action == TrayAction.DisableAll).Enabled);
    }

    [Fact]
    public void Check_update_is_disabled_while_a_check_is_running()
    {
        var entries = TrayMenuModel.Build(State() with { CanCheckUpdate = false });

        Assert.False(entries.Single(e => e.Action == TrayAction.CheckUpdate).Enabled);
    }

    [Fact]
    public void Separators_are_not_actionable()
    {
        var separators = TrayMenuModel.Build(State()).Where(e => e.Action == TrayAction.Separator).ToList();

        Assert.Equal(2, separators.Count);
        Assert.All(separators, s => Assert.False(s.Enabled));
    }
}
