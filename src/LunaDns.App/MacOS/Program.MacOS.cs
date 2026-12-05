using LunaDns.App.MacOS;
using LunaDns.Platform.MacOS;

namespace LunaDns.App;

/// <summary>
/// macOS: giao diện chạy quyền user, không đổi hệ thống; mọi bật/tắt đi qua dịch vụ nền (DaemonFeatureController).
/// --cleanup/--install-system/--uninstall là lệnh của Windows: trên macOS dùng <c>sudo lunadns cleanup|install|uninstall</c>.
/// </summary>
internal static partial class Program
{
    private static int RunPlatform(AppPaths paths, string[] args) => CommandLine.Parse(args) switch
    {
        CommandKind.Gui => RunMacGui(paths, args),
        CommandKind.Report => RunReport(paths, () => CreateMacDiagnostics(null)),
        var other => RejectFlag(other),
    };

    /// <summary>E6: cờ của Windows (hoặc cờ lạ) trên app macOS: in lý do và cách làm đúng thay vì thoát im lặng.</summary>
    private static int RejectFlag(CommandKind kind)
    {
        Console.Error.WriteLine(FlagMessage(kind));
        return 2;
    }

    internal static string FlagMessage(CommandKind kind) => kind switch
    {
        CommandKind.Cleanup => "--cleanup chỉ dành cho Windows. Trên macOS dùng: sudo lunadns cleanup",
        CommandKind.InstallSystem => "--install-system chỉ dành cho Windows. Trên macOS cài dịch vụ nền bằng: sudo lunadns install",
        CommandKind.Uninstall => "--uninstall chỉ dành cho Windows. Trên macOS gỡ bằng: sudo lunadns uninstall",
        _ => "Tuỳ chọn không hiểu. LunaDNS trên macOS chỉ nhận --report; các lệnh khác dùng 'lunadns --help'.",
    };

    private static int RunMacGui(AppPaths paths, string[] args)
    {
        using var instance = MacAppInstance.TryAcquire(paths.DataDirectory);
        if (instance is null)
        {
            MacAppInstance.SignalShow(paths.DataDirectory);
            return 0;
        }
        var loggerFactory = AppServices.CreateLoggerFactory(paths);
        var services = new AppServices(paths, _ => DaemonFeatureController.CreateDefault(loggerFactory), loggerFactory);
        return RunGui(args, instance, services);
    }

    /// <summary>daemon null (lệnh --report): tự hỏi dịch vụ nền một lần để biết phiên bản và số mục journal.</summary>
    internal static MacReportDiagnostics CreateMacDiagnostics(DaemonFeatureController? daemon)
    {
        if (daemon is null)
        {
            daemon = DaemonFeatureController.CreateDefault(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
            Task.Run(() => daemon.RefreshAsync()).GetAwaiter().GetResult();
        }
        return new MacReportDiagnostics(MacNetworkConfigurator.CreateDefault(), daemon);
    }
}
