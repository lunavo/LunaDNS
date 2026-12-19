using LunaDns.Core.Features;
using LunaDns.Core.Probing;

namespace LunaDns.App.NetworkProfiles;

/// <summary>Kết quả Kiểm tra nhóm Steam đối với hồ sơ mạng (0.16 mục 4).</summary>
internal enum NetworkCheckKind
{
    /// <summary>Mọi host Steam qua được với công tắc đang bật.</summary>
    Passes,
    /// <summary>Qua được nếu bật thêm công tắc trong <see cref="NetworkCheck.Missing"/>; hồ sơ không cũ.</summary>
    NeedsFeatures,
    /// <summary>Có host Steam không vào được, hoặc DNS vẫn bị đè dù Định tuyến DNS đang bật.</summary>
    Blocked,
    /// <summary>Lần Kiểm tra không có host Steam nào (người dùng bỏ nhóm Steam).</summary>
    NotApplicable,
}

/// <summary>Phân loại kết quả Kiểm tra cho nhóm Steam; thay <c>NetworkProfileCoordinator.Passes</c> cũ.</summary>
internal sealed record NetworkCheck(NetworkCheckKind Kind, ProbeRemedies Missing)
{
    public static NetworkCheck Classify(IReadOnlyList<ProbeResult> results, FeatureStatus status)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(status);
        var steam = results.Where(r => ProbeTargets.Steam.Contains(r.Host, StringComparer.OrdinalIgnoreCase)).ToList();
        if (steam.Count == 0) return new(NetworkCheckKind.NotApplicable, ProbeRemedies.None);
        // DnsPoisoned khi Định tuyến DNS đang bật: DNS bị đè (VPN, hosts), bật thêm gì cũng không qua.
        if (steam.Any(r => r.Verdict == ProbeVerdict.Unreachable || (r.Verdict == ProbeVerdict.DnsPoisoned && status.DnsRouting)))
            return new(NetworkCheckKind.Blocked, ProbeRemedies.None);
        // SniFiltered đạt khi Proxy SNI bật (như Passes cũ). Chưa bật thì đề xuất như ProbeAdvisor: Proxy SNI kèm Định tuyến DNS.
        var pending = steam.Where(r => r.Verdict == ProbeVerdict.DnsPoisoned || (r.Verdict == ProbeVerdict.SniFiltered && !status.SniProxy));
        var missing = ProbeAdvisor.Recommend(pending) & ~status.Remedies;
        return missing == ProbeRemedies.None ? new(NetworkCheckKind.Passes, missing) : new(NetworkCheckKind.NeedsFeatures, missing);
    }
}
