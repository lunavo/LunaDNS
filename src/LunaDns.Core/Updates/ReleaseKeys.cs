namespace LunaDns.Core.Updates;

/// <summary>
/// Khoá công khai ký update-manifest.json (spec 0.15.0): keyId → SPKI DER base64. Khoá bí mật chỉ ở máy PO, KHÁC khoá danh sách.
/// Rỗng ⇒ mọi manifest ra UnknownKey (app báo không xác minh được, không cài). Task 8 nhúng release-2026a.
/// </summary>
public static class ReleaseKeys
{
    public static IReadOnlyDictionary<string, string> Production { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
}
