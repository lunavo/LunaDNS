using System.Reflection;
using System.Runtime.InteropServices;
using LunaDns.Core.Features;
using LunaDns.Core.Hosts;
using LunaDns.Core.Journal;
using LunaDns.Core.Platform;
using LunaDns.MacCli;
using LunaDns.Platform.MacOS;
using LunaDns.Platform.MacOS.Daemon;
using LunaDns.Platform.MacOS.Processes;
using LunaDns.Platform.MacOS.Proxy;
using Microsoft.Extensions.Logging;

// CLI macOS. Hai cách chạy:
//  - Có dịch vụ nền (khuyên dùng): sudo lunadns install một lần, sau đó lunadns on/off/status không cần sudo.
//  - Không cài: sudo lunadns run, giữ Terminal mở.
const int Ok = 0, Pending = 1, BadArgs = 2;

var parsed = CliParser.Parse(args);
var version = typeof(Engine).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
return parsed.Verb switch
{
    CliVerb.On => await OnAsync(parsed.Proxy, parsed.AllowProxyOverride),
    CliVerb.Off => await SendAsync(new DaemonRequest(DaemonProtocol.DisableAll)),
    CliVerb.AutoResume => await SendAsync(new DaemonRequest(DaemonProtocol.SetAutoResume, Enabled: parsed.Enabled)),
    CliVerb.Status => await StatusAsync(),
    CliVerb.Run => await RunAsync(parsed.Proxy, parsed.AllowProxyOverride),
    CliVerb.Daemon => await DaemonAsync(version),
    CliVerb.Cleanup => Cleanup(),
    CliVerb.Install => await InstallAsync(),
    CliVerb.Uninstall => await UninstallAsync(),
    CliVerb.Version => PrintVersion(version),
    CliVerb.Help => Help(Ok),
    _ => Invalid(parsed.Error),
};

static int PrintVersion(string version)
{
    Console.WriteLine($"lunadns {version}");
    return Ok;
}

static int Invalid(string? error)
{
    Console.Error.WriteLine(error ?? "Lệnh không hợp lệ.");
    Console.Error.WriteLine("Chạy 'lunadns --help' để xem các lệnh.");
    return BadArgs;
}

static int Help(int code)
{
    Console.WriteLine("""
        LunaDNS cho macOS (bản dòng lệnh thử nghiệm)

        Dùng dịch vụ nền (cài một lần, tự dọn sau khi khởi động lại máy):
          sudo lunadns install   Cài dịch vụ nền (launchd) vào /Library/PrivilegedHelperTools.
          lunadns on [--proxy] [--allow-proxy-override]
                                 Bật Định tuyến DNS; --proxy bật thêm Proxy SNI. Không cần sudo.
          lunadns off            Tắt hết và khôi phục; lần khởi động sau không tự bật.
          lunadns auto-resume on|off
                                 Bật/tắt Tự bật lại: sau khi khởi động máy hoặc cài lại dịch vụ nền,
                                 bật lại những gì bạn để bật lần trước (mặc định bật).
          lunadns status         Xem LunaDNS đang đổi gì trên máy.
          sudo lunadns uninstall Tắt, khôi phục, gỡ dịch vụ nền và dữ liệu.

        Không cài:
          sudo lunadns run [--proxy] [--allow-proxy-override]
                                 Như "on" nhưng chạy tới khi Ctrl+C.
          sudo lunadns cleanup   Hoàn tác mọi thay đổi còn trong journal.

          lunadns --version      In phiên bản.

        Mã thoát: 0 xong, 1 còn việc chưa xong (xem log), 2 tham số sai hoặc thiếu quyền.
        """);
    return code;
}

static bool RequireRoot()
{
    if (Environment.UserName == "root") return true;
    Console.Error.WriteLine("Lệnh này đổi cấu hình hệ thống, cần chạy bằng sudo.");
    return false;
}

static void PrintSweep(OrphanSweepResult result)
{
    if (result.Removed > 0)
        Console.WriteLine($"Đã gỡ {result.Removed} thay đổi LunaDNS không còn trong journal ({result.DnsRoutes} định tuyến DNS, {result.AutoProxies} PAC, {result.HostsLines} dòng hosts).");
    foreach (var failure in result.Failed)
        Console.Error.WriteLine($"Chưa gỡ được thay đổi mồ côi {failure.Op}: {failure.Error.Message}");
}

static void PrintRollback(RollbackResult result)
{
    if (result.Reverted > 0) Console.WriteLine($"Đã hoàn tác {result.Reverted} thay đổi.");
    foreach (var failure in result.Failed)
        Console.Error.WriteLine($"Chưa hoàn tác được {failure.Entry.Op} ({failure.Entry.Feature}): {failure.Error.Message}");
}

static void PrintStatus(DaemonStatus s, DaemonResume? resume)
{
    Console.WriteLine($"Định tuyến DNS: {(s.DnsRouting ? $"bật (127.0.0.1:{MacNetworkConfigurator.DefaultDnsPort})" : "tắt")}");
    Console.WriteLine($"Proxy SNI: {(s.SniProxy ? $"bật (127.0.0.1:{s.ProxyPort}, {s.ProxyConnections} kết nối)" : "tắt")}");
    if (s.DohServer is { } doh) Console.WriteLine($"DoH đang trả lời: {doh}{(s.DohFallback == true ? " (dự phòng)" : "")}");
    Console.WriteLine($"Journal: {s.JournalEntries} mục");
    if (resume is null) return;
    var wanted = string.Join(", ", new[] { resume.DnsRouting ? "Định tuyến DNS" : null, resume.SniProxy ? "Proxy SNI" : null }.OfType<string>());
    Console.WriteLine($"Tự bật lại: {(resume.Enabled ? "bật" : "tắt")}{(wanted.Length > 0 ? $" (nhớ: {wanted})" : "")}"
        + (resume.Restoring ? ", đang bật lại" : "")
        + (resume.FailedFeature is { } failed ? $", lần cuối lỗi: {failed} {resume.Outcome} {resume.Error}".TrimEnd() : ""));
}

static async Task<int> SendAsync(DaemonRequest request)
{
    try
    {
        var response = await new DaemonClient().SendAsync(request);
        if (response.Message is { } message) (response.Ok ? Console.Out : Console.Error).WriteLine(message);
        if (response.Status is { } status) PrintStatus(status, response.Resume);
        return response.Ok ? Ok : Pending;
    }
    catch (DaemonUnavailableException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return Pending;
    }
}

static async Task<int> OnAsync(bool proxy, bool allowProxyOverride)
{
    var code = await SendAsync(new DaemonRequest(DaemonProtocol.Enable, FeatureKeys.DnsRouting));
    if (code != Ok || !proxy) return code;
    return await SendAsync(new DaemonRequest(DaemonProtocol.Enable, FeatureKeys.SniProxy, allowProxyOverride));
}

/// <summary>Có daemon thì hỏi daemon; không có thì tự đọc /etc/resolver, networksetup, /etc/hosts.</summary>
static async Task<int> StatusAsync()
{
    try
    {
        var response = await new DaemonClient().SendAsync(new DaemonRequest(DaemonProtocol.Status));
        Console.WriteLine($"Dịch vụ nền: đang chạy ({response.Version})");
        if (response.Status is { } status) PrintStatus(status, response.Resume);
        else if (response.Message is { } message) Console.Error.WriteLine(message);
        return response.Ok ? Ok : Pending;
    }
    catch (DaemonUnavailableException)
    {
        Console.WriteLine(Installer.IsInstalled ? "Dịch vụ nền: đã cài nhưng không trả lời" : "Dịch vụ nền: chưa cài");
    }

    var configurator = MacNetworkConfigurator.CreateDefault();
    var resolver = configurator.Dns.ListOurs();
    Console.WriteLine(resolver.Count == 0
        ? "Định tuyến DNS: tắt"
        : $"Định tuyến DNS: bật ({string.Join(", ", resolver)} → 127.0.0.1:{configurator.Dns.Port})");
    try
    {
        var services = configurator.Proxy.ServicesUsingLunaDnsPac();
        Console.WriteLine(services.Count == 0 ? "Proxy SNI: tắt" : $"Proxy SNI: bật trên {string.Join(", ", services)}");
    }
    catch (LunaDns.Core.Platform.ConfiguratorException ex)
    {
        Console.WriteLine($"Proxy SNI: không đọc được ({ex.Message})");
    }
    var hosts = System.Text.Encoding.UTF8.GetString(configurator.Hosts.Read()).Split('\n')
        .Count(l => l.Contains(HostsEditor.Marker, StringComparison.Ordinal));
    Console.WriteLine(hosts == 0 ? "Dòng hosts của LunaDNS: không có" : $"Dòng hosts của LunaDNS: {hosts}");
    // Load không ném (B5) mà coi file không đọc được là rỗng: thử mở trước để vẫn báo đúng khi thiếu sudo.
    var journalFile = new MacPaths().JournalFile;
    try
    {
        if (File.Exists(journalFile)) File.OpenRead(journalFile).Dispose();
        Console.WriteLine($"Journal: {new JsonFileJournalStore(journalFile).Load().Count} mục");
    }
    catch (UnauthorizedAccessException)
    {
        Console.WriteLine("Journal: cần sudo để đọc");
    }
    return Ok;
}

static int Cleanup()
{
    if (!RequireRoot()) return BadArgs;
    var paths = new MacPaths();
    paths.EnsureCreated(DateTimeOffset.Now);
    using var held = Engine.TryLock(paths);
    if (held is null)
    {
        Console.Error.WriteLine("LunaDNS đang chạy (dịch vụ nền hoặc run); dùng 'lunadns off' hoặc Ctrl+C thay vì cleanup.");
        return Pending;
    }
    using var loggers = new LoggerFactory();
    loggers.AddProvider(new LunaDns.Core.Logging.RollingFileLoggerProvider(paths.LogDirectory));
    var configurator = MacNetworkConfigurator.CreateDefault(loggerFactory: loggers);
    var journal = new ChangeJournal(new JsonFileJournalStore(paths.JournalFile, loggers.CreateLogger<JsonFileJournalStore>()),
        SystemChanges.Reverters(configurator));
    var result = journal.RollbackAll();
    PrintRollback(result);
    var sweep = OrphanSweeper.Sweep(journal, configurator, loggers.CreateLogger("Cleanup"));
    PrintSweep(sweep);
    if (result.Success && result.Reverted == 0 && sweep.Success && sweep.Removed == 0) Console.WriteLine("Không còn thay đổi nào cần hoàn tác.");
    return result.Success && sweep.Success ? Ok : Pending;
}

static Task WaitForStopSignalAsync(out IDisposable registrations)
{
    var stop = new TaskCompletionSource();
    void Handler(PosixSignalContext c)
    {
        c.Cancel = true;
        stop.TrySetResult();
    }
    var list = new[]
    {
        PosixSignalRegistration.Create(PosixSignal.SIGINT, Handler),
        PosixSignalRegistration.Create(PosixSignal.SIGTERM, Handler),
        PosixSignalRegistration.Create(PosixSignal.SIGHUP, Handler),
    };
    registrations = new Registrations(list);
    return stop.Task;
}

static async Task<int> RunAsync(bool proxy, bool allowProxyOverride)
{
    if (!RequireRoot()) return BadArgs;
    await using var engine = Engine.TryOpen(new MacPaths(), w => Console.Error.WriteLine("Cảnh báo: " + w));
    if (engine is null)
    {
        Console.Error.WriteLine("LunaDNS đã chạy (dịch vụ nền hoặc phiên run khác). Dùng 'lunadns on' nếu đã cài dịch vụ nền.");
        return Pending;
    }
    PrintRollback(engine.StartupRollback);
    PrintSweep(engine.StartupSweep);
    if (!engine.StartupRollback.Success) return Pending;

    var commands = new DaemonCommands(engine.Features, engine.Journal, "run", engine.Settings, engine.DomainList, engine.Loggers.CreateLogger<DaemonCommands>(),
        log: LogReader(engine, new ConsoleUser()));
    var wanted = proxy ? new[] { FeatureKeys.DnsRouting, FeatureKeys.SniProxy } : [FeatureKeys.DnsRouting];
    foreach (var key in wanted)
    {
        var response = await commands.HandleAsync(new DaemonRequest(DaemonProtocol.Enable, key, allowProxyOverride), CancellationToken.None);
        if (response.Message is { } message) Console.Error.WriteLine(message);
        if (!response.Ok)
        {
            PrintRollback(await engine.Features.ShutdownAsync());
            return Pending;
        }
    }
    var status = engine.Features.GetStatus();
    Console.WriteLine($"Đang chạy. DNS stub 127.0.0.1:{engine.Configurator.Dns.Port}"
        + (status.ProxyPort is { } port ? $", proxy 127.0.0.1:{port}" : "") + ". Ctrl+C để tắt và khôi phục.");

    var stopped = WaitForStopSignalAsync(out var registrations);
    using (registrations) await stopped;

    var final = await engine.Features.ShutdownAsync();
    PrintRollback(final);
    Console.WriteLine(final.Success ? "Đã tắt và khôi phục." : "Còn thay đổi chưa hoàn tác; chạy: sudo lunadns cleanup");
    return final.Success ? Ok : Pending;
}

/// <summary>
/// Chạy dưới launchd bằng root. Lúc khởi động hoàn tác journal còn sót (thay tác vụ dọn dẹp lúc boot của Windows), mở socket,
/// rồi mới tự bật lại wanted ở nền (F1; installer chỉ chờ ping vài giây). SIGTERM (tắt máy, bootout) = tắt hết và hoàn tác,
/// giữ wanted cho lần khởi động sau.
/// </summary>
static async Task<int> DaemonAsync(string version)
{
    if (!RequireRoot()) return BadArgs;
    await using var engine = Engine.TryOpen(new MacPaths(), w => Console.Error.WriteLine("Cảnh báo: " + w));
    if (engine is null)
    {
        Console.Error.WriteLine("Đã có phiên LunaDNS khác giữ khoá (ví dụ 'sudo lunadns run').");
        return Pending;
    }
    PrintRollback(engine.StartupRollback);
    PrintSweep(engine.StartupSweep);

    var consoleUser = new ConsoleUser();
    var commands = new DaemonCommands(engine.Features, engine.Journal, version, engine.Settings, engine.DomainList, engine.Loggers.CreateLogger<DaemonCommands>(),
        engine.Resumer, LogReader(engine, consoleUser));
    var stopped = WaitForStopSignalAsync(out var registrations);
    using (registrations)
    {
        await using var server = DaemonServer.Start(DaemonProtocol.SocketPath, commands.HandleAsync, consoleUser.IsAllowed,
            engine.Loggers.CreateLogger<DaemonServer>());
        Console.WriteLine($"LunaDNS {version}: dịch vụ nền nghe {DaemonProtocol.SocketPath}.");
        using var stopResume = new CancellationTokenSource();
        var resume = ResumeAsync(engine, stopResume.Token);
        // E3: service mạng cắm thêm khi Proxy SNI đang bật cũng phải đi qua PAC.
        var serviceWatch = new AutoProxyServiceWatcher(engine.Features, engine.Configurator.Proxy, engine.Loggers.CreateLogger<AutoProxyServiceWatcher>())
            .RunAsync(stopResume.Token);
        await Task.WhenAny(stopped, server.Completion);
        await stopResume.CancelAsync();
        await resume;
        await serviceWatch;
    }
    var final = await engine.Features.ShutdownAsync();
    PrintRollback(final);
    return final.Success ? Ok : Pending;
}

/// <summary>get-log (F3): log của chính tiến trình này, che tên người đang ngồi trước máy (hỏi lại mỗi lần) và tên máy.</summary>
static DaemonLogReader LogReader(Engine engine, ConsoleUser consoleUser) =>
    new(engine.Paths.LogDirectory, consoleUser.CurrentName, Environment.MachineName);

/// <summary>Ranh giới của việc nền: lỗi lạ chỉ ghi ra stderr (launchd log), không làm daemon chết.</summary>
static async Task ResumeAsync(Engine engine, CancellationToken cancellationToken)
{
    try
    {
        await engine.Resumer.RunAsync(engine.StartupRollback.Success, cancellationToken);
    }
    catch (Exception ex) when (ex is not OutOfMemoryException)
    {
        Console.Error.WriteLine($"Tự bật lại lỗi: {ex}");
    }
}

static async Task<int> InstallAsync()
{
    if (!RequireRoot()) return BadArgs;
    var installer = new Installer(new ProcessRunner(), Console.WriteLine);
    return await installer.InstallAsync(AppContext.BaseDirectory) ? Ok : Pending;
}

static async Task<int> UninstallAsync()
{
    if (!RequireRoot()) return BadArgs;
    new Installer(new ProcessRunner(), Console.WriteLine).Uninstall();
    var code = Cleanup();
    if (code != Ok)
    {
        Console.Error.WriteLine($"Giữ lại {MacPaths.DefaultRoot} vì còn thay đổi chưa hoàn tác.");
        return code;
    }
    if (Directory.Exists(MacPaths.DefaultRoot)) Directory.Delete(MacPaths.DefaultRoot, recursive: true);
    Console.WriteLine("Đã gỡ LunaDNS khỏi máy.");
    await Task.CompletedTask;
    return Ok;
}

internal sealed class Registrations(IDisposable[] items) : IDisposable
{
    public void Dispose()
    {
        foreach (var item in items) item.Dispose();
    }
}
