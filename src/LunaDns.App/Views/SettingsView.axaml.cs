using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace LunaDns.App.Views;

/// <summary>L1 (spec 2026-12-06): trang Cài đặt cùng cửa sổ; "← Quay lại" hoặc Esc về màn chính.</summary>
internal sealed partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    /// <summary>Mở trang: focus vào "← Quay lại" để bàn phím không rơi vào bánh răng đã ẩn.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && IsVisible) Dispatcher.UIThread.Post(() => BackButton.Focus());
    }
}
