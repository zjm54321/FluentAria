namespace FluentAria.Core.Models;

public sealed record Aria2UriInfo(string Uri, string Status);

public sealed record Aria2FileInfo(
    int Index,
    string Path,
    long Length,
    long CompletedLength,
    bool Selected,
    IReadOnlyList<Aria2UriInfo> Uris,
    string? Priority = null);

public sealed record Aria2BittorrentInfo(
    string? Name,
    string? Comment,
    long? CreationDate,
    IReadOnlyList<IReadOnlyList<string>> AnnounceList);

public sealed record Aria2TaskItem(
    string Gid,
    DownloadTaskStatus Status,
    long TotalLength,
    long CompletedLength,
    long UploadLength,
    long DownloadSpeed,
    long UploadSpeed,
    int Connections,
    int NumSeeders,
    long PieceLength,
    int NumPieces,
    string? Bitfield,
    string? InfoHash,
    string? Dir,
    string? ErrorCode,
    string? ErrorMessage,
    Aria2BittorrentInfo? Bittorrent,
    IReadOnlyList<Aria2FileInfo> Files,
    IReadOnlyList<string> FollowedBy,
    string? BelongsTo,
    bool Seeder = false)
{
    public bool IsBitTorrent => Bittorrent is not null || !string.IsNullOrWhiteSpace(InfoHash);

    public bool IsSeeding => Status == DownloadTaskStatus.Active && (
        Seeder || (IsBitTorrent && TotalLength > 0 && CompletedLength >= TotalLength));

    public string Title
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Bittorrent?.Name))
                return Bittorrent.Name;

            var firstPath = Files.Count > 0 ? Files[0].Path : null;
            if (!string.IsNullOrWhiteSpace(firstPath))
            {
                var fileName = System.IO.Path.GetFileName(firstPath.TrimEnd('/', '\\'));
                if (!string.IsNullOrWhiteSpace(fileName))
                    return fileName;
            }

            var firstUri = Files.Count > 0 && Files[0].Uris.Count > 0 ? Files[0].Uris[0].Uri : null;
            if (!string.IsNullOrWhiteSpace(firstUri))
            {
                if (firstUri.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
                    return firstUri.Length > 64 ? firstUri[..64] + "…" : firstUri;

                if (Uri.TryCreate(firstUri, UriKind.Absolute, out var parsed))
                {
                    var seg = System.IO.Path.GetFileName(Uri.UnescapeDataString(parsed.AbsolutePath));
                    if (!string.IsNullOrWhiteSpace(seg))
                        return seg;
                }

                return firstUri;
            }

            return Gid;
        }
    }

    public double ProgressRatio => TotalLength > 0
        ? Math.Clamp((double)CompletedLength / TotalLength, 0.0, 1.0)
        : (Status == DownloadTaskStatus.Complete ? 1.0 : 0.0);

    public long? EtaSeconds => DownloadSpeed > 0 && TotalLength > CompletedLength
        ? (TotalLength - CompletedLength) / DownloadSpeed
        : null;
}

public sealed record Aria2PeerInfo(
    string PeerId,
    string Ip,
    int Port,
    string? Bitfield,
    bool AmChoking,
    bool PeerChoking,
    long DownloadSpeed,
    long UploadSpeed,
    bool Seeder,
    string? ClientName);

public sealed record Aria2ServerInfo(string Uri, string CurrentUri, long DownloadSpeed);

public sealed record Aria2ServerGroup(int Index, IReadOnlyList<Aria2ServerInfo> Servers);

public sealed record Aria2GlobalStat(
    long DownloadSpeed,
    long UploadSpeed,
    int NumActive,
    int NumWaiting,
    int NumStopped,
    int NumStoppedTotal);

public sealed record Aria2VersionInfo(
    string Version,
    string Product,
    string RpcVersion,
    IReadOnlyList<string> EnabledFeatures);

public sealed class AddTaskOptions
{
    public string? Dir { get; set; }
    public string? Out { get; set; }
    public int? Split { get; set; }
    public int? MaxConnectionPerServer { get; set; }
    public string? MaxDownloadLimit { get; set; }
    public string? UserAgent { get; set; }
    public string? Referer { get; set; }
    public string? AllProxy { get; set; }
    public string? SelectFile { get; set; }
    public bool PauseAfterAdd { get; set; }
    public List<string> ExtraHeaders { get; } = [];
    public Dictionary<string, string> CustomOptions { get; } = new(StringComparer.Ordinal);
}

public sealed record TorrentFileEntry(int Index, string RelativePath, long Size, bool IsSelected = true);

public sealed record TorrentMetadata(
    string Name,
    string InfoHash,
    long TotalSize,
    string? Comment,
    IReadOnlyList<TorrentFileEntry> Files,
    IReadOnlyList<string> Trackers);

public sealed record EngineReleaseInfo(
    string TagName,
    string Version,
    string DownloadUrl,
    string ExpectedSha256,
    DateTimeOffset PublishedAt,
    string ReleaseNotes);

public sealed record EngineStatus(
    EngineLifecycleState State,
    string? Version,
    string? Product,
    int RpcPort,
    string? Message);

public sealed record Aria2TaskEventArgs(Aria2TaskEventType EventType, string Gid);

public readonly record struct DownloadActivitySummary(int DownloadingCount, int SeedingCount, int QueuedWaitingCount)
{
    public static DownloadActivitySummary From(
        IReadOnlyList<Aria2TaskItem> activeItems,
        IReadOnlyList<Aria2TaskItem> waitingItems)
    {
        var downloadingCount = 0;
        var seedingCount = 0;
        for (var i = 0; i < activeItems.Count; i++)
        {
            if (activeItems[i].IsSeeding) seedingCount++;
            else if (activeItems[i].Status == DownloadTaskStatus.Active) downloadingCount++;
        }

        var queuedWaitingCount = 0;
        for (var i = 0; i < waitingItems.Count; i++)
        {
            if (waitingItems[i].Status == DownloadTaskStatus.Waiting)
                queuedWaitingCount++;
        }

        return new(downloadingCount, seedingCount, queuedWaitingCount);
    }
}
