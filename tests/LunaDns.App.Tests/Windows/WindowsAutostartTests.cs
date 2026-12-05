namespace LunaDns.App.Tests;

public sealed class WindowsAutostartTests
{
    private const string Exe = @"C:\Program Files\LunaDNS\LunaDNS.exe";

    private readonly FakeAutostartTaskStore _store = new();

    private WindowsAutostart Create(string exe = Exe) => new(_store, exe);

    [Fact]
    public void No_task_is_off()
    {
        Assert.Equal(AutostartState.Off, Create().Get());
    }

    [Fact]
    public void Task_pointing_at_this_exe_is_on_ignoring_case()
    {
        _store.RegisteredExe = Exe.ToUpperInvariant();

        Assert.Equal(AutostartState.On, Create().Get());
    }

    [Fact]
    public void Task_read_back_with_question_marks_for_non_ascii_characters_is_on()
    {
        _store.RegisteredExe = @"C:\Users\L?u V?\LunaDNS\LunaDNS.exe";

        Assert.Equal(AutostartState.On, Create(@"C:\Users\Lưu Võ\LunaDNS\LunaDNS.exe").Get());
    }

    [Fact]
    public void Task_pointing_at_another_exe_is_stale()
    {
        _store.RegisteredExe = @"D:\old\LunaDNS.exe";

        Assert.Equal(AutostartState.StalePath, Create().Get());
    }

    [Fact]
    public void Enable_registers_the_running_exe_and_replaces_a_stale_task()
    {
        _store.RegisteredExe = @"D:\old\LunaDNS.exe";

        Create().Enable();

        Assert.Equal(Exe, _store.RegisteredExe);
    }

    [Fact]
    public void Disable_deletes_the_task()
    {
        _store.RegisteredExe = Exe;

        Create().Disable();

        Assert.Null(_store.RegisteredExe);
    }
}
