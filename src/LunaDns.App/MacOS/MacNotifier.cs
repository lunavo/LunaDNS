using System.Diagnostics;
using LunaDns.App.Notifications;
using Microsoft.Extensions.Logging;

namespace LunaDns.App.MacOS;

/// <summary>Thông báo macOS qua osascript. Title/body đi qua argv của AppleScript, không bao giờ ghép vào chuỗi lệnh.</summary>
internal sealed partial class MacNotifier(ILogger<MacNotifier> logger, Action<ProcessStartInfo>? launch = null) : INotifier
{
    private readonly ILogger _logger = logger;
    private readonly Action<ProcessStartInfo> _launch = launch ?? Launch;

    public void Show(string title, string body)
    {
        try
        {
            _launch(BuildStartInfo(title, body));
        }
        catch (Exception ex)
        {
            LogShowFailed(ex);
        }
    }

    public static ProcessStartInfo BuildStartInfo(string title, string body)
    {
        var info = new ProcessStartInfo("/usr/bin/osascript")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        info.ArgumentList.Add("-e");
        info.ArgumentList.Add("on run argv");
        info.ArgumentList.Add("-e");
        info.ArgumentList.Add("display notification (item 2 of argv) with title (item 1 of argv)");
        info.ArgumentList.Add("-e");
        info.ArgumentList.Add("end run");
        info.ArgumentList.Add("--"); // tiêu đề bắt đầu bằng "-" không bị osascript đọc thành tuỳ chọn
        info.ArgumentList.Add(title);
        info.ArgumentList.Add(body);
        return info;
    }

    private static void Launch(ProcessStartInfo info) => Process.Start(info)?.Dispose();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Không hiện được thông báo macOS.")]
    private partial void LogShowFailed(Exception ex);
}
