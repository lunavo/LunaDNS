using LunaDns.Core.Hosts;
using LunaDns.Core.Platform;

namespace LunaDns.App;

/// <summary>Khác biệt nền tảng mà giao diện cần biết. Phần cài đặt nằm trong Windows/ và MacOS/.</summary>
internal static partial class PlatformInfo
{
    /// <summary>Nút "Gỡ khỏi máy": chỉ bản Windows do Setup cài. macOS gỡ bằng <c>sudo lunadns uninstall</c>.</summary>
    public static partial bool CanUninstall();

    /// <summary>Mục Nâng cao (điểm cắt, record, độ trễ, DoH). Cả hai nền tảng đều hiện; macOS gửi qua set-tuning của dịch vụ nền.</summary>
    public static partial bool HasAdvancedSettings();

    /// <summary>Tự chạy khi đăng nhập (spec F1): task trên Windows, LaunchAgent trên macOS.</summary>
    public static partial IAutostart CreateAutostart(AppPaths paths);

    /// <summary>macOS: gỡ dịch vụ nền + dữ liệu bằng <c>lunadns uninstall</c> qua cùng đường xin quyền admin với cài đặt. Windows: null (dùng unins000.exe).</summary>
    public static partial Func<Task<Features.ServiceInstallResult>>? ServiceUninstaller();

    /// <summary>
    /// Mục DoH "Tự nhập". macOS ẩn: <c>DaemonTuning</c> chỉ mang máy DoH dựng sẵn (enum), chưa mang URL và IP bootstrap
    /// nên dịch vụ nền không áp được máy tự nhập.
    /// </summary>
    public static partial bool SupportsCustomDoh();

    public static partial IPlatformDiagnostics CreateDiagnostics(AppServices services);

    /// <summary>Đuôi log của dịch vụ nền cho báo cáo (F3). Windows: null, vì giao diện chính là bên ghi log.</summary>
    public static partial Task<IReadOnlyList<string>?> ServiceLogAsync(AppServices services);

    /// <summary>Nhận diện mạng đang dùng (MAC gateway) cho hồ sơ theo mạng.</summary>
    public static partial INetworkIdentity CreateNetworkIdentity();

    /// <summary>Thư mục chứa file hosts, cho nút "Mở thư mục hosts" (K5).</summary>
    public static partial string HostsFolder();

    /// <summary>Đọc dòng hosts lạ cho K5 (chỉ đọc).</summary>
    public static partial IHostsOverrideReader CreateHostsOverrideReader();

    /// <summary>Thư mục {DataDirectory}/updates cho bản cài tải về; Windows tạo với ACL chỉ admin ghi.</summary>
    public static partial Updates.UpdateFolder CreateUpdateFolder(AppPaths paths);

    /// <summary>
    /// Cài bản mới đã xác minh (spec 0.15.0). Windows đã cài: Setup im lặng sau khi thoát. Windows portable: null (nút "Tải" mở trang Release).
    /// macOS: mở .dmg trong Finder.
    /// </summary>
    public static partial Updates.IUpdateInstaller? CreateUpdateInstaller(Func<Task> quitForUpdate, ISystemShell shell);
}
