using System.Security.Cryptography;
using System.Text;
using LunaDns.Core.Signing;

namespace LunaDns.Core.Tests.Signing;

public sealed class SignedEnvelopeTests
{
    private static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly ECDsa Other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly Dictionary<string, string> Keys = new(StringComparer.Ordinal) { ["k"] = SignedEnvelope.PublicKey(Key) };

    [Fact]
    public void Seal_then_open_returns_the_payload()
    {
        var payload = Encoding.UTF8.GetBytes("""{"a":1}""");
        var opened = SignedEnvelope.Open(SignedEnvelope.Seal(payload, Key, "k"), Keys, 65536);
        Assert.Equal(EnvelopeOutcome.Ok, opened.Outcome);
        Assert.Equal(payload, opened.Payload);
    }

    [Fact]
    public void Seal_output_is_keyId_payload_sig_camel_case() =>
        Assert.StartsWith("""{"keyId":"k","payload":""", Encoding.UTF8.GetString(SignedEnvelope.Seal([1], Key, "k")));

    [Fact]
    public void Too_large() => Assert.Equal(EnvelopeOutcome.TooLarge, SignedEnvelope.Open(new byte[11], Keys, 10).Outcome);

    [Fact]
    public void Unknown_key() =>
        Assert.Equal(EnvelopeOutcome.UnknownKey, SignedEnvelope.Open(SignedEnvelope.Seal([1], Key, "x"), Keys, 65536).Outcome);

    [Fact]
    public void Wrong_key_is_bad_signature() =>
        Assert.Equal(EnvelopeOutcome.BadSignature, SignedEnvelope.Open(SignedEnvelope.Seal([1], Other, "k"), Keys, 65536).Outcome);

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"keyId":"k","payload":"e30="}""")]
    [InlineData("""{"keyId":"k","payload":"%%%","sig":"AAAA"}""")]
    [InlineData("""{"keyId":"k","payload":"e30=","sig":"AAAA"}""")]
    public void Broken_is_malformed(string text) =>
        Assert.Equal(EnvelopeOutcome.Malformed, SignedEnvelope.Open(Encoding.UTF8.GetBytes(text), Keys, 65536).Outcome);
}
