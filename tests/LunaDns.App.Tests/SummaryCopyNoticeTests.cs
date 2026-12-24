using LunaDns.App.ViewModels;

namespace LunaDns.App.Tests;

public class SummaryCopyNoticeTests
{
    [Fact]
    public void Copied_reports_success() =>
        Assert.Equal((Strings.SummaryCopied, Tone.Info), SummaryCopyNotice.For(true));

    [Fact]
    public void Not_copied_warns_and_points_at_the_report() =>
        Assert.Equal((Strings.SummaryCopyFailed, Tone.Warning), SummaryCopyNotice.For(false));
}
