using LunaDns.Platform.MacOS.Processes;

namespace LunaDns.MacCli.Tests;

/// <summary>
/// Gỡ/nâng cấp: launchd cho daemon cũ tới ExitTimeOut để tự hoàn tác sau SIGTERM. Đổi thư mục cài trước lúc đó thì daemon cũ
/// có thể bị giết giữa chừng hoàn tác, nên phải chờ ít nhất ExitTimeOut + 5 giây.
/// </summary>
public sealed class InstallerBootoutTests
{
    [Fact]
    public void Bootout_waits_at_least_exit_timeout_plus_five_seconds_while_the_old_daemon_is_still_loaded()
    {
        var runner = new StillLoadedRunner();
        var slept = TimeSpan.Zero;

        new Installer(runner, _ => { }, d => slept += d).Uninstall();

        Assert.True(slept >= TimeSpan.FromSeconds(Installer.ExitTimeOutSeconds + 5), $"chỉ chờ {slept}");
        Assert.True(slept < TimeSpan.FromSeconds(Installer.ExitTimeOutSeconds + 10), $"chờ quá lâu {slept}");
    }

    [Fact]
    public void Bootout_stops_waiting_once_the_old_daemon_is_gone()
    {
        var runner = new StillLoadedRunner { LoadedFor = 3 };
        var slept = TimeSpan.Zero;

        new Installer(runner, _ => { }, d => slept += d).Uninstall();

        Assert.True(slept < TimeSpan.FromSeconds(2), $"chờ {slept}");
    }

    [Fact]
    public void Plist_exit_timeout_matches_the_wait()
    {
        Assert.Contains($"<key>ExitTimeOut</key><integer>{Installer.ExitTimeOutSeconds}</integer>", Installer.Plist(), StringComparison.Ordinal);
    }

    private sealed class StillLoadedRunner : IProcessRunner
    {
        public int LoadedFor { get; init; } = int.MaxValue;

        private int _prints;

        public ProcessResult Run(string fileName, IReadOnlyList<string> arguments) =>
            arguments[0] == "print" ? new ProcessResult(++_prints <= LoadedFor ? 0 : 113, "") : new ProcessResult(0, "");
    }
}
