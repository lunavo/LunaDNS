namespace LunaDns.App.Tests;

internal sealed class FakeAutostart : IAutostart
{
    public AutostartState State { get; set; }

    public Exception? Error { get; set; }

    public List<string> Calls { get; } = [];

    public string? EnableBlockedReason { get; set; }

    public AutostartState Get() => State;

    public void Enable()
    {
        Calls.Add("Enable");
        if (Error is not null) throw Error;
        State = AutostartState.On;
    }

    public void Disable()
    {
        Calls.Add("Disable");
        if (Error is not null) throw Error;
        State = AutostartState.Off;
    }
}
