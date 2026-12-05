namespace LunaDns.Core.Tests;

/// <summary>Chờ điều kiện do luồng nền đặt, tối đa 5 giây.</summary>
internal static class Eventually
{
    public static async Task TrueAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Điều kiện không thành sau 5 giây.");
            await Task.Delay(10);
        }
    }

    /// <summary>
    /// Tiến đồng hồ giả từng <paramref name="step"/> cho tới khi <paramref name="task"/> xong, tối đa 5 giây thật.
    /// Thay cho "chờ điều kiện rồi Advance một lần": điều kiện (vd đã gửi tới máy thứ hai) có thể thành trước khi mã
    /// dưới test kịp đăng ký hẹn giờ kế tiếp, khi đó lần Advance duy nhất rơi vào khoảng trống và test treo mãi.
    /// </summary>
    public static async Task AdvanceUntilAsync(this Microsoft.Extensions.Time.Testing.FakeTimeProvider time, Task task, TimeSpan step)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!task.IsCompleted)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Task không xong sau 5 giây dù đã tiến đồng hồ giả.");
            time.Advance(step);
            await Task.WhenAny(task, Task.Delay(10));
        }
        await task;
    }
}
