namespace LunaDns.Core.Probing;

/// <summary>Cho phép <see cref="RouteCheck"/> được test mà không đụng mạng thật.</summary>
public interface IConnectivityCheck
{
    Task<ConnectivityState> CheckAsync(CancellationToken cancellationToken);
}
