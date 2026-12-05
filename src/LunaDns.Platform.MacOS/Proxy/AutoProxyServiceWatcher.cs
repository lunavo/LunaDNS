using LunaDns.Core.Features;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LunaDns.Platform.MacOS.Proxy;

/// <summary>
/// E3: PAC chỉ được đặt cho các network service có lúc bật Proxy SNI. Cắm dây LAN/USB mới hoặc bật Wi-Fi sau đó thì service
/// mới đi thẳng, không qua proxy. Watcher quét danh sách service mỗi <see cref="Interval"/> khi proxy đang bật; service mới
/// được đặt PAC và ghi thêm một mục journal (để tắt proxy trả lại đúng trạng thái cũ).
/// Dùng <c>-listnetworkserviceorder</c> thay vì <c>-listallnetworkservices</c>: cần cột Device để bỏ VPN, như lúc bật.
/// </summary>
public sealed partial class AutoProxyServiceWatcher(FeatureSet features, NetworkSetupAutoProxy proxy, ILogger? logger = null)
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly ILogger _logger = logger ?? NullLogger.Instance;

    /// <summary>Service đã được xử lý trong lần bật proxy hiện tại; null = proxy đang tắt (hoặc chưa thấy).</summary>
    private HashSet<string>? _known;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await ScanAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    LogScanFailed(_logger, ex);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // daemon đang tắt
        }
    }

    /// <summary>Một lượt quét. Trả số service mới đã đặt PAC.</summary>
    public async Task<int> ScanAsync(CancellationToken cancellationToken = default)
    {
        if (!features.IsEnabled(Feature.SniProxy))
        {
            _known = null;
            return 0;
        }
        var current = await Task.Run(() => proxy.ListServices(), cancellationToken).ConfigureAwait(false);
        _known?.IntersectWith(current); // service biến mất rồi quay lại có thể đã mất cấu hình: coi như mới
        // Lần đầu thấy proxy bật: mọi service đang dùng PAC của LunaDNS là phần của lần bật này.
        _known ??= [.. await Task.Run(() => proxy.ServicesUsingLunaDnsPac(), cancellationToken).ConfigureAwait(false)];
        var added = current.Where(s => !_known.Contains(s)).ToList();
        if (added.Count == 0) return 0;

        var applied = 0;
        await features.RunIfEnabledAsync(Feature.SniProxy, (changes, service) =>
        {
            if (service is not IRunningProxy running) return;
            var snapshot = proxy.PlanAdditional(running.PacUrl, added);
            if (snapshot is null) return;
            changes.AddAutoProxyServices(FeatureKeys.SniProxy, snapshot);
            applied = snapshot.Services!.Count;
            LogApplied(_logger, string.Join(", ", snapshot.Services.Select(s => s.Service)));
        }, cancellationToken).ConfigureAwait(false);
        foreach (var service in added) _known.Add(service); // kể cả service bị bỏ qua: không ghi log lại mỗi 30 giây
        return applied;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Dịch vụ mạng mới xuất hiện khi Proxy SNI đang bật; đã đặt PAC cho: {Services}.")]
    private static partial void LogApplied(ILogger logger, string services);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Quét dịch vụ mạng lỗi; thử lại sau.")]
    private static partial void LogScanFailed(ILogger logger, Exception exception);
}
