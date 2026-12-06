using System.Net;
using System.Security.Cryptography;
using LunaDns.App.Updates;
using LunaDns.Core.Signing;
using LunaDns.Core.Updates;

namespace LunaDns.App.Tests;

public sealed class UpdateDownloaderTests : IDisposable
{
    private const string Repo = "o/r";
    private const string Asset = "LunaDNS-Setup-0.15.0.exe";
    private const string Base = "https://github.com/o/r/releases/download/v0.15.0/";
    private static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly Dictionary<string, string> Keys = new(StringComparer.Ordinal) { ["test"] = SignedEnvelope.PublicKey(Key) };
    private static readonly byte[] Setup = [.. Enumerable.Range(0, 200_000).Select(i => (byte)i)];
    private static readonly Version Latest = new(0, 15, 0);

    private readonly TempDirectory _temp = new();
    private readonly Dictionary<string, Func<HttpResponseMessage>> _routes = new(StringComparer.Ordinal);

    public void Dispose() => _temp.Dispose();

    private string Folder => Path.Combine(_temp.Path, "updates");

    private UpdateDownloader Create() =>
        new(new HttpClient(new Router(_routes)), Repo, new Version(0, 14, 1), Keys, new UpdateFolder(Folder, p => Directory.CreateDirectory(p)), _ => Asset);

    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    private void Serve(byte[] asset, string? hash = null, long? size = null)
    {
        var manifest = ReleaseManifestSigning.Sign("0.15.0", DateTimeOffset.UtcNow,
            new Dictionary<string, ReleaseFile> { [Asset] = new(hash ?? Sha(Setup), size ?? Setup.Length) }, Key, "test");
        _routes[Base + "update-manifest.json"] = () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(manifest) };
        _routes[Base + Asset] = () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(asset) };
    }

    [Fact]
    public async Task Valid_release_is_ready_and_locked_against_writers()
    {
        Serve(Setup);
        var progress = new List<int>();
        var result = await Create().DownloadAsync(Latest, new SyncProgress(progress.Add), CancellationToken.None);
        Assert.Equal(DownloadOutcome.Ready, result.Outcome);
        using var update = result.Update!;
        Assert.Equal(Path.Combine(Folder, Asset), update.Path);
        Assert.Equal(Setup, File.ReadAllBytes(update.Path));
        Assert.Equal(100, progress[^1]);
        if (OperatingSystem.IsWindows()) // FileShare chỉ là khoá bắt buộc trên Windows
            Assert.ThrowsAny<IOException>(() => new FileStream(update.Path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite));
    }

    [Fact]
    public async Task Missing_manifest_is_NoManifest()
    {
        _routes[Base + "update-manifest.json"] = () => new(HttpStatusCode.NotFound);
        Assert.Equal(DownloadOutcome.NoManifest, (await Create().DownloadAsync(Latest, null, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Server_error_is_Network()
    {
        _routes[Base + "update-manifest.json"] = () => new(HttpStatusCode.InternalServerError);
        Assert.Equal(DownloadOutcome.Network, (await Create().DownloadAsync(Latest, null, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Bad_signature_is_Invalid_with_detail()
    {
        _routes[Base + "update-manifest.json"] = () => new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(ReleaseManifestSigning.Sign("0.15.0", DateTimeOffset.UtcNow,
                new Dictionary<string, ReleaseFile> { [Asset] = new(Sha(Setup), Setup.Length) }, ECDsa.Create(ECCurve.NamedCurves.nistP256), "test")),
        };
        var result = await Create().DownloadAsync(Latest, null, CancellationToken.None);
        Assert.Equal(DownloadOutcome.Invalid, result.Outcome);
        Assert.Equal(ReleaseManifestOutcome.BadSignature, result.Detail);
    }

    [Fact]
    public async Task Asset_missing_from_manifest_is_NoPackage()
    {
        var manifest = ReleaseManifestSigning.Sign("0.15.0", DateTimeOffset.UtcNow,
            new Dictionary<string, ReleaseFile> { ["other.dmg"] = new(Sha(Setup), Setup.Length) }, Key, "test");
        _routes[Base + "update-manifest.json"] = () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(manifest) };
        Assert.Equal(DownloadOutcome.NoPackage, (await Create().DownloadAsync(Latest, null, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Tampered_asset_is_HashMismatch_and_deleted()
    {
        var evil = (byte[])Setup.Clone();
        evil[5] ^= 1;
        Serve(evil);
        Assert.Equal(DownloadOutcome.HashMismatch, (await Create().DownloadAsync(Latest, null, CancellationToken.None)).Outcome);
        Assert.False(File.Exists(Path.Combine(Folder, Asset)));
    }

    [Fact]
    public async Task Asset_longer_than_manifest_size_is_HashMismatch_and_deleted()
    {
        Serve([.. Setup, 0]);
        Assert.Equal(DownloadOutcome.HashMismatch, (await Create().DownloadAsync(Latest, null, CancellationToken.None)).Outcome);
        Assert.False(File.Exists(Path.Combine(Folder, Asset)));
    }

    [Fact]
    public async Task Cancel_deletes_partial_file_and_throws()
    {
        Serve(Setup);
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(p => { if (p > 0) cts.Cancel(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().DownloadAsync(Latest, progress, cts.Token));
        Assert.False(File.Exists(Path.Combine(Folder, Asset)));
    }

    [Fact]
    public async Task Old_files_in_folder_are_removed_before_download()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, "stale.exe"), "x");
        Serve(Setup);
        using var update = (await Create().DownloadAsync(Latest, null, CancellationToken.None)).Update!;
        Assert.False(File.Exists(Path.Combine(Folder, "stale.exe")));
    }

    private sealed class SyncProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    private sealed class Router(Dictionary<string, Func<HttpResponseMessage>> routes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = routes.TryGetValue(request.RequestUri!.ToString(), out var make) ? make() : new HttpResponseMessage(HttpStatusCode.NotFound);
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }
}
