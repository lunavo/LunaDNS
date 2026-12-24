using LunaDns.Core.Updates;
using Microsoft.Extensions.Logging;

namespace LunaDns.App.Updates;

internal enum UpdateStatus
{
    UpToDate,
    NewerAvailable,
    Failed,
}

/// <summary>Manifest: the verified manifest of <see cref="Latest"/>, only with NewerAvailable; the downloader uses it as is.</summary>
internal sealed record UpdateCheckResult(UpdateStatus Status, Version? Latest, string? Url, ReleaseManifest? Manifest = null)
{
    public static readonly UpdateCheckResult Failed = new(UpdateStatus.Failed, null, null);
}

/// <summary>
/// 0.17: the latest version comes from one signed file, the update-manifest.json asset of the fixed release "update-index",
/// not from the GitHub API (rate limits, cache, drafts). The signature decides; anything else is Failed. There is no fallback.
/// </summary>
internal sealed partial class UpdateChecker(HttpClient http, string repository, Version current,
    IReadOnlyDictionary<string, string> keys, ILogger? logger = null)
{
    internal const string IndexTag = "update-index";
    internal const string ManifestName = "update-manifest.json";

    internal static string IndexUrl(string repository) => $"https://github.com/{repository}/releases/download/{IndexTag}/{ManifestName}";

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken)
    {
        byte[] file;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, IndexUrl(repository));
            request.Headers.UserAgent.ParseAdd($"LunaDNS/{Normalize(current)}");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return Fail($"HTTP {(int)response.StatusCode}");
            if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps) return Fail("chuyển hướng ra ngoài https");
            file = await CappedContent.ReadAsync(response, ReleaseManifestVerifier.MaxBytes + 1, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            return Fail(ex.Message);
        }
        catch (IOException ex)
        {
            // The connection dropped while the body streamed in (HttpIOException is an IOException).
            return Fail(ex.Message);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient timeout; a caller's cancellation keeps propagating.
            return Fail("hết giờ");
        }

        var verification = ReleaseManifestVerifier.VerifyLatest(file, keys, current);
        switch (verification)
        {
            case { Outcome: ReleaseManifestOutcome.Accepted, Manifest: { } manifest }:
                if (logger is not null) LogNewer(logger, manifest.Version);
                return new(UpdateStatus.NewerAvailable, manifest.Version, ReleasePage(manifest.Version), manifest);
            case { Outcome: ReleaseManifestOutcome.NotNewer, Seen: { } seen }:
                if (logger is not null) LogUpToDate(logger, seen);
                return new(UpdateStatus.UpToDate, seen, ReleasePage(seen));
            default:
                return Fail($"chỉ mục không hợp lệ ({verification.Outcome})");
        }
    }

    /// <summary>Chỉ nhận đúng "vX.Y.Z".</summary>
    public static Version? ParseTag(string tag) =>
        tag.Length > 1 && tag[0] == 'v' && tag.Count(c => c == '.') == 2 && Version.TryParse(tag[1..], out var version) ? version : null;

    /// <summary>Phiên bản 3 phần như tag: thiếu Build thì 0, bỏ Revision.</summary>
    internal static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    private string ReleasePage(Version version) => $"https://github.com/{repository}/releases/tag/v{version.ToString(3)}";

    private UpdateCheckResult Fail(string reason)
    {
        if (logger is not null) LogFailed(logger, reason);
        return UpdateCheckResult.Failed;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Kiểm tra cập nhật: có bản mới {Version}.")]
    private static partial void LogNewer(ILogger logger, Version version);

    [LoggerMessage(Level = LogLevel.Information, Message = "Kiểm tra cập nhật: đang dùng bản mới nhất (chỉ mục ghi {Version}).")]
    private static partial void LogUpToDate(ILogger logger, Version version);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Kiểm tra cập nhật: không kiểm tra được ({Reason}).")]
    private static partial void LogFailed(ILogger logger, string reason);
}
