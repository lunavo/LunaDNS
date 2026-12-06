using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LunaDns.Core.Signing;

public enum EnvelopeOutcome { Ok, TooLarge, Malformed, UnknownKey, BadSignature }

public readonly record struct OpenedEnvelope(EnvelopeOutcome Outcome, byte[]? Payload);

/// <summary>
/// Phong bì ký chung cho domains.json (D4) và update-manifest.json (0.15.0): {"keyId","payload" base64,"sig" base64 P1363}.
/// Chữ ký ECDSA P-256/SHA-256 kiểm trên byte payload, trước khi ai parse payload.
/// </summary>
public static class SignedEnvelope
{
    public const int SignatureBytes = 64;

    public static string PublicKey(ECDsa key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    }

    public static byte[] Seal(byte[] payload, ECDsa key, string keyId)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(key);
        var signature = key.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return JsonSerializer.SerializeToUtf8Bytes(
            new Envelope(keyId, Convert.ToBase64String(payload), Convert.ToBase64String(signature)), EnvelopeJsonContext.Default.Envelope);
    }

    public static OpenedEnvelope Open(ReadOnlySpan<byte> file, IReadOnlyDictionary<string, string> keys, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (file.Length > maxBytes) return new(EnvelopeOutcome.TooLarge, null);
        Envelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize(file, EnvelopeJsonContext.Default.Envelope);
        }
        catch (JsonException)
        {
            return new(EnvelopeOutcome.Malformed, null);
        }
        if (envelope?.KeyId is null || envelope.Payload is null || envelope.Sig is null) return new(EnvelopeOutcome.Malformed, null);
        if (!keys.TryGetValue(envelope.KeyId, out var publicKey)) return new(EnvelopeOutcome.UnknownKey, null);
        byte[] payload, signature;
        try
        {
            payload = Convert.FromBase64String(envelope.Payload);
            signature = Convert.FromBase64String(envelope.Sig);
        }
        catch (FormatException)
        {
            return new(EnvelopeOutcome.Malformed, null);
        }
        if (signature.Length != SignatureBytes) return new(EnvelopeOutcome.Malformed, null);
        return Valid(publicKey, payload, signature) ? new(EnvelopeOutcome.Ok, payload) : new(EnvelopeOutcome.BadSignature, null);
    }

    private static bool Valid(string publicKey, byte[] payload, byte[] signature)
    {
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            return ecdsa.VerifyData(payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return false;
        }
    }
}

internal sealed record Envelope(string? KeyId, string? Payload, string? Sig);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = false)]
[JsonSerializable(typeof(Envelope))]
internal sealed partial class EnvelopeJsonContext : JsonSerializerContext;
