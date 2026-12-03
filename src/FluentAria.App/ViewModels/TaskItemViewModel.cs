using CommunityToolkit.Mvvm.ComponentModel;
using FluentAria.App.Controls;
using FluentAria.Core.Formatting;
using FluentAria.Core.Models;

namespace FluentAria.App.ViewModels;

public sealed partial class TaskItemViewModel : ObservableObject
{
    public string Gid { get; }

    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private DownloadTaskStatus _status;
    [ObservableProperty] private string _statusLabel = string.Empty;
    [ObservableProperty] private BadgeTone _statusTone = BadgeTone.Neutral;

    [ObservableProperty] private long _totalLength;
    [ObservableProperty] private long _completedLength;
    [ObservableProperty] private long _uploadLength;
    [ObservableProperty] private long _downloadSpeed;
    [ObservableProperty] private long _uploadSpeed;
    [ObservableProperty] private int _connections;
    [ObservableProperty] private int _numSeeders;
    [ObservableProperty] private long _pieceLength;
    [ObservableProperty] private int _numPieces;
    [ObservableProperty] private int _completedPieces;
    [ObservableProperty] private string? _bitfield;
    [ObservableProperty] private string? _infoHash;
    [ObservableProperty] private string? _dir;
    [ObservableProperty] private string? _errorCode;
    [ObservableProperty] private string? _errorMessage;

    [ObservableProperty] private string _formattedSize = "0 B";
    [ObservableProperty] private string _formattedCompleted = "0 B";
    [ObservableProperty] private string _formattedUploaded = "0 B";
    [ObservableProperty] private string _shareRatioText = "0.00";
    [ObservableProperty] private string _formattedProgressText = "0 B / 0 B · 0%";
    [ObservableProperty] private string _formattedDisplaySize = "0 B";
    [ObservableProperty] private string _formattedPercentText = "0.0%";
    [ObservableProperty] private string _formattedSpeed = "—";
    [ObservableProperty] private string _formattedDownloadSpeed = "0 B/s";
    [ObservableProperty] private string _formattedUploadSpeed = "0 B/s";
    [ObservableProperty] private string _speedTooltip = "下载: 0 B/s · 上传: 0 B/s";
    [ObservableProperty] private string _formattedEta = "—";
    [ObservableProperty] private long _etaSecondsSortKey = long.MaxValue;
    [ObservableProperty] private string _formattedPieces = "—";
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private bool _isIndeterminate;
    [ObservableProperty] private bool _isActiveTask;
    [ObservableProperty] private bool _isStoppedTask;
    [ObservableProperty] private bool _isBitTorrent;
    [ObservableProperty] private bool _isSeeding;
    [ObservableProperty] private string _taskTypeLabel = "HTTP";
    [ObservableProperty] private bool _canResume;
    [ObservableProperty] private bool _canPause;
    [ObservableProperty] private bool _canRetry;
    [ObservableProperty] private bool _canOpenFolder;
    [ObservableProperty] private string? _primaryFilePath;
    [ObservableProperty] private string? _primaryUri;
    [ObservableProperty] private string? _magnetLink;
    [ObservableProperty] private string _trackersText = "—";
    [ObservableProperty] private string _btComment = "—";
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private string _connectionsSummary = "0";

    public TaskItemViewModel(Aria2TaskItem item)
    {
        Gid = item.Gid;
        UpdateFrom(item);
    }

    public void UpdateFrom(Aria2TaskItem item)
    {
        Title = item.Title;
        Status = item.Status;
        IsActiveTask = item.Status == DownloadTaskStatus.Active;
        IsStoppedTask = item.Status is DownloadTaskStatus.Complete or DownloadTaskStatus.Error or DownloadTaskStatus.Removed;
        IsBitTorrent = item.Bittorrent is not null || !string.IsNullOrWhiteSpace(item.InfoHash);
        IsSeeding = item.Status == DownloadTaskStatus.Active
            && IsBitTorrent
            && item.TotalLength > 0
            && item.CompletedLength >= item.TotalLength;

        (StatusLabel, StatusTone) = item.Status switch
        {
            DownloadTaskStatus.Active when IsSeeding => ("做种中", BadgeTone.Success),
            DownloadTaskStatus.Active => ("下载中", BadgeTone.Attention),
            DownloadTaskStatus.Waiting => ("等待中", BadgeTone.Neutral),
            DownloadTaskStatus.Paused => ("已暂停", BadgeTone.Caution),
            DownloadTaskStatus.Complete => ("已完成", BadgeTone.Success),
            DownloadTaskStatus.Error => ("失败", BadgeTone.Critical),
            DownloadTaskStatus.Removed => ("已移除", BadgeTone.Neutral),
            _ => ("未知", BadgeTone.Neutral)
        };

        TotalLength = item.TotalLength;
        CompletedLength = item.CompletedLength;
        UploadLength = item.UploadLength;
        DownloadSpeed = item.DownloadSpeed;
        UploadSpeed = item.UploadSpeed;
        Connections = item.Connections;
        NumSeeders = item.NumSeeders;
        PieceLength = item.PieceLength;
        NumPieces = item.NumPieces;
        Bitfield = item.Bitfield;
        CompletedPieces = CountCompletedPieces(item.Bitfield, item.NumPieces);
        InfoHash = string.IsNullOrWhiteSpace(item.InfoHash) ? "—" : item.InfoHash;
        Dir = string.IsNullOrWhiteSpace(item.Dir) ? "—" : item.Dir;
        ErrorCode = item.ErrorCode;
        ErrorMessage = item.ErrorMessage;
        HasError = !string.IsNullOrWhiteSpace(item.ErrorMessage);

        var ratio = item.ProgressRatio;
        ProgressPercent = ratio * 100.0;
        FormattedPercentText = $"{ProgressPercent:0.0}%";
        IsIndeterminate = item.Status == DownloadTaskStatus.Active && item.TotalLength <= 0;

        FormattedSize = item.TotalLength > 0 ? FormatHelpers.FormatBytes(item.TotalLength) : "未知大小";
        FormattedCompleted = FormatHelpers.FormatBytes(item.CompletedLength);
        FormattedUploaded = FormatHelpers.FormatBytes(item.UploadLength);
        ShareRatioText = item.TotalLength > 0 ? $"{(double)item.UploadLength / item.TotalLength:0.00}" : "0.00";
        FormattedProgressText = item.TotalLength > 0
            ? $"{FormattedCompleted} / {FormattedSize}"
            : FormattedCompleted;
        FormattedDisplaySize = item.Status == DownloadTaskStatus.Complete && item.TotalLength > 0
            ? FormattedSize
            : FormattedProgressText;

        FormattedDownloadSpeed = FormatHelpers.FormatSpeed(item.DownloadSpeed);
        FormattedUploadSpeed = FormatHelpers.FormatSpeed(item.UploadSpeed);

        if (item.Status == DownloadTaskStatus.Active)
        {
            FormattedSpeed = IsSeeding || (item.DownloadSpeed == 0 && item.UploadSpeed > 0)
                ? $"↑ {FormattedUploadSpeed}"
                : $"↓ {FormattedDownloadSpeed}";
        }
        else if (item.Status == DownloadTaskStatus.Complete)
        {
            FormattedSpeed = "已完成";
        }
        else
        {
            FormattedSpeed = "—";
        }

        EtaSecondsSortKey = item.EtaSeconds ?? long.MaxValue;
        FormattedEta = item.Status == DownloadTaskStatus.Active && !IsSeeding
            ? FormatHelpers.FormatEta(item.EtaSeconds)
            : "—";

        FormattedPieces = item.NumPieces > 0
            ? $"{CompletedPieces}/{item.NumPieces} × {FormatHelpers.FormatBytes(item.PieceLength)}"
            : "—";

        var firstUri = item.Files.FirstOrDefault(f => f.Uris.Count > 0)?.Uris[0].Uri;
        PrimaryUri = firstUri;

        if (IsBitTorrent)
        {
            TaskTypeLabel = "BT";
            ConnectionsSummary = $"{item.NumSeeders} 种子 / {item.Connections} 连接";
            MagnetLink = !string.IsNullOrWhiteSpace(item.InfoHash)
                ? $"magnet:?xt=urn:btih:{item.InfoHash}&dn={Uri.EscapeDataString(Title)}"
                : firstUri is not null && firstUri.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)
                    ? firstUri
                    : null;
            TrackersText = item.Bittorrent?.AnnounceList is { Count: > 0 } tiers
                ? string.Join(", ", tiers.SelectMany(t => t).Take(8))
                : "—";
            BtComment = string.IsNullOrWhiteSpace(item.Bittorrent?.Comment) ? "—" : item.Bittorrent.Comment!;
        }
        else
        {
            TaskTypeLabel = firstUri is not null && firstUri.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)
                ? "Magnet"
                : firstUri is not null && firstUri.StartsWith("ed2k:", StringComparison.OrdinalIgnoreCase)
                    ? "ED2K"
                    : firstUri is not null && (firstUri.StartsWith("ftp:", StringComparison.OrdinalIgnoreCase) || firstUri.StartsWith("sftp:", StringComparison.OrdinalIgnoreCase))
                        ? "FTP"
                        : "HTTP";
            ConnectionsSummary = $"{item.Connections} 连接";
            MagnetLink = firstUri is not null && firstUri.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)
                ? firstUri
                : null;
            TrackersText = "—";
            BtComment = "—";
        }

        SpeedTooltip = $"下载: {FormattedDownloadSpeed}\n上传: {FormattedUploadSpeed}\n连接: {ConnectionsSummary}";

        CanPause = item.Status is DownloadTaskStatus.Active or DownloadTaskStatus.Waiting;
        CanResume = item.Status is DownloadTaskStatus.Paused;
        CanRetry = item.Status == DownloadTaskStatus.Error
            && !IsBitTorrent
            && !string.IsNullOrWhiteSpace(firstUri);

        var firstPath = item.Files.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f.Path))?.Path;
        PrimaryFilePath = firstPath;
        CanOpenFolder = !string.IsNullOrWhiteSpace(firstPath) || !string.IsNullOrWhiteSpace(item.Dir);
    }

    private static int CountCompletedPieces(string? hexBitfield, int totalPieces)
    {
        if (string.IsNullOrEmpty(hexBitfield) || totalPieces <= 0) return 0;
        int count = 0;
        for (int i = 0; i < totalPieces; i++)
        {
            if (PieceMapControl.IsPieceCompleted(hexBitfield, i)) count++;
        }
        return count;
    }
}

public sealed partial class TaskDetailFileViewModel : ObservableObject
{
    public int Index { get; }
    public string FileName { get; }
    public string RelativePath { get; }
    public string Extension { get; }

    [ObservableProperty] private long _length;
    [ObservableProperty] private string _sizeText = "0 B";
    [ObservableProperty] private string _progressText = "0%";
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _priorityLabel = "默认";

    public TaskDetailFileViewModel(Aria2FileInfo file, string? baseDir)
    {
        Index = file.Index;
        var path = file.Path;
        if (!string.IsNullOrWhiteSpace(baseDir) && path.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase))
        {
            RelativePath = path[baseDir.Length..].TrimStart('/', '\\');
        }
        else
        {
            RelativePath = path;
        }
        if (string.IsNullOrWhiteSpace(RelativePath)) RelativePath = $"文件 #{file.Index}";
        FileName = Path.GetFileName(RelativePath);
        if (string.IsNullOrWhiteSpace(FileName)) FileName = RelativePath;
        Extension = Path.GetExtension(FileName).ToLowerInvariant();

        UpdateFrom(file);
    }

    public void UpdateFrom(Aria2FileInfo file, bool preserveSelection = false)
    {
        Length = file.Length;
        SizeText = FormatHelpers.FormatBytes(file.Length);
        var ratio = file.Length > 0
            ? Math.Clamp((double)file.CompletedLength / file.Length, 0.0, 1.0)
            : (file.Selected ? 1.0 : 0.0);
        ProgressPercent = ratio * 100.0;
        ProgressText = $"{ProgressPercent:0.0}%";
        if (!preserveSelection)
            IsSelected = file.Selected;
        PriorityLabel = string.IsNullOrWhiteSpace(file.Priority) ? "默认" : file.Priority!;
    }
}

public sealed partial class TaskDetailConnectionViewModel : ObservableObject
{
    public string Key { get; }

    [ObservableProperty] private string _endpoint = string.Empty;
    [ObservableProperty] private string _clientOrSource = string.Empty;
    [ObservableProperty] private string _progressText = "—";
    [ObservableProperty] private string _downloadSpeedText = "0 B/s";
    [ObservableProperty] private string _uploadSpeedText = "0 B/s";
    [ObservableProperty] private string _roleLabel = string.Empty;
    [ObservableProperty] private BadgeTone _roleTone = BadgeTone.Neutral;

    public TaskDetailConnectionViewModel(
        string key,
        string endpoint,
        string clientOrSource,
        string progressText,
        string downloadSpeedText,
        string uploadSpeedText,
        string roleLabel,
        BadgeTone roleTone)
    {
        Key = key;
        Update(endpoint, clientOrSource, progressText, downloadSpeedText, uploadSpeedText, roleLabel, roleTone);
    }

    public void Update(
        string endpoint,
        string clientOrSource,
        string progressText,
        string downloadSpeedText,
        string uploadSpeedText,
        string roleLabel,
        BadgeTone roleTone)
    {
        Endpoint = endpoint;
        ClientOrSource = clientOrSource;
        ProgressText = progressText;
        DownloadSpeedText = downloadSpeedText;
        UploadSpeedText = uploadSpeedText;
        RoleLabel = roleLabel;
        RoleTone = roleTone;
    }
}
