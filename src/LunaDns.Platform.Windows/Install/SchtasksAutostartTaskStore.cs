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

/// <summary>Như SchtasksCleanupTaskStore: XML tạm ghi trong xmlDirectory (thư mục dữ liệu đã ACL), không phải %TEMP%.</summary>
public sealed class SchtasksAutostartTaskStore(string xmlDirectory, string taskName = AutostartTaskDefinition.TaskName) : IAutostartTaskStore
{
    public string? ReadExe()
    {
        var result = Schtasks.Run("/Query", "/TN", taskName, "/XML");
        return result.ExitCode == 0 ? AutostartTaskDefinition.ExeFromXml(result.Output) : null;
    }

    public void Register(string exePath)
    {
        var sid = WindowsIdentity.GetCurrent().User?.Value ?? throw new InvalidOperationException("Không biết SID người dùng hiện tại.");
        var xmlFile = Path.Combine(xmlDirectory, "autostart-task.xml");
        File.WriteAllText(xmlFile, AutostartTaskDefinition.BuildXml(exePath, sid), Encoding.Unicode);
        try
        {
            var result = Schtasks.Run("/Create", "/TN", taskName, "/XML", xmlFile, "/F");
            if (result.ExitCode != 0) throw new InvalidOperationException($"schtasks /Create trả {result.ExitCode}: {result.Error}");
        }
        finally
        {
            File.Delete(xmlFile);
        }
    }

    public void Delete()
    {
        if (Schtasks.Run("/Query", "/TN", taskName).ExitCode != 0) return;
        var result = Schtasks.Run("/Delete", "/TN", taskName, "/F");
        if (result.ExitCode != 0) throw new InvalidOperationException($"schtasks /Delete trả {result.ExitCode}: {result.Error}");
    }
}
