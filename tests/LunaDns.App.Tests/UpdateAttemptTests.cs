using LunaDns.App.Updates;

namespace LunaDns.App.Tests;

public sealed class UpdateAttemptTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lunadns-attempt-").FullName;

    private string File => Path.Combine(_dir, "update-attempt.txt");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void No_attempt_reports_nothing() =>
        Assert.Null(UpdateAttempt.TakeFailed(File, new Version(0, 15, 1)));

    [Fact]
    public void Still_on_the_old_version_reports_the_target_once()
    {
        UpdateAttempt.Record(File, new Version(0, 15, 2));

        Assert.Equal(new Version(0, 15, 2), UpdateAttempt.TakeFailed(File, new Version(0, 15, 1, 0)));
        Assert.Null(UpdateAttempt.TakeFailed(File, new Version(0, 15, 1, 0)));
    }

    [Fact]
    public void Reaching_the_target_reports_nothing_and_forgets_it()
    {
        UpdateAttempt.Record(File, new Version(0, 15, 2));

        Assert.Null(UpdateAttempt.TakeFailed(File, new Version(0, 15, 2, 0)));
        Assert.False(System.IO.File.Exists(File));
    }

    [Fact]
    public void Garbage_is_dropped_without_a_report()
    {
        System.IO.File.WriteAllText(File, "not a version");

        Assert.Null(UpdateAttempt.TakeFailed(File, new Version(0, 15, 1)));
        Assert.False(System.IO.File.Exists(File));
    }

    [Fact]
    public void Record_into_a_missing_folder_does_not_throw() =>
        UpdateAttempt.Record(Path.Combine(_dir, "missing", "update-attempt.txt"), new Version(0, 15, 2));
}
