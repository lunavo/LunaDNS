using LunaDns.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace LunaDns.Core.Domains;

public sealed record DomainListStoreData(DomainListUpdate? Current, long HighestSerial, DateTimeOffset? CheckedAt)
{
    public static DomainListStoreData Empty { get; } = new(null, 0, null);
}

/// <summary>
/// domain-list.json trong thư mục dữ liệu đã có ACL (spec D4 "Lưu trữ và quyền"). Lúc nạp luôn xác minh lại chữ ký;
/// sai thì chạy với lớp 1 nhưng vẫn giữ HighestSerial (chống hạ cấp). Ghi: file tạm rồi move, như JsonFileSettingsStore.
/// </summary>
public sealed class DomainListStore(string path, IReadOnlyDictionary<string, string> keys, ILogger? logger = null)
{
    private readonly ILogger _logger = logger ?? NullLogger.Instance;

    public DomainListStoreData Load()
    {
        if (!File.Exists(path)) return DomainListStoreData.Empty;
        DomainListFile? file;
        try
        {
            var raw = AtomicFile.TryRead(path, _logger);
            if (raw is null) return DomainListStoreData.Empty;
            file = JsonSerializer.Deserialize(raw, DomainListJsonContext.Default.DomainListFile);
        }
        catch (JsonException)
        {
            AtomicFile.Quarantine(path, _logger);
            return DomainListStoreData.Empty;
        }
        if (file is null) return DomainListStoreData.Empty;

        DomainListUpdate? current = null;
        if (file.Envelope is { } envelope)
        {
            try
            {
                var verified = DomainListVerifier.Verify(Convert.FromBase64String(envelope), keys, file.HighestSerial, requireNewer: false);
                if (verified.Outcome == DomainListOutcome.Accepted) current = verified.Update;
            }
            catch (FormatException)
            {
                // Base64 hỏng: coi như không có bản lớp 2.
            }
        }
        return new DomainListStoreData(current, file.HighestSerial, file.CheckedAt);
    }

    public void Save(DomainListStoreData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var file = new DomainListFile(data.Current is { } c ? Convert.ToBase64String(c.File) : null, data.HighestSerial, data.CheckedAt);
        AtomicFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(file, DomainListJsonContext.Default.DomainListFile));
    }
}
