using System.Net.Sockets;

namespace LunaDns.Core.Probing;

/// <summary>Vì sao một lần bắt tay TLS thử không thành công (None = thành công).</summary>
public enum HandshakeFailure
{
    None,
    ConnectTimeout,
    ConnectRefused,
    ConnectReset,
    TlsTimeout,
    TlsReset,
    CertInvalid,
    Other,

    /// <summary>No handshake was tried: DoH returned no address for the host.</summary>
    NoAddress,
}

/// <summary>Kết quả một lần bắt tay thử: lý do lỗi (nếu có), họ địa chỉ đã dùng và thời gian đã tốn.</summary>
public sealed record HandshakeOutcome(HandshakeFailure Failure, AddressFamily Family, TimeSpan Elapsed)
{
    public bool Success => Failure == HandshakeFailure.None;

    public static HandshakeOutcome Ok(AddressFamily family, TimeSpan elapsed) => new(HandshakeFailure.None, family, elapsed);
}
