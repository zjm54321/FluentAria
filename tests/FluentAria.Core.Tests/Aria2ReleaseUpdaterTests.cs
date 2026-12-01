using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAria.Core.Engine;
using FluentAria.Core.Models;
using Xunit;

namespace FluentAria.Core.Tests;

public sealed class Aria2ReleaseUpdaterTests
{
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData("  ")]
    [InlineData(" *")]
    [InlineData("\t")]
    public void ParsesTextAndBinaryChecksumFormats(string separator)
    {
        var content = $"{new string('a', 64)}  other.exe\r\n{Hash.ToUpperInvariant()}{separator}aria2-next.exe\r\n";
        Assert.Equal(Hash, Aria2ReleaseUpdater.ParseSha256FromChecksumsFile(content, "aria2-next.exe"));
    }

    [Fact]
    public void MatchesExactFilenameAndRejectsMissingMalformedOrConflictingEntries()
    {
        Assert.Throws<InvalidDataException>(() => Aria2ReleaseUpdater.ParseSha256FromChecksumsFile($"{Hash}  prefix-aria2-next.exe", "aria2-next.exe"));
        Assert.Throws<InvalidDataException>(() => Aria2ReleaseUpdater.ParseSha256FromChecksumsFile("xyz  aria2-next.exe", "aria2-next.exe"));
        Assert.Throws<InvalidDataException>(() => Aria2ReleaseUpdater.ParseSha256FromChecksumsFile($"{Hash}  aria2-next.exe\n{new string('a', 64)}  aria2-next.exe", "aria2-next.exe"));
        Assert.Equal(Hash, Aria2ReleaseUpdater.ParseSha256FromChecksumsFile($"{Hash}  ./aria2-next.exe", "aria2-next.exe"));
    }

    [Fact]
    public async Task RejectsMismatchWithoutReplacingExistingExecutable()
    {
        using var directory = new TestDirectory();
        var target = directory.File("aria2-next.exe");
        await File.WriteAllTextAsync(target, "existing executable");
        using var http = new HttpClient(new ResponseHandler(_ => new ByteArrayContent("wrong payload"u8.ToArray())));
        var updater = new Aria2ReleaseUpdater(http);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => updater.DownloadAndInstallAsync(Release(Hash), target));
        Assert.Contains("SHA-256 mismatch", error.Message);
        Assert.Equal("existing executable", await File.ReadAllTextAsync(target));
        Assert.False(File.Exists(target + ".tmp"));
    }

    [Fact]
    public async Task InstallsVerifiedPayloadAtomically()
    {
        using var directory = new TestDirectory();
        var bytes = "verified executable"u8.ToArray();
        using var http = new HttpClient(new ResponseHandler(request =>
        {
            Assert.Equal("FluentAria", request.Headers.UserAgent.ToString());
            return new ByteArrayContent(bytes);
        }));
        var target = directory.File("engine/aria2-next.exe");
        Assert.Equal(target, await new Aria2ReleaseUpdater(http).DownloadAndInstallAsync(Release(Convert.ToHexString(SHA256.HashData(bytes))), target));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(target));
        Assert.False(File.Exists(target + ".tmp"));
    }

    [Fact]
    public async Task LatestReleaseFetchesArchitectureAssetAndChecksumManifest()
    {
        var architecture = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x86_64";
        var asset = $"aria2-next-1.2.3-windows-{architecture}.exe";
        var requests = new List<string>();
        using var http = new HttpClient(new ResponseHandler(request =>
        {
            Assert.Equal("FluentAria", request.Headers.UserAgent.ToString());
            requests.Add(request.RequestUri!.AbsoluteUri);
            if (request.RequestUri.Host == "api.github.com") return new StringContent(JsonSerializer.Serialize(new
            {
                tag_name = "v1.2.3", published_at = "2026-12-01T00:00:00Z", body = "Release notes",
                assets = new[]
                {
                    new { name = asset, browser_download_url = "https://example.test/engine.exe" },
                    new { name = "aria2-next-1.2.3-checksums.sha256", browser_download_url = "https://example.test/checksums" }
                }
            }));
            return new StringContent($"{Hash}  {asset}\n");
        }));
        var release = await new Aria2ReleaseUpdater(http).CheckLatestReleaseAsync();
        Assert.NotNull(release);
        Assert.Equal("1.2.3", release.Version);
        Assert.Equal(Hash, release.ExpectedSha256);
        Assert.Equal("https://example.test/engine.exe", release.DownloadUrl);
        Assert.Equal("Release notes", release.ReleaseNotes);
        Assert.Equal(2, requests.Count);
    }

    private static EngineReleaseInfo Release(string hash) => new("v1", "1", "https://example.test/engine.exe", hash, DateTimeOffset.UtcNow, "");

    private sealed class ResponseHandler(Func<HttpRequestMessage, HttpContent> createContent) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = createContent(request) });
    }
}
