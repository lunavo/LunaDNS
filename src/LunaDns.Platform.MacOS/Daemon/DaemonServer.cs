using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LunaDns.Platform.MacOS.Daemon;

public delegate Task<DaemonResponse> DaemonHandler(DaemonRequest request, CancellationToken cancellationToken);

/// <summary>
/// Nghe Unix socket. Socket mở quyền 666 để mọi user kết nối được, nhưng mỗi kết nối bị kiểm UID qua getpeereid và
/// <paramref name="authorize"/>; không qua thì đóng ngay. Thư mục chứa socket (/var/run) chỉ root ghi được nên không ai
/// đặt socket giả được. Mỗi kết nối một yêu cầu; tối đa <see cref="MaxConcurrent"/> kết nối được phục vụ song song, nên một
/// client treo (chưa gửi gì) chỉ giữ một chỗ tới hết hạn đọc 5 giây, không chặn client khác. FeatureSet có khoá riêng nên các
/// lệnh đổi trạng thái vẫn tuần tự.
/// </summary>
public sealed partial class DaemonServer : IAsyncDisposable
{
    public const int MaxConcurrent = 8;

    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);
    private readonly SemaphoreSlim _slots = new(MaxConcurrent, MaxConcurrent);
    private readonly ConcurrentDictionary<Task, byte> _inFlight = new();
    private readonly Func<Socket, uint?> _peerUid;
    private readonly Socket _listener;
    private readonly DaemonHandler _handler;
    private readonly Func<uint, bool> _authorize;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    private DaemonServer(string path, Socket listener, DaemonHandler handler, Func<uint, bool> authorize, ILogger logger, Func<Socket, uint?> peerUid)
    {
        _peerUid = peerUid;
        SocketPath = path;
        _listener = listener;
        _handler = handler;
        _authorize = authorize;
        _logger = logger;
        _loop = AcceptLoopAsync();
    }

    public string SocketPath { get; }

    public Task Completion => _loop;

    public static DaemonServer Start(string path, DaemonHandler handler, Func<uint, bool> authorize, ILogger<DaemonServer>? logger = null)
        => Start(path, handler, authorize, logger, peerUid: null);

    /// <param name="peerUid">Chỉ test: thay getpeereid (không có trên Windows). null = dùng getpeereid.</param>
    internal static DaemonServer Start(string path, DaemonHandler handler, Func<uint, bool> authorize, ILogger<DaemonServer>? logger, Func<Socket, uint?>? peerUid)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(authorize);
        if (File.Exists(path)) File.Delete(path); // socket cũ của lần chạy trước (launchd khởi động lại)
        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            listener.Bind(new UnixDomainSocketEndPoint(path));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead
                | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite);
            listener.Listen(16);
        }
        catch
        {
            listener.Dispose();
            throw;
        }
        return new DaemonServer(path, listener, handler, authorize, (ILogger?)logger ?? NullLogger.Instance, peerUid ?? PeerCredentials.EffectiveUid);
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            Socket client;
            try
            {
                // Hết chỗ thì chưa accept: kết nối mới nằm trong backlog (16) tới khi có chỗ.
                await _slots.WaitAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            try
            {
                client = await _listener.AcceptAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                _slots.Release();
                return;
            }
            catch (ObjectDisposedException)
            {
                _slots.Release();
                return;
            }
            catch (SocketException) when (_stop.IsCancellationRequested)
            {
                // Dispose đóng listener đúng lúc AcceptAsync đang bắt đầu: accept hoàn tất đồng bộ với OperationAborted,
                // và .NET chỉ đổi lỗi đó thành OperationCanceledException ở nhánh bất đồng bộ.
                _slots.Release();
                return;
            }
            Track(client);
        }
    }

    /// <summary>
    /// Phục vụ ở nền, nhả chỗ khi xong. Task bị theo dõi để DisposeAsync chờ. Lỗi của handler (hay của chính lượt phục vụ)
    /// được log ở đây, không để task faulted làm DisposeAsync ném.
    /// </summary>
    private void Track(Socket client)
    {
        var task = Task.Run(async () =>
        {
            try
            {
                await ServeAsync(client).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogServeFailed(_logger, ex);
            }
            finally
            {
                _slots.Release();
            }
        });
        _inFlight.TryAdd(task, 0);
        _ = task.ContinueWith(t => _inFlight.TryRemove(t, out _), TaskScheduler.Default);
    }

    private async Task ServeAsync(Socket client)
    {
        using (client)
        {
            var uid = _peerUid(client);
            if (uid is null || !_authorize(uid.Value))
            {
                LogRejected(_logger, uid);
                await WriteAsync(client, new DaemonResponse(false, DaemonProtocol.NotConsoleUserMessage, Code: DaemonProtocol.NotConsoleUser))
                    .ConfigureAwait(false);
                return;
            }

            DaemonResponse response;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                timeout.CancelAfter(ReadTimeout);
                var line = await ReadLineAsync(client, timeout.Token).ConfigureAwait(false);
                var request = line is null ? null : JsonSerializer.Deserialize(line, DaemonProtocol.RequestInfo);
                response = request is null
                    ? new DaemonResponse(false, "Yêu cầu rỗng hoặc quá dài.")
                    : await _handler(request, _stop.Token).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                response = new DaemonResponse(false, "Yêu cầu không đúng định dạng.");
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (SocketException)
            {
                return;
            }
            await WriteAsync(client, response).ConfigureAwait(false);
        }
    }

    /// <summary>Đọc tới '\n', tối đa MaxLineBytes. Quá dài hoặc đóng sớm thì null.</summary>
    private static async Task<string?> ReadLineAsync(Socket client, CancellationToken cancellationToken)
    {
        var buffer = new byte[DaemonProtocol.MaxLineBytes];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await client.ReceiveAsync(buffer.AsMemory(length), SocketFlags.None, cancellationToken).ConfigureAwait(false);
            if (read == 0) return null;
            var newline = Array.IndexOf(buffer, (byte)'\n', length, read);
            length += read;
            if (newline >= 0) return Encoding.UTF8.GetString(buffer, 0, newline);
        }
        return null;
    }

    private static async Task WriteAsync(Socket client, DaemonResponse response)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response, DaemonProtocol.ResponseInfo) + "\n");
        try
        {
            await client.SendAsync(bytes, SocketFlags.None).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            // client đã đi
        }
    }

    /// <summary>Không ném: Program.cs còn phải gọi Features.ShutdownAsync() sau bước này để hoàn tác.</summary>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        _listener.Dispose();
        try
        {
            await _loop.ConfigureAwait(false);
            await Task.WhenAll(_inFlight.Keys).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogServeFailed(_logger, ex);
        }
        _slots.Dispose();
        _stop.Dispose();
        try
        {
            File.Delete(SocketPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // không quan trọng: lần khởi động sau xoá
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Lỗi khi phục vụ một yêu cầu điều khiển.")]
    private static partial void LogServeFailed(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Từ chối kết nối điều khiển từ UID {Uid}.")]
    private static partial void LogRejected(ILogger logger, uint? uid);
}
