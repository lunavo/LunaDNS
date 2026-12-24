using System.Globalization;
using System.Net.Sockets;
using LunaDns.Core.Dns;
using LunaDns.Core.Tls;

namespace LunaDns.Core.Probing;

/// <summary>Chữ trung tính (không phụ thuộc giao diện) mô tả cấu hình và lượt bắt tay, dùng cho báo cáo và bản tóm tắt chép được.</summary>
public static class TuningText
{
    /// <summary>"FirstByte · 0 ms · Cloudflare"; Tự nhập không lộ URL.</summary>
    public static string Summary(DohProvider doh, TuneCandidate candidate) =>
        $"{Candidate(candidate)} · {(doh == DohProvider.Custom ? "Tự nhập" : DohCatalog.Get(doh).Name)}";

    /// <summary>"FirstByte + tách record · 10 ms".</summary>
    public static string Candidate(TuneCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return string.Create(CultureInfo.InvariantCulture,
            $"{(candidate.Split.Mode == SplitMode.MidSni ? "MidSni" : "FirstByte")}{(candidate.Split.Records ? " + tách record" : string.Empty)} · {candidate.DelayMs} ms");
    }

    /// <summary>"TlsTimeout 3000 ms v4", or "NoAddress" when nothing was tried.</summary>
    public static string Describe(HandshakeOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (outcome.Failure == HandshakeFailure.NoAddress) return nameof(HandshakeFailure.NoAddress);
        return string.Create(CultureInfo.InvariantCulture,
            $"{(outcome.Success ? "Ok" : outcome.Failure.ToString())} {(long)outcome.Elapsed.TotalMilliseconds} ms {(outcome.Family == AddressFamily.InterNetworkV6 ? "v6" : "v4")}");
    }
}

