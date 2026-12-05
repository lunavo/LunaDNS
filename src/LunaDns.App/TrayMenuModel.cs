using LunaDns.Core.Features;

namespace LunaDns.App;

internal enum TrayAction
{
    None,
    ToggleDns,
    ToggleSni,
    Open,
    CheckUpdate,
    DisableAll,
    Quit,
    Separator,
}

/// <summary>Một dòng menu khay. Dòng trạng thái là Action None, không bấm được.</summary>
internal sealed record TrayMenuEntry(TrayAction Action, string Text, bool Enabled = true, bool Checkable = false, bool Checked = false);

/// <summary>Đầu vào của menu: lấy từ MainViewModel mỗi lần trạng thái đổi.</summary>
internal sealed record TrayMenuState(bool DnsOn, bool SniOn, bool CanToggleDns, bool CanToggleSni, bool CanDisableAll, bool CanCheckUpdate);

/// <summary>Mô hình menu khay / thanh menu (spec Khay), tách khỏi Avalonia để test theo trạng thái.</summary>
internal static class TrayMenuModel
{
    public static IReadOnlyList<TrayMenuEntry> Build(TrayMenuState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return
        [
            new(TrayAction.None, Strings.Format(nameof(Strings.TrayStatusFormat), OnOff(state.DnsOn), OnOff(state.SniOn)), Enabled: false),
            new(TrayAction.ToggleDns, Strings.FeatureTitle(Feature.DnsRouting), state.CanToggleDns, Checkable: true, Checked: state.DnsOn),
            new(TrayAction.ToggleSni, Strings.FeatureTitle(Feature.SniProxy), state.CanToggleSni, Checkable: true, Checked: state.SniOn),
            new(TrayAction.Separator, string.Empty, Enabled: false),
            new(TrayAction.Open, Strings.TrayOpen),
            new(TrayAction.CheckUpdate, Strings.CheckUpdateButton, state.CanCheckUpdate),
            new(TrayAction.Separator, string.Empty, Enabled: false),
            new(TrayAction.DisableAll, Strings.DisableAllButton, state.CanDisableAll),
            new(TrayAction.Quit, Strings.TrayQuit),
        ];
    }

    private static string OnOff(bool on) => on ? Strings.TrayStateOn : Strings.TrayStateOff;
}
