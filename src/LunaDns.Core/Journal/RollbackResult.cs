namespace LunaDns.Core.Journal;

public sealed record RollbackFailure(JournalEntry Entry, Exception Error);

/// <param name="Skipped">Số mục có Op lạ (bản mới hơn ghi): giữ nguyên cho bản sau, không tính là lỗi.</param>
/// <param name="SaveFailed">Revert xong nhưng không lưu được journal (kể cả lần thử lại cuối vòng); mục đã revert còn trong file, lần sau revert idempotent.</param>
public sealed record RollbackResult(int Reverted, IReadOnlyList<RollbackFailure> Failed, int Skipped = 0, bool SaveFailed = false)
{
    public bool Success => Failed.Count == 0;
}
