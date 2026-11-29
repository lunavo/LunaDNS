using System.Security.Cryptography;
using LunaDns.Core.Domains;
using LunaDns.DomainListSigner;

namespace LunaDns.DomainListSigner.Tests;

public sealed class SerialNumberTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Format_is_fourteen_digits_of_utc_time() =>
        Assert.Equal(20261129120000L, SerialNumber.From(T0));

    [Fact]
    public void Utc_time_is_used_whatever_the_offset() =>
        Assert.Equal(20261129120000L, SerialNumber.From(new DateTimeOffset(2026, 11, 29, 19, 0, 0, TimeSpan.FromHours(7))));

    [Fact]
    public void Two_signings_one_second_apart_have_increasing_serials() =>
        Assert.True(SerialNumber.From(T0.AddSeconds(1)) > SerialNumber.From(T0));

    [Fact]
    public void New_serial_is_greater_than_any_old_twelve_digit_serial()
    {
        const long LatestPossibleOld = 999912312359L; // yyyyMMddHHmm lớn nhất
        Assert.True(SerialNumber.From(T0) > LatestPossibleOld);
        Assert.True(SerialNumber.From(new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero)) > 202611291200L);
    }

    [Fact]
    public void Client_that_already_holds_an_old_serial_accepts_the_new_one()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var keys = new Dictionary<string, string>(StringComparer.Ordinal) { ["k"] = DomainListSigning.PublicKey(key) };
        var source = new DomainListSource(new Dictionary<string, List<string>> { ["steam"] = ["cdn.example.net"] });
        var signed = DomainListSigning.Sign(source, SerialNumber.From(T0), T0, key, "k");

        var result = DomainListVerifier.Verify(signed, keys, highestSerial: 202611291200L);

        Assert.Equal(DomainListOutcome.Accepted, result.Outcome);
        Assert.Equal(20261129120000L, result.Update!.Serial);
    }
}
