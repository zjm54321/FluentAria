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
    [ObservableProperty] private string? _infoHash;
    [ObservableProperty] private string? _dir;
    [ObservableProperty] private string? _errorCode;
    [ObservableProperty] private string? _errorMessage;

    [ObservableProperty] private string _formattedSize = "0 B";
    [ObservableProperty] private string _formattedCompleted = "0 B";
    [ObservableProperty] private string _formattedUploaded = "0 B";
    [ObservableProperty] private string _formattedProgressText = "0 B / 0 B · 0%";
    [ObservableProperty] private string _formattedSpeed = "—";
    [ObservableProperty] private string _formattedDownloadSpeed = "0 B/s";
    [ObservableProperty] private string _formattedUploadSpeed = "0 B/s";
    [ObservableProperty] private string _formattedEta = "—";
    [ObservableProperty] private string _formattedPieces = "—";
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private bool _isIndeterminate;
    [ObservableProperty] private bool _isBitTorrent;
    [ObservableProperty] private string _taskTypeLabel = "HTTP";
    [ObservableProperty] private bool _canResume;
    [ObservableProperty] private bool _canPause;
    [ObservableProperty] private bool _canOpenFolder;
    [ObservableProperty] private string? _primaryFilePath;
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
        (StatusLabel, StatusTone) = item.Status switch
        {
            DownloadTaskStatus.Active => ("下载中", BadgeTone.Attention),
            DownloadTaskStatus.Waiting => ("等待中", BadgeTone.Neutral),
            DownloadTaskStatus.Paused => ("已暂停", BadgeTone.Caution),
            DownloadTaskStatus.Complete => ("已完成", BadgeTone.Success),
            DownloadTaskStatus.Error => ("错误", BadgeTone.Critical),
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
        InfoHash = item.InfoHash;
        Dir = item.Dir;
        ErrorCode = item.ErrorCode;
        ErrorMessage = item.ErrorMessage;
        HasError = !string.IsNullOrWhiteSpace(item.ErrorMessage);

        var ratio = item.ProgressRatio;
        ProgressPercent = ratio * 100.0;
        IsIndeterminate = item.Status == DownloadTaskStatus.Active && item.TotalLength <= 0;

        FormattedSize = item.TotalLength > 0 ? FormatHelpers.FormatBytes(item.TotalLength) : "未知大小";
        FormattedCompleted = FormatHelpers.FormatBytes(item.CompletedLength);
        FormattedUploaded = FormatHelpers.FormatBytes(item.UploadLength);
        FormattedProgressText = item.TotalLength > 0
            ? $"{FormattedCompleted} / {FormattedSize} · {ProgressPercent:0.0}%"
            : $"{FormattedCompleted}";

        FormattedDownloadSpeed = FormatHelpers.FormatSpeed(item.DownloadSpeed);
        FormattedUploadSpeed = FormatHelpers.FormatSpeed(item.UploadSpeed);

        if (item.Status == DownloadTaskStatus.Active)
        {
            FormattedSpeed = item.UploadSpeed > 0
                ? $"↓ {FormattedDownloadSpeed} · ↑ {FormattedUploadSpeed}"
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

        FormattedEta = item.Status == DownloadTaskStatus.Active ? FormatHelpers.FormatEta(item.EtaSeconds) : "—";
        FormattedPieces = item.NumPieces > 0
            ? $"{item.NumPieces} × {FormatHelpers.FormatBytes(item.PieceLength)}"
            : "—";

        IsBitTorrent = item.Bittorrent is not null || !string.IsNullOrWhiteSpace(item.InfoHash);
        if (IsBitTorrent)
        {
            TaskTypeLabel = "BT";
            ConnectionsSummary = $"{item.NumSeeders} 种子 / {item.Connections} 连接";
        }
        else
        {
            var firstUri = item.Files.Count > 0 && item.Files[0].Uris.Count > 0 ? item.Files[0].Uris[0].Uri : null;
            TaskTypeLabel = firstUri is not null && firstUri.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)
                ? "Magnet"
                : firstUri is not null && firstUri.StartsWith("ed2k:", StringComparison.OrdinalIgnoreCase)
                    ? "ED2K"
                    : "HTTP";
            ConnectionsSummary = $"{item.Connections} 连接";
        }

        CanPause = item.Status is DownloadTaskStatus.Active or DownloadTaskStatus.Waiting;
        CanResume = item.Status is DownloadTaskStatus.Paused or DownloadTaskStatus.Error;

        var firstPath = item.Files.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f.Path))?.Path;
        PrimaryFilePath = firstPath;
        CanOpenFolder = !string.IsNullOrWhiteSpace(firstPath) || !string.IsNullOrWhiteSpace(item.Dir);
    }
}

public sealed partial class TaskDetailFileViewModel : ObservableObject
{
    public int Index { get; }
    public string FileName { get; }
    public string RelativePath { get; }

    [ObservableProperty] private string _sizeText = "0 B";
    [ObservableProperty] private string _progressText = "0%";
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private bool _isSelected;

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

        UpdateFrom(file);
    }

    public void UpdateFrom(Aria2FileInfo file)
    {
        SizeText = FormatHelpers.FormatBytes(file.Length);
        var ratio = file.Length > 0 ? Math.Clamp((double)file.CompletedLength / file.Length, 0.0, 1.0) : (file.Selected ? 1.0 : 0.0);
        ProgressPercent = ratio * 100.0;
        ProgressText = $"{ProgressPercent:0.0}%";
        IsSelected = file.Selected;
    }
}

public sealed class TaskDetailConnectionViewModel
{
    public string Endpoint { get; init; } = string.Empty;
    public string ClientOrSource { get; init; } = string.Empty;
    public string SpeedText { get; init; } = string.Empty;
    public string RoleLabel { get; init; } = string.Empty;
    public BadgeTone RoleTone { get; init; } = BadgeTone.Neutral;
}
