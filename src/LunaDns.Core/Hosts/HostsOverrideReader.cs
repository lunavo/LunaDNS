using LunaDns.Core.Platform;
using Microsoft.Extensions.Logging;

namespace LunaDns.Core.Hosts;

/// <summary>Đọc file hosts để App biết dòng lạ cho tên miền đang định tuyến (K5). Chỉ đọc, không sửa file.</summary>
public interface IHostsOverrideReader
{
    /// <param name="domains">Tên miền đang định tuyến (đã chuẩn hoá, chữ thường).</param>
    HostsOverrides Read(IEnumerable<string> domains);
}

public sealed partial class HostsOverrideReader(Func<byte[]> readHosts, ILogger logger) : IHostsOverrideReader
{
    public HostsOverrides Read(IEnumerable<string> domains)
    {
        ArgumentNullException.ThrowIfNull(domains);
        try
        {
            var result = HostsOverrideParser.Parse(readHosts(), domains);
            if (!result.Readable) LogUnsupported(logger);
            else if (result.Entries.Count > 0) LogFound(logger, result.Entries.Count);
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ConfiguratorException)
        {
            LogReadFailed(logger, ex);
            return HostsOverrides.Unreadable;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "File hosts có {Count} dòng của phần mềm khác cho tên miền đang định tuyến")]
    private static partial void LogFound(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "File hosts dạng UTF-16, không kiểm tra được dòng lạ")]
    private static partial void LogUnsupported(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Không đọc được file hosts để kiểm tra dòng lạ")]
    private static partial void LogReadFailed(ILogger logger, Exception exception);
}
