using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAria.Core.Contracts;
using FluentAria.Core.Models;

namespace FluentAria.Core.Engine;

public sealed class Aria2ReleaseUpdater(HttpClient httpClient) : IAria2ReleaseUpdater
{
    private const string LatestReleaseUrl = "https://api.github.com/repos/AnInsomniacy/aria2-next/releases/latest";
    private readonly SemaphoreSlim _installGate = new(1, 1);

    public async Task<string?> GetInstalledVersionAsync(string executablePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(executablePath)) return null;
        using var process = Process.Start(new ProcessStartInfo(executablePath)
        {
            Arguments = "--version", UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        }) ?? throw new InvalidOperationException("Unable to query aria2-next version.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            var text = await output;
            await error;
            return ParseInstalledVersion(text);
        }
        finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
    }

    private static string? ParseInstalledVersion(string output)
    {
        var firstLine = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(firstLine)) return null;
        var match = Regex.Match(firstLine, @"\b(\d+\.\d+(?:\.\d+)*)\b");
        return match.Success ? match.Groups[1].Value : firstLine.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
    }

    public bool IsUpdateAvailable(string? installedVersion, string? latestVersion)
    {
        if (!TryNormalizeVersion(latestVersion, out var latest)) return false;
        if (string.IsNullOrWhiteSpace(installedVersion)) return true;
        return TryNormalizeVersion(installedVersion, out var installed) && latest > installed;
    }

    private static bool TryNormalizeVersion(string? value, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var parts = value.Trim().TrimStart('v', 'V').Split('.');
        if (parts.Length is < 2 or > 4) return false;
        return Version.TryParse(string.Join('.', parts.Concat(Enumerable.Repeat("0", 4 - parts.Length))), out version);
    }

    public async Task<EngineReleaseInfo?> CheckLatestReleaseAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(LatestReleaseUrl, cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = document.RootElement;
        var tag = root.GetProperty("tag_name").GetString()!;
        var version = tag.StartsWith('v') ? tag[1..] : tag;
        var architecture = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x86_64";
        var assetName = $"aria2-next-{version}-windows-{architecture}.exe";
        var checksumsName = $"aria2-next-{version}-checksums.sha256";
        var assets = root.GetProperty("assets").EnumerateArray().ToArray();
        var executable = assets.FirstOrDefault(asset => asset.GetProperty("name").GetString() == assetName);
        var checksums = assets.FirstOrDefault(asset => asset.GetProperty("name").GetString() == checksumsName);
        if (executable.ValueKind == JsonValueKind.Undefined || checksums.ValueKind == JsonValueKind.Undefined)
            throw new InvalidDataException($"Release {tag} is missing {assetName} or {checksumsName}.");
        using var checksumResponse = await SendAsync(checksums.GetProperty("browser_download_url").GetString()!, cancellationToken);
        var hash = ParseSha256FromChecksumsFile(await checksumResponse.Content.ReadAsStringAsync(cancellationToken), assetName);
        return new EngineReleaseInfo(tag, version, executable.GetProperty("browser_download_url").GetString()!, hash,
            root.GetProperty("published_at").GetDateTimeOffset(), root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "");
    }

    public static string ParseSha256FromChecksumsFile(string content, string assetFileName)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(assetFileName);
        string? found = null;
        foreach (var line in content.Split('\n'))
        {
            var trimmed = line.Trim();
            var separator = trimmed.IndexOfAny([' ', '\t']);
            if (separator < 0) continue;
            var hash = trimmed[..separator];
            var name = trimmed[(separator + 1)..].TrimStart(' ', '\t', '*');
            if (name.StartsWith("./", StringComparison.Ordinal)) name = name[2..];
            if (!string.Equals(name, assetFileName, StringComparison.Ordinal)) continue;
            if (hash.Length != 64 || !hash.All(Uri.IsHexDigit))
                throw new InvalidDataException($"Invalid SHA-256 checksum for {assetFileName}.");
            if (found is not null && !string.Equals(found, hash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Conflicting SHA-256 checksums for {assetFileName}.");
            found = hash.ToLowerInvariant();
        }
        return found ?? throw new InvalidDataException($"SHA-256 checksum not found for {assetFileName}.");
    }

    public async Task<string> DownloadAndInstallAsync(EngineReleaseInfo release, string targetExecutablePath, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var expected = release.ExpectedSha256;
        if (expected.Length != 64 || !expected.All(Uri.IsHexDigit))
            throw new InvalidDataException("A valid SHA-256 checksum is required before installing aria2-next.");
        await _installGate.WaitAsync(cancellationToken);
        var temporaryPath = targetExecutablePath + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(targetExecutablePath))!);
            using var response = await SendAsync(release.DownloadUrl, cancellationToken);
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var length = response.Content.Headers.ContentLength;
            long received = 0;
            await using (var target = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                var buffer = new byte[81920];
                int count;
                while ((count = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    hash.AppendData(buffer, 0, count);
                    await target.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                    received += count;
                    if (length > 0) progress?.Report((double)received / length.Value);
                }
                await target.FlushAsync(cancellationToken);
            }
            if (!CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(expected)))
                throw new InvalidDataException("SHA-256 mismatch: the downloaded aria2-next executable was not installed.");
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, targetExecutablePath, overwrite: true);
            progress?.Report(1);
            return targetExecutablePath;
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            _installGate.Release();
        }
    }

    private async Task<HttpResponseMessage> SendAsync(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("FluentAria");
        var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        try { response.EnsureSuccessStatusCode(); return response; }
        catch { response.Dispose(); throw; }
    }
}
