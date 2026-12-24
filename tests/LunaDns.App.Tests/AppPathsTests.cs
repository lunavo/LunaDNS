namespace LunaDns.App.Tests;

public sealed class AppPathsTests
{
    [Fact]
    public void Reports_live_in_a_reports_folder_under_the_data_directory()
    {
        var paths = AppPaths.Default();
        Assert.Equal(Path.Combine(paths.DataDirectory, "reports"), paths.ReportDirectory);
    }
}
