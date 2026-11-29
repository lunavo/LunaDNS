using System.Globalization;
using Microsoft.Extensions.Logging;

namespace LunaDns.Core.Settings;

/// <summary>Đọc/ghi file cấu hình dùng chung cho settings, profiles, domain-list: ghi tạm + flush xuống đĩa + move; đọc lỗi IO không ném.</summary>
internal static partial class AtomicFile
{
    /// <summary>Ghi tạm cạnh file đích, flush tới đĩa rồi thay file đích. Tạo thư mục cha nếu chưa có.</summary>
    public static void Write(string path, ReadOnlySpan<byte> bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Đọc cả file. Lỗi IO/quyền (file bị khoá, ổ lỗi) thì trả null, người gọi dùng mặc định; không ném.</summary>
    public static byte[]? TryRead(string path, ILogger logger)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogReadFailed(logger, path, ex);
            return null;
        }
    }

    /// <summary>Đổi tên file hỏng sang <c>.corrupt-&lt;giờ&gt;</c> để chẩn đoán. Đổi tên lỗi thì chỉ log, không ném.</summary>
    public static void Quarantine(string path, ILogger logger)
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var target = $"{path}.corrupt-{stamp}";
        try
        {
            for (var n = 1; File.Exists(target) || Directory.Exists(target); n++)
                target = string.Create(CultureInfo.InvariantCulture, $"{path}.corrupt-{stamp}-{n}");
            File.Move(path, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogQuarantineFailed(logger, path, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Không đọc được {Path}; dùng giá trị mặc định.")]
    private static partial void LogReadFailed(ILogger logger, string path, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Không cách ly được file hỏng {Path}; để nguyên, lần lưu sau ghi đè.")]
    private static partial void LogQuarantineFailed(ILogger logger, string path, Exception error);
}
