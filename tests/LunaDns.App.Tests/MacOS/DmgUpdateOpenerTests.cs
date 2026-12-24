using LunaDns.App.MacOS;
using LunaDns.App.Updates;

namespace LunaDns.App.Tests.MacOS;

public sealed class DmgUpdateOpenerTests
{
    [Fact]
    public async Task Opens_the_dmg_and_releases_the_handle()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "LunaDNS-0.15.0-macos-arm64.dmg");
        File.WriteAllText(path, "x");
        var shell = new FakeShell();
        var update = new VerifiedUpdate(path, new Version(0, 15, 0), new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));
        Assert.Equal(UpdateInstallOutcome.Opened, await new DmgUpdateOpener(shell).InstallAsync(update));
        Assert.Equal([path], shell.Processes);
        using var write = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
    }

    private sealed class FakeShell : ISystemShell
    {
        public List<string> Processes { get; } = [];

        public void OpenUrl(string url) { }

        public void StartProcess(string path) => Processes.Add(path);

        public void OpenFolder(string path) { }

        public void Reveal(string file) { }

        public List<string> Clipboard { get; } = [];

        public Task<bool> SetClipboardTextAsync(string text)
        {
            Clipboard.Add(text);
            return Task.FromResult(true);
        }
    }
}
