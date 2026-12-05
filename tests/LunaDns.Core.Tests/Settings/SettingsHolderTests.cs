using LunaDns.Core.Settings;

namespace LunaDns.Core.Tests.Settings;

public sealed class SettingsHolderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lunadns-holder-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Loads_once_and_save_updates_file_and_current()
    {
        var store = new JsonFileSettingsStore(Path.Combine(_dir, "settings.json"));
        var holder = new SettingsHolder(store);
        Assert.Equal(0, holder.Current.SplitDelayMs);

        holder.Save(holder.Current with { SplitDelayMs = 10 });

        Assert.Equal(10, holder.Current.SplitDelayMs);
        Assert.Equal(10, store.Load().SplitDelayMs);
    }

    [Fact]
    public void Failed_save_keeps_current()
    {
        var path = Path.Combine(_dir, "settings.json");
        Directory.CreateDirectory(path); // settings.json là thư mục: ghi sẽ lỗi
        var holder = new SettingsHolder(new JsonFileSettingsStore(path));

        // Windows báo ghi vào thư mục là UnauthorizedAccessException, macOS/Linux là IOException.
        var error = Assert.ThrowsAny<SystemException>(() => holder.Save(holder.Current with { SplitDelayMs = 10 }));
        Assert.True(error is IOException or UnauthorizedAccessException, error.GetType().FullName);
        Assert.Equal(0, holder.Current.SplitDelayMs);
    }
    /// <summary>E4: lượt đọc-sửa-ghi đang giữ khoá (như set-tuning) thì Update song song chờ, và cả hai thay đổi đều còn.</summary>
    [Fact]
    public async Task Update_waits_for_the_held_lock_and_keeps_both_changes()
    {
        var store = new JsonFileSettingsStore(Path.Combine(_dir, "settings.json"));
        var holder = new SettingsHolder(store);
        Task update;
        using (await holder.LockAsync())
        {
            var previous = holder.Current;
            holder.Current = previous with { SplitDelayMs = 10 }; // đặt tạm trong lúc áp
            update = Task.Run(() => holder.Update(s => s with { AutoResume = false }));
            await Task.Delay(100);
            Assert.False(update.IsCompleted);
            holder.Save(previous with { SplitDelayMs = 10 });
        }
        await update.WaitAsync(TimeSpan.FromSeconds(5));

        var saved = store.Load();
        Assert.Equal(10, saved.SplitDelayMs);
        Assert.False(saved.AutoResume);
        Assert.False(holder.Current.AutoResume);
    }

    [Fact]
    public void Update_with_failed_save_keeps_current_and_throws()
    {
        var path = Path.Combine(_dir, "settings.json");
        Directory.CreateDirectory(path);
        var holder = new SettingsHolder(new JsonFileSettingsStore(path));

        Assert.ThrowsAny<SystemException>(() => holder.Update(s => s with { SplitDelayMs = 10 }));
        Assert.Equal(0, holder.Current.SplitDelayMs);
        holder.Update(s => s); // khoá đã được nhả
    }
}
