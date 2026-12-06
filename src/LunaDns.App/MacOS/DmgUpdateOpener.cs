using LunaDns.App.Updates;

namespace LunaDns.App.MacOS;

/// <summary>Spec 0.15.0 luồng macOS: mở .dmg đã xác minh trong Finder; người dùng tự kéo vào Applications.</summary>
internal sealed class DmgUpdateOpener(ISystemShell shell) : IUpdateInstaller
{
    public Task<UpdateInstallOutcome> InstallAsync(VerifiedUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        using (update) shell.StartProcess(update.Path);
        return Task.FromResult(UpdateInstallOutcome.Opened);
    }
}
