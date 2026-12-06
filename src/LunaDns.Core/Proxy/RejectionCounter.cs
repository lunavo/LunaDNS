namespace LunaDns.Core.Proxy;

/// <summary>L4: số kết nối bị từ chối 503 vì hết slot trong 60 s gần nhất và mốc lần cuối (<see cref="ProxyRejections.Last"/> giữ lại sau khi cửa sổ trống).</summary>
public sealed record ProxyRejections(int InLastMinute, DateTimeOffset? Last)
{
    public static ProxyRejections None { get; } = new(0, null);
}

/// <summary>Đếm theo 60 ô một giây (bộ nhớ cố định, không phụ thuộc số từ chối). Dùng <see cref="TimeProvider"/> để test.</summary>
public sealed class RejectionCounter(TimeProvider clock)
{
    private const int Window = 60;
    private readonly object _gate = new();
    private readonly long[] _second = new long[Window];
    private readonly int[] _count = new int[Window];
    private DateTimeOffset? _last;

    public void Record()
    {
        var now = clock.GetUtcNow();
        var sec = now.ToUnixTimeSeconds();
        lock (_gate)
        {
            var i = (int)(sec % Window);
            if (_second[i] != sec)
            {
                _second[i] = sec;
                _count[i] = 0;
            }
            _count[i]++;
            _last = now;
        }
    }

    public ProxyRejections Snapshot()
    {
        var sec = clock.GetUtcNow().ToUnixTimeSeconds();
        lock (_gate)
        {
            var total = 0;
            for (var i = 0; i < Window; i++)
                if (_second[i] > sec - Window && _second[i] <= sec) total += _count[i];
            return new ProxyRejections(total, _last);
        }
    }
}
