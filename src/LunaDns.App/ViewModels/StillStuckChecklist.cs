using System.Windows.Input;
using LunaDns.Core.Features;

namespace LunaDns.App.ViewModels;

/// <summary>Các dòng của bảng "Vẫn không vào được?" (K4), theo thứ tự spec.</summary>
internal enum StillStuckStep
{
    QuitSteam,
    EnableBoth,
    Tune,
    Hosts,
    Diagnostics,
}

/// <param name="ActionText">Chữ trên nút; null khi dòng chỉ là hướng dẫn (thoát Steam).</param>
internal sealed record StillStuckItem(StillStuckStep Step, string Text, string? ActionText, ICommand? Command)
{
    public bool HasAction => Command is not null;
}

/// <summary>Lệnh của MainViewModel cho từng dòng: bảng kiểm không tự bật gì, chỉ trỏ tới đúng lệnh của VM.</summary>
internal sealed record StillStuckCommands(ICommand EnableBoth, ICommand Tune, ICommand OpenHosts, ICommand Diagnostics);

/// <summary>
/// K4: (1) thoát hẳn Steam rồi mở lại; (2) "Bật cả hai" dù Kiểm tra không thấy chặn (Steam CM/IPv6 có thể bị chặn ở chỗ Kiểm tra
/// không đo), bỏ khi cả hai đã bật; (3) Tìm cấu hình hợp mạng; (4) cảnh báo file hosts, chỉ khi K5 thấy dòng lạ; (5) Chẩn đoán.
/// </summary>
internal static class StillStuckChecklist
{
    public static IReadOnlyList<StillStuckItem> Build(FeatureStatus status, string? hostsWarning, StillStuckCommands commands)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(commands);
        var items = new List<StillStuckItem>(5) { new(StillStuckStep.QuitSteam, Strings.StillStuckQuitSteam, null, null) };
        if (!(status.DnsRouting && status.SniProxy))
            items.Add(new(StillStuckStep.EnableBoth, Strings.StillStuckEnableBoth, Strings.StillStuckEnableBothButton, commands.EnableBoth));
        items.Add(new(StillStuckStep.Tune, Strings.StillStuckTune, Strings.TuneButton, commands.Tune));
        if (!string.IsNullOrEmpty(hostsWarning))
            items.Add(new(StillStuckStep.Hosts, hostsWarning, Strings.OpenHostsFolder, commands.OpenHosts));
        items.Add(new(StillStuckStep.Diagnostics, Strings.StillStuckDiagnostics, Strings.DiagnosticsButton, commands.Diagnostics));
        return items;
    }
}
