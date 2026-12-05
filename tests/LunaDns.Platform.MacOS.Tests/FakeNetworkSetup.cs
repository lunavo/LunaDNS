using LunaDns.Platform.MacOS.Processes;
using LunaDns.Platform.MacOS.Proxy;

namespace LunaDns.Platform.MacOS.Tests;

/// <summary>networksetup giả: giữ URL/trạng thái auto-proxy và proxy thủ công của từng service, ghi lại mọi lệnh đổi.</summary>
internal sealed class FakeNetworkSetup : IProcessRunner
{
    public const string ServiceOrder = """
        An asterisk (*) denotes that a network service is disabled.
        (1) Luna Ethernet
        (Hardware Port: AX88179A, Device: en7)

        (2) Luna Wifi
        (Hardware Port: Wi-Fi, Device: en0)

        (*) Old USB
        (Hardware Port: USB 10/100 LAN, Device: en5)

        (3) Surfshark. WireGuard
        (Hardware Port: com.surfshark.vpnclient.macos.direct, Device: )

        """;

    public Dictionary<string, (string? Url, bool Enabled)> Auto { get; } = new(StringComparer.Ordinal)
    {
        ["Luna Ethernet"] = (null, false),
        ["Luna Wifi"] = ("http://127.0.0.1:8099/canopi.pac", false),
        ["Old USB"] = (null, false),
        ["Surfshark. WireGuard"] = (null, false),
    };

    private readonly List<(string Name, string Device)> _extra = [];

    /// <summary>Cắm thêm một card (như USB LAN) sau khi dịch vụ đã chạy.</summary>
    public void AddService(string name, string device)
    {
        _extra.Add((name, device));
        Auto[name] = (null, false);
    }

    public HashSet<string> ManualProxy { get; } = new(StringComparer.Ordinal);

    public List<string> Changes { get; } = [];

    public List<string> Calls { get; } = [];

    /// <summary>Lần -setautoproxyurl kế tiếp trả mã 4 với câu này (một lần), như networksetup thật khi service vừa đổi tên.</summary>
    public string? FailNextSetUrl { get; set; }

    /// <summary>-listnetworkserviceorder lỗi (giả lập networksetup hỏng).</summary>
    public bool FailList { get; set; }

    /// <summary>-getautoproxyurl của các service này lỗi (service vừa bị đổi tên hay gỡ giữa chừng).</summary>
    public HashSet<string> FailGet { get; } = new(StringComparer.Ordinal);

    public ProcessResult Run(string fileName, IReadOnlyList<string> arguments)
    {
        Calls.Add(fileName + " " + string.Join(' ', arguments));
        if (fileName != NetworkSetupAutoProxy.Tool) return new ProcessResult(0, "");
        var cmd = arguments[0];
        switch (cmd)
        {
            case "-listnetworkserviceorder" when FailList:
                return new ProcessResult(1, "** Error: giả lập");
            case "-listnetworkserviceorder":
                return new ProcessResult(0, ServiceOrder + string.Concat(_extra.Select((e, i) =>
                    $"({4 + i}) {e.Name}\n(Hardware Port: Test, Device: {e.Device})\n\n")));
            case "-getautoproxyurl" when FailGet.Contains(arguments[1]):
                return new ProcessResult(4, "** Error: giả lập");
            case "-getautoproxyurl":
                var (url, enabled) = Auto[arguments[1]];
                return new ProcessResult(0, $"URL: {url ?? "(null)"}\nEnabled: {(enabled ? "Yes" : "No")}\n");
            case "-getwebproxy":
            case "-getsecurewebproxy":
                return new ProcessResult(0, $"Enabled: {(ManualProxy.Contains(arguments[1]) ? "Yes" : "No")}\nServer: 127.0.0.1\nPort: 9090\n");
            case "-setautoproxyurl" when FailNextSetUrl is { } failure:
                FailNextSetUrl = null;
                return new ProcessResult(4, failure);
            case "-setautoproxyurl":
                Auto[arguments[1]] = (arguments[2], true);
                Changes.Add($"url {arguments[1]} {arguments[2]}");
                return new ProcessResult(0, "");
            case "-setautoproxystate":
                Auto[arguments[1]] = (Auto[arguments[1]].Url, arguments[2] == "on");
                Changes.Add($"state {arguments[1]} {arguments[2]}");
                return new ProcessResult(0, "");
            default:
                return new ProcessResult(4, "** Error: unknown");
        }
    }
}
