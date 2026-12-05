using LunaDns.App.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace LunaDns.App.Tests;

public sealed class AutostartViewModelTests
{
    private readonly FakeAutostart _autostart = new();
    private readonly List<Exception> _errors = [];

    private AutostartViewModel Create(IAutostart? autostart = null) => new(autostart ?? _autostart, _errors.Add, NullLogger.Instance);

    [Fact]
    public void Without_a_platform_implementation_the_switch_is_hidden()
    {
        var vm = new AutostartViewModel(null, _errors.Add, NullLogger.Instance);

        Assert.False(vm.IsSupported);
    }

    [Fact]
    public void State_is_read_from_the_system_not_stored()
    {
        _autostart.State = AutostartState.On;
        var vm = Create();

        Assert.True(vm.IsSupported);
        Assert.True(vm.IsOn);
        Assert.False(vm.HasHint);
    }

    [Fact]
    public async Task Toggle_off_to_on_enables()
    {
        var vm = Create();

        await vm.ToggleCommand.ExecuteAsync();

        Assert.Equal(["Enable"], _autostart.Calls);
        Assert.True(vm.IsOn);
    }

    [Fact]
    public async Task Toggle_on_to_off_disables()
    {
        _autostart.State = AutostartState.On;
        var vm = Create();

        await vm.ToggleCommand.ExecuteAsync();

        Assert.Equal(["Disable"], _autostart.Calls);
        Assert.False(vm.IsOn);
    }

    /// <summary>Ô đang tích (task còn, trỏ đường dẫn cũ): bỏ tích luôn là tắt, không âm thầm ghi lại task.</summary>
    [Fact]
    public async Task Stale_path_unchecking_disables()
    {
        _autostart.State = AutostartState.StalePath;
        var vm = Create();
        Assert.True(vm.IsOn);

        await vm.ToggleCommand.ExecuteAsync();

        Assert.Equal(["Disable"], _autostart.Calls);
        Assert.False(vm.IsOn);
        Assert.False(vm.HasHint);
    }

    [Fact]
    public async Task Stale_path_is_fixed_by_its_own_repair_button()
    {
        _autostart.State = AutostartState.StalePath;
        var vm = Create();

        Assert.True(vm.HasHint);
        Assert.True(vm.CanRepair);
        Assert.Equal(Strings.AutostartStale, vm.HintText);
        await vm.RepairCommand.ExecuteAsync();

        Assert.Equal(["Enable"], _autostart.Calls);
        Assert.True(vm.IsOn);
        Assert.False(vm.HasHint);
        Assert.False(vm.CanRepair);
    }

    [Fact]
    public async Task Failure_goes_to_error_handler_and_switch_snaps_back_to_the_real_state()
    {
        _autostart.Error = new InvalidOperationException("schtasks");
        var vm = Create();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await vm.ToggleCommand.ExecuteAsync();

        Assert.Single(_errors);
        Assert.False(vm.IsOn);
        Assert.Contains(nameof(AutostartViewModel.IsOn), changed); // CheckBox đã tự đảo, phải kéo về
    }
}
