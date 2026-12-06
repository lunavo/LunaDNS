namespace LunaDns.App.Updates;

/// <summary>{DataDirectory}/updates. Windows tạo bằng ACL chỉ admin ghi (PlatformInfo.CreateUpdateFolder).</summary>
internal sealed class UpdateFolder(string path, Action<string> create)
{
    public string Path { get; } = path;

    /// <summary>Xoá sạch rồi tạo lại; trước mỗi lần tải.</summary>
    public void Reset()
    {
        if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        create(Path);
    }

    /// <summary>Lúc mở app: xoá bản cài cũ. Setup vừa cài xong có thể còn giữ file ⇒ bỏ qua lỗi.</summary>
    public void TryClear()
    {
        try
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
