using System.Net;
using System.Net.Sockets;
using LunaDns.Core.Dns;
using LunaDns.Core.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LunaDns.Core.Probing;

/// <summary>Một điểm đối chứng: HTTP thường, mong đợi đúng mã và (nếu có) nội dung chứa chuỗi này.</summary>
public sealed record ConnectivityProbe(Uri Uri, int ExpectedStatus, string? ExpectedBody);

/// <summary>
/// D7: phân biệt "mạng chưa thông" (Wi-Fi có captive portal, chưa có Internet) với "bị chặn Steam". HTTP thường tới các điểm
/// đối chứng của nhiều hãng. Chỉ cần MỘT điểm đúng là <see cref="ConnectivityState.Online"/> (chặn telemetry bằng Pi-hole không làm hỏng).
/// Không điểm nào đúng mà có điểm trả lời (chuyển hướng, nội dung lạ) là <see cref="ConnectivityState.Portal"/>; không điểm nào nối được là
/// <see cref="ConnectivityState.Offline"/>. Handler phải tắt tự chuyển hướng: chuyển hướng chính là dấu hiệu của portal.
/// </summary>
public sealed partial class ConnectivityCheck : IConnectivityCheck
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);
    /// <summary>Hạn nối một địa chỉ, trong tổng <see cref="DefaultTimeout"/>: một IPv6 chết không ăn hết thời gian của điểm.</summary>
    internal static readonly TimeSpan PerAddressConnectTimeout = TimeSpan.FromSeconds(2);
    /// <summary>Giãn giữa hai địa chỉ khi nối (đua so le, IPv4 trước).</summary>
    internal static readonly TimeSpan ConnectStagger = TimeSpan.FromMilliseconds(250);

    public static IReadOnlyList<ConnectivityProbe> DefaultProbes { get; } =
    [
        new(new Uri("http://www.msftconnecttest.com/connecttest.txt"), 200, "Microsoft Connect Test"),
        new(new Uri("http://connectivitycheck.gstatic.com/generate_204"), 204, null),
        new(new Uri("http://captive.apple.com/hotspot-detect.html"), 200, "Success"),
    ];

    private readonly HttpMessageHandler _handler;
    private readonly IReadOnlyList<ConnectivityProbe> _probes;
    private readonly TimeSpan _timeout;
    private readonly ILogger _logger;

    /// <param name="handler">Handler HTTP (test truyền bản giả). Không bị dispose cùng đối tượng này.</param>
    public ConnectivityCheck(HttpMessageHandler handler, IReadOnlyList<ConnectivityProbe>? probes = null, TimeSpan? timeout = null,
        ILogger<ConnectivityCheck>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _handler = handler;
        _probes = probes is { Count: > 0 } ? probes : DefaultProbes;
        _timeout = timeout ?? DefaultTimeout;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <summary>Handler thật: không tự chuyển hướng, dùng proxy hệ thống nếu có, nối IPv4 trước rồi đua so le các địa chỉ.</summary>
    public static HttpMessageHandler CreateHandler() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        ConnectTimeout = DefaultTimeout,
        PooledConnectionLifetime = TimeSpan.FromMinutes(1),
        ConnectCallback = (context, ct) => ConnectAsync(context.DnsEndPoint, System.Net.Dns.GetHostAddressesAsync, DohClient.ConnectSocketAsync,
            TimeProvider.System, ct),
    };

    /// <summary>
    /// Nối tới <paramref name="endPoint"/>: địa chỉ IPv4 trước, IPv6 sau, chạy đua so le <see cref="ConnectStagger"/>; mỗi địa chỉ
    /// có hạn <see cref="PerAddressConnectTimeout"/>. Mạng có IPv6 chết không vì thế bị báo Offline.
    /// </summary>
    internal static async ValueTask<Stream> ConnectAsync(DnsEndPoint endPoint, Func<string, CancellationToken, Task<IPAddress[]>> resolve,
        Func<IPEndPoint, CancellationToken, Task<Stream>> connect, TimeProvider time, CancellationToken cancellationToken)
    {
        var addresses = IPAddress.TryParse(endPoint.Host, out var literal)
            ? [literal]
            : await resolve(endPoint.Host, cancellationToken).ConfigureAwait(false);
        if (addresses.Length == 0) throw new HttpRequestException($"Không phân giải được {endPoint.Host}.");
        var ordered = addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ToArray();

        var result = await StaggeredRace.RunAsync(ordered.Length, ConnectStagger, time,
            async (slot, ct) =>
            {
                using var limit = new CancellationTokenSource(PerAddressConnectTimeout, time);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
                return await connect(new IPEndPoint(ordered[slot], endPoint.Port), linked.Token).ConfigureAwait(false);
            },
            ex => ex is SocketException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested),
            cancellationToken,
            discard: static stream => stream.Dispose()).ConfigureAwait(false);
        if (result.Succeeded) return result.Value!;
        var message = $"Không nối được tới {endPoint.Host}.";
        var last = result.Failures.Count == 0 ? null : result.Failures[^1];
        throw last is null ? new HttpRequestException(message) : new HttpRequestException(message, last);
    }

    public async Task<ConnectivityState> CheckAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pending = _probes.Select(p => ProbeAsync(p, stop.Token)).ToList();
        var anyAnswered = false;
        while (pending.Count > 0)
        {
            var done = await Task.WhenAny(pending).ConfigureAwait(false);
            pending.Remove(done);
            var outcome = await done.ConfigureAwait(false);
            if (outcome == Outcome.Match)
            {
                await stop.CancelAsync().ConfigureAwait(false);
                return ConnectivityState.Online;
            }
            anyAnswered |= outcome == Outcome.Mismatch;
        }
        cancellationToken.ThrowIfCancellationRequested();
        var state = anyAnswered ? ConnectivityState.Portal : ConnectivityState.Offline;
        LogNotOnline(_logger, state);
        return state;
    }

    private enum Outcome
    {
        Match,
        Mismatch,
        Failed,
    }

    private async Task<Outcome> ProbeAsync(ConnectivityProbe probe, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_timeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, probe.Uri);
            using var invoker = new HttpMessageInvoker(_handler, disposeHandler: false);
            using var response = await invoker.SendAsync(request, timeout.Token).ConfigureAwait(false);
            // 407: proxy hệ thống đòi đăng nhập, không phải trang captive portal.
            if (response.StatusCode == HttpStatusCode.ProxyAuthenticationRequired) return Outcome.Failed;
            if ((int)response.StatusCode != probe.ExpectedStatus) return Outcome.Mismatch;
            if (probe.ExpectedBody is null) return Outcome.Match;
            var body = await ReadHeadAsync(response, timeout.Token).ConfigureAwait(false);
            return body.Contains(probe.ExpectedBody, StringComparison.Ordinal) ? Outcome.Match : Outcome.Mismatch;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            return Outcome.Failed;
        }
    }

    private static async Task<string> ReadHeadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[2048];
        var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        return System.Text.Encoding.UTF8.GetString(buffer, 0, read);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Kiểm tra kết nối: mạng chưa thông ({State})")]
    private static partial void LogNotOnline(ILogger logger, ConnectivityState state);
}
