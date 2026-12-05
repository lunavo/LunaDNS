namespace LunaDns.Core.Hosts;

/// <summary>Một dòng hosts do phần mềm khác thêm cho tên miền đang định tuyến. Host đã chuẩn hoá (chữ thường, không dấu chấm cuối).</summary>
public sealed record HostsOverride(string Host, string Address);

/// <summary>
/// Kết quả đọc file hosts (K5). <see cref="Readable"/> = false: file UTF-16 hoặc không đọc được, <see cref="Entries"/> rỗng
/// (khác với "đọc được và không có dòng lạ").
/// </summary>
public sealed record HostsOverrides(bool Readable, IReadOnlyList<HostsOverride> Entries)
{
    public static HostsOverrides Unreadable { get; } = new(false, []);

    public static HostsOverrides None { get; } = new(true, []);
}
