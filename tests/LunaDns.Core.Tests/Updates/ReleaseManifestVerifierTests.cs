using System.Security.Cryptography;
using LunaDns.Core.Signing;
using LunaDns.Core.Updates;

namespace LunaDns.Core.Tests.Updates;

public sealed class ReleaseManifestVerifierTests
{
    private static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly Dictionary<string, string> Keys = new(StringComparer.Ordinal) { ["test"] = SignedEnvelope.PublicKey(Key) };
    private static readonly DateTimeOffset Issued = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
    private static readonly string Hash = new('a', 64);
    private static readonly Version V15 = new(0, 15, 0);
    private static readonly Version V14 = new(0, 14, 1);

    private static byte[] Good(string version = "0.15.0") =>
        ReleaseManifestSigning.Sign(version, Issued, new Dictionary<string, ReleaseFile> { [$"LunaDNS-Setup-{version}.exe"] = new(Hash, 1234) }, Key, "test");

    private static ReleaseManifestOutcome Raw(string json) =>
        ReleaseManifestVerifier.Verify(ReleaseManifestSigning.SignRaw(json, Key, "test"), Keys, V15, V14).Outcome;

    [Fact]
    public void Valid_manifest_is_accepted()
    {
        var result = ReleaseManifestVerifier.Verify(Good(), Keys, V15, V14);
        Assert.Equal(ReleaseManifestOutcome.Accepted, result.Outcome);
        Assert.Equal(V15, result.Manifest!.Version);
        Assert.Equal(new ReleaseFile(Hash, 1234), result.Manifest.Files["LunaDNS-Setup-0.15.0.exe"]);
    }

    [Fact]
    public void Four_part_current_version_is_normalized() =>
        Assert.Equal(ReleaseManifestOutcome.Accepted, ReleaseManifestVerifier.Verify(Good(), Keys, V15, new Version(0, 14, 1, 0)).Outcome);

    [Fact]
    public void Envelope_failures_map_through()
    {
        Assert.Equal(ReleaseManifestOutcome.TooLarge, ReleaseManifestVerifier.Verify(new byte[65537], Keys, V15, V14).Outcome);
        Assert.Equal(ReleaseManifestOutcome.UnknownKey, ReleaseManifestVerifier.Verify(Good(), new Dictionary<string, string> { ["x"] = Keys["test"] }, V15, V14).Outcome);
        var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Equal(ReleaseManifestOutcome.BadSignature, ReleaseManifestVerifier.Verify(Good(), new Dictionary<string, string> { ["test"] = SignedEnvelope.PublicKey(other) }, V15, V14).Outcome);
        Assert.Equal(ReleaseManifestOutcome.Malformed, ReleaseManifestVerifier.Verify("x"u8, Keys, V15, V14).Outcome);
    }

    [Fact]
    public void Version_must_equal_the_tag() =>
        Assert.Equal(ReleaseManifestOutcome.VersionMismatch, ReleaseManifestVerifier.Verify(Good("0.15.0"), Keys, new Version(0, 16, 0), V14).Outcome);

    [Theory]
    [InlineData("0.14.1")]
    [InlineData("0.13.0")]
    public void Not_newer_than_running_is_rejected(string version) =>
        Assert.Equal(ReleaseManifestOutcome.NotNewer, ReleaseManifestVerifier.Verify(Good(version), Keys, Version.Parse(version), V14).Outcome);

    [Fact]
    public void Unknown_format() =>
        Assert.Equal(ReleaseManifestOutcome.UnknownFormat, Raw("""{"format":2,"product":"LunaDNS","version":"0.15.0","issued":"2026-12-20T10:00:00Z","files":{}}"""));

    [Fact]
    public void Wrong_product() =>
        Assert.Equal(ReleaseManifestOutcome.WrongProduct, Raw($$$$"""{"format":1,"product":"Other","version":"0.15.0","issued":"2026-12-20T10:00:00Z","files":{"a.exe":{"sha256":"{{{{Hash}}}}","size":1}}}"""));

    [Theory]
    [InlineData("""{"format":1,"product":"LunaDNS","version":"0.15","issued":"2026-12-20T10:00:00Z","files":{"a.exe":{"sha256":"HASH","size":1}}}""")]
    [InlineData("""{"format":1,"product":"LunaDNS","version":"0.15.0","files":{"a.exe":{"sha256":"HASH","size":1}}}""")]
    [InlineData("""{"format":1,"product":"LunaDNS","version":"0.15.0","issued":"2026-12-20T10:00:00Z","files":{}}""")]
    [InlineData("""{"format":1,"product":"LunaDNS","version":"0.15.0","issued":"2026-12-20T10:00:00Z","files":{"a.exe":{"sha256":"UPPER","size":1}}}""")]
    [InlineData("""{"format":1,"product":"LunaDNS","version":"0.15.0","issued":"2026-12-20T10:00:00Z","files":{"a.exe":{"sha256":"abc","size":1}}}""")]
    [InlineData("""{"format":1,"product":"LunaDNS","version":"0.15.0","issued":"2026-12-20T10:00:00Z","files":{"a.exe":{"sha256":"HASH","size":0}}}""")]
    [InlineData("""{"format":1,"product":"LunaDNS","version":"0.15.0","issued":"2026-12-20T10:00:00Z","files":{"a.exe":{"sha256":"HASH","size":536870913}}}""")]
    [InlineData("""{"format":1,"product":"LunaDNS","version":"0.15.0","issued":"2026-12-20T10:00:00Z","files":{"../a.exe":{"sha256":"HASH","size":1}}}""")]
    [InlineData("""{"format":1,"product":"LunaDNS","version":"0.15.0","issued":"2026-12-20T10:00:00Z","files":{"x/a.exe":{"sha256":"HASH","size":1}}}""")]
    [InlineData("""{"format":1,"product":"LunaDNS","version":"0.15.0","issued":"2026-12-20T10:00:00Z","files":{"x\\a.exe":{"sha256":"HASH","size":1}}}""")]
    [InlineData("""{"format":1,"product":"LunaDNS","version":"0.15.0","issued":"2026-12-20T10:00:00Z","files":{"a.exe":null}}""")]
    [InlineData("""[1,2]""")]
    public void Bad_payload_is_malformed(string json) =>
        Assert.Equal(ReleaseManifestOutcome.Malformed, Raw(json.Replace("HASH", Hash, StringComparison.Ordinal).Replace("UPPER", new string('A', 64), StringComparison.Ordinal)));

    [Fact]
    public void Production_release_keys_differ_from_domain_list_keys() =>
        Assert.Empty(ReleaseKeys.Production.Keys.Intersect(LunaDns.Core.Domains.DomainListKeys.Production.Keys));

    [Fact]
    public void Production_has_exactly_release_2026a_as_p256()
    {
        var (id, spki) = Assert.Single(ReleaseKeys.Production);
        Assert.Equal("release-2026a", id);
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(spki), out _);
        Assert.Equal(256, key.KeySize);
        Assert.DoesNotContain(spki, LunaDns.Core.Domains.DomainListKeys.Production.Values);
    }

    [Fact]
    public void VerifyLatest_accepts_a_newer_version_without_being_told_which()
    {
        var result = ReleaseManifestVerifier.VerifyLatest(Good("0.17.3"), Keys, V14);
        Assert.Equal(ReleaseManifestOutcome.Accepted, result.Outcome);
        Assert.Equal(new Version(0, 17, 3), result.Manifest!.Version);
        Assert.Equal(new Version(0, 17, 3), result.Seen);
    }

    [Theory]
    [InlineData("0.14.1")]
    [InlineData("0.14.0")]
    public void VerifyLatest_reports_same_or_older_as_NotNewer_with_the_version_seen(string version)
    {
        var result = ReleaseManifestVerifier.VerifyLatest(Good(version), Keys, V14);
        Assert.Equal(ReleaseManifestOutcome.NotNewer, result.Outcome);
        Assert.Null(result.Manifest);
        Assert.Equal(Version.Parse(version), result.Seen);
    }

    [Fact]
    public void VerifyLatest_never_reports_VersionMismatch_and_keeps_every_other_check()
    {
        Assert.Equal(ReleaseManifestOutcome.TooLarge, ReleaseManifestVerifier.VerifyLatest(new byte[65537], Keys, V14).Outcome);
        Assert.Equal(ReleaseManifestOutcome.UnknownKey,
            ReleaseManifestVerifier.VerifyLatest(Good(), new Dictionary<string, string> { ["x"] = Keys["test"] }, V14).Outcome);
        var tampered = Good();
        tampered[^10] ^= 1;
        Assert.NotEqual(ReleaseManifestOutcome.Accepted, ReleaseManifestVerifier.VerifyLatest(tampered, Keys, V14).Outcome);
        Assert.Equal(ReleaseManifestOutcome.WrongProduct, ReleaseManifestVerifier.VerifyLatest(
            ReleaseManifestSigning.SignRaw($$$$"""{"format":1,"product":"Other","version":"0.15.0","issued":"2026-12-20T10:00:00Z","files":{"a.exe":{"sha256":"{{{{Hash}}}}","size":1}}}""", Key, "test"), Keys, V14).Outcome);
    }

    [Fact]
    public void Verify_with_expected_version_still_rejects_a_mismatch()
    {
        Assert.Equal(ReleaseManifestOutcome.VersionMismatch, ReleaseManifestVerifier.Verify(Good("0.16.0"), Keys, V15, V14).Outcome);
    }
}
