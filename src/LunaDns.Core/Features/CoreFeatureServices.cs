using System.Net;
using LunaDns.Core.Dns;
using LunaDns.Core.Proxy;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LunaDns.Core.Features;

/// <summary>
/// Dựng dịch vụ thật. Mỗi dịch vụ có DohClient riêng, tạo theo <paramref name="dohServers"/> lúc mở và huỷ cùng dịch vụ.
/// D1: <see cref="IRunningService.TryApplyTuning"/> đổi điểm cắt (SplitProxy/PUBG) và đổi DoH nóng khi danh sách máy DoH đổi:
/// dựng DohClient mới theo <paramref name="dohServers"/> hiện hành, đổi upstream của handler/resolver, dispose client cũ sau khi truy vấn đang bay xong (tối đa 5 s).
/// Proxy và listener PUBG phân giải máy chủ qua DoH, không qua DNS hệ thống (KH3 quyết định 5, KH5 quyết định 4).
/// Endpoint và <paramref name="dohFactory"/> chỉ đổi trong test.
/// </summary>
public sealed class CoreFeatureServices(
    Func<IReadOnlyList<DohServer>> dohServers,
    ILoggerFactory? loggerFactory = null,
    IPEndPoint? dnsEndPoint = null,
    IPEndPoint? pubgEndPoint = null,
    Func<IReadOnlyList<DohServer>, DohClient>? dohFactory = null) : IFeatureServices
{
    private readonly ILoggerFactory _loggers = loggerFactory ?? NullLoggerFactory.Instance;

    public IRunningService StartDnsStub(IReadOnlyList<string> domains)
    {
        var doh = CreateDoh();
        try
        {
            var handler = new DnsQueryHandler(domains, doh.Upstream, new DnsCache(), _loggers.CreateLogger<DnsQueryHandler>());
            var stub = DohStubServer.Start(dnsEndPoint ?? DohStubServer.DefaultEndPoint, handler, _loggers.CreateLogger<DohStubServer>());
            return new RunningService(stub.Completion, stub.DisposeAsync, doh, upstream => handler.SwapUpstream(upstream), null);
        }
        catch
        {
            doh.Dispose();
            throw;
        }
    }

    public IRunningProxy StartSniProxy(IReadOnlyList<string> domains, int? port, FeatureTuning tuning)
    {
        ArgumentNullException.ThrowIfNull(tuning);
        var doh = CreateDoh();
        try
        {
            var options = new SplitProxyOptions
            {
                Domains = domains,
                FirstPort = port ?? SplitProxyOptions.DefaultFirstPort,
                LastPort = port ?? SplitProxyOptions.DefaultLastPort,
                Split = tuning.Split,
                SplitDelay = tuning.SplitDelay,
            };
            var resolver = new DohHostResolver(doh.Upstream, new DnsCache());
            var proxy = SplitProxy.Start(options, new TcpUpstreamConnector(resolver), _loggers.CreateLogger<SplitProxy>());
            return new RunningProxy(proxy, doh, resolver);
        }
        catch
        {
            doh.Dispose();
            throw;
        }
    }

    public IRunningService StartPubgForwarder(IReadOnlyList<string> domains, FeatureTuning tuning)
    {
        ArgumentNullException.ThrowIfNull(tuning);
        var doh = CreateDoh();
        try
        {
            var options = new SniForwarderOptions { Domains = domains, Split = tuning.Split, SplitDelay = tuning.SplitDelay };
            var resolver = new DohHostResolver(doh.Upstream, new DnsCache());
            var forwarder = SniForwarder.Start(pubgEndPoint ?? SniForwarder.DefaultEndPoint, options, new TcpUpstreamConnector(resolver),
                _loggers.CreateLogger<SniForwarder>());
            return new RunningService(forwarder.Completion, forwarder.DisposeAsync, doh, upstream => resolver.SwapUpstream(upstream),
                t => forwarder.UpdateTuning(t.Split, t.SplitDelay));
        }
        catch
        {
            doh.Dispose();
            throw;
        }
    }

    private DohSlot CreateDoh() => new(dohServers, dohFactory ?? (servers => DohClient.Create(servers, _loggers.CreateLogger<DohClient>())));

    /// <summary>DohClient hiện hành của một dịch vụ, bọc <see cref="TrackedUpstream"/> để đổi nóng được.</summary>
    private sealed class DohSlot
    {
        private readonly Func<IReadOnlyList<DohServer>> _servers;
        private readonly Func<IReadOnlyList<DohServer>, DohClient> _factory;
        private IReadOnlyList<DohServer> _current;
        private DohClient _client;
        private TrackedUpstream _upstream;

        public DohSlot(Func<IReadOnlyList<DohServer>> servers, Func<IReadOnlyList<DohServer>, DohClient> factory)
        {
            _servers = servers;
            _factory = factory;
            _current = servers();
            _client = factory(_current);
            _upstream = new TrackedUpstream(_client);
        }

        public TrackedUpstream Upstream => _upstream;

        public DohActivity? Activity => _client.Activity;

        /// <summary>
        /// Danh sách máy DoH (endpoint/bootstrap) đổi thì dựng client mới, đổi qua <paramref name="swap"/> (xoá cache), rồi cho
        /// client cũ nghỉ hưu (dispose khi hết truy vấn bay, tối đa 5 s). Không đổi thì giữ nguyên client và cache.
        /// </summary>
        public void Replace(Action<IDnsUpstream> swap)
        {
            var servers = _servers();
            if (SameServers(servers, _current)) return;
            var next = _factory(servers);
            _current = servers;
            var nextUpstream = new TrackedUpstream(next);
            var oldClient = _client;
            var oldUpstream = _upstream;
            _client = next;
            _upstream = nextUpstream;
            swap(nextUpstream);
            _ = oldUpstream.RetireAsync(oldClient.Dispose, TrackedUpstream.DefaultRetireWait);
        }

        public void Dispose() => _client.Dispose();

        private static bool SameServers(IReadOnlyList<DohServer> a, IReadOnlyList<DohServer> b) =>
            a.Count == b.Count && a.Zip(b).All(pair => pair.First.Endpoint == pair.Second.Endpoint
                                                       && pair.First.BootstrapAddresses.SequenceEqual(pair.Second.BootstrapAddresses));
    }

    private class RunningService(Task completion, Func<ValueTask> stop, DohSlot doh, Action<IDnsUpstream> swapDoh, Action<FeatureTuning>? applySplit)
        : IRunningService
    {
        public Task Completion => completion;

        public DohActivity? Doh => doh.Activity;

        public bool TryApplyTuning(FeatureTuning tuning)
        {
            ArgumentNullException.ThrowIfNull(tuning);
            applySplit?.Invoke(tuning);
            doh.Replace(swapDoh);
            return true;
        }

        public async ValueTask DisposeAsync()
        {
            await stop().ConfigureAwait(false);
            doh.Dispose();
        }
    }

    private sealed class RunningProxy(SplitProxy proxy, DohSlot doh, DohHostResolver resolver) : IRunningProxy
    {
        public Task Completion => proxy.Completion;

        public DohActivity? Doh => doh.Activity;

        public Uri PacUrl => proxy.PacUrl;

        public int Port => proxy.Port;

        public int ActiveConnections => proxy.ActiveConnections;

        public ProxyRejections Rejections => proxy.Rejections;

        public bool TryApplyTuning(FeatureTuning tuning)
        {
            ArgumentNullException.ThrowIfNull(tuning);
            proxy.UpdateTuning(tuning.Split, tuning.SplitDelay);
            doh.Replace(upstream => resolver.SwapUpstream(upstream));
            return true;
        }

        public async ValueTask DisposeAsync()
        {
            await proxy.DisposeAsync().ConfigureAwait(false);
            doh.Dispose();
        }
    }
}
