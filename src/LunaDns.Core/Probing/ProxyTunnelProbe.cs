using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using LunaDns.Core.Proxy;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LunaDns.Core.Probing;

/// <summary>Cài đặt thật của <see cref="IProxyTunnel"/>: TCP tới 127.0.0.1, CONNECT, rồi SslStream kiểm chứng chỉ theo tên host.</summary>
public sealed partial class ProxyTunnelProbe : IProxyTunnel
{
    /// <summary>
    /// Hạn chờ dòng trả lời CONNECT: proxy chỉ trả lời sau khi phân giải DoH + nối upstream (trong
    /// <see cref="SplitProxy.UpstreamConnectTimeout"/>, quá hạn thì 502), nên chờ lâu hơn hạn đó một chút.
    /// </summary>
    public static readonly TimeSpan DefaultReplyTimeout = SplitProxy.UpstreamConnectTimeout + TimeSpan.FromSeconds(1);

    private readonly TimeSpan _replyTimeout;
    private readonly ILogger _logger;

    public ProxyTunnelProbe(TimeSpan? replyTimeout = null, ILogger<ProxyTunnelProbe>? logger = null)
    {
        _replyTimeout = replyTimeout ?? DefaultReplyTimeout;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public async Task<ProxyTunnelResult> ProbeAsync(int proxyPort, string host, CancellationToken cancellationToken)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, proxyPort), cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException ex)
        {
            LogFailed(_logger, host, ex.Message);
            return new ProxyTunnelResult(ProxyTunnelOutcome.Failed, "Không nối được proxy");
        }

        using var stream = new NetworkStream(socket, ownsSocket: false);
        try
        {
            var request = Encoding.ASCII.GetBytes($"CONNECT {host}:443 HTTP/1.1\r\nHost: {host}:443\r\n\r\n");
            await stream.WriteAsync(request, cancellationToken).ConfigureAwait(false);
            int status;
            using (var reply = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                reply.CancelAfter(_replyTimeout);
                try
                {
                    status = await ReadStatusAsync(stream, reply.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // Quá hạn của chính proxy mà vẫn im: proxy hỏng, không phải bận (bận là 503).
                    LogFailed(_logger, host, "proxy không trả lời kịp");
                    return new ProxyTunnelResult(ProxyTunnelOutcome.Failed, "Proxy không trả lời kịp");
                }
            }
            if (status == 503) return new ProxyTunnelResult(ProxyTunnelOutcome.Busy, "503");
            if (status != 200)
            {
                LogFailed(_logger, host, $"HTTP {status}");
                return new ProxyTunnelResult(ProxyTunnelOutcome.Failed, $"HTTP {status}");
            }

            using var ssl = new SslStream(stream, leaveInnerStreamOpen: true);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, cancellationToken)
                .ConfigureAwait(false);
            return new ProxyTunnelResult(ProxyTunnelOutcome.Established);
        }
        catch (Exception ex) when (ex is SocketException or IOException or AuthenticationException or InvalidDataException)
        {
            LogFailed(_logger, host, ex.Message);
            return new ProxyTunnelResult(ProxyTunnelOutcome.Failed, ex.Message);
        }
    }

    /// <summary>Đọc tới hết phần đầu phản hồi (CRLFCRLF) từng byte để không nuốt dữ liệu TLS đi sau; trả mã trạng thái.</summary>
    private static async Task<int> ReadStatusAsync(Stream stream, CancellationToken cancellationToken)
    {
        var head = new List<byte>(64);
        var one = new byte[1];
        while (head.Count < 4096)
        {
            if (await stream.ReadAsync(one, cancellationToken).ConfigureAwait(false) == 0) throw new IOException("Proxy đóng kết nối.");
            head.Add(one[0]);
            var n = head.Count;
            if (n >= 4 && head[n - 4] == '\r' && head[n - 3] == '\n' && head[n - 2] == '\r' && head[n - 1] == '\n') break;
        }
        var line = Encoding.ASCII.GetString([.. head]).Split("\r\n")[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (line.Length < 2 || !int.TryParse(line[1], out var status)) throw new InvalidDataException("Phản hồi proxy không hợp lệ.");
        return status;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "CONNECT qua proxy tới {Host} không thành công: {Reason}")]
    private static partial void LogFailed(ILogger logger, string host, string reason);
}
