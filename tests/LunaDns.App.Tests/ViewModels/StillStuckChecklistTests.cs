using LunaDns.App.ViewModels;
using LunaDns.Core.Features;

namespace LunaDns.App.Tests.ViewModels;

/// <summary>K4 (spec 2026-12-05): bảng "Vẫn không vào được?" mở từ thẻ Kết luận, mỗi dòng một hành động.</summary>
public sealed class StillStuckChecklistTests
{
    private static readonly FeatureStatus Off = new(false, false, false, null, 0);
    private static readonly FeatureStatus BothOn = new(true, true, false, 18080, 0);

    private readonly List<string> _ran = [];
    private readonly StillStuckCommands _commands;

    public StillStuckChecklistTests()
    {
        _commands = new StillStuckCommands(Command("both"), Command("tune"), Command("hosts"), Command("diagnostics"));
    }

    private AsyncCommand Command(string name) => new(() =>
    {
        _ran.Add(name);
        return Task.CompletedTask;
    }, _ => { });

    private static List<string> Steps(IReadOnlyList<StillStuckItem> items) => [.. items.Select(i => i.Step.ToString())];

    [Fact]
    public void Without_hosts_lines_has_four_steps_in_spec_order()
    {
        var items = StillStuckChecklist.Build(Off, hostsWarning: null, _commands);

        Assert.Equal(["QuitSteam", "EnableBoth", "Tune", "Diagnostics"], Steps(items));
        Assert.False(items[0].HasAction); // thoát Steam là việc người dùng tự làm
    }

    [Fact]
    public void Hosts_step_only_when_k5_found_lines()
    {
        var items = StillStuckChecklist.Build(Off, "File hosts có 2 dòng…", _commands);

        Assert.Equal(["QuitSteam", "EnableBoth", "Tune", "Hosts", "Diagnostics"], Steps(items));
        var hosts = items.Single(i => i.Step == StillStuckStep.Hosts);
        Assert.Equal("File hosts có 2 dòng…", hosts.Text);
        Assert.Equal("Mở thư mục hosts", hosts.ActionText);
        Assert.Same(_commands.OpenHosts, hosts.Command);
    }

    [Fact]
    public void Enable_both_is_left_out_when_both_are_already_on()
    {
        var items = StillStuckChecklist.Build(BothOn, null, _commands);

        Assert.DoesNotContain(items, i => i.Step == StillStuckStep.EnableBoth);
    }

    [Fact]
    public async Task Enable_both_runs_the_view_model_command()
    {
        var items = StillStuckChecklist.Build(Off, null, _commands);
        var both = items.Single(i => i.Step == StillStuckStep.EnableBoth);

        Assert.Equal("Bật cả hai", both.ActionText);
        Assert.Same(_commands.EnableBoth, both.Command);
        await ((AsyncCommand)both.Command!).ExecuteAsync();
        Assert.Equal(["both"], _ran);
    }

    [Fact]
    public void Tune_and_diagnostics_use_their_commands()
    {
        var items = StillStuckChecklist.Build(Off, null, _commands);

        Assert.Same(_commands.Tune, items.Single(i => i.Step == StillStuckStep.Tune).Command);
        Assert.Same(_commands.Diagnostics, items.Single(i => i.Step == StillStuckStep.Diagnostics).Command);
        Assert.Equal(Strings.DiagnosticsButton, items.Single(i => i.Step == StillStuckStep.Diagnostics).ActionText);
    }

    [Fact]
    public void Quit_steam_text_differs_on_mac()
    {
        Assert.Contains("Exit", Strings.Lookup("StillStuckQuitSteam", macOS: false), StringComparison.Ordinal);
        Assert.Contains("Quit", Strings.Lookup("StillStuckQuitSteam", macOS: true), StringComparison.Ordinal);
    }

}
