using LunaDns.App.Updates;

namespace LunaDns.App.Tests;

[Collection("UpdateHandoff")] // UpdateHandoff tĩnh: chung collection với UpdateHandoffTests
public sealed class SetupLauncherTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose()
    {
        UpdateHandoff.Take()?.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public void Arguments_are_silent_update_with_pid_and_log() =>
        Assert.Equal(
            ["/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/UPDATEPID=4242", @"/LOG=C:\data\logs\update-setup.log"],
            SetupLauncher.Arguments(4242, @"C:\data\logs"));

    [Fact]
    public async Task SetupUpdateInstaller_hands_off_before_quitting()
    {
        var path = Path.Combine(_temp.Path, "s.exe");
        File.WriteAllText(path, "x");
        var update = new VerifiedUpdate(path, new Version(0, 15, 0), new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));
        VerifiedUpdate? seen = null;
        var installer = new SetupUpdateInstaller(() => { seen = UpdateHandoff.Take(); return Task.CompletedTask; });
        Assert.Equal(UpdateInstallOutcome.Quitting, await installer.InstallAsync(update));
        Assert.Same(update, seen);
        update.Dispose();
    }
}
