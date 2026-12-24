using LunaDns.Core.Diagnostics;
using Microsoft.Extensions.Logging;

namespace LunaDns.App.ViewModels;

/// <summary>Diagnostics report, summary copy and the log folder. The host owns the message bar and the reveal path.</summary>
internal sealed partial class DiagnosticsViewModel
{
    private readonly ISystemShell _shell;
    private readonly string _logDirectory;
    private readonly Func<Task<string>> _writeReport;
    private readonly Func<DiagnosticSummaryInput> _summaryInput;
    private readonly Action<string, Tone, string?> _showMessage;
    private readonly ILogger _logger;

    /// <param name="writeReport">Collects what the report needs and writes it; returns the file path.</param>
    /// <param name="showMessage">Text, tone and the file to offer "reveal" for (null: none).</param>
    public DiagnosticsViewModel(ISystemShell shell, string logDirectory, Func<Task<string>> writeReport,
        Func<DiagnosticSummaryInput> summaryInput, Action<string, Tone, string?> showMessage, Action<Exception> onError, ILogger logger)
    {
        _shell = shell;
        _logDirectory = logDirectory;
        _writeReport = writeReport;
        _summaryInput = summaryInput;
        _showMessage = showMessage;
        _logger = logger;
        DiagnosticsCommand = new AsyncCommand(DiagnosticsAsync, onError);
        CopySummaryCommand = new AsyncCommand(CopySummaryAsync, onError);
        OpenLogFolderCommand = new AsyncCommand(OpenLogFolderAsync, onError);
    }

    public AsyncCommand DiagnosticsCommand { get; }

    /// <summary>Chép bản tóm tắt ngắn (không IP) vào clipboard để dán cho người hỗ trợ.</summary>
    public AsyncCommand CopySummaryCommand { get; }

    /// <summary>U2: thư mục log của giao diện (~/Library/Application Support/LunaDNS/logs, %ProgramData%\LunaDNS\logs).</summary>
    public AsyncCommand OpenLogFolderCommand { get; }

    private async Task DiagnosticsAsync()
    {
        _showMessage(Strings.DiagnosticsRunning, Tone.Info, null);
        try
        {
            var path = await _writeReport().ConfigureAwait(true);
            _showMessage(Strings.Format(nameof(Strings.ReportSavedFormat), path), Tone.Info, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogReportFailed(_logger, ex);
            _showMessage(Strings.Format(nameof(Strings.ReportFailedFormat), ex.Message), Tone.Error, null);
        }
    }

    private async Task CopySummaryAsync()
    {
        var text = DiagnosticSummary.Build(_summaryInput());
        var (message, tone) = SummaryCopyNotice.For(await _shell.SetClipboardTextAsync(text).ConfigureAwait(true));
        _showMessage(message, tone, null);
    }

    private Task OpenLogFolderAsync()
    {
        try
        {
            Directory.CreateDirectory(_logDirectory);
            _shell.OpenFolder(_logDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _showMessage(Strings.Format(nameof(Strings.OpenFolderFailedFormat), ex.Message), Tone.Error, null);
        }
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Không ghi được báo cáo chẩn đoán.")]
    private static partial void LogReportFailed(ILogger logger, Exception error);
}
