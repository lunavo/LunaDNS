namespace LunaDns.App;

/// <summary>
/// D1: gộp các lần chỉnh mục Nâng cao. Mỗi <see cref="Request"/> đặt lại đồng hồ; hết <c>window</c> không có lần chỉnh mới
/// thì áp đúng một lần. Tính năng đang tắt thì chỉ lưu (không áp). Lần chỉnh đến khi đang áp thì xếp một lượt áp kế tiếp.
/// </summary>
internal sealed class TuningCoalescer : IDisposable
{
    private readonly TimeSpan _window;
    private readonly TimeProvider _time;
    private readonly Func<bool> _isActive;
    private readonly Func<CancellationToken, Task> _apply;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _gate = new();
    private ITimer? _timer;
    private Task _running = Task.CompletedTask;
    private bool _disposed;

    public TuningCoalescer(TimeSpan window, TimeProvider time, Func<bool> isActive, Func<CancellationToken, Task> apply)
    {
        _window = window;
        _time = time;
        _isActive = isActive;
        _apply = apply;
    }

    public void Request()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _timer?.Dispose();
            _timer = _time.CreateTimer(_ => Fire(), null, _window, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Chờ lượt áp đang chạy (nếu có) xong; chỉ dùng trong test.</summary>
    public Task IdleAsync()
    {
        lock (_gate) return _running;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
        _lifetime.Cancel();
    }

    private void Fire()
    {
        lock (_gate)
        {
            if (_disposed) return;
            var previous = _running;
            _running = RunAsync(previous);
        }
    }

    private async Task RunAsync(Task previous)
    {
        try
        {
            await previous.ConfigureAwait(false); // không áp hai lượt chồng nhau
        }
        catch (Exception)
        {
            // Lượt trước đã tự báo lỗi.
        }
        if (_lifetime.IsCancellationRequested || !_isActive()) return;
        try
        {
            await _apply(_lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Đóng app giữa chừng.
        }
    }
}
