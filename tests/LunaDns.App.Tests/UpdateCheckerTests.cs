using System.Net;
using System.Security.Cryptography;
using LunaDns.App.Updates;
using LunaDns.Core.Signing;
using LunaDns.Core.Updates;

namespace LunaDns.App.Tests;

public sealed class UpdateCheckerTests
{
    private const string Repo = "owner/lunadns";
    private const string Index = "https://github.com/owner/lunadns/releases/download/update-index/update-manifest.json";
    private static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly Dictionary<string, string> Keys = new(StringComparer.Ordinal) { ["test"] = SignedEnvelope.PublicKey(Key) };

    private static byte[] Manifest(string version, ECDsa? key = null) =>
        ReleaseManifestSigning.Sign(version, DateTimeOffset.UtcNow,
            new Dictionary<string, ReleaseFile> { [$"LunaDNS-Setup-{version}.exe"] = new(new string('a', 64), 1234) }, key ?? Key, "test");

    private static UpdateChecker Checker(string current, Func<HttpRequestMessage, HttpResponseMessage> respond, List<HttpRequestMessage>? seen = null) =>
        new(new HttpClient(new StubHandler(respond, seen)), Repo, Version.Parse(current), Keys);

    private static Func<HttpRequestMessage, HttpResponseMessage> Bytes(byte[] body) =>
        _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    [Theory]
    [InlineData("v0.9.1", 0, 9, 1)]
    [InlineData("v10.0.0", 10, 0, 0)]
    public void ParseTag_accepts_v_major_minor_patch(string tag, int major, int minor, int patch)
    {
        Assert.Equal(new Version(major, minor, patch), UpdateChecker.ParseTag(tag));
    }

    [Theory]
    [InlineData("0.9.1")]
    [InlineData("v0.9")]
    [InlineData("v0.9.1-beta")]
    [InlineData("nightly")]
    public void ParseTag_rejects_other_shapes(string tag)
    {
        Assert.Null(UpdateChecker.ParseTag(tag));
    }

    [Fact]
    public async Task Newer_signed_index_is_NewerAvailable_with_the_manifest_and_release_page()
    {
        var seen = new List<HttpRequestMessage>();

        var result = await Checker("0.16.1", Bytes(Manifest("0.17.0")), seen).CheckAsync(CancellationToken.None);

        Assert.Equal(UpdateStatus.NewerAvailable, result.Status);
        Assert.Equal(new Version(0, 17, 0), result.Latest);
        Assert.Equal("https://github.com/owner/lunadns/releases/tag/v0.17.0", result.Url);
        Assert.Equal(new Version(0, 17, 0), result.Manifest!.Version);
        var request = Assert.Single(seen);
        Assert.Equal(Index, request.RequestUri!.ToString());
        Assert.Equal("LunaDNS/0.16.1", request.Headers.UserAgent.ToString());
    }

    [Theory]
    [InlineData("0.17.0")]
    [InlineData("0.18.0")]
    public async Task Same_or_older_index_is_UpToDate_without_a_manifest(string current)
    {
        var result = await Checker(current, Bytes(Manifest("0.17.0"))).CheckAsync(CancellationToken.None);

        Assert.Equal(UpdateStatus.UpToDate, result.Status);
        Assert.Equal(new Version(0, 17, 0), result.Latest);
        Assert.Null(result.Manifest);
    }

    [Fact]
    public async Task Index_signed_by_an_unknown_key_is_Failed()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var result = await Checker("0.16.1", Bytes(Manifest("0.17.0", other))).CheckAsync(CancellationToken.None);
        Assert.Equal(UpdateCheckResult.Failed, result);
    }

    [Fact]
    public async Task Garbage_is_Failed()
    {
        var result = await Checker("0.16.1", Bytes("<html>rate limited</html>"u8.ToArray())).CheckAsync(CancellationToken.None);
        Assert.Equal(UpdateStatus.Failed, result.Status);
    }

    [Fact]
    public async Task Index_over_64_KB_is_Failed()
    {
        var result = await Checker("0.16.1", Bytes(new byte[ReleaseManifestVerifier.MaxBytes + 1])).CheckAsync(CancellationToken.None);
        Assert.Equal(UpdateStatus.Failed, result.Status);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Http_error_is_Failed_and_there_is_no_second_request(HttpStatusCode status)
    {
        var seen = new List<HttpRequestMessage>();
        var result = await Checker("0.16.1", _ => new HttpResponseMessage(status), seen).CheckAsync(CancellationToken.None);
        Assert.Equal(UpdateStatus.Failed, result.Status);
        Assert.Single(seen); // no fallback
    }

    [Fact]
    public async Task A_redirect_that_ends_on_http_is_Failed()
    {
        var result = await Checker("0.16.1", _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Manifest("0.17.0")),
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, "http://objects.example/update-manifest.json"),
        }).CheckAsync(CancellationToken.None);
        Assert.Equal(UpdateStatus.Failed, result.Status);
    }

    [Fact]
    public async Task Network_error_is_Failed()
    {
        var result = await Checker("0.16.1", _ => throw new HttpRequestException("no route")).CheckAsync(CancellationToken.None);
        Assert.Equal(UpdateStatus.Failed, result.Status);
    }

    [Fact]
    public async Task A_connection_that_drops_while_reading_the_body_is_Failed()
    {
        var result = await Checker("0.16.1", _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new DroppingStream()) })
            .CheckAsync(CancellationToken.None);
        Assert.Equal(UpdateStatus.Failed, result.Status);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_swallowed()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Checker("0.16.1", Bytes(Manifest("0.17.0"))).CheckAsync(cts.Token));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond, List<HttpRequestMessage>? seen) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            seen?.Add(request);
            var response = respond(request);
            response.RequestMessage ??= request; // HttpClientHandler does this; a stub must do it itself
            return Task.FromResult(response);
        }
    }

    /// <summary>A body whose connection drops mid-stream, as HttpIOException does on a real socket.</summary>
    private sealed class DroppingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("connection reset");
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(new IOException("connection reset"));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromException<int>(new IOException("connection reset"));
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
