using System.Security;
using LunaDns.Platform.MacOS.Daemon;
using LunaDns.Platform.MacOS.Processes;

namespace LunaDns.MacCli;

/// <summary>
/// Cài/gỡ launchd daemon, tương đương --install-system/--uninstall + tác vụ SYSTEM của Windows (spec 4.7).
/// Bản chạy được chép vào thư mục chỉ root ghi được, nên user thường không tráo được chương trình mà root sẽ chạy.
/// </summary>
internal sealed class Installer(IProcessRunner runner, Action<string> say, Action<TimeSpan>? sleep = null)
{
    /// <summary>ExitTimeOut của plist: launchd cho daemon chừng ấy giây để tự hoàn tác sau SIGTERM rồi mới SIGKILL.</summary>
    public const int ExitTimeOutSeconds = 20;

    private static readonly TimeSpan BootoutPoll = TimeSpan.FromMilliseconds(250);

    /// <summary>Chờ daemon cũ thoát hẳn trước khi đổi thư mục cài: hết ExitTimeOut cộng 5 giây dự phòng.</summary>
    private static readonly TimeSpan BootoutWait = TimeSpan.FromSeconds(ExitTimeOutSeconds + 5);
    private static readonly TimeSpan StartPoll = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan StartWait = TimeSpan.FromSeconds(30);

    public const string InstallDir = "/Library/PrivilegedHelperTools/" + DaemonProtocol.Label;
    public const string PlistPath = "/Library/LaunchDaemons/" + DaemonProtocol.Label + ".plist";
    public const string CommandLink = "/usr/local/bin/lunadns";
    private const string Launchctl = "/bin/launchctl";
    private const string Xattr = "/usr/bin/xattr";

    private const UnixFileMode Exec = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
    private const UnixFileMode Read = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    public static string Executable => Path.Combine(InstallDir, "lunadns");

    public async Task<bool> InstallAsync(string sourceDir)
    {
        var source = Path.GetFullPath(sourceDir);
        if (!File.Exists(Path.Combine(source, "lunadns")))
        {
            say("Không thấy file chạy 'lunadns' cạnh chương trình. Hãy cài từ bản đã publish (xem docs/guide/09-macos.md).");
            return false;
        }
        if (string.Equals(source.TrimEnd('/'), InstallDir, StringComparison.Ordinal))
        {
            say("Đang chạy từ chính thư mục cài; chạy install từ bản tải về mới.");
            return false;
        }

        try
        {
            // E5: chép vào thư mục tạm cạnh đích trước (daemon cũ vẫn chạy), xong mới dừng daemon và đổi tên.
            Deploy(source, InstallDir, beforeSwap: Bootout); // Bootout: daemon cũ nhận SIGTERM và tự hoàn tác
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            say($"Không chép được bản cài: {ex.Message}. Bản cũ (nếu có) được giữ nguyên.");
            if (File.Exists(PlistPath)) runner.Run(Launchctl, ["bootstrap", "system", PlistPath]); // bật lại daemon cũ nếu đã dừng
            return false;
        }
        // Bản tải về (.dmg) mang com.apple.quarantine, File.Copy giữ nguyên thuộc tính này. Gatekeeper có thể chặn âm thầm binary
        // ký ad-hoc còn quarantine khi launchd chạy nó (không có hộp thoại "Open Anyway" cho daemon). Mã thoát khác 0 khi không có
        // thuộc tính nào: bỏ qua.
        runner.Run(Xattr, ["-dr", "com.apple.quarantine", InstallDir]);

        await File.WriteAllTextAsync(PlistPath, Plist()).ConfigureAwait(false);
        File.SetUnixFileMode(PlistPath, Read);

        var boot = runner.Run(Launchctl, ["bootstrap", "system", PlistPath]);
        if (boot.ExitCode != 0)
        {
            say($"launchctl bootstrap lỗi: {boot.Output.Trim()}");
            return false;
        }
        LinkCommand();

        var pong = await WaitForDaemonAsync(() => new DaemonClient().SendAsync(new DaemonRequest(DaemonProtocol.Ping))).ConfigureAwait(false);
        if (pong is null)
        {
            say("Đã cài nhưng dịch vụ nền chưa trả lời; xem /Library/Application Support/LunaDNS/logs.");
            return false;
        }
        say($"Đã cài dịch vụ nền LunaDNS {pong.Version} ({InstallDir}).");
        return true;
    }

    /// <summary>
    /// Pings until the daemon answers, or returns null after <see cref="StartWait"/>. The first start of a new ad-hoc signed
    /// install is slow: macOS checks every library as it loads (about 6 s measured).
    /// </summary>
    internal async Task<DaemonResponse?> WaitForDaemonAsync(Func<Task<DaemonResponse>> ping)
    {
        var wait = sleep ?? Thread.Sleep;
        for (var waited = TimeSpan.Zero; waited < StartWait; waited += StartPoll)
        {
            try
            {
                return await ping().ConfigureAwait(false);
            }
            catch (DaemonUnavailableException)
            {
                wait(StartPoll);
            }
        }
        return null;
    }

    /// <summary>Gỡ daemon (daemon tự hoàn tác khi nhận SIGTERM), file cài, lệnh tắt; dữ liệu do bên gọi xoá sau khi cleanup.</summary>
    public void Uninstall()
    {
        Bootout();
        if (File.Exists(PlistPath)) File.Delete(PlistPath);
        if (Directory.Exists(InstallDir)) Directory.Delete(InstallDir, recursive: true);
        var link = new FileInfo(CommandLink);
        if (link.LinkTarget is { } target && target.StartsWith(InstallDir, StringComparison.Ordinal)) link.Delete();
    }

    public static bool IsInstalled => File.Exists(PlistPath);

    internal void Bootout()
    {
        var result = runner.Run(Launchctl, ["bootout", "system/" + DaemonProtocol.Label]);
        // Mã khác 0 khi daemon chưa nạp: bình thường. Chờ tiến trình cũ nhả khoá (đã hoàn tác xong), tối đa hết ExitTimeOut.
        if (result.ExitCode == 0)
        {
            var wait = sleep ?? Thread.Sleep;
            for (var waited = TimeSpan.Zero; waited < BootoutWait && IsLoaded(); waited += BootoutPoll) wait(BootoutPoll);
        }
    }

    private bool IsLoaded() => runner.Run(Launchctl, ["print", "system/" + DaemonProtocol.Label]).ExitCode == 0;

    /// <summary>/usr/local/bin/lunadns trỏ vào bản cài, nếu thư mục có sẵn và tên chưa bị chương trình khác dùng.</summary>
    private static void LinkCommand()
    {
        if (!Directory.Exists(Path.GetDirectoryName(CommandLink))) return;
        var link = new FileInfo(CommandLink);
        if (link.Exists || link.LinkTarget is not null)
        {
            if (link.LinkTarget is not { } target || !target.StartsWith(InstallDir, StringComparison.Ordinal)) return;
            link.Delete();
        }
        File.CreateSymbolicLink(CommandLink, Executable);
    }

    /// <summary>
    /// Cài kiểu giao dịch (E5): chép <paramref name="source"/> vào <c>&lt;đích&gt;.new</c>, gọi <paramref name="beforeSwap"/>,
    /// rồi đổi tên đích cũ thành <c>.old</c>, <c>.new</c> thành đích, xoá <c>.old</c>. Lỗi ở bước nào cũng giữ nguyên bản cũ
    /// (không để lại thư mục tạm) và ném lại.
    /// </summary>
    internal static void Deploy(string source, string installDir, Action<string>? onFileCopied = null, Action? beforeSwap = null)
    {
        var staging = installDir + ".new";
        var backup = installDir + ".old";
        DeleteIfExists(staging); // dấu vết của lần cài bị ngắt
        DeleteIfExists(backup);
        try
        {
            Copy(source, staging, onFileCopied);
            beforeSwap?.Invoke();
        }
        catch
        {
            DeleteIfExists(staging);
            throw;
        }
        var hadOld = Directory.Exists(installDir);
        try
        {
            if (hadOld) Directory.Move(installDir, backup);
            Directory.Move(staging, installDir);
        }
        catch
        {
            if (hadOld && !Directory.Exists(installDir) && Directory.Exists(backup)) Directory.Move(backup, installDir);
            DeleteIfExists(staging);
            throw;
        }
        DeleteIfExists(backup);
    }

    private static void DeleteIfExists(string directory)
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    private static void Copy(string from, string to, Action<string>? onFileCopied)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(to);
        else Directory.CreateDirectory(to, Exec);
        SetMode(to, Exec);
        foreach (var dir in Directory.EnumerateDirectories(from))
            Copy(dir, Path.Combine(to, Path.GetFileName(dir)), onFileCopied);
        foreach (var file in Directory.EnumerateFiles(from))
        {
            var dest = Path.Combine(to, Path.GetFileName(file));
            File.Copy(file, dest, overwrite: true);
            SetMode(dest, Path.GetFileName(file) == "lunadns" ? Exec : Read);
            onFileCopied?.Invoke(dest);
        }
    }

    /// <summary>Windows (chỉ chạy test) không có quyền kiểu Unix.</summary>
    private static void SetMode(string path, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, mode);
    }

    internal static string Plist()
    {
        var exe = SecurityElement.Escape(Executable);
        var log = SecurityElement.Escape(Path.Combine(MacPaths.DefaultRoot, "logs", "daemon.out"));
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
              <key>Label</key><string>{DaemonProtocol.Label}</string>
              <key>ProgramArguments</key>
              <array><string>{exe}</string><string>daemon</string></array>
              <key>RunAtLoad</key><true/>
              <key>KeepAlive</key><true/>
              <key>ExitTimeOut</key><integer>{ExitTimeOutSeconds}</integer>
              <key>StandardOutPath</key><string>{log}</string>
              <key>StandardErrorPath</key><string>{log}</string>
            </dict>
            </plist>

            """;
    }
}
