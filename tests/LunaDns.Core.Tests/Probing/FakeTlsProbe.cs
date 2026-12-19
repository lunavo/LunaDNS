using System.Net;
using System.Net.Sockets;
using LunaDns.Core.Probing;

namespace LunaDns.Core.Tests.Probing;

internal sealed class FakeTlsProbe : ITlsProbe
{
    private readonly List<(IPAddress Address, string Host, bool Split)> _calls = [];

    /// <summary>Mặc định: mọi lần bắt tay đều thành công.</summary>
    public Func<IPAddress, string, bool, CancellationToken, Task<bool>> RespondAsync { get; set; } =
        (_, _, _, _) => Task.FromResult(true);

    /// <summary>Hạn mỗi lần bắt tay như TlsProbe thật (null = không hạn); quá hạn ⇒ TlsTimeout.</summary>
    public TimeSpan? Timeout { get; set; }

    /// <summary>Nếu đặt, thay cho việc map bool của <see cref="RespondAsync"/>.</summary>
    public Func<IPAddress, string, bool, CancellationToken, Task<HandshakeOutcome>>? RespondOutcomeAsync { get; set; }

    public IReadOnlyList<(IPAddress Address, string Host, bool Split)> Calls
    {
        get
        {
            lock (_calls) return [.. _calls];
        }
    }

    public async Task<HandshakeOutcome> HandshakeAsync(IPAddress address, string host, bool split, CancellationToken cancellationToken)
    {
        lock (_calls) _calls.Add((address, host, split));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (Timeout is { } limit) linked.CancelAfter(limit);
        try
        {
            if (RespondOutcomeAsync is { } outcome) return await outcome(address, host, split, linked.Token);
            return await RespondAsync(address, host, split, linked.Token)
                ? HandshakeOutcome.Ok(AddressFamily.InterNetwork, TimeSpan.FromMilliseconds(1))
                : new HandshakeOutcome(HandshakeFailure.TlsTimeout, AddressFamily.InterNetwork, TimeSpan.FromMilliseconds(1));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new HandshakeOutcome(HandshakeFailure.TlsTimeout, address.AddressFamily, Timeout ?? TimeSpan.Zero);
        }
    }
}
