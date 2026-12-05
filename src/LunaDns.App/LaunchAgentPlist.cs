using System.Xml.Linq;

namespace LunaDns.App;

/// <summary>LaunchAgent của app (spec F1, macOS): ~/Library/LaunchAgents/vn.lunavo.lunadns.app.plist, chạy binary trong bundle với --minimized.</summary>
internal static class LaunchAgentPlist
{
    public const string Label = "vn.lunavo.lunadns.app";

    public static string Build(string binaryPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(binaryPath);
        var dict = new XElement("dict",
            new XElement("key", "Label"), new XElement("string", Label),
            new XElement("key", "ProgramArguments"),
            new XElement("array", new XElement("string", binaryPath), new XElement("string", CommandLine.MinimizedSwitch)),
            new XElement("key", "RunAtLoad"), new XElement("true"));
        var document = new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XDocumentType("plist", "-//Apple//DTD PLIST 1.0//EN", "http://www.apple.com/DTDs/PropertyList-1.0.dtd", null),
            new XElement("plist", new XAttribute("version", "1.0"), dict));
        return document.Declaration + Environment.NewLine + document.DocumentType + Environment.NewLine + document.Root + Environment.NewLine;
    }

    /// <summary>Binary ở ProgramArguments[0]; null khi plist không đọc được.</summary>
    public static string? BinaryFrom(string plist)
    {
        try
        {
            var dict = XDocument.Parse(plist, LoadOptions.None).Root?.Element("dict");
            var keys = dict?.Elements().ToList();
            if (keys is null) return null;
            for (var i = 0; i + 1 < keys.Count; i++)
            {
                if (keys[i].Name == "key" && keys[i].Value == "ProgramArguments")
                    return keys[i + 1].Elements("string").FirstOrDefault()?.Value;
            }
            return null;
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }
}

/// <summary>Ghi/xoá plist bằng quyền người dùng, không cần root và không gọi launchctl (có hiệu lực từ lần đăng nhập sau).</summary>
internal sealed class LaunchAgentAutostart(string plistPath, string binaryPath) : IAutostart
{
    public static string DefaultPlistPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", LaunchAgentPlist.Label + ".plist");

    /// <summary>
    /// App Translocation (app tải về chưa chuyển chỗ, macOS chạy từ bản sao tạm …/AppTranslocation/…) hay chạy thẳng từ ổ DMG
    /// (/Volumes/…): đường dẫn đó mất sau khi khởi động lại hoặc tháo ổ, LaunchAgent trỏ vào sẽ hỏng.
    /// </summary>
    public static bool IsTransientLocation(string binaryPath) =>
        binaryPath.Contains("/AppTranslocation/", StringComparison.Ordinal)
        || binaryPath.StartsWith("/Volumes/", StringComparison.Ordinal);

    public string? EnableBlockedReason => IsTransientLocation(binaryPath) ? Strings.AutostartMoveToApplications : null;

    public AutostartState Get()
    {
        if (!File.Exists(plistPath)) return AutostartState.Off;
        return string.Equals(LaunchAgentPlist.BinaryFrom(File.ReadAllText(plistPath)), binaryPath, StringComparison.Ordinal)
            ? AutostartState.On
            : AutostartState.StalePath;
    }

    public void Enable()
    {
        if (EnableBlockedReason is { } reason) throw new InvalidOperationException(reason);
        Directory.CreateDirectory(Path.GetDirectoryName(plistPath)!);
        File.WriteAllText(plistPath, LaunchAgentPlist.Build(binaryPath));
    }

    public void Disable()
    {
        if (File.Exists(plistPath)) File.Delete(plistPath);
    }
}
