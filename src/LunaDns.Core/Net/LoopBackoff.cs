namespace LunaDns.Core.Net;

/// <summary>
/// Nghỉ giữa các lần vòng nghe (accept/receive) gặp lỗi socket lạ (A2): 50 ms, gấp đôi mỗi lần liên tiếp, tối đa 1 s.
/// Vòng nghe không chết vì một lỗi thoáng qua (hết handle, mạng đổi); chỉ dừng khi bị huỷ hoặc socket đã dispose.
/// </summary>
internal static class LoopBackoff
{
    private static readonly TimeSpan First = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan Max = TimeSpan.FromSeconds(1);

    /// <param name="consecutiveFailures">Số lỗi liên tiếp tính cả lỗi vừa xảy ra (≥ 1).</param>
    public static TimeSpan DelayFor(int consecutiveFailures)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(consecutiveFailures, 1);
        var shift = Math.Min(consecutiveFailures - 1, 5);
        var delay = TimeSpan.FromTicks(First.Ticks << shift);
        return delay > Max ? Max : delay;
    }

    /// <summary>Chờ hết nghỉ rồi trả true; trả false nếu bị huỷ trong lúc nghỉ (vòng nghe nên dừng).</summary>
    public static async Task<bool> WaitAsync(int consecutiveFailures, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(DelayFor(consecutiveFailures), cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
