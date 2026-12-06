using LunaDns.Core.Hosts;
using Microsoft.Extensions.Logging.Abstractions;
using LunaDns.Core.Platform;
using LunaDns.Platform.Windows.Diagnostics;
using LunaDns.Platform.Windows.Hosts;
using LunaDns.Platform.Windows.Install;
using LunaDns.Platform.Windows.Net;

namespace LunaDns.App;

internal static partial class PlatformInfo
{
    public static partial bool CanUninstall() =>
        InstallLocation.IsInstalled(Environment.ProcessPath ?? string.Empty, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));

    public static partial bool HasAdvancedSettings() => true;

    public static partial IAutostart CreateAutostart(AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return new WindowsAutostart(new SchtasksAutostartTaskStore(paths.DataDirectory), Environment.ProcessPath ?? string.Empty);
    }

    public static partial bool SupportsCustomDoh() => true;

    public static partial Func<Task<Features.ServiceInstallResult>>? ServiceUninstaller() => null;

    public static partial IPlatformDiagnostics CreateDiagnostics(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return new WindowsReportDiagnostics(WindowsDiagnostics.CreateDefault(), services.Paths.JournalFile);
    }

    public static partial Task<IReadOnlyList<string>?> ServiceLogAsync(AppServices services) => Task.FromResult<IReadOnlyList<string>?>(null);

    public static partial INetworkIdentity CreateNetworkIdentity() => new WindowsNetworkIdentity();

    public static partial string HostsFolder() => Path.GetDirectoryName(HostsFileStore.DefaultPath())!;

    public static partial IHostsOverrideReader CreateHostsOverrideReader() =>
        new HostsOverrideReader(new HostsFileStore(HostsFileStore.DefaultPath()).Read, NullLogger.Instance);

    public static partial Updates.UpdateFolder CreateUpdateFolder(AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        // Chỉ SYSTEM/Administrators ghi được: Setup chạy quyền admin từ thư mục này (spec 0.15.0).
        return new Updates.UpdateFolder(Path.Combine(paths.DataDirectory, "updates"), p => new DirectoryInfo(p).Create(DataDirectoryAcl.Build()));
    }

    public static partial Updates.IUpdateInstaller? CreateUpdateInstaller(Func<Task> quitForUpdate, ISystemShell shell) =>
        CanUninstall() ? new SetupUpdateInstaller(quitForUpdate) : null; // portable ⇒ null ⇒ nút "Tải" như cũ
}
