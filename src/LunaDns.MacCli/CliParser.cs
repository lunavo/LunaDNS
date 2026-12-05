namespace LunaDns.MacCli;

internal enum CliVerb
{
    Help,
    Version,
    On,
    Off,
    AutoResume,
    Status,
    Run,
    Daemon,
    Cleanup,
    Install,
    Uninstall,
    Invalid,
}

/// <param name="Error">Câu báo lỗi cho stderr khi <see cref="Verb"/> là Invalid (lệnh lạ, tuỳ chọn lạ, thiếu/thừa tham số).</param>
internal sealed record CliCommand(CliVerb Verb, bool Proxy = false, bool AllowProxyOverride = false, bool Enabled = false, string? Error = null);

/// <summary>
/// Đọc dòng lệnh <c>lunadns</c> (E6). Tuỳ chọn lạ hoặc thừa tham số là lỗi (mã thoát 2) thay vì bị lờ đi: gõ nhầm
/// <c>lunadns on --proxxy</c> không được âm thầm bật mỗi DNS.
/// </summary>
internal static class CliParser
{
    private const string Proxy = "--proxy";
    private const string AllowOverride = "--allow-proxy-override";

    public static CliCommand Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Count == 0) return new(CliVerb.Help);
        var rest = args.Skip(1).ToList();
        return args[0] switch
        {
            "help" or "--help" or "-h" => NoArguments(CliVerb.Help, rest),
            "--version" or "-v" or "version" => NoArguments(CliVerb.Version, rest),
            "on" => WithProxyOptions(CliVerb.On, rest),
            "run" => WithProxyOptions(CliVerb.Run, rest),
            "off" => NoArguments(CliVerb.Off, rest),
            "status" => NoArguments(CliVerb.Status, rest),
            "daemon" => NoArguments(CliVerb.Daemon, rest),
            "cleanup" => NoArguments(CliVerb.Cleanup, rest),
            "install" => NoArguments(CliVerb.Install, rest),
            "uninstall" => NoArguments(CliVerb.Uninstall, rest),
            "auto-resume" => rest is [var value] && value is "on" or "off"
                ? new CliCommand(CliVerb.AutoResume, Enabled: value == "on")
                : Invalid("auto-resume cần đúng một tham số: on hoặc off."),
            var other => Invalid(other.StartsWith('-') ? $"Tuỳ chọn không hiểu: {other}" : $"Lệnh không hiểu: {other}"),
        };
    }

    private static CliCommand NoArguments(CliVerb verb, List<string> rest) =>
        rest.Count == 0 ? new(verb) : Invalid(Unknown(rest[0]));

    private static CliCommand WithProxyOptions(CliVerb verb, List<string> rest)
    {
        var proxy = false;
        var allow = false;
        foreach (var option in rest)
        {
            switch (option)
            {
                case Proxy:
                    proxy = true;
                    break;
                case AllowOverride:
                    allow = true;
                    break;
                default:
                    return Invalid(Unknown(option));
            }
        }
        return new(verb, proxy, allow);
    }

    private static string Unknown(string argument) =>
        argument.StartsWith('-') ? $"Tuỳ chọn không hiểu: {argument}" : $"Tham số thừa: {argument}";

    private static CliCommand Invalid(string error) => new(CliVerb.Invalid, Error: error);
}
