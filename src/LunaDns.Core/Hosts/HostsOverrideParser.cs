using System.Net;
using System.Text;
using LunaDns.Core.Domains;

namespace LunaDns.Core.Hosts;

/// <summary>
/// Chỉ đọc nội dung hosts (K5): trả các dòng ánh xạ tên miền đang định tuyến mà không phải dòng của LunaDNS.
/// UTF-16 ⇒ <see cref="HostsOverrides.Unreadable"/>; không bao giờ ném vì nội dung.
/// </summary>
public static class HostsOverrideParser
{
    public static HostsOverrides Parse(ReadOnlySpan<byte> content, IEnumerable<string> domains)
    {
        ArgumentNullException.ThrowIfNull(domains);
        ReadOnlySpan<byte> utf16Le = [0xFF, 0xFE];
        ReadOnlySpan<byte> utf16Be = [0xFE, 0xFF];
        if (content.StartsWith(utf16Le) || content.StartsWith(utf16Be)) return HostsOverrides.Unreadable;
        ReadOnlySpan<byte> utf8Bom = [0xEF, 0xBB, 0xBF];
        if (content.StartsWith(utf8Bom)) content = content[utf8Bom.Length..];

        var routed = domains as IReadOnlyCollection<string> ?? [.. domains];
        var found = new List<HostsOverride>();
        var seen = new HashSet<HostsOverride>();
        var from = 0;
        while (from < content.Length)
        {
            var newline = content[from..].IndexOf((byte)'\n');
            var end = newline < 0 ? content.Length : from + newline + 1;
            var line = content[from..end].TrimEnd("\r\n"u8);
            from = end;
            if (HostsEditor.IsOwnLine(line)) continue;

            var text = Encoding.UTF8.GetString(line);
            var hash = text.IndexOf('#', StringComparison.Ordinal);
            if (hash >= 0) text = text[..hash];
            var tokens = text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 2 || !IPAddress.TryParse(tokens[0], out _)) continue;
            foreach (var token in tokens.Skip(1))
            {
                var host = DomainMatcher.Normalize(token);
                if (!DomainMatcher.Matches(host, routed)) continue;
                var entry = new HostsOverride(host, tokens[0]);
                if (seen.Add(entry)) found.Add(entry);
            }
        }
        return found.Count == 0 ? HostsOverrides.None : new HostsOverrides(true, found);
    }
}
