using FluentAria.Core.Models;

namespace FluentAria.Core.Contracts;

public interface IAria2RpcClient : IAsyncDisposable
{
    bool IsConnected { get; }
    event EventHandler<bool>? ConnectionChanged;
    event EventHandler<Aria2TaskEventArgs>? TaskEvent;

    Task ConnectAsync(int port, string secret, CancellationToken cancellationToken = default);
    Task DisconnectAsync();

    Task<Aria2VersionInfo> GetVersionAsync(CancellationToken cancellationToken = default);
    Task<Aria2GlobalStat> GetGlobalStatAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Aria2TaskItem>> TellActiveAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Aria2TaskItem>> TellWaitingAsync(int offset = 0, int count = 100, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Aria2TaskItem>> TellStoppedAsync(int offset = 0, int count = 100, CancellationToken cancellationToken = default);
    Task<Aria2TaskItem> TellStatusAsync(string gid, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Aria2FileInfo>> GetFilesAsync(string gid, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Aria2PeerInfo>> GetPeersAsync(string gid, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Aria2ServerGroup>> GetServersAsync(string gid, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, string>> GetOptionAsync(string gid, CancellationToken cancellationToken = default);
    Task ChangeOptionAsync(string gid, IReadOnlyDictionary<string, string> options, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, string>> GetGlobalOptionAsync(CancellationToken cancellationToken = default);
    Task ChangeGlobalOptionAsync(IReadOnlyDictionary<string, string> options, CancellationToken cancellationToken = default);

    Task<string> AddUriAsync(IReadOnlyList<string> uris, AddTaskOptions? options = null, CancellationToken cancellationToken = default);
    Task<string> AddTorrentAsync(byte[] torrentBytes, AddTaskOptions? options = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> AddMetalinkAsync(byte[] metalinkBytes, AddTaskOptions? options = null, CancellationToken cancellationToken = default);

    Task<string> PauseAsync(string gid, bool force = false, CancellationToken cancellationToken = default);
    Task PauseAllAsync(bool force = false, CancellationToken cancellationToken = default);
    Task<string> UnpauseAsync(string gid, CancellationToken cancellationToken = default);
    Task UnpauseAllAsync(CancellationToken cancellationToken = default);
    Task<string> RemoveAsync(string gid, bool force = false, CancellationToken cancellationToken = default);
    Task<int> ChangePositionAsync(string gid, int pos, string how, CancellationToken cancellationToken = default);
    Task RemoveDownloadResultAsync(string gid, CancellationToken cancellationToken = default);
    Task PurgeDownloadResultAsync(CancellationToken cancellationToken = default);
    Task ShutdownAsync(bool force = false, CancellationToken cancellationToken = default);
}

public interface IAria2EngineManager : IAsyncDisposable
{
    EngineStatus Status { get; }
    int CurrentRpcPort { get; }
    string CurrentRpcSecret { get; }
    string EngineExecutablePath { get; }
    string ConfigDirectory { get; }

    event EventHandler<EngineStatus>? StatusChanged;

    Task<bool> EnsureAndStartAsync(AppSettings settings, IProgress<double>? downloadProgress = null, CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    Task<bool> RestartAsync(AppSettings settings, CancellationToken cancellationToken = default);
    Task ApplyGlobalOptionsAsync(AppSettings settings, CancellationToken cancellationToken = default);
}

public interface IAria2ReleaseUpdater
{
    Task<string?> GetInstalledVersionAsync(string executablePath, CancellationToken cancellationToken = default);
    Task<EngineReleaseInfo?> CheckLatestReleaseAsync(CancellationToken cancellationToken = default);
    Task<string> DownloadAndInstallAsync(EngineReleaseInfo release, string targetExecutablePath, IProgress<double>? progress = null, CancellationToken cancellationToken = default);
    bool IsUpdateAvailable(string? installedVersion, string? latestVersion);
}

public interface ITorrentParserService
{
    TorrentMetadata ParseFile(string filePath);
    TorrentMetadata ParseBytes(byte[] bytes);
}

public interface IPowerManagementService : IDisposable
{
    bool IsKeepingAwake { get; }
    string? ActiveReason { get; }
    event EventHandler<bool>? KeepAwakeChanged;
    void UpdateDownloadActivity(bool hasActiveDownloads, bool preventSleepEnabled);
    void UpdateDownloadActivity(int activeCount, int waitingCount, bool preventSleepEnabled);
}

public interface IFileProtocolAssociationService
{
    bool IsTorrentAssociated();
    bool IsMetalinkAssociated();
    bool IsMagnetAssociated();
    bool IsEd2kAssociated();
    void ApplyAssociations(string executablePath, bool torrent, bool magnet, bool ed2k);
}

public interface IStartupService
{
    bool IsEnabled();
    void SetEnabled(string executablePath, bool enabled, bool startMinimized);
}

public interface IProcessMemoryService
{
    void TrimCurrentProcessWorkingSet();
}

public interface ISettingsStore
{
    AppSettings Current { get; }
    event EventHandler<AppSettings>? SettingsChanged;
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}
