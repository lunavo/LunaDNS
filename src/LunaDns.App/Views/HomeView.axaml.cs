using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace LunaDns.App.Views;

/// <summary>L1 (spec 2026-12-06): Màn chính — header, banner, Kiểm tra, Trạng thái, Tắt hết.</summary>
internal sealed partial class HomeView : UserControl
{
    public HomeView() => InitializeComponent();

    /// <summary>Quay lại từ Cài đặt: đưa focus về bánh răng để bàn phím không rơi vào nút đã ẩn.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && IsVisible) Dispatcher.UIThread.Post(() => SettingsButton.Focus());
    }
}
