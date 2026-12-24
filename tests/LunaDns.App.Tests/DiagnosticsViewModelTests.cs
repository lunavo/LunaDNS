using LunaDns.App.ViewModels;
using LunaDns.Core.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace LunaDns.App.Tests;

public sealed class DiagnosticsViewModelTests : IDisposable
{
    private sealed class FakeShell : ISystemShell
    {
        public bool ClipboardWorks { get; set; } = true;
        public List<string> Clipboard { get; } = [];
        public List<string> Folders { get; } = [];
        public Exception? OpenFolderThrows { get; set; }

        public void OpenUrl(string url) => throw new NotSupportedException();
        public void StartProcess(string path) => throw new NotSupportedException();
        public void Reveal(string file) => throw new NotSupportedException();

        public void OpenFolder(string path)
        {
            if (OpenFolderThrows is { } ex) throw ex;
            Folders.Add(path);
        }

        public Task<bool> SetClipboardTextAsync(string text)
        {
            Clipboard.Add(text);
            return Task.FromResult(ClipboardWorks);
        }
    }

    private static readonly DiagnosticSummaryInput Input = new("0.17.0", "TestOS 1", "Cloudflare · đầu gói", true, false, null, null);

    private readonly TempDirectory _temp = new();
    private readonly FakeShell _shell = new();
    private readonly List<(string Text, Tone Tone, string? Reveal)> _messages = [];
    private Func<Task<string>> _write = () => Task.FromResult(@"C:\x\LunaDNS-report-1.txt");

    public void Dispose() => _temp.Dispose();

    private DiagnosticsViewModel Create() =>
        new(_shell, _temp.PathOf("logs"), () => _write(), () => Input, (text, tone, reveal) => _messages.Add((text, tone, reveal)),
            _ => { }, NullLogger.Instance);

    [Fact]
    public async Task Report_success_shows_the_path_with_a_reveal_target()
    {
        await Create().DiagnosticsCommand.ExecuteAsync();

        Assert.Equal((Strings.DiagnosticsRunning, Tone.Info, (string?)null), _messages[0]);
        Assert.Equal((Strings.Format(nameof(Strings.ReportSavedFormat), @"C:\x\LunaDNS-report-1.txt"), Tone.Info, @"C:\x\LunaDNS-report-1.txt"), _messages[^1]);
    }

    [Fact]
    public async Task Report_failure_is_shown_as_an_error()
    {
        _write = () => throw new IOException("đĩa đầy");

        await Create().DiagnosticsCommand.ExecuteAsync();

        Assert.Equal((Strings.Format(nameof(Strings.ReportFailedFormat), "đĩa đầy"), Tone.Error, (string?)null), _messages[^1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Copy_summary_puts_the_summary_on_the_clipboard_and_reports_the_outcome(bool works)
    {
        _shell.ClipboardWorks = works;

        await Create().CopySummaryCommand.ExecuteAsync();

        Assert.Equal([DiagnosticSummary.Build(Input)], _shell.Clipboard);
        var (text, tone) = SummaryCopyNotice.For(works);
        Assert.Equal((text, tone, (string?)null), _messages[^1]);
    }

    [Fact]
    public async Task Open_log_folder_creates_and_opens_it()
    {
        await Create().OpenLogFolderCommand.ExecuteAsync();

        Assert.True(Directory.Exists(_temp.PathOf("logs")));
        Assert.Equal([_temp.PathOf("logs")], _shell.Folders);
    }

    [Fact]
    public async Task Open_log_folder_failure_is_shown_as_an_error()
    {
        _shell.OpenFolderThrows = new IOException("không mở được");

        await Create().OpenLogFolderCommand.ExecuteAsync();

        Assert.Equal((Strings.Format(nameof(Strings.OpenFolderFailedFormat), "không mở được"), Tone.Error, (string?)null), _messages[^1]);
    }
}
