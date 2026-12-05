using LunaDns.Platform.MacOS.Daemon;
using Microsoft.Extensions.Logging;

namespace LunaDns.Platform.MacOS.Tests;

/// <summary>
/// E4: handler ném lỗi thì dịch vụ nền ghi log, vẫn phục vụ tiếp, và DisposeAsync không ném (Program.cs còn phải gọi
/// Features.ShutdownAsync để hoàn tác). Dùng uid giả nên chạy được cả trên Windows.
/// </summary>
public sealed class DaemonServerFaultTests
{
    private readonly string _socket = Path.Combine(Path.GetTempPath(), $"lunadns-f-{Guid.NewGuid():N}.sock");

    [Fact]
    public async Task Handler_exception_is_logged_server_keeps_serving_and_dispose_does_not_throw()
    {
        var logger = new ListLogger();
        var server = DaemonServer.Start(_socket, (request, _) => request.Command == DaemonProtocol.Enable
                ? throw new InvalidOperationException("boom")
                : Task.FromResult(new DaemonResponse(true, Version: "test")),
            _ => true, logger, peerUid: _ => 0u);
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => new DaemonClient(_socket).SendAsync(new DaemonRequest(DaemonProtocol.Enable, "dns-routing")));
            Assert.True((await new DaemonClient(_socket).SendAsync(new DaemonRequest(DaemonProtocol.Ping))).Ok);
        }
        finally
        {
            await server.DisposeAsync();
        }

        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error && e.Error is InvalidOperationException { Message: "boom" });
    }

    private sealed class ListLogger : ILogger<DaemonServer>
    {
        public List<(LogLevel Level, Exception? Error)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Entries) Entries.Add((logLevel, exception));
        }
    }
}
