using LunaDns.Platform.MacOS.Daemon;
using LunaDns.Platform.MacOS.Processes;

namespace LunaDns.MacCli.Tests;

/// <summary>
/// A freshly installed, ad-hoc signed daemon is checked file by file on its first start, so it can open its socket several
/// seconds after launchd spawned it. Reporting a failure in that window is wrong: the install succeeded.
/// </summary>
public sealed class InstallerStartWaitTests
{
    [Fact]
    public async Task Waits_for_a_daemon_that_answers_after_fifteen_seconds()
    {
        var slept = TimeSpan.Zero;
        var installer = new Installer(new NoopRunner(), _ => { }, d => slept += d);

        var pong = await installer.WaitForDaemonAsync(() => slept < TimeSpan.FromSeconds(15)
            ? throw new DaemonUnavailableException("not yet")
            : Task.FromResult(new DaemonResponse(true)));

        Assert.NotNull(pong);
    }

    [Fact]
    public async Task Gives_up_on_a_daemon_that_never_answers()
    {
        var slept = TimeSpan.Zero;
        var installer = new Installer(new NoopRunner(), _ => { }, d => slept += d);

        var pong = await installer.WaitForDaemonAsync(() => throw new DaemonUnavailableException("never"));

        Assert.Null(pong);
        Assert.InRange(slept, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(35));
    }

    private sealed class NoopRunner : IProcessRunner
    {
        public ProcessResult Run(string fileName, IReadOnlyList<string> arguments) => new(0, "");
    }
}
