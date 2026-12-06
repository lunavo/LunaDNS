namespace LunaDns.Core.Tests;

internal static class FileLock
{
    /// <summary>
    /// Giữ file độc quyền rồi nhả sau <paramref name="after"/> (như antivirus/OneDrive khoá thoáng qua). Nhả trên thread riêng,
    /// không dùng Task.Delay trên thread pool: runner CI nghẽn pool thì lần nhả trễ quá các lần thử lại của AtomicFile (500 ms).
    /// </summary>
    public static Task Briefly(string path, TimeSpan after)
    {
        var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var released = new TaskCompletionSource();
        new Thread(() =>
        {
            Thread.Sleep(after);
            locked.Dispose();
            released.SetResult();
        }) { IsBackground = true }.Start();
        return released.Task;
    }
}
