namespace LunaDns.App.ViewModels;

/// <summary>Một dòng trong danh sách "+N thông báo": bấm để đưa banner đó lên khe hiển thị.</summary>
internal sealed class BannerOverflowItemViewModel(BannerEntry entry, Action<BannerKind> promote, Action<Exception> onError)
{
    public BannerKind Kind { get; } = entry.Kind;

    public string Text { get; } = entry.Text;

    public AsyncCommand ShowCommand { get; } = new(() =>
    {
        promote(entry.Kind);
        return Task.CompletedTask;
    }, onError);
}
