using System.Security.Principal;
using System.Text;

namespace LunaDns.Platform.Windows.Install;

/// <summary>Task tự chạy khi đăng nhập (spec F1). Khác task dọn dẹp: thuộc về người dùng đang chạy app, không phải SYSTEM.</summary>
public interface IAutostartTaskStore
{
    /// <summary>Đường dẫn exe mà task đang trỏ tới; null khi chưa có task.</summary>
    string? ReadExe();

    /// <summary>Tạo hoặc thay task chạy exePath --minimized cho người dùng hiện tại. Lỗi ném InvalidOperationException.</summary>
    void Register(string exePath);

    /// <summary>Xoá nếu có; không có thì không làm gì. Lỗi ném InvalidOperationException.</summary>
    void Delete();
}

/// <summary>
/// Như SchtasksCleanupTaskStore: XML tạm ghi trong xmlDirectory (thư mục dữ liệu đã ACL), không phải %TEMP%.
/// Task của người dùng đang chạy tiến trình (\LunaDNS\Autostart-&lt;SID&gt;); --uninstall chạy nâng quyền bởi chính người dùng
/// đó nên xoá đúng task của họ.
/// </summary>
public sealed class SchtasksAutostartTaskStore : IAutostartTaskStore
{
    private readonly string _xmlDirectory;
    private readonly string _sid;

    public SchtasksAutostartTaskStore(string xmlDirectory)
    {
        _xmlDirectory = xmlDirectory;
        _sid = WindowsIdentity.GetCurrent().User?.Value ?? throw new InvalidOperationException("Không biết SID người dùng hiện tại.");
        TaskName = AutostartTaskDefinition.TaskNameFor(_sid);
    }

    public string TaskName { get; }

    public string? ReadExe()
    {
        var result = Schtasks.Run("/Query", "/TN", TaskName, "/XML");
        return result.ExitCode == 0 ? AutostartTaskDefinition.ExeFromXml(result.Output) : null;
    }

    public void Register(string exePath)
    {
        var xmlFile = Path.Combine(_xmlDirectory, "autostart-task.xml");
        File.WriteAllText(xmlFile, AutostartTaskDefinition.BuildXml(exePath, _sid), Encoding.Unicode);
        try
        {
            var result = Schtasks.Run("/Create", "/TN", TaskName, "/XML", xmlFile, "/F");
            if (result.ExitCode != 0) throw new InvalidOperationException($"schtasks /Create trả {result.ExitCode}: {result.Error}");
        }
        finally
        {
            File.Delete(xmlFile);
        }
    }

    public void Delete()
    {
        if (Schtasks.Run("/Query", "/TN", TaskName).ExitCode != 0) return;
        var result = Schtasks.Run("/Delete", "/TN", TaskName, "/F");
        if (result.ExitCode != 0) throw new InvalidOperationException($"schtasks /Delete trả {result.ExitCode}: {result.Error}");
    }
}
