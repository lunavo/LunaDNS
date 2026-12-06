namespace LunaDns.App.Updates;

/// <summary>
/// Bản cài đã khớp manifest ký. Giữ handle chỉ đọc FileShare.Read: không handle ghi nào mở được cho tới Dispose,
/// nên byte đã băm là byte Setup sẽ chạy (spec 0.15.0, mô hình đe doạ).
/// </summary>
internal sealed class VerifiedUpdate(string path, Version version, FileStream handle) : IDisposable
{
    public string Path { get; } = path;

    public Version Version { get; } = version;

    public void Dispose() => handle.Dispose();
}
