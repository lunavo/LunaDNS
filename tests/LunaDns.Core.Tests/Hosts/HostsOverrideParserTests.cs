using System.Text;
using LunaDns.Core.Hosts;

namespace LunaDns.Core.Tests.Hosts;

public sealed class HostsOverrideParserTests
{
    private static readonly string[] Steam = ["steampowered.com", "steamcommunity.com"];

    private static HostsOverrides Parse(string text, IEnumerable<string>? domains = null) =>
        HostsOverrideParser.Parse(Encoding.UTF8.GetBytes(text), domains ?? Steam);

    [Fact]
    public void Empty_file_has_no_overrides_and_is_readable()
    {
        var result = Parse("");
        Assert.True(result.Readable);
        Assert.Empty(result.Entries);
    }

    [Fact]
    public void Finds_a_line_for_a_routed_domain_and_its_subdomain()
    {
        var result = Parse("1.2.3.4 store.steampowered.com\r\n5.6.7.8 steamcommunity.com\r\n9.9.9.9 example.com\r\n");
        Assert.Equal([new HostsOverride("store.steampowered.com", "1.2.3.4"), new HostsOverride("steamcommunity.com", "5.6.7.8")], result.Entries);
    }

    [Fact]
    public void Ignores_comment_lines_and_trailing_comments()
    {
        var result = Parse("# 1.2.3.4 steamcommunity.com\n   # x\n1.2.3.4 steamcommunity.com # added by guide\n");
        Assert.Equal([new HostsOverride("steamcommunity.com", "1.2.3.4")], result.Entries);
    }

    [Fact]
    public void Accepts_tabs_and_runs_of_spaces()
    {
        var result = Parse("1.2.3.4\t\tsteamcommunity.com\n  5.6.7.8     store.steampowered.com  \n");
        Assert.Equal(2, result.Entries.Count);
    }

    [Fact]
    public void Reads_ipv6_addresses()
    {
        var result = Parse("2600:1400::1 steamcommunity.com\n");
        Assert.Equal([new HostsOverride("steamcommunity.com", "2600:1400::1")], result.Entries);
    }

    [Fact]
    public void Splits_several_names_on_one_line_and_keeps_only_routed_ones()
    {
        var result = Parse("1.2.3.4 example.com steamcommunity.com api.steampowered.com\n");
        Assert.Equal([new HostsOverride("steamcommunity.com", "1.2.3.4"), new HostsOverride("api.steampowered.com", "1.2.3.4")], result.Entries);
    }

    [Fact]
    public void Matches_case_insensitively_and_returns_lowercase_hosts()
    {
        var result = Parse("1.2.3.4 STEAMCommunity.COM.\n");
        Assert.Equal([new HostsOverride("steamcommunity.com", "1.2.3.4")], result.Entries);
    }

    [Fact]
    public void Does_not_match_a_longer_unrelated_name()
    {
        Assert.Empty(Parse("1.2.3.4 notsteamcommunity.com\n").Entries);
    }

    [Fact]
    public void Skips_lines_with_an_invalid_address()
    {
        Assert.Empty(Parse("not-an-ip steamcommunity.com\nsteamcommunity.com\n").Entries);
    }

    [Fact]
    public void Skips_the_lines_lunadns_wrote()
    {
        var result = Parse("127.0.0.1 steamcommunity.com # LunaDNS\n::1 store.steampowered.com # LunaDNS\n1.2.3.4 steamcommunity.com\n");
        Assert.Equal([new HostsOverride("steamcommunity.com", "1.2.3.4")], result.Entries);
    }

    [Fact]
    public void Keeps_a_foreign_line_that_only_mentions_lunadns_in_a_different_shape()
    {
        var result = Parse("1.2.3.4 steamcommunity.com # LunaDNS\n");
        Assert.Single(result.Entries);
    }

    [Fact]
    public void Handles_a_utf8_bom_and_ansi_comments()
    {
        byte[] bom = [0xEF, 0xBB, 0xBF];
        byte[] body = [.. Encoding.UTF8.GetBytes("1.2.3.4 steamcommunity.com\n# gh"), 0xE9, (byte)'\n'];
        var result = HostsOverrideParser.Parse([.. bom, .. body], Steam);
        Assert.True(result.Readable);
        Assert.Single(result.Entries);
    }

    [Fact]
    public void Repeated_pairs_are_listed_once()
    {
        Assert.Single(Parse("1.2.3.4 steamcommunity.com\n1.2.3.4 steamcommunity.com\n").Entries);
    }

    [Theory]
    [InlineData(0xFF, 0xFE)]
    [InlineData(0xFE, 0xFF)]
    public void Utf16_is_reported_unreadable_instead_of_throwing(byte b0, byte b1)
    {
        var result = HostsOverrideParser.Parse([b0, b1, (byte)'1', 0], Steam);
        Assert.False(result.Readable);
        Assert.Empty(result.Entries);
    }
}
