using LunaDns.App.ViewModels;

namespace LunaDns.App.Tests.ViewModels;

/// <summary>K3 (spec 2026-12-05): mỗi lúc một banner, các banner thấp hơn gộp thành "+N thông báo".</summary>
public sealed class BannerQueueTests
{
    private readonly BannerQueue _queue = new();

    [Fact]
    public void Empty_HasNoCurrent()
    {
        Assert.Null(_queue.Current);
        Assert.Empty(_queue.Overflow);
        Assert.Equal(0, _queue.OverflowCount);
        Assert.Empty(_queue.Pinned);
    }

    [Fact]
    public void SingleBanner_IsCurrent_NoOverflow()
    {
        _queue.Set(BannerKind.Update, "có bản mới");

        Assert.Equal(BannerKind.Update, _queue.Current!.Kind);
        Assert.Equal("có bản mới", _queue.Current.Text);
        Assert.Equal(0, _queue.OverflowCount);
    }

    [Fact]
    public void Priority_Error_Then_NetworkBlocked_Then_Resume_Then_Update_Then_Info()
    {
        // Đăng ký ngược thứ tự ưu tiên để chứng minh thứ tự không phụ thuộc lúc đến.
        _queue.Set(BannerKind.Info, "i");
        _queue.Set(BannerKind.Update, "u");
        _queue.Set(BannerKind.Resume, "r");
        _queue.Set(BannerKind.NetworkBlocked, "n");
        _queue.Set(BannerKind.Error, "e");

        Assert.Equal(BannerKind.Error, _queue.Current!.Kind);
        Assert.Equal([BannerKind.NetworkBlocked, BannerKind.Resume, BannerKind.Update, BannerKind.Info],
            _queue.Overflow.Select(b => b.Kind));
        Assert.Equal(4, _queue.OverflowCount);

        _queue.Clear(BannerKind.Error);
        Assert.Equal(BannerKind.NetworkBlocked, _queue.Current!.Kind);
        _queue.Clear(BannerKind.NetworkBlocked);
        Assert.Equal(BannerKind.Resume, _queue.Current!.Kind);
        _queue.Clear(BannerKind.Resume);
        Assert.Equal(BannerKind.Update, _queue.Current!.Kind);
        _queue.Clear(BannerKind.Update);
        Assert.Equal(BannerKind.Info, _queue.Current!.Kind);
        _queue.Clear(BannerKind.Info);
        Assert.Null(_queue.Current);
    }

    [Fact]
    public void Dismissing_Current_PromotesNext_AndShrinksOverflow()
    {
        _queue.Set(BannerKind.Resume, "r");
        _queue.Set(BannerKind.Update, "u");

        Assert.Equal(1, _queue.OverflowCount);
        _queue.Clear(BannerKind.Resume);

        Assert.Equal(BannerKind.Update, _queue.Current!.Kind);
        Assert.Equal(0, _queue.OverflowCount);
    }

    [Fact]
    public void EmptyOrNullText_ClearsBanner()
    {
        _queue.Set(BannerKind.Info, "x");
        _queue.Set(BannerKind.Info, string.Empty);
        Assert.Null(_queue.Current);

        _queue.Set(BannerKind.Info, "x");
        _queue.Set(BannerKind.Info, null);
        Assert.Null(_queue.Current);
    }

    [Fact]
    public void ServiceBanner_IsPinned_AndNotCountedInOverflow()
    {
        _queue.Set(BannerKind.Service, "cài dịch vụ nền");
        _queue.Set(BannerKind.Error, "lỗi");
        _queue.Set(BannerKind.Update, "u");

        Assert.Equal([BannerKind.Service], _queue.Pinned.Select(b => b.Kind));
        Assert.Equal(BannerKind.Error, _queue.Current!.Kind);
        Assert.Equal([BannerKind.Update], _queue.Overflow.Select(b => b.Kind));
    }

    [Fact]
    public void ServiceBanner_Alone_LeavesSlotFree()
    {
        _queue.Set(BannerKind.Service, "cài dịch vụ nền");

        Assert.Null(_queue.Current);
        Assert.Single(_queue.Pinned);
    }

    [Fact]
    public void Report_IsNotMerged_EvenWithError()
    {
        _queue.Set(BannerKind.Report, "Đã lưu báo cáo: C:\\x.txt");
        _queue.Set(BannerKind.Error, "lỗi");
        _queue.Set(BannerKind.Update, "u");

        Assert.Equal([BannerKind.Report], _queue.Pinned.Select(b => b.Kind));
        Assert.Equal(BannerKind.Error, _queue.Current!.Kind);
        Assert.Equal(1, _queue.OverflowCount);
    }

    [Fact]
    public void Pinned_ComeInDeclaredOrder_ServiceFirst()
    {
        _queue.Set(BannerKind.Report, "r");
        _queue.Set(BannerKind.Service, "s");

        Assert.Equal([BannerKind.Service, BannerKind.Report], _queue.Pinned.Select(b => b.Kind));
    }

    [Fact]
    public void Promote_ShowsChosenBanner_AndOthersGoToOverflow()
    {
        _queue.Set(BannerKind.Error, "e");
        _queue.Set(BannerKind.Update, "u");

        _queue.Promote(BannerKind.Update);

        Assert.Equal(BannerKind.Update, _queue.Current!.Kind);
        Assert.Equal([BannerKind.Error], _queue.Overflow.Select(b => b.Kind));
    }

    [Fact]
    public void Promote_ThenClose_FallsBackToPriorityOrder()
    {
        _queue.Set(BannerKind.Error, "e");
        _queue.Set(BannerKind.Update, "u");
        _queue.Promote(BannerKind.Update);

        _queue.Clear(BannerKind.Update);

        Assert.Equal(BannerKind.Error, _queue.Current!.Kind);
    }

    [Fact]
    public void Promote_IsPreempted_ByNewHigherPriorityBanner()
    {
        _queue.Set(BannerKind.Update, "u");
        _queue.Set(BannerKind.Info, "i");
        _queue.Promote(BannerKind.Info);
        Assert.Equal(BannerKind.Info, _queue.Current!.Kind);

        _queue.Set(BannerKind.Error, "e");

        Assert.Equal(BannerKind.Error, _queue.Current!.Kind);
    }

    [Fact]
    public void Promote_OfInactiveOrPinned_IsIgnored()
    {
        _queue.Set(BannerKind.Error, "e");
        _queue.Set(BannerKind.Service, "s");

        _queue.Promote(BannerKind.Update);
        _queue.Promote(BannerKind.Service);

        Assert.Equal(BannerKind.Error, _queue.Current!.Kind);
    }

    [Fact]
    public void TextChange_OfCurrent_UpdatesText_AndRaisesChanged()
    {
        _queue.Set(BannerKind.Info, "a");
        var raised = 0;
        _queue.Changed += (_, _) => raised++;

        _queue.Set(BannerKind.Info, "b");
        _queue.Set(BannerKind.Info, "b"); // không đổi: không báo

        Assert.Equal("b", _queue.Current!.Text);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Clear_OfInactive_DoesNotRaise()
    {
        var raised = 0;
        _queue.Changed += (_, _) => raised++;

        _queue.Clear(BannerKind.Update);

        Assert.Equal(0, raised);
    }

    [Fact]
    public void IsShown_TrueForCurrentAndPinnedOnly()
    {
        _queue.Set(BannerKind.Service, "s");
        _queue.Set(BannerKind.Error, "e");
        _queue.Set(BannerKind.Update, "u");

        Assert.True(_queue.IsShown(BannerKind.Service));
        Assert.True(_queue.IsShown(BannerKind.Error));
        Assert.False(_queue.IsShown(BannerKind.Update));
        Assert.False(_queue.IsShown(BannerKind.Info));
    }
}
