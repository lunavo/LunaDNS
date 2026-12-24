namespace LunaDns.Core.Dns;

/// <summary>
/// URL DoH tự nhập (D2). IP lưu dạng chuỗi cho gọn JSON; <see cref="CustomDohParser.ToServer"/> parse lúc dựng máy chủ.
/// <see cref="ResolvedAddresses"/> lấy qua DoH dựng sẵn lúc bấm Lưu hoặc Đo, không bao giờ qua DNS hệ thống.
/// </summary>
public sealed record CustomDoh
{
    /// <summary>Limits the macOS background service enforces; Windows keeps its own settings unchanged.</summary>
    public const int MaxEndpointLength = 2048;

    public const int MaxAddresses = 16;

    public string Endpoint { get; init; } = string.Empty;

    /// <summary>Ô "IP (tuỳ chọn)". Có thì dùng, không hỏi DoH.</summary>
    public IReadOnlyList<string> ManualAddresses { get; init; } = [];

    public IReadOnlyList<string> ResolvedAddresses { get; init; } = [];

    public bool SameAs(CustomDoh? other) =>
        other is not null
        && string.Equals(Endpoint, other.Endpoint, StringComparison.Ordinal)
        && ManualAddresses.SequenceEqual(other.ManualAddresses, StringComparer.Ordinal)
        && ResolvedAddresses.SequenceEqual(other.ResolvedAddresses, StringComparer.Ordinal);

    public CustomDoh Capped() =>
        this with { ManualAddresses = [.. ManualAddresses.Take(MaxAddresses)], ResolvedAddresses = [.. ResolvedAddresses.Take(MaxAddresses)] };
}
