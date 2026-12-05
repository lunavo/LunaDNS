using LunaDns.Core.Hosts;

namespace LunaDns.App.ViewModels;

/// <summary>
/// K5: câu cảnh báo dòng hosts lạ đè tên miền đang định tuyến (vd. "1.2.3.4 steamcommunity.com" do công cụ khác ghi).
/// Chỉ báo và mở thư mục hosts; LunaDNS không bao giờ sửa dòng của người khác. Không đọc được file thì im lặng.
/// </summary>
internal static class HostsWarning
{
    private const int MaxListed = 3;

    public static string? Text(HostsOverrides? overrides)
    {
        if (overrides is not { Readable: true, Entries.Count: > 0 }) return null;
        var listed = string.Join(", ", overrides.Entries.Take(MaxListed).Select(e => $"{e.Host} → {e.Address}"));
        if (overrides.Entries.Count > MaxListed) listed += ", …";
        return Strings.Format(nameof(Strings.HostsOverridesFormat), overrides.Entries.Count, listed);
    }
}
