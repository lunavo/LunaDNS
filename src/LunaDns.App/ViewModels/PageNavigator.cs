namespace LunaDns.App.ViewModels;

/// <summary>L1 (spec 2026-12-06): hai trang trong cùng cửa sổ chính.</summary>
internal enum AppPage
{
    Home,
    Settings,
}

/// <summary>
/// L1: trang đang hiện trong cửa sổ chính. Tách khỏi Avalonia để test; <see cref="MainViewModel"/> chỉ chuyển tiếp.
/// Lệnh trỏ vào mục đã dời sang Cài đặt (checklist K4, banner cập nhật) chạy thẳng trên VM, không cần đổi trang.
/// </summary>
internal sealed class PageNavigator : ObservableObject
{
    private AppPage _page = AppPage.Home;

    public AppPage Page
    {
        get => _page;
        private set
        {
            if (!SetProperty(ref _page, value)) return;
            OnPropertyChanged(nameof(IsHome));
            OnPropertyChanged(nameof(IsSettings));
        }
    }

    public bool IsHome => _page == AppPage.Home;

    public bool IsSettings => _page == AppPage.Settings;

    public void OpenSettings() => Page = AppPage.Settings;

    /// <summary>"← Quay lại", Esc trên trang Cài đặt, và khay "Mở LunaDNS" (luôn mở màn chính).</summary>
    public void Back() => Page = AppPage.Home;

    /// <summary>Esc: chỉ trang Cài đặt dùng phím này (về màn chính); trên màn chính để control khác xử lý.</summary>
    public bool HandleEscape()
    {
        if (!IsSettings) return false;
        Back();
        return true;
    }
}
