namespace LunaDns.Core.Dns;

/// <summary>
/// Bọc một <see cref="IDnsUpstream"/> để đếm truy vấn đang bay (D1). Khi đổi máy DoH, upstream cũ được
/// <see cref="RetireAsync"/>: dispose khi truy vấn đang bay xong, hoặc sau tối đa <c>maxWait</c> nếu có truy vấn treo.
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
        lock (_gate) _active++;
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
}
