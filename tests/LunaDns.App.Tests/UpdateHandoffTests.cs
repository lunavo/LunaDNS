using LunaDns.App.Updates;

namespace LunaDns.App.Tests;

[Collection("UpdateHandoff")] // trạng thái tĩnh: không chạy song song
public sealed class UpdateHandoffTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose()
    {
        UpdateHandoff.Take()?.Dispose();
        _temp.Dispose();
    }

    private VerifiedUpdate Make()
    {
        var path = Path.Combine(_temp.Path, "s.exe");
        File.WriteAllText(path, "x");
        return new VerifiedUpdate(path, new Version(0, 15, 0), new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));
    }

    [Fact]
    public void Take_returns_once()
    {
        var update = Make();
        UpdateHandoff.Set(update);
        Assert.Same(update, UpdateHandoff.Take());
        Assert.Null(UpdateHandoff.Take());
        update.Dispose();
    }

    [Fact]
    public void Settle_failed_restore_drops_and_releases_the_update()
    {
        var update = Make();
        UpdateHandoff.Set(update);
        UpdateHandoff.Settle(restored: false);
        Assert.Null(UpdateHandoff.Take());
        using var write = new FileStream(update.Path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite); // handle đã đóng
    }

    [Fact]
    public void Settle_restored_keeps_the_update()
    {
        var update = Make();
        UpdateHandoff.Set(update);
        UpdateHandoff.Settle(restored: true);
        Assert.Same(update, UpdateHandoff.Take());
        update.Dispose();
    }
}
