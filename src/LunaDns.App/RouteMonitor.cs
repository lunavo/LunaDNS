using LunaDns.Core.Features;
using LunaDns.Core.Probing;

namespace LunaDns.App;

/// <summary>
/// K1 trong giao diện: chạy kiểm tra đường đi qua LunaDNS theo sự kiện (bật/tắt, áp đề xuất/cấu hình, đổi mạng, bấm Kiểm tra),
/// không theo timer. Lượt mới huỷ lượt cũ; kết quả lượt cũ về muộn bị bỏ. Kết quả gắn với tổ hợp tính năng đã kiểm, nên bật/tắt
/// từ ngoài giao diện (macOS: "lunadns on/off") làm nó hết giá trị cho tới lượt sau. Gọi từ luồng UI; hạn 8 giây nằm trong RouteCheck.
/// </summary>
internal sealed class RouteMonitor(Func<RouteFeatures, CancellationToken, Task<RouteReport>> check)
{
    private CancellationTokenSource? _current;
    private int _generation;
    private RouteFeatures? _checkedFor;
    private RouteReport? _last;

    /// <summary>Báo khi bắt đầu/kết thúc một lượt hoặc kết quả đổi.</summary>
    public event EventHandler? Changed;

    public bool IsChecking => _current is not null;

    public static RouteFeatures FeaturesOf(FeatureStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return new RouteFeatures(status.DnsRouting, status.SniProxy, status.ProxyPort);
    }

    /// <summary>Kết quả cho trạng thái này; null khi chưa kiểm với đúng tổ hợp Định tuyến DNS/Proxy SNI đang bật.</summary>
    public RouteReport? For(FeatureStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return _checkedFor is { } f && f.DnsRouting == status.DnsRouting && f.SniProxy == status.SniProxy ? _last : null;
    }

    /// <summary>Huỷ lượt đang chạy rồi kiểm lại theo <paramref name="status"/>; không tính năng nào bật thì chỉ xoá kết quả.</summary>
    public async Task RunAsync(FeatureStatus status)
    {
        var features = FeaturesOf(status);
        var generation = ++_generation;
        _current?.Cancel();
        _current = null;
        if (!features.DnsRouting && !features.SniProxy)
        {
            Forget();
            return;
        }
        using var cts = new CancellationTokenSource();
        _current = cts;
        OnChanged();
        try
        {
            var report = await check(features, cts.Token);
            if (generation != _generation) return;
            _last = report;
            _checkedFor = features;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // lượt mới hoặc Cancel đã thay chỗ
        }
        finally
        {
            if (generation == _generation)
            {
                _current = null;
                OnChanged();
            }
        }
    }

    /// <summary>Huỷ lượt đang chạy, giữ kết quả cũ.</summary>
    public void Cancel()
    {
        _generation++;
        if (_current is null) return;
        _current.Cancel();
        _current = null;
        OnChanged();
    }

    /// <summary>Bỏ kết quả (vd. vừa đổi mạng), huỷ lượt đang chạy.</summary>
    public void Forget()
    {
        _generation++;
        _current?.Cancel();
        _current = null;
        _last = null;
        _checkedFor = null;
        OnChanged();
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
