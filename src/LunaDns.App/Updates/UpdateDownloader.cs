using System.Net;
using System.Security.Cryptography;
using LunaDns.Core.Updates;

namespace LunaDns.App.Updates;

internal enum DownloadOutcome { Ready, NoManifest, Network, Invalid, HashMismatch, NoPackage }

internal sealed record DownloadResult(DownloadOutcome Outcome, VerifiedUpdate? Update = null, ReleaseManifestOutcome? Detail = null);

/// <summary>
/// Spec 0.15.0: tải update-manifest.json của tag vX.Y.Z (URL tự dựng), xác minh chữ ký/phiên bản, tải asset của nền tảng
/// vào thư mục updates, mở lại chỉ đọc rồi băm trên handle đó. Không ném trừ huỷ do người gọi.
/// </summary>
internal sealed class UpdateDownloader(HttpClient http, string repository, Version current, IReadOnlyDictionary<string, string> keys,
    UpdateFolder folder, Func<Version, string?> assetName)
{
    private const int Buffer = 81920;

    public async Task<DownloadResult> DownloadAsync(Version latest, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(latest);
        var tag = $"v{latest.Major}.{latest.Minor}.{Math.Max(latest.Build, 0)}";
        var baseUrl = $"https://github.com/{repository}/releases/download/{tag}/";
        string? file = null;
        try
        {
            byte[] manifest;
            using (var response = await http.GetAsync(baseUrl + "update-manifest.json", HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                if (response.StatusCode == HttpStatusCode.NotFound) return new(DownloadOutcome.NoManifest);
                if (!response.IsSuccessStatusCode || response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps) return new(DownloadOutcome.Network);
                manifest = await ReadCappedAsync(response, ReleaseManifestVerifier.MaxBytes + 1, cancellationToken).ConfigureAwait(false);
            }
            var verification = ReleaseManifestVerifier.Verify(manifest, keys, latest, current);
            if (verification.Outcome != ReleaseManifestOutcome.Accepted) return new(DownloadOutcome.Invalid, Detail: verification.Outcome);
            if (assetName(latest) is not { } name || !verification.Manifest!.Files.TryGetValue(name, out var expected)) return new(DownloadOutcome.NoPackage);

            folder.Reset();
            file = Path.Combine(folder.Path, name);
            using (var response = await http.GetAsync(baseUrl + name, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode || response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps) return new(DownloadOutcome.Network);
                if (response.Content.Headers.ContentLength is { } length && length != expected.Size) return Mismatch(file);
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var target = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, Buffer, useAsync: true);
                var buffer = new byte[Buffer];
                long total = 0;
                var lastPercent = -1;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > expected.Size) break;
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    var percent = (int)(total * 100 / expected.Size);
                    if (percent != lastPercent) progress?.Report(lastPercent = percent);
                }
                if (total != expected.Size) { await target.DisposeAsync().ConfigureAwait(false); return Mismatch(file); }
            }
            var handle = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(handle, cancellationToken).ConfigureAwait(false)).ToLowerInvariant();
            if (actual != expected.Sha256 || handle.Length != expected.Size)
            {
                await handle.DisposeAsync().ConfigureAwait(false);
                return Mismatch(file);
            }
            handle.Position = 0;
            return new(DownloadOutcome.Ready, new VerifiedUpdate(file, latest, handle));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryDelete(file);
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException)
        {
            TryDelete(file);
            return new(DownloadOutcome.Network);
        }
    }

    private static DownloadResult Mismatch(string file)
    {
        TryDelete(file);
        return new(DownloadOutcome.HashMismatch);
    }

    private static void TryDelete(string? file)
    {
        if (file is null) return;
        try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static async Task<byte[]> ReadCappedAsync(HttpResponseMessage response, int cap, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            memory.Write(buffer, 0, read);
            if (memory.Length >= cap) break; // Verify trả TooLarge
        }
        return memory.ToArray();
    }
}
