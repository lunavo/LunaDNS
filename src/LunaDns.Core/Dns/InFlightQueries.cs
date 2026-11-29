namespace LunaDns.Core.Dns;

/// <summary>
/// Gộp truy vấn đang bay (A6): nhiều bên cùng hỏi một <see cref="DnsQuestion"/> chưa có trong cache thì chỉ một truy vấn
/// đi upstream, mọi bên chờ chung kết quả. Truy vấn gộp chạy độc lập với token của từng bên: một bên huỷ chỉ thôi chờ,
/// không làm hỏng các bên còn lại. Dùng chung một thể hiện giữa các bên cùng upstream để gộp xuyên bên.
/// </summary>
public sealed class InFlightQueries
{
    private readonly object _gate = new();
    private readonly Dictionary<DnsQuestion, Task<byte[]>> _running = [];

    public Task<byte[]> RunAsync(DnsQuestion question, Func<Task<byte[]>> start, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(start);
        cancellationToken.ThrowIfCancellationRequested();
        Task<byte[]> shared;
        TaskCompletionSource<byte[]>? source = null;
        lock (_gate)
        {
            if (!_running.TryGetValue(question, out shared!))
            {
                source = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                shared = source.Task;
                _running[question] = shared;
            }
        }
        if (source is not null) _ = PumpAsync(question, start, source);
        return shared.WaitAsync(cancellationToken);
    }

    private async Task PumpAsync(DnsQuestion question, Func<Task<byte[]>> start, TaskCompletionSource<byte[]> source)
    {
        try
        {
            source.SetResult(await start().ConfigureAwait(false));
        }
        catch (Exception ex)
        {
            source.SetException(ex);
            _ = source.Task.Exception; // không ai chờ nữa (mọi bên đã huỷ) thì không để lỗi thành unobserved
        }
        finally
        {
            lock (_gate) _running.Remove(question);
        }
    }
}
