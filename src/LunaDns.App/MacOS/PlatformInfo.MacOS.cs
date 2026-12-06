using LunaDns.Core.Hosts;
using Microsoft.Extensions.Logging.Abstractions;
using LunaDns.Platform.MacOS.Hosts;
using LunaDns.App.MacOS;
using LunaDns.Core.Platform;
using LunaDns.Platform.MacOS.Net;
using LunaDns.Platform.MacOS.Processes;

namespace LunaDns.App;

internal static partial class PlatformInfo
{
    public static partial bool CanUninstall() => true;

    public static partial bool HasAdvancedSettings() => true;

    public static partial bool SupportsCustomDoh() => false;

    public static partial Func<Task<Features.ServiceInstallResult>>? ServiceUninstaller() =>
        async () => DaemonSetup.FindCli(AppContext.BaseDirectory) is { } cli
            ? await new DaemonSetup().UninstallAsync(cli).ConfigureAwait(true)
            : new Features.ServiceInstallResult(false, false, Strings.ServiceCliMissing);

    public static partial IAutostart CreateAutostart(AppPaths paths) =>
        new LaunchAgentAutostart(LaunchAgentAutostart.DefaultPlistPath(), Environment.ProcessPath ?? string.Empty);

    public static partial IPlatformDiagnostics CreateDiagnostics(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return Program.CreateMacDiagnostics(services.Features as DaemonFeatureController);
    }

    public static partial async Task<IReadOnlyList<string>?> ServiceLogAsync(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.Features is DaemonFeatureController daemon ? await daemon.GetServiceLogAsync().ConfigureAwait(false) : null;
    }

    public static partial INetworkIdentity CreateNetworkIdentity() => new MacNetworkIdentity(new ProcessRunner());

    public static partial string HostsFolder() => "/etc"; // thư mục của UnixHostsFileStore.DefaultPath

    public static partial IHostsOverrideReader CreateHostsOverrideReader() =>
        new HostsOverrideReader(new UnixHostsFileStore().Read, NullLogger.Instance);

    public static partial Updates.UpdateFolder CreateUpdateFolder(AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return new Updates.UpdateFolder(Path.Combine(paths.DataDirectory, "updates"), p => Directory.CreateDirectory(p));
    }

    public static partial Updates.IUpdateInstaller? CreateUpdateInstaller(Func<Task> quitForUpdate, ISystemShell shell) =>
        new DmgUpdateOpener(shell);
}
