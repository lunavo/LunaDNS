using System.Xml.Linq;

namespace LunaDns.Platform.Windows.Install;

/// <summary>
/// XML của task \LunaDNS\Autostart-&lt;SID&gt; (spec F1): chạy "LunaDNS.exe --minimized" khi chính người dùng này đăng nhập, trễ 10 giây.
/// InteractiveToken + HighestAvailable: app cần quyền admin, task đưa token đã nâng quyền vào phiên của người dùng mà không hiện UAC.
/// Tên theo SID: task nằm trong thư viện chung của máy, một tên chung thì người dùng thứ hai bật sẽ ghi đè task của người đầu
/// (và tắt hay --uninstall của người này xoá mất task của người kia).
/// </summary>
public static class AutostartTaskDefinition
{
    public const string TaskPrefix = @"\LunaDNS\Autostart-";

    public const string Argument = "--minimized";

    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>\LunaDNS\Autostart-&lt;SID&gt;. SID phải đúng dạng S-1-… (chỉ chữ số và gạch nối) để không thành đường dẫn khác.</summary>
    public static string TaskNameFor(string userSid)
    {
        ArgumentException.ThrowIfNullOrEmpty(userSid);
        if (!userSid.StartsWith("S-1-", StringComparison.Ordinal) || !userSid.Skip(2).All(c => char.IsAsciiDigit(c) || c == '-'))
            throw new ArgumentException("Không phải SID người dùng.", nameof(userSid));
        return TaskPrefix + userSid;
    }

    public static string BuildXml(string exePath, string userSid)
    {
        ArgumentException.ThrowIfNullOrEmpty(exePath);
        ArgumentException.ThrowIfNullOrEmpty(userSid);
        if (!Path.IsPathFullyQualified(exePath)) throw new ArgumentException("Cần đường dẫn tuyệt đối.", nameof(exePath));

        var task = new XElement(Ns + "Task", new XAttribute("version", "1.2"),
            new XElement(Ns + "RegistrationInfo",
                new XElement(Ns + "Description", "Mở LunaDNS xuống khay khi người dùng đăng nhập.")),
            new XElement(Ns + "Triggers",
                new XElement(Ns + "LogonTrigger",
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "UserId", userSid),
                    new XElement(Ns + "Delay", "PT10S"))),
            new XElement(Ns + "Principals",
                new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                    new XElement(Ns + "UserId", userSid),
                    new XElement(Ns + "LogonType", "InteractiveToken"),
                    new XElement(Ns + "RunLevel", "HighestAvailable"))),
            new XElement(Ns + "Settings",
                new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                new XElement(Ns + "ExecutionTimeLimit", "PT0S"),
                // Mặc định của Task Scheduler là 7 (dưới bình thường): app proxy/DNS chạy chậm khi máy bận.
                new XElement(Ns + "Priority", "4"),
                new XElement(Ns + "Enabled", "true")),
            new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                new XElement(Ns + "Exec",
                    new XElement(Ns + "Command", $"\"{exePath}\""),
                    new XElement(Ns + "Arguments", Argument))));

        return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>" + Environment.NewLine + task;
    }

    /// <summary>
    /// Đường dẫn <paramref name="registered"/> đọc từ task có phải <paramref name="exePath"/> không, không phân biệt hoa thường.
    /// stdout của schtasks theo code page OEM nên ký tự ngoài ASCII đọc về thành <c>?</c>: dấu <c>?</c> ở bản đọc được khớp mọi
    /// ký tự (cả một cặp surrogate), để thư mục có dấu không bị báo StalePath sai. Đường dẫn Windows không chứa <c>?</c> thật.
    /// </summary>
    public static bool SameExe(string registered, string exePath)
    {
        ArgumentNullException.ThrowIfNull(registered);
        ArgumentNullException.ThrowIfNull(exePath);
        return Matches(registered, 0, exePath, 0);
    }

    private static bool Matches(string registered, int i, string exe, int j)
    {
        for (; i < registered.Length; i++, j++)
        {
            if (j >= exe.Length) return false;
            if (registered[i] != '?')
            {
                if (char.ToUpperInvariant(registered[i]) != char.ToUpperInvariant(exe[j])) return false;
                continue;
            }
            // Một dấu ? có thể thay cả một cặp surrogate (emoji): thử nhánh nuốt hai ký tự trước.
            if (j + 1 < exe.Length && char.IsSurrogatePair(exe[j], exe[j + 1]) && Matches(registered, i + 1, exe, j + 2)) return true;
        }
        return j == exe.Length;
    }

    /// <summary>Đường dẫn exe trong XML của task (schtasks /Query /XML); null khi XML không đọc được hay không có Exec.</summary>
    public static string? ExeFromXml(string xml)
    {
        try
        {
            var command = XDocument.Parse(xml).Descendants(Ns + "Exec").FirstOrDefault()?.Element(Ns + "Command")?.Value.Trim();
            return string.IsNullOrEmpty(command) ? null : command.Trim('"');
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }
}
