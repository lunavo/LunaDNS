using System.ComponentModel;
using System.Diagnostics;
using LunaDns.App.Updates;
using Microsoft.Extensions.Logging;

namespace LunaDns.App;

/// <summary>Spec 0.15.0 luồng Windows bước 4: giao bản cài rồi Thoát &amp; khôi phục (giữ wanted).</summary>
internal sealed class SetupUpdateInstaller(Func<Task> quitForUpdate) : IUpdateInstaller
{
    public async Task<UpdateInstallOutcome> InstallAsync(VerifiedUpdate update)
    {
        UpdateHandoff.Set(update);
        await quitForUpdate().ConfigureAwait(true);
        return UpdateInstallOutcome.Quitting;
    }
}

/// <summary>Bước 5: chạy Setup im lặng; Setup chờ PID app thoát hẳn (InitializeSetup trong LunaDNS.iss).</summary>
internal static partial class SetupLauncher
{
    public static IReadOnlyList<string> Arguments(int pid, string logDirectory) =>
        ["/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", $"/UPDATEPID={pid}", $"/LOG={Path.Combine(logDirectory, UpdateAttempt.SetupLogName)}"];

    public static void Start(VerifiedUpdate update, string logDirectory, int pid, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(update);
        using (update) // đóng handle chỉ sau khi CreateProcess đã ánh xạ file
        {
            var info = new ProcessStartInfo(update.Path) { UseShellExecute = false };
            foreach (var argument in Arguments(pid, logDirectory)) info.ArgumentList.Add(argument);
            try
            {
                Process.Start(info)?.Dispose();
                LogStarted(logger, update.Version);
            }
            catch (Win32Exception ex)
            {
                LogStartFailed(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Đã chạy Setup cập nhật lên {Version}.")]
    private static partial void LogStarted(ILogger logger, Version version);

    [LoggerMessage(Level = LogLevel.Error, Message = "Không chạy được Setup cập nhật.")]
    private static partial void LogStartFailed(ILogger logger, Exception ex);
}
