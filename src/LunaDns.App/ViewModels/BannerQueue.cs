namespace LunaDns.App.ViewModels;

/// <summary>
/// Các loại banner, theo thứ tự ưu tiên giảm dần (K3, spec 2026-12-05). Service và Report được ghim riêng,
/// không vào khe chung: Service làm xám công tắc nên luôn hiện; Report giữ ngữ cảnh nút "Hiện trong Explorer".
/// </summary>
internal enum BannerKind
{
    Service,
    Report,
    Error,
    NetworkBlocked,
    NetworkNeedsFeatures,
    Resume,
    Update,
    SteamHint,
    Info,
}

internal sealed record BannerEntry(BannerKind Kind, string Text);

/// <summary>
/// Mỗi lúc một banner: lỗi > mạng bị chặn > mạng cần bật công tắc > tiếp tục > cập nhật > thông tin. Phần còn lại là Overflow ("+N thông báo").
/// Không phụ thuộc Avalonia; từng banner vẫn giữ nút/lệnh riêng, hàng đợi chỉ quyết định cái nào hiện.
/// </summary>
internal sealed class BannerQueue
{
    private readonly SortedDictionary<BannerKind, string> _active = [];
    private BannerKind? _promoted;

    /// <summary>Báo khi Current, Pinned, Overflow hoặc chữ của một banner đang hoạt động đổi.</summary>
    public event EventHandler? Changed;

    public static bool IsPinnedKind(BannerKind kind) => kind is BannerKind.Service or BannerKind.Report;

    /// <summary>Banner ghim (Service rồi Report), hiện luôn bất kể khe chung.</summary>
    public IReadOnlyList<BannerEntry> Pinned =>
        _active.Where(p => IsPinnedKind(p.Key)).Select(p => new BannerEntry(p.Key, p.Value)).ToList();

    /// <summary>Banner đang chiếm khe chung; null khi không có.</summary>
    public BannerEntry? Current
    {
        get
        {
            if (_promoted is { } promoted && _active.TryGetValue(promoted, out var text)) return new(promoted, text);
            return Shared().FirstOrDefault();
        }
    }

    /// <summary>Các banner còn lại theo thứ tự ưu tiên.</summary>
    public IReadOnlyList<BannerEntry> Overflow
    {
        get
        {
            var current = Current;
            return Shared().Where(e => current is null || e.Kind != current.Kind).ToList();
        }
    }

    public int OverflowCount => Overflow.Count;

    /// <summary>True khi banner đang hiện thật (ghim hoặc ở khe chung).</summary>
    public bool IsShown(BannerKind kind) =>
        _active.ContainsKey(kind) && (IsPinnedKind(kind) || Current?.Kind == kind);

    /// <summary>Đặt hoặc xoá (text rỗng/null) một banner. Banner mới ưu tiên cao hơn bản đang được chọn tay thì chiếm khe.</summary>
    public void Set(BannerKind kind, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            Clear(kind);
            return;
        }
        var isNew = !_active.TryGetValue(kind, out var old);
        if (!isNew && old == text) return;
        _active[kind] = text;
        if (isNew && _promoted is { } promoted && kind < promoted) _promoted = null;
        OnChanged();
    }

    public void Clear(BannerKind kind)
    {
        if (!_active.Remove(kind)) return;
        if (_promoted == kind) _promoted = null;
        OnChanged();
    }

    /// <summary>Người dùng mở danh sách "+N thông báo" và chọn một banner: nó lên khe chung đến khi đóng hoặc có banner cao hơn.</summary>
    public void Promote(BannerKind kind)
    {
        if (IsPinnedKind(kind) || !_active.ContainsKey(kind) || Current?.Kind == kind) return;
        _promoted = kind;
        OnChanged();
    }

    private IEnumerable<BannerEntry> Shared() =>
        _active.Where(p => !IsPinnedKind(p.Key)).Select(p => new BannerEntry(p.Key, p.Value));

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
