namespace LunaDns.Core.Updates;

/// <summary>
/// Khoá công khai ký update-manifest.json (spec 0.15.0): keyId → SPKI DER base64. Khoá bí mật chỉ ở máy PO, KHÁC khoá danh sách.
/// Manifest ký bằng khoá không có ở đây ⇒ UnknownKey (app báo không xác minh được, không cài).
/// </summary>
public static class ReleaseKeys
{
    public static IReadOnlyDictionary<string, string> Production { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // 06/12/2026, khoá ~/.lunadns/release-2026a.pem trên máy PO (KHÁC domain-list-2026a).
            ["release-2026a"] = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEFnGZl8P9o0dwowddAAM4BFagwtZqEoGfDLwfpeXePKzQckW6jZFxvkXHE/FIgxw50hiylrd9GOg6iIagEpIi7A==",
        };
}
