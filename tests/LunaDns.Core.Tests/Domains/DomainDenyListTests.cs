using LunaDns.Core.Dns;
using LunaDns.Core.Domains;

namespace LunaDns.Core.Tests.Domains;

public sealed class DomainDenyListTests
{
    [Theory]
    [InlineData("accounts.pubg.com")]
    [InlineData("easyanticheat.net")]
    [InlineData("dns.google")]
    [InlineData("captive.apple.com")]
    public void Exact_entry_is_denied(string host) =>
        Assert.Equal(host, DomainDenyList.Find(host)?.Domain);

    [Theory]
    [InlineData("api.easyanticheat.net", "easyanticheat.net")]
    [InlineData("a.b.battleye.com", "battleye.com")]
    [InlineData("eaanticheat.ac.ea.com", "ac.ea.com")]
    public void Subdomain_of_an_entry_is_denied_and_names_the_entry(string host, string entry) =>
        Assert.Equal(entry, DomainDenyList.Find(host)?.Domain);

    [Theory]
    [InlineData("pubg.com", "accounts.pubg.com")]
    [InlineData("ea.com", "ac.ea.com")]
    [InlineData("google", "dns.google")]
    public void Parent_of_an_entry_is_denied_because_a_dns_rule_would_include_the_entry(string host, string entry) =>
        Assert.Equal(entry, DomainDenyList.Find(host)?.Domain);

    [Theory]
    [InlineData("notbattleye.com")]
    [InlineData("xbattleye.com")]
    [InlineData("battleye.com.example.org")]
    [InlineData("steampowered.com")]
    [InlineData("reddit.com")]
    public void Lookalike_or_unrelated_names_are_not_denied(string host) =>
        Assert.Null(DomainDenyList.Find(host));

    [Theory]
    [InlineData("xenuine.example.com")]
    [InlineData("cdn.xenuine-games.net")]
    public void Label_containing_xenuine_is_denied_as_anti_cheat(string host)
    {
        var denied = DomainDenyList.Find(host);

        Assert.NotNull(denied);
        Assert.Equal(host, denied.Domain);
        Assert.Contains("anti-cheat", denied.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_entry_has_a_reason_and_is_normalised()
    {
        foreach (var d in DomainDenyList.Domains)
        {
            Assert.False(string.IsNullOrWhiteSpace(d.Reason));
            Assert.Equal(DomainPolicy.Normalize(d.Domain), d.Domain);
        }
    }

    [Fact]
    public void Null_host_throws() =>
        Assert.Throws<ArgumentNullException>(() => DomainDenyList.Find(null!));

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
