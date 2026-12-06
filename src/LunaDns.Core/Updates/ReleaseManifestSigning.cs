using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LunaDns.Core.Signing;

namespace LunaDns.Core.Updates;

/// <summary>Ký update-manifest.json (DomainListSigner sign-release và test).</summary>
public static class ReleaseManifestSigning
{
    public static byte[] Sign(string version, DateTimeOffset issued, IReadOnlyDictionary<string, ReleaseFile> files, ECDsa key, string keyId)
    {
        ArgumentNullException.ThrowIfNull(files);
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            new ReleaseManifestPayload(ReleaseManifestVerifier.SupportedFormat, ReleaseManifestVerifier.Product, version, issued,
                files.ToDictionary(kv => kv.Key, kv => (ReleaseFilePayload?)new ReleaseFilePayload(kv.Value.Sha256, kv.Value.Size), StringComparer.Ordinal)),
            ReleaseManifestJsonContext.Default.ReleaseManifestPayload);
        return SignedEnvelope.Seal(payload, key, keyId);
    }

    public static byte[] SignRaw(string payloadJson, ECDsa key, string keyId) => SignedEnvelope.Seal(Encoding.UTF8.GetBytes(payloadJson), key, keyId);
}
