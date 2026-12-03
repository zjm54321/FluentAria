namespace FluentAria.Core.Models;

public sealed class AppSettings
{
    public string DownloadDirectory { get; set; } = GetDefaultDownloadDirectory();
    public int PreferredRpcPort { get; set; } = 6800;
    public bool AutoFallbackRpcPort { get; set; } = true;
    public string RpcSecret { get; set; } = "fluentaria-local";

    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool StartMinimized { get; set; } = false;
    public bool LaunchAtStartup { get; set; } = false;
    public bool TrimMemoryOnTrayHide { get; set; } = true;

    public bool PreventSleepWhileDownloading { get; set; } = true;

    public bool EnableToastNotifications { get; set; } = true;
    public bool EnableCompletionSound { get; set; } = true;
    public CompletionSoundMode CompletionSoundMode { get; set; } = CompletionSoundMode.SystemDefault;
    public string? CustomSoundPath { get; set; }

    public bool AutoCheckEngineUpdates { get; set; } = true;
    public bool AutoInstallEngineUpdates { get; set; } = true;
    public int EngineUpdateCheckIntervalHours { get; set; } = 24;
    public DateTimeOffset? LastEngineUpdateCheckUtc { get; set; }
    public bool AssociateTorrentFiles { get; set; } = false;
    public bool AssociateMagnetLinks { get; set; } = false;
    public bool AssociateEd2kLinks { get; set; } = false;

    public ThemePreference Theme { get; set; } = ThemePreference.Default;
    public bool ReduceMotion { get; set; } = false;

    // AriaNg UI & Behavior parity
    public string TaskDisplayOrder { get; set; } = "Default";
    public bool ConfirmTaskRemoval { get; set; } = true;
    public bool RemoveOldAfterRetry { get; set; } = true;
    public bool CopyWithFieldNamePrefix { get; set; } = false;
    public int PieceMapDisplayThreshold { get; set; } = 10240;
    public bool NavigateToDownloadingAfterCreate { get; set; } = true;
    public int TaskRefreshIntervalMs { get; set; } = 1000;

    public int DefaultMaxConcurrentDownloads { get; set; } = 5;
    public int DefaultSplit { get; set; } = 16;
    public int DefaultMaxConnectionPerServer { get; set; } = 16;
    public string DefaultMaxDownloadLimit { get; set; } = "0";
    public string DefaultMaxUploadLimit { get; set; } = "0";
    public string SeedRatio { get; set; } = "1.0";
    public int BtPort { get; set; } = 51413;
    public bool EnableDht { get; set; } = true;
    public string UserAgent { get; set; } = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
    public string ProxyUrl { get; set; } = string.Empty;
    public string BtTrackers { get; set; } = string.Empty;
    public Dictionary<string, string> ExtraAria2Options { get; set; } = new(StringComparer.Ordinal);

    public double WindowWidth { get; set; } = 1120;
    public double WindowHeight { get; set; } = 720;

    private static string GetDefaultDownloadDirectory()
    {
        var userDownloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        return Directory.Exists(userDownloads) ? userDownloads : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }
}
