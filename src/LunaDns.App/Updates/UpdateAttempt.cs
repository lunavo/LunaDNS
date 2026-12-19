namespace LunaDns.App.Updates;

/// <summary>
/// 0.15.2: ghi phiên bản đích ngay trước khi chạy Setup im lặng. GUI đã thoát nên Setup lỗi thì người dùng chỉ thấy app biến mất;
/// lần mở app sau, nếu vẫn chưa lên bản đích thì báo một lần kèm nhật ký Setup. Mọi lỗi đọc/ghi đều bỏ qua.
/// </summary>
internal static class UpdateAttempt
{
    public const string FileName = "update-attempt.txt";

    public const string SetupLogName = "update-setup.log";

    public static void Record(string file, Version target)
    {
        ArgumentNullException.ThrowIfNull(target);
        try
        {
            File.WriteAllText(file, UpdateChecker.Normalize(target).ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Đọc rồi xoá dấu. Trả bản đích khi app vẫn thấp hơn nó (lần cập nhật trước chưa xong), ngược lại null.</summary>
    public static Version? TakeFailed(string file, Version current)
    {
        ArgumentNullException.ThrowIfNull(current);
        string text;
        try
        {
            if (!File.Exists(file)) return null;
            text = File.ReadAllText(file).Trim();
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        if (!Version.TryParse(text, out var target)) return null;
        target = UpdateChecker.Normalize(target);
        return target > UpdateChecker.Normalize(current) ? target : null;
    }
}
