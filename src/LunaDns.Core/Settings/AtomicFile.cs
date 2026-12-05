using System.Globalization;
using Microsoft.Extensions.Logging;

namespace LunaDns.Core.Settings;

/// <summary>
/// Đọc/ghi file cấu hình dùng chung cho settings, profiles, domain-list: ghi tạm + flush xuống đĩa + move. Đọc gặp lỗi IO (file
/// bị khoá) thì thử lại ngắn rồi ném: trả mặc định ở đây sẽ để lần Save sau ghi đè mất dữ liệu thật. File hỏng (JSON sai) là việc
/// của người gọi: cách ly bằng <see cref="Quarantine"/> rồi dùng mặc định.
/// </summary>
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

    /// <summary>Các lần chờ trước khi đọc lại file đang bị khoá (antivirus, OneDrive, tiến trình khác đang ghi).</summary>
    private static readonly TimeSpan[] ReadRetryDelays =
        [TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(150), TimeSpan.FromMilliseconds(300)];

    /// <summary>
    /// Đọc cả file. Lỗi IO (file bị khoá) thì thử lại sau <see cref="ReadRetryDelays"/>; vẫn lỗi thì log và ném lại, không trả
    /// mặc định. Lỗi quyền ném ngay. File không tồn tại ném <see cref="FileNotFoundException"/> như <see cref="File.ReadAllBytes"/>.
    /// </summary>
    public static byte[] Read(string path, ILogger logger)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return File.ReadAllBytes(path);
            }
            catch (IOException ex) when (ex is not FileNotFoundException and not DirectoryNotFoundException)
            {
                if (attempt >= ReadRetryDelays.Length)
                {
                    LogReadFailed(logger, path, ex);
                    throw;
                }
                Thread.Sleep(ReadRetryDelays[attempt]);
            }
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

    [LoggerMessage(Level = LogLevel.Error, Message = "Không đọc được {Path} (file đang bị khoá?); không dùng mặc định để khỏi ghi đè.")]
    private static partial void LogReadFailed(ILogger logger, string path, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Không cách ly được file hỏng {Path}; để nguyên, lần lưu sau ghi đè.")]
    private static partial void LogQuarantineFailed(ILogger logger, string path, Exception error);
}
