using LunaDns.Core.Proxy;

namespace LunaDns.Core.Features;

public interface IRunningProxy : IRunningService
{
    Uri PacUrl { get; }

    int Port { get; }

    int ActiveConnections { get; }

    /// <summary>L4: số kết nối bị từ chối vì hết slot; bản cài không đếm trả <see cref="ProxyRejections.None"/>.</summary>
    ProxyRejections Rejections => ProxyRejections.None;
}
