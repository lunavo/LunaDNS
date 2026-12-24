using System.Text.Json;
using System.Text.RegularExpressions;
using LunaDns.Core.Signing;

namespace LunaDns.Core.Updates;

/// <summary>Spec 0.15.0 "Định dạng": phong bì → format → product → version = tag và > bản đang chạy → files.</summary>
public static partial class ReleaseManifestVerifier
{
    public const int MaxBytes = 65536;
    public const int SupportedFormat = 1;
    public const string Product = "LunaDNS";
    public const long MaxFileSize = 512L * 1024 * 1024;

    public static Version Normalize(Version v)
    {
        ArgumentNullException.ThrowIfNull(v);
        return new(v.Major, v.Minor, Math.Max(v.Build, 0));
    }

    public static ReleaseManifestVerification Verify(ReadOnlySpan<byte> file, IReadOnlyDictionary<string, string> keys, Version expected, Version current)
    {
        ArgumentNullException.ThrowIfNull(expected);
        return VerifyCore(file, keys, expected, current);
    }

    /// <summary>
    /// For the update index: the file itself says which version is the latest. Every other check is the same as
    /// <see cref="Verify"/>; a signed manifest for a version that is not newer is <see cref="ReleaseManifestOutcome.NotNewer"/>.
    /// </summary>
    public static ReleaseManifestVerification VerifyLatest(ReadOnlySpan<byte> file, IReadOnlyDictionary<string, string> keys, Version current) =>
        VerifyCore(file, keys, expected: null, current);

    private static ReleaseManifestVerification VerifyCore(ReadOnlySpan<byte> file, IReadOnlyDictionary<string, string> keys, Version? expected, Version current)
    {
        var opened = SignedEnvelope.Open(file, keys, MaxBytes);
        switch (opened.Outcome)
        {
            case EnvelopeOutcome.TooLarge: return new(ReleaseManifestOutcome.TooLarge);
            case EnvelopeOutcome.Malformed: return new(ReleaseManifestOutcome.Malformed);
            case EnvelopeOutcome.UnknownKey: return new(ReleaseManifestOutcome.UnknownKey);
            case EnvelopeOutcome.BadSignature: return new(ReleaseManifestOutcome.BadSignature);
        }
        ReleaseManifestPayload? body;
        try
        {
            body = JsonSerializer.Deserialize(opened.Payload, ReleaseManifestJsonContext.Default.ReleaseManifestPayload);
        }
        catch (JsonException)
        {
            return new(ReleaseManifestOutcome.Malformed);
        }
        if (body is null) return new(ReleaseManifestOutcome.Malformed);
        if (body.Format != SupportedFormat) return new(ReleaseManifestOutcome.UnknownFormat);
        if (body.Product != Product) return new(ReleaseManifestOutcome.WrongProduct);
        if (body.Version is null || !VersionPattern().IsMatch(body.Version) || body.Issued is null || body.Files is null || body.Files.Count == 0)
            return new(ReleaseManifestOutcome.Malformed);
        var version = Version.Parse(body.Version);
        if (expected is not null && version != Normalize(expected)) return new(ReleaseManifestOutcome.VersionMismatch);
        if (version <= Normalize(current)) return new(ReleaseManifestOutcome.NotNewer, Seen: version);
        var files = new Dictionary<string, ReleaseFile>(StringComparer.Ordinal);
        foreach (var (name, entry) in body.Files)
        {
            if (entry?.Sha256 is not { } sha || entry.Size is not { } size) return new(ReleaseManifestOutcome.Malformed);
            if (!HashPattern().IsMatch(sha) || size is <= 0 or > MaxFileSize) return new(ReleaseManifestOutcome.Malformed);
            if (name.Length == 0 || name.Contains('/', StringComparison.Ordinal) || name.Contains('\\', StringComparison.Ordinal) || name.Contains("..", StringComparison.Ordinal))
                return new(ReleaseManifestOutcome.Malformed);
            files[name] = new ReleaseFile(sha, size);
        }
        return new(ReleaseManifestOutcome.Accepted, new ReleaseManifest(version, body.Issued.Value, files), version);
    }

    [GeneratedRegex(@"^\d{1,4}\.\d{1,4}\.\d{1,6}$")]
    private static partial Regex VersionPattern();

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex HashPattern();
}
