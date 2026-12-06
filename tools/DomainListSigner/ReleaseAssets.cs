using System.Security.Cryptography;
using System.Text.RegularExpressions;
using LunaDns.Core.Updates;

namespace LunaDns.DomainListSigner;

/// <summary>
/// sign-release: đọc SHA256SUMS.txt + SHA256SUMS-macos.txt trong thư mục đã tải từ Release nháp, tự băm lại từng file.
/// Bắt buộc có Setup và hai .dmg; mọi tên phải chứa đúng phiên bản. Một lỗi là không ký.
/// </summary>
public static partial class ReleaseAssets
{
    public static (IReadOnlyDictionary<string, ReleaseFile> Files, IReadOnlyList<string> Errors) Collect(string dir, string version)
    {
        var files = new Dictionary<string, ReleaseFile>(StringComparer.Ordinal);
        var errors = new List<string>();
        foreach (var sums in new[] { "SHA256SUMS.txt", "SHA256SUMS-macos.txt" })
        {
            var path = Path.Combine(dir, sums);
            if (!File.Exists(path)) { errors.Add($"Thiếu {sums}."); continue; }
            foreach (var line in File.ReadAllLines(path).Where(l => l.Length > 0))
            {
                var m = SumLine().Match(line);
                if (!m.Success) { errors.Add($"{sums}: dòng lạ \"{line}\"."); continue; }
                var (expected, name) = (m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value);
                if (!name.Contains(version, StringComparison.Ordinal)) { errors.Add($"{name}: tên không chứa {version}."); continue; }
                var file = Path.Combine(dir, name);
                if (!File.Exists(file)) { errors.Add($"{name}: thiếu file."); continue; }
                using var stream = File.OpenRead(file);
                var actual = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                if (actual != expected) { errors.Add($"{name}: SHA-256 lệch với {sums}."); continue; }
                files[name] = new ReleaseFile(actual, stream.Length);
            }
        }
        foreach (var required in new[] { $"LunaDNS-Setup-{version}.exe", $"LunaDNS-{version}-macos-arm64.dmg", $"LunaDNS-{version}-macos-x64.dmg" })
            if (!files.ContainsKey(required) && !errors.Any(e => e.StartsWith(required, StringComparison.Ordinal))) errors.Add($"Thiếu {required} trong SUMS.");
        return (files, errors);
    }

    [GeneratedRegex(@"^([0-9a-fA-F]{64}) [ *](\S.*)$")]
    private static partial Regex SumLine();
}
