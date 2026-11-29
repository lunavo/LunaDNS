using LunaDns.Core.Dns;
using LunaDns.Core.Domains;

namespace LunaDns.Core.Tests.Domains;

public sealed class DomainDenyListTests
{
    [Fact]
    public void Every_builtin_doh_host_is_denied()
    {
        foreach (var choice in DohCatalog.BuiltIn)
            Assert.NotNull(DomainDenyList.Find(choice.Server.Endpoint.Host));
    }

    [Theory]
    [InlineData("dns.quad9.net")]
    [InlineData("unfiltered.adguard-dns.com")]
    public void Added_doh_hosts_are_denied_as_own_doh(string host) =>
        Assert.Contains("DoH", DomainDenyList.Find(host)!.Reason, StringComparison.Ordinal);
}
