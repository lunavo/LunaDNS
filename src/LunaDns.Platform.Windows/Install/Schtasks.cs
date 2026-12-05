using System.Diagnostics;

namespace LunaDns.Platform.Windows.Install;

/// <summary>Gọi %SystemRoot%\System32\schtasks.exe (đường dẫn tuyệt đối, không tra PATH).</summary>
internal static class Schtasks
{
    private static readonly string Exe = Path.Combine(Environment.SystemDirectory, "schtasks.exe");

    public static (int ExitCode, string Output, string Error) Run(params string[] args)
    {
        var info = new ProcessStartInfo(Exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Không chạy được schtasks.exe.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return (process.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult().Trim());
    }
}
