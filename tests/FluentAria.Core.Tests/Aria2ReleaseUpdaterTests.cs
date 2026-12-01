using System.Net;
using System.Reflection;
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
    [InlineData("3.1.2", "3.1.3", true)]
    [InlineData("3.1.2", "3.1.2", false)]
    [InlineData("3.1.3", "3.1.2", false)]
    [InlineData("v3.1.2", "v3.1.3", true)]
    [InlineData(" V3.1.2 ", " v3.1.2.0 ", false)]
    [InlineData("3.1", "3.1.0", false)]
    [InlineData("3.1.0.0", "3.1.0.1", true)]
    [InlineData("3.9.0", "3.10.0", true)]
    [InlineData(null, "3.1.2", true)]
    [InlineData("", "3.1.2", true)]
    [InlineData("3.1.2", null, false)]
    [InlineData("3.1.2", "invalid", false)]
    [InlineData("invalid", "3.1.2", false)]
    public void ComparesNormalizedSemanticVersions(string? installed, string? latest, bool expected)
    {
        using var http = new HttpClient();
        Assert.Equal(expected, new Aria2ReleaseUpdater(http).IsUpdateAvailable(installed, latest));
    }

    [Theory]
    [InlineData("aria2 version 3.1.2 (aria2-next build)\r\nEnabled Features: HTTPS", "3.1.2")]
    [InlineData("aria2-next 3.1.2.4 release\n", "3.1.2.4")]
    [InlineData("aria2 version 3.1\n", "3.1")]
    [InlineData("11.0.100-preview.1\r\n", "11.0.100")]
    [InlineData("aria2-next unknown\n", "unknown")]
    [InlineData("", null)]
    public void InstalledVersionParsingExtractsSemVerFromFirstLine(string output, string? expected)
    {
        var parse = typeof(Aria2ReleaseUpdater).GetMethod("ParseInstalledVersion", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.Equal(expected, (string?)parse.Invoke(null, [output]));
    }

    [Fact]
    public async Task InstalledVersionQueriesExecutableAndReturnsNullForMissingFile()
    {
        using var directory = new TestDirectory();
        using var http = new HttpClient();
        var updater = new Aria2ReleaseUpdater(http);
        Assert.Null(await updater.GetInstalledVersionAsync(directory.File("missing.exe")));
        var dotnet = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet.exe"));
        var version = await updater.GetInstalledVersionAsync(dotnet);
        Assert.NotNull(version);
        Assert.Matches(@"^\d+\.\d+\.\d+(?:\.\d+)?$", version);
    }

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
