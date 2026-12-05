namespace LunaDns.Core.Dns;

/// <summary>
/// Bọc một <see cref="IDnsUpstream"/> để đếm truy vấn đang bay (D1). Khi đổi máy DoH, upstream cũ được
/// <see cref="RetireAsync"/>: dispose khi truy vấn đang bay xong, hoặc sau tối đa <c>maxWait</c> nếu có truy vấn treo.
/// Bản đã nghỉ hưu không nhận truy vấn mới (đếm và kiểm "đã nghỉ" trong cùng một khoá), nên không truy vấn nào chạy trên
/// client đã dispose; bên gọi đọc lại upstream hiện hành qua <see cref="QueryCurrentAsync"/>.
/// </summary>
public sealed class TrackedUpstream(IDnsUpstream inner) : IDnsUpstream
{
    public static readonly TimeSpan DefaultRetireWait = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();
    private readonly TaskCompletionSource _idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _active;
    private bool _retired;

    public IDnsUpstream Inner => inner;

    public async Task<byte[]> QueryAsync(ReadOnlyMemory<byte> query, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_retired) throw new RetiredException();
            _active++;
        }
        try
        {
            return await inner.QueryAsync(query, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                _active--;
                if (_retired && _active == 0) _idle.TrySetResult();
            }
        }
    }

    /// <summary>
    /// Hỏi upstream <paramref name="current"/> trả về. Nếu đó là bản vừa nghỉ hưu (bị đổi ngay sau khi đọc) thì đọc lại và
    /// hỏi bản thay thế; không có bản thay thế thì báo <see cref="DohException"/>.
    /// </summary>
    public static async Task<byte[]> QueryCurrentAsync(Func<IDnsUpstream> current, ReadOnlyMemory<byte> query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(current);
        while (true)
        {
            var upstream = current();
            try
            {
                return await upstream.QueryAsync(query, cancellationToken).ConfigureAwait(false);
            }
            catch (RetiredException ex)
            {
                // Nghỉ hưu luôn đến sau khi đã đổi sang bản mới (DohSlot.Replace), nên đọc lại là thấy bản mới.
                if (ReferenceEquals(current(), upstream)) throw new DohException("Máy chủ DoH đã ngừng dùng.", ex);
            }
        }
    }

    public async Task RetireAsync(Action dispose, TimeSpan maxWait)
    {
        ArgumentNullException.ThrowIfNull(dispose);
        lock (_gate)
        {
            _retired = true;
            if (_active == 0) _idle.TrySetResult();
        }
        try
        {
            await _idle.Task.WaitAsync(maxWait).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Truy vấn treo quá hạn: đóng luôn, truy vấn đó sẽ lỗi như khi tắt tính năng.
        }
        dispose();
    }

    private sealed class RetiredException() : Exception("Upstream đã nghỉ hưu.");
}
