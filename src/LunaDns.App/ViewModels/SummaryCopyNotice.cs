namespace LunaDns.App.ViewModels;

/// <summary>What to tell the user after Copy summary: the clipboard can be missing (no main window, headless session).</summary>
internal static class SummaryCopyNotice
{
    public static (string Text, Tone Tone) For(bool copied) =>
        copied ? (Strings.SummaryCopied, Tone.Info) : (Strings.SummaryCopyFailed, Tone.Warning);
}
