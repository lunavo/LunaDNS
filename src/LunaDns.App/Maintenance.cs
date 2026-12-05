using LunaDns.App.Features;
using LunaDns.App.Updates;
using LunaDns.App.ViewModels;

namespace LunaDns.App;

/// <summary>Logic của nút "Kiểm tra cập nhật" và tự kiểm khi mở app (spec 4.10, 2026-11-15) và "Gỡ khỏi máy" (KH7 K4), tách khỏi VM để test.</summary>
internal sealed class Maintenance(IUserPrompts prompts, ISystemShell shell, IAutostart? autostart = null)
{
    public async Task<UpdateCheckResult> CheckForUpdateAsync(Func<CancellationToken, Task<UpdateCheckResult>> check, Version current, CancellationToken cancellationToken)
    {
        var result = await check(cancellationToken).ConfigureAwait(true);
        var shown = UpdateChecker.Normalize(current).ToString();
        switch (result.Status)
        {
            case UpdateStatus.NewerAvailable:
                var message = Strings.Format(nameof(Strings.UpdateAvailableFormat), result.Latest, shown);
                if (await prompts.ConfirmAsync(Strings.UpdateAvailableTitle, message).ConfigureAwait(true)) shell.OpenUrl(result.Url!);
                break;
            case UpdateStatus.UpToDate:
                await prompts.InformAsync(Strings.UpToDateTitle, Strings.Format(nameof(Strings.UpToDateFormat), shown)).ConfigureAwait(true);
                break;
            default:
                await prompts.InformAsync(Strings.CheckUpdateButton, Strings.UpdateCheckFailed).ConfigureAwait(true);
                break;
        }

        return result;
    }

    /// <summary>Tự kiểm khi mở app (spec 2026-11-15): không hộp thoại; null khi không có bản mới hay kiểm lỗi.</summary>
    public static async Task<UpdateCheckResult?> CheckSilentlyAsync(Func<CancellationToken, Task<UpdateCheckResult>> check, CancellationToken cancellationToken)
    {
        try
        {
            var result = await check(cancellationToken).ConfigureAwait(true);
            return result.Status == UpdateStatus.NewerAvailable ? result : null;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Dòng "Đang dùng LunaDNS x.y.z" ở khu Cập nhật (spec D5); ba số như hộp thoại "bản mới nhất".</summary>
    public static string VersionText(Version current) =>
        Strings.Format(nameof(Strings.VersionFormat), UpdateChecker.Normalize(current).ToString());

    /// <summary>true khi đã mở trình gỡ: bên gọi phải thoát app (hoàn tác) để AppMutex của Setup cho gỡ tiếp.</summary>
    public async Task<bool> UninstallAsync(string uninstallerPath)
    {
        if (!await prompts.ConfirmAsync(Strings.UninstallConfirmTitle, Strings.UninstallConfirmMessage).ConfigureAwait(true)) return false;
        // Không chặn việc gỡ: trình gỡ gọi --uninstall, lệnh đó xoá task lần nữa.
        DisableAutostart();
        shell.StartProcess(uninstallerPath);
        return true;
    }

    /// <summary>
    /// macOS: gỡ dịch vụ nền và dữ liệu qua <paramref name="uninstall"/> (osascript, hỏi mật khẩu). true khi đã gỡ: bên gọi thoát app.
    /// Người dùng huỷ hộp mật khẩu thì im lặng; lỗi khác thì báo và giữ app mở.
    /// </summary>
    public async Task<bool> UninstallServiceAsync(Func<Task<ServiceInstallResult>> uninstall)
    {
        ArgumentNullException.ThrowIfNull(uninstall);
        if (!await prompts.ConfirmAsync(Strings.UninstallConfirmTitle, Strings.UninstallConfirmMessage).ConfigureAwait(true)) return false;
        var result = await uninstall().ConfigureAwait(true);
        if (result.Success)
        {
            DisableAutostart();
            return true;
        }
        if (!result.Cancelled)
            await prompts.InformAsync(Strings.UninstallConfirmTitle, Strings.Format(nameof(Strings.UninstallFailedFormat), result.Output)).ConfigureAwait(true);
        return false;
    }

    /// <summary>Xoá mục tự chạy khi đăng nhập (task Windows / LaunchAgent macOS); lỗi không chặn việc gỡ.</summary>
    private void DisableAutostart()
    {
        try
        {
            autostart?.Disable();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            // Bỏ qua: Windows --uninstall xoá lại; macOS LaunchAgent trỏ tới app đã gỡ thì launchd chỉ báo lỗi, không chạy gì.
        }
    }
}
