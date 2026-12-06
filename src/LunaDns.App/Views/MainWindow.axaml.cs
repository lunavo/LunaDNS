using Avalonia.Controls;
using Avalonia.Input;
using LunaDns.App.ViewModels;

namespace LunaDns.App.Views;

internal sealed partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    /// <summary>L1: Esc trên trang Cài đặt = Quay lại. Control đang mở (menu, ComboBox) dùng Esc trước nên không tới đây.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!e.Handled && e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && DataContext is MainViewModel vm && vm.HandleEscape())
            e.Handled = true;
        base.OnKeyDown(e);
    }

    /// <summary>Nút X chỉ thu xuống khay (spec 4.8). Thoát thật là menu khay hoặc đăng xuất (CloseReason khác WindowClosing).</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }
}
