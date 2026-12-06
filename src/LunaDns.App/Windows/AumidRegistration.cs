using Microsoft.Win32;

namespace LunaDns.App;

/// <summary>Đăng ký AUMID cho app không đóng gói: <c>HKCU\Software\Classes\AppUserModelId\&lt;id&gt;</c> (DisplayName, IconUri).</summary>
internal static class AumidRegistration
{
    public const string Id = "LunaDNS.App";
    public const string DefaultRoot = @"Software\Classes\AppUserModelId";

    public static void Register(string root, string id, string displayName, string? iconPath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(root + "\\" + id, writable: true);
        key.SetValue("DisplayName", displayName, RegistryValueKind.String);
        if (iconPath is not null) key.SetValue("IconUri", iconPath, RegistryValueKind.String);
        else key.DeleteValue("IconUri", throwOnMissingValue: false);
    }

    /// <summary>Icon cạnh exe nếu có (lunadns.ico / .png), không thì null.</summary>
    public static string? FindIcon(string baseDirectory)
    {
        foreach (var name in new[] { "lunadns.ico", "lunadns.png" })
        {
            var path = Path.Combine(baseDirectory, name);
            if (File.Exists(path)) return path;
        }

        return null;
    }
}
