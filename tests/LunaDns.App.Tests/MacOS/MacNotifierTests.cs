using System.Diagnostics;
using LunaDns.App.MacOS;
using Microsoft.Extensions.Logging.Abstractions;

namespace LunaDns.App.Tests.MacOS;

public sealed class MacNotifierTests
{
    [Fact]
    public void Passes_title_and_body_as_separate_argv_items_not_in_the_script()
    {
        ProcessStartInfo? seen = null;
        var notifier = new MacNotifier(NullLogger<MacNotifier>.Instance, info => seen = info);

        notifier.Show("Tiêu \"đề\"", "Nội dung'; do shell script \"x\"");

        Assert.NotNull(seen);
        Assert.Equal("/usr/bin/osascript", seen!.FileName);
        Assert.False(seen.UseShellExecute);
        Assert.Equal(
            [
                "-e", "on run argv",
                "-e", "display notification (item 2 of argv) with title (item 1 of argv)",
                "-e", "end run",
                "Tiêu \"đề\"", "Nội dung'; do shell script \"x\"",
            ],
            seen.ArgumentList);
    }

    [Fact]
    public void Launch_failure_is_swallowed()
    {
        var notifier = new MacNotifier(NullLogger<MacNotifier>.Instance, _ => throw new InvalidOperationException("boom"));
        notifier.Show("t", "b");
    }
}
