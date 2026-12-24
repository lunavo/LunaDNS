using System.Text.Json.Serialization;

namespace LunaDns.Core.Updates;

public sealed record ReleaseFile(string Sha256, long Size);

/// <summary>update-manifest.json đã xác minh (spec 0.15.0).</summary>
public sealed record ReleaseManifest(Version Version, DateTimeOffset Issued, IReadOnlyDictionary<string, ReleaseFile> Files);

public enum ReleaseManifestOutcome { Accepted, TooLarge, Malformed, UnknownKey, BadSignature, UnknownFormat, WrongProduct, VersionMismatch, NotNewer }

public sealed record ReleaseManifestVerification(ReleaseManifestOutcome Outcome, ReleaseManifest? Manifest = null, Version? Seen = null);

internal sealed record ReleaseManifestPayload(int Format, string? Product, string? Version, DateTimeOffset? Issued, Dictionary<string, ReleaseFilePayload?>? Files);

internal sealed record ReleaseFilePayload(string? Sha256, long? Size);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = false)]
[JsonSerializable(typeof(ReleaseManifestPayload))]
internal sealed partial class ReleaseManifestJsonContext : JsonSerializerContext;
