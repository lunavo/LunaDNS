namespace LunaDns.MacCli.Tests;

/// <summary>E5: cài kiểu giao dịch vào thư mục tạm; lỗi giữa chừng giữ bản cũ và không để lại thư mục tạm.</summary>
public sealed class InstallerDeployTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lunadns-mc-" + Guid.NewGuid().ToString("N"));
    private readonly string _source;
    private readonly string _target;

    public InstallerDeployTests()
    {
        _source = Path.Combine(_root, "src");
        _target = Path.Combine(_root, "installed");
        Directory.CreateDirectory(Path.Combine(_source, "sub"));
        File.WriteAllText(Path.Combine(_source, "lunadns"), "new-binary");
        File.WriteAllText(Path.Combine(_source, "a.dll"), "new-a");
        File.WriteAllText(Path.Combine(_source, "sub", "b.dll"), "new-b");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private void SeedOldInstall()
    {
        Directory.CreateDirectory(_target);
        File.WriteAllText(Path.Combine(_target, "lunadns"), "old-binary");
        File.WriteAllText(Path.Combine(_target, "only-old.dll"), "old");
    }

    private void AssertNoLeftovers()
    {
        Assert.False(Directory.Exists(_target + ".new"));
        Assert.False(Directory.Exists(_target + ".old"));
    }

    [Fact]
    public void Fresh_install_copies_the_whole_tree()
    {
        Installer.Deploy(_source, _target);

        Assert.Equal("new-binary", File.ReadAllText(Path.Combine(_target, "lunadns")));
        Assert.Equal("new-b", File.ReadAllText(Path.Combine(_target, "sub", "b.dll")));
        AssertNoLeftovers();
    }

    [Fact]
    public void Reinstall_replaces_the_old_tree_without_leaving_old_files()
    {
        SeedOldInstall();

        Installer.Deploy(_source, _target);

        Assert.Equal("new-binary", File.ReadAllText(Path.Combine(_target, "lunadns")));
        Assert.False(File.Exists(Path.Combine(_target, "only-old.dll")));
        AssertNoLeftovers();
    }

    [Fact]
    public void Failure_in_the_middle_of_copying_keeps_the_old_install()
    {
        SeedOldInstall();
        var copied = 0;

        Assert.Throws<IOException>(() => Installer.Deploy(_source, _target, onFileCopied: _ =>
        {
            if (++copied == 2) throw new IOException("disk full");
        }));

        Assert.Equal("old-binary", File.ReadAllText(Path.Combine(_target, "lunadns")));
        Assert.True(File.Exists(Path.Combine(_target, "only-old.dll")));
        AssertNoLeftovers();
    }

    [Fact]
    public void Failure_before_the_swap_keeps_the_old_install_and_never_stops_early()
    {
        SeedOldInstall();
        var swapped = false;

        Assert.Throws<InvalidOperationException>(() => Installer.Deploy(_source, _target, beforeSwap: () => throw new InvalidOperationException("boom")));
        Installer.Deploy(_source, _target, beforeSwap: () => swapped = Directory.Exists(_target + ".new") && File.ReadAllText(Path.Combine(_target, "lunadns")) == "old-binary");

        Assert.True(swapped, "bản mới phải nằm sẵn trong thư mục tạm và bản cũ còn nguyên khi daemon bị dừng");
        Assert.Equal("new-binary", File.ReadAllText(Path.Combine(_target, "lunadns")));
        AssertNoLeftovers();
    }

    [Fact]
    public void Leftovers_of_an_interrupted_install_are_cleared()
    {
        SeedOldInstall();
        Directory.CreateDirectory(_target + ".new");
        File.WriteAllText(Path.Combine(_target + ".new", "stale"), "x");
        Directory.CreateDirectory(_target + ".old");

        Installer.Deploy(_source, _target);

        Assert.False(File.Exists(Path.Combine(_target, "stale")));
        AssertNoLeftovers();
    }

    [Fact]
    public void Plist_runs_the_installed_binary_with_daemon_argument()
    {
        var plist = Installer.Plist();

        Assert.Contains($"<string>{Installer.Executable}</string><string>daemon</string>", plist, StringComparison.Ordinal);
        Assert.Contains("<key>KeepAlive</key><true/>", plist, StringComparison.Ordinal);
    }
}
