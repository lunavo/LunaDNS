using LunaDns.Core.Dns;

namespace LunaDns.Core.Tests.Dns;

public sealed class CustomDohTests
{
    private static readonly CustomDoh A = new() { Endpoint = "https://doh.example/dns-query", ManualAddresses = ["1.1.1.1"], ResolvedAddresses = ["9.9.9.9"] };

    [Fact]
    public void SameAs_compares_content_not_list_identity()
    {
        Assert.True(A.SameAs(A with { ManualAddresses = ["1.1.1.1"], ResolvedAddresses = ["9.9.9.9"] }));
        Assert.False(A.SameAs(A with { ResolvedAddresses = ["9.9.9.10"] }));
        Assert.False(A.SameAs(A with { Endpoint = "https://other.example/dns-query" }));
        Assert.False(A.SameAs(null));
    }

    [Fact]
    public void Capped_keeps_the_first_sixteen_of_each_list()
    {
        string[] many = [.. Enumerable.Range(1, 20).Select(i => $"10.0.0.{i}")];
        var capped = (A with { ManualAddresses = many, ResolvedAddresses = many }).Capped();
        Assert.Equal(many[..16], capped.ManualAddresses);
        Assert.Equal(many[..16], capped.ResolvedAddresses);
    }
}
