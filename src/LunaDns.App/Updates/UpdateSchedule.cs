namespace LunaDns.App.Updates;

/// <summary>
/// D5: lịch tự kiểm cập nhật khi app chạy: một lần sau <c>initialDelay</c> (lúc mở app), rồi mỗi <c>interval</c> (24 giờ).
/// Lỗi của một lượt kiểm không dừng lịch; huỷ token thì thôi. Đồng hồ là TimeProvider để test.
/// </summary>
internal sealed class UpdateSchedule(TimeProvider time, TimeSpan initialDelay, TimeSpan interval)
{
    public async Task RunAsync(Func<CancellationToken, Task> check, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(check);
        try
        {
            await Task.Delay(initialDelay, time, cancellationToken).ConfigureAwait(true);
            while (true)
            {
                try
                {
                    await check(cancellationToken).ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                {
                    // Tự kiểm là việc phụ: lượt sau thử lại, người dùng vẫn có nút Kiểm tra cập nhật.
                }

                await Task.Delay(interval, time, cancellationToken).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // App đóng.
        }
    }
}
