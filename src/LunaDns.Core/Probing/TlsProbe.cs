using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using LunaDns.Core.Tls;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LunaDns.Core.Probing;

/// <summary>
/// Bắt tay TLS thật bằng SslStream trên socket trần (không bao giờ qua proxy hệ thống). Chứng chỉ được kiểm tra
/// theo tên host, nên trang chặn hay máy chủ giả không thể qua. Không gửi dữ liệu ứng dụng nào.
/// </summary>
public sealed partial class TlsProbe : ITlsProbe
{
    private readonly int _port;
    private readonly HelloSplit _split;
    private readonly TimeSpan _delay;
    private readonly RemoteCertificateValidationCallback? _validation;
    private readonly TimeSpan _timeout;
    private readonly ILogger _logger;

    public TlsProbe(HelloSplit? split = null, ILogger<TlsProbe>? logger = null, TimeSpan? timeout = null)
        : this(443, split ?? HelloSplit.Default, null, logger, timeout: timeout)
    {
    }

    /// <summary>D3: thử đúng tổ hợp cắt gói + độ trễ mà proxy sẽ dùng.</summary>
    public TlsProbe(HelloSplit split, TimeSpan delay, ILogger<TlsProbe>? logger = null, TimeSpan? timeout = null)
        : this(443, split, null, logger, delay, timeout)
    {
    }

    /// <summary>Cho test: cổng và cách kiểm tra chứng chỉ tuỳ chọn.</summary>
    internal TlsProbe(int port, HelloSplit split, RemoteCertificateValidationCallback? validation, ILogger<TlsProbe>? logger,
        TimeSpan delay = default, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(split);
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(delay, SplitWriter.MaxDelay);
        _port = port;
        _split = split;
        _delay = delay;
        _timeout = timeout ?? Prober.DefaultCheckTimeout;
        _validation = validation;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public async Task<HandshakeOutcome> HandshakeAsync(IPAddress address, string host, bool split, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        var clock = Stopwatch.StartNew();
        var tlsPhase = false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        HandshakeFailure failure;
        Exception? error = null;
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, _port), timeout.Token).ConfigureAwait(false);
            tlsPhase = true;
            Stream transport = new NetworkStream(socket, ownsSocket: false);
            if (split) transport = new SplittingStream(transport, _split, _delay);
            using var ssl = new SslStream(transport, leaveInnerStreamOpen: false);
            var options = new SslClientAuthenticationOptions
            {
                TargetHost = host,
                RemoteCertificateValidationCallback = _validation,
            };
            await ssl.AuthenticateAsClientAsync(options, timeout.Token).ConfigureAwait(false);
            return HandshakeOutcome.Ok(address.AddressFamily, clock.Elapsed);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            error = ex;
            failure = Classify(ex, tlsPhase, timedOut: true);
        }
        catch (Exception ex) when (ex is SocketException or IOException or AuthenticationException)
        {
            error = ex;
            failure = Classify(ex, tlsPhase, timedOut: false);
        }

        var elapsed = clock.Elapsed;
        LogFailed(_logger, host, split, failure, (long)elapsed.TotalMilliseconds, error);
        return new HandshakeOutcome(failure, address.AddressFamily, elapsed);
    }

    /// <summary>Quy lỗi bắt tay về một lý do. <paramref name="tlsPhase"/>: đã nối TCP xong, đang ở bước TLS.</summary>
    internal static HandshakeFailure Classify(Exception ex, bool tlsPhase, bool timedOut)
    {
        if (timedOut) return Timeout(tlsPhase);
        var socket = ex as SocketException ?? (ex.InnerException as SocketException);
        if (socket is not null)
        {
            switch (socket.SocketErrorCode)
            {
                case SocketError.TimedOut: return Timeout(tlsPhase);
                case SocketError.ConnectionRefused: return HandshakeFailure.ConnectRefused;
                case SocketError.ConnectionReset or SocketError.ConnectionAborted: return Reset(tlsPhase);
            }
        }
        if (ex is AuthenticationException)
        {
            if (!tlsPhase) return HandshakeFailure.Other;
            // Bọc lỗi IO bên dưới: kết nối bị cắt giữa bắt tay, không phải chứng chỉ sai.
            return ex.InnerException is IOException or SocketException ? HandshakeFailure.TlsReset : HandshakeFailure.CertInvalid;
        }
        if (ex is IOException && tlsPhase) return HandshakeFailure.TlsReset;
        return HandshakeFailure.Other;

        static HandshakeFailure Timeout(bool tls) => tls ? HandshakeFailure.TlsTimeout : HandshakeFailure.ConnectTimeout;
        static HandshakeFailure Reset(bool tls) => tls ? HandshakeFailure.TlsReset : HandshakeFailure.ConnectReset;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Bắt tay TLS tới {Host} (cắt gói: {Split}) không thành công: {Failure} sau {ElapsedMs} ms")]
    private static partial void LogFailed(ILogger logger, string host, bool split, HandshakeFailure failure, long elapsedMs, Exception? exception);
}
