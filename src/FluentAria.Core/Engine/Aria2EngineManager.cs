using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using FluentAria.Core.Contracts;
using FluentAria.Core.Models;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.JobObjects;

namespace FluentAria.Core.Engine;

public sealed class Aria2EngineManager(IAria2RpcClient rpcClient, IAria2ReleaseUpdater releaseUpdater) : IAria2EngineManager
{
    // changeGlobalOption accepts download defaults plus these global options, not arbitrary startup settings.
    // The application's log and session paths remain managed by BuildConfiguration.
    private static readonly HashSet<string> RuntimeGlobalOptions = new(StringComparer.Ordinal)
    {
        "bt-max-open-files", "download-result", "keep-unfinished-download-result", "log-level",
        "max-concurrent-downloads", "max-download-result", "max-overall-download-limit", "max-overall-upload-limit",
        "optimize-concurrent-downloads", "save-cookies", "server-stat-of",
        "all-proxy", "all-proxy-passwd", "all-proxy-user", "allow-overwrite", "allow-piece-length-change",
        "always-resume", "async-dns", "auto-file-renaming", "bt-enable-hook-after-hash-check", "bt-enable-lpd",
        "bt-exclude-tracker", "bt-external-ip", "bt-force-encryption", "bt-hash-check-seed", "bt-load-saved-metadata",
        "bt-max-peers", "bt-metadata-only", "bt-min-crypto-level", "bt-prioritize-piece", "bt-remove-unselected-file",
        "bt-request-peer-speed-limit", "bt-require-crypto", "bt-save-metadata", "bt-seed-unverified", "bt-stop-timeout",
        "bt-tracker", "bt-tracker-connect-timeout", "bt-tracker-interval", "bt-tracker-timeout", "check-integrity",
        "conditional-get", "connect-timeout", "content-disposition-default-utf8", "continue", "dir", "dry-run",
        "enable-http-keep-alive", "enable-http-pipelining", "enable-mmap", "enable-peer-exchange", "file-allocation",
        "follow-metalink", "follow-torrent", "force-save", "ftp-passwd", "ftp-pasv", "ftp-proxy", "ftp-proxy-passwd",
        "ftp-proxy-user", "ftp-reuse-connection", "ftp-type", "ftp-user", "gid", "hash-check-only", "header",
        "http-accept-gzip", "http-auth-challenge", "http-no-cache", "http-passwd", "http-proxy", "http-proxy-passwd",
        "http-proxy-user", "http-user", "https-proxy", "https-proxy-passwd", "https-proxy-user", "lowest-speed-limit",
        "max-connection-per-server", "max-download-limit", "max-file-not-found", "max-mmap-limit",
        "max-resume-failure-tries", "max-tries", "max-upload-limit", "metalink-base-uri", "metalink-enable-unique-protocol",
        "metalink-language", "metalink-location", "metalink-os", "metalink-preferred-protocol", "metalink-version",
        "min-split-size", "no-file-allocation-limit", "no-netrc", "no-proxy", "parameterized-uri", "pause-metadata",
        "piece-length", "proxy-method", "realtime-chunk-checksum", "referer", "remote-time", "remove-control-file",
        "retry-wait", "reuse-uri", "rpc-save-upload-metadata", "seed-ratio", "seed-time", "split", "ssh-host-key-md",
        "stream-piece-selector", "timeout", "uri-selector", "use-head", "user-agent"
    };

    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private Process? _process;
    private SafeFileHandle? _job;
    private bool _jobAssigned;
    public string ConfigDirectory { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FluentAria");
    public string EngineExecutablePath => Path.Combine(ConfigDirectory, "engine", "aria2-next.exe");
    public int CurrentRpcPort { get; private set; }
    public string CurrentRpcSecret { get; private set; } = "";
    public EngineStatus Status { get; private set; } = new(EngineLifecycleState.Stopped, null, null, 0, null);
    public event EventHandler<EngineStatus>? StatusChanged;

    public async Task<bool> EnsureAndStartAsync(AppSettings settings, IProgress<double>? downloadProgress = null, CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken);
        try { return await StartCoreAsync(settings, downloadProgress, cancellationToken); }
        finally { _lifecycleGate.Release(); }
    }

    private async Task<bool> StartCoreAsync(AppSettings settings, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (_process is { HasExited: false } && rpcClient.IsConnected) return true;
        try
        {
            await StopCoreAsync(cancellationToken);
            Directory.CreateDirectory(Path.GetDirectoryName(EngineExecutablePath)!);
            Directory.CreateDirectory(Path.Combine(ConfigDirectory, "state"));
            if (!File.Exists(EngineExecutablePath))
            {
                UpdateStatus(EngineLifecycleState.Provisioning, "正在准备 aria2-next 引擎…");
                var installed = FindBootstrapExecutable();
                if (installed is not null) File.Copy(installed, EngineExecutablePath, overwrite: true);
                else
                {
                    var release = await releaseUpdater.CheckLatestReleaseAsync(cancellationToken)
                        ?? throw new InvalidOperationException("No aria2-next release is available.");
                    await releaseUpdater.DownloadAndInstallAsync(release, EngineExecutablePath, progress, cancellationToken);
                }
            }
            CurrentRpcPort = SelectRpcPort(settings.PreferredRpcPort, settings.AutoFallbackRpcPort);
            CurrentRpcSecret = settings.RpcSecret;
            UpdateStatus(EngineLifecycleState.Starting, "正在启动 aria2-next…");
            Directory.CreateDirectory(settings.DownloadDirectory);
            var sessionPath = Path.Combine(ConfigDirectory, "aria2.session");
            if (!File.Exists(sessionPath)) await File.WriteAllTextAsync(sessionPath, "", cancellationToken);
            var configPath = Path.Combine(ConfigDirectory, "aria2.conf");
            await File.WriteAllLinesAsync(configPath, BuildConfiguration(settings), cancellationToken);
            LaunchInJob(configPath);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            while (true)
            {
                timeout.Token.ThrowIfCancellationRequested();
                if (_process!.HasExited) throw new InvalidOperationException($"aria2-next exited with code {_process.ExitCode} before RPC was ready.");
                using var probe = new TcpClient();
                try
                {
                    await probe.ConnectAsync(IPAddress.Loopback, CurrentRpcPort, timeout.Token);
                    await rpcClient.ConnectAsync(CurrentRpcPort, CurrentRpcSecret, timeout.Token);
                    break;
                }
                catch (Exception ex) when (ex is SocketException or WebSocketException)
                {
                    await Task.Delay(150, timeout.Token);
                }
            }
            var version = await rpcClient.GetVersionAsync(timeout.Token);
            Status = new(EngineLifecycleState.Running, version.Version, version.Product, CurrentRpcPort, null);
            StatusChanged?.Invoke(this, Status);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await CleanupProcessAsync();
            UpdateStatus(EngineLifecycleState.Stopped, null);
            throw;
        }
        catch (Exception exception)
        {
            await CleanupProcessAsync();
            UpdateStatus(EngineLifecycleState.Error, exception.Message);
            return false;
        }
    }

    private static string? FindBootstrapExecutable()
    {
        var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links", "aria2-next.exe");
        if (File.Exists(winget)) return winget;
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory.Trim('"'), "aria2-next.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    public static int SelectRpcPort(int preferredPort, bool autoFallback)
    {
        if (preferredPort is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(preferredPort));
        if (IsPortAvailable(preferredPort)) return preferredPort;
        if (!autoFallback) throw new IOException($"RPC port {preferredPort} is already in use.");
        for (var port = 16800; port < 16900; port++) if (IsPortAvailable(port)) return port;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        try { listener.Start(); return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    private static bool IsPortAvailable(int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        try { listener.Start(); return true; }
        catch (SocketException) { return false; }
        finally { listener.Stop(); }
    }

    private IEnumerable<string> BuildConfiguration(AppSettings settings)
    {
        var options = new Dictionary<string, string>(BuildGlobalOptions(settings))
        {
            ["enable-rpc"] = "true", ["rpc-listen-port"] = CurrentRpcPort.ToString(CultureInfo.InvariantCulture),
            ["rpc-secret"] = CurrentRpcSecret, ["rpc-allow-origin-all"] = "true", ["rpc-listen-all"] = "false",
            ["rpc-secure"] = "false", ["rpc-user"] = "", ["rpc-passwd"] = "", ["daemon"] = "false",
            ["input-file"] = Path.Combine(ConfigDirectory, "aria2.session"), ["save-session"] = Path.Combine(ConfigDirectory, "aria2.session"),
            ["save-session-interval"] = "30", ["log"] = Path.Combine(ConfigDirectory, "aria2.log"), ["log-level"] = "warn",
            ["listen-port"] = settings.BtPort.ToString(CultureInfo.InvariantCulture), ["dht-listen-port"] = settings.BtPort.ToString(CultureInfo.InvariantCulture),
            ["dht-file-path"] = Path.Combine(ConfigDirectory, "dht.dat"), ["dht-file-path6"] = Path.Combine(ConfigDirectory, "dht6.dat"),
            ["enable-dht"] = settings.EnableDht ? "true" : "false", ["enable-dht6"] = settings.EnableDht ? "true" : "false"
        };
        foreach (var (key, value) in options)
        {
            if (value.Contains('\n') || value.Contains('\r')) throw new ArgumentException($"The {key} setting cannot contain a newline.");
            yield return key + "=" + value;
        }
    }

    private static Dictionary<string, string> BuildGlobalOptions(AppSettings settings)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["continue"] = "true"
        };
        foreach (var (key, value) in settings.ExtraAria2Options)
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            options[key] = key is "bt-tracker" or "bt-exclude-tracker" ? NormalizeTrackers(value) : value;
        }
        options["dir"] = settings.DownloadDirectory;
        options["split"] = settings.DefaultSplit.ToString(CultureInfo.InvariantCulture);
        options["max-connection-per-server"] = settings.DefaultMaxConnectionPerServer.ToString(CultureInfo.InvariantCulture);
        options["max-concurrent-downloads"] = settings.DefaultMaxConcurrentDownloads.ToString(CultureInfo.InvariantCulture);
        options["max-overall-download-limit"] = settings.DefaultMaxDownloadLimit;
        options["max-overall-upload-limit"] = settings.DefaultMaxUploadLimit;
        options["user-agent"] = settings.UserAgent;
        options["seed-ratio"] = settings.SeedRatio;
        options["all-proxy"] = settings.ProxyUrl;
        options["bt-tracker"] = NormalizeTrackers(settings.BtTrackers);
        return options;
    }

    private static string NormalizeTrackers(string value) => value.Replace("\r\n", ",").Replace('\n', ',').Replace('\r', ',');

    private unsafe void LaunchInJob(string configPath)
    {
        _job = PInvoke.CreateJobObject(null, (string?)null);
        if (_job.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        var information = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        information.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        if (!PInvoke.SetInformationJobObject((HANDLE)_job.DangerousGetHandle(), JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation, &information, (uint)sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION)))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        var startInfo = new ProcessStartInfo(EngineExecutablePath) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = ConfigDirectory };
        startInfo.ArgumentList.Add("--conf-path=" + configPath);
        startInfo.ArgumentList.Add("--state-dir=" + Path.Combine(ConfigDirectory, "state"));
        _process = Process.Start(startInfo) ?? throw new InvalidOperationException("Unable to start aria2-next.");
        if (!PInvoke.AssignProcessToJobObject(_job, _process.SafeHandle))
        {
            var error = Marshal.GetLastWin32Error();
            _process.Kill(entireProcessTree: true);
            throw new Win32Exception(error);
        }
        _jobAssigned = true;
        var process = _process;
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) =>
        {
            if (ReferenceEquals(_process, process) && Status.State == EngineLifecycleState.Running)
                UpdateStatus(EngineLifecycleState.Error, $"aria2-next exited with code {process.ExitCode}.");
        };
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken);
        try { await StopCoreAsync(cancellationToken); }
        finally { _lifecycleGate.Release(); }
    }

    private async Task StopCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_process is { HasExited: false } process && rpcClient.IsConnected)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                try
                {
                    await rpcClient.ShutdownAsync(cancellationToken: timeout.Token);
                    await process.WaitForExitAsync(timeout.Token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested) { }
            }
        }
        finally
        {
            await CleanupProcessAsync();
            UpdateStatus(EngineLifecycleState.Stopped, null);
        }
    }

    private async Task CleanupProcessAsync()
    {
        var process = _process;
        _process = null;
        var assignedToJob = _jobAssigned;
        _jobAssigned = false;
        _job?.Dispose();
        _job = null;
        if (process is not null)
        {
            try
            {
                if (!assignedToJob && !process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
            finally { process.Dispose(); }
        }
        await rpcClient.DisconnectAsync();
    }

    public async Task<bool> RestartAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            await StopCoreAsync(cancellationToken);
            return await StartCoreAsync(settings, null, cancellationToken);
        }
        finally { _lifecycleGate.Release(); }
    }

    public Task ApplyGlobalOptionsAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
        rpcClient.ChangeGlobalOptionAsync(BuildGlobalOptions(settings).Where(option => RuntimeGlobalOptions.Contains(option.Key))
            .ToDictionary(option => option.Key, option => option.Value, StringComparer.Ordinal), cancellationToken);

    public static AppSettings ImportLegacyConfig(string confPath, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var line in File.ReadLines(confPath))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith(';')) continue;
            var separator = trimmed.IndexOf('=');
            if (separator < 1) continue;
            var key = trimmed[..separator].Trim();
            var value = trimmed[(separator + 1)..].Trim();
            if (key.Length == 0 || !char.IsAsciiLetter(key[0]) || key.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-')) continue;
            if (key is "dht-file-path" or "dht-file-path6") continue;
            if (value.Length == 0 && (key.StartsWith("rpc-", StringComparison.Ordinal) ||
                key is "enable-rpc" or "dir" or "input-file" or "save-session" or "log" or "conf-path")) continue;
            settings.ExtraAria2Options[key] = value;
            var integer = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number);
            var boolean = value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1";
            switch (key)
            {
                case "dir": settings.DownloadDirectory = value; break;
                case "rpc-listen-port" when integer: settings.PreferredRpcPort = number; break;
                case "rpc-secret": settings.RpcSecret = value; break;
                case "split" when integer: settings.DefaultSplit = number; break;
                case "max-connection-per-server" when integer: settings.DefaultMaxConnectionPerServer = number; break;
                case "max-concurrent-downloads" when integer: settings.DefaultMaxConcurrentDownloads = number; break;
                case "max-download-limit": case "max-overall-download-limit": settings.DefaultMaxDownloadLimit = value; break;
                case "max-upload-limit": case "max-overall-upload-limit": settings.DefaultMaxUploadLimit = value; break;
                case "user-agent": settings.UserAgent = value; break;
                case "listen-port" when integer: settings.BtPort = number; break;
                case "enable-dht": settings.EnableDht = boolean; break;
                case "seed-ratio": settings.SeedRatio = value; break;
                case "all-proxy": settings.ProxyUrl = value; break;
                case "bt-tracker": settings.BtTrackers = value; break;
            }
        }
        return settings;
    }

    private void UpdateStatus(EngineLifecycleState state, string? message)
    {
        Status = new(state, Status.Version, Status.Product, CurrentRpcPort, message);
        StatusChanged?.Invoke(this, Status);
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
