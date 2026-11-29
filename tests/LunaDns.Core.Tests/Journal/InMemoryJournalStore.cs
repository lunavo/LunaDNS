using LunaDns.Core.Journal;

namespace LunaDns.Core.Tests.Journal;

internal sealed class InMemoryJournalStore : IJournalStore
{
    public List<JournalEntry> Saved { get; private set; } = [];
    public int SaveCount { get; private set; }

    /// <summary>Số lần Save kế tiếp sẽ ném IOException (giả lập ổ đầy/file bị khoá); lần ném không tính vào SaveCount.</summary>
    public int FailSaves { get; set; }

    public IReadOnlyList<JournalEntry> Load() => [.. Saved];

    public void Save(IReadOnlyList<JournalEntry> entries)
    {
        if (FailSaves > 0)
        {
            FailSaves--;
            throw new IOException("giả lập lỗi lưu");
        }
        Saved = [.. entries];
        SaveCount++;
    }
}
