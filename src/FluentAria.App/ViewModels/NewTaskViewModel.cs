using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAria.Core.Contracts;
using FluentAria.Core.Formatting;
using FluentAria.Core.Models;

namespace FluentAria.App.ViewModels;

public sealed partial class TorrentFileSelectionItem : ObservableObject
{
    public int Index { get; }
    public string RelativePath { get; }
    public string SizeText { get; }

    [ObservableProperty] private bool _isSelected;

    public TorrentFileSelectionItem(TorrentFileEntry entry)
    {
        Index = entry.Index;
        RelativePath = entry.RelativePath;
        SizeText = FormatHelpers.FormatBytes(entry.Size);
        IsSelected = entry.IsSelected;
    }
}

public sealed partial class NewTaskViewModel : ObservableObject
{
    private readonly IAria2RpcClient _rpcClient;
    private readonly ITorrentParserService _torrentParser;
    private readonly ISettingsStore _settingsStore;

    [ObservableProperty] private int _modeIndex;
    [ObservableProperty] private string _uriText = string.Empty;
    [ObservableProperty] private string _torrentFilePath = string.Empty;
    [ObservableProperty] private string _torrentName = string.Empty;
    [ObservableProperty] private string _torrentTotalSizeText = string.Empty;
    [ObservableProperty] private string _torrentInfoHash = string.Empty;
    [ObservableProperty] private bool _hasParsedTorrent;

    [ObservableProperty] private string _downloadDirectory = string.Empty;
    [ObservableProperty] private string _outFileName = string.Empty;
    [ObservableProperty] private double _split = 8;
    [ObservableProperty] private string _userAgent = string.Empty;
    [ObservableProperty] private string _referer = string.Empty;
    [ObservableProperty] private string _proxyUrl = string.Empty;
    [ObservableProperty] private bool _pauseAfterAdd;

    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private bool _isSubmitting;

    private byte[]? _torrentBytes;

    public ObservableCollection<TorrentFileSelectionItem> TorrentFiles { get; } = [];

    public NewTaskViewModel(
        IAria2RpcClient rpcClient,
        ITorrentParserService torrentParser,
        ISettingsStore settingsStore)
    {
        _rpcClient = rpcClient;
        _torrentParser = torrentParser;
        _settingsStore = settingsStore;

        var settings = _settingsStore.Current;
        DownloadDirectory = settings.DownloadDirectory;
        Split = Math.Clamp(settings.DefaultSplit, 1, 64);
        UserAgent = settings.UserAgent;
        ProxyUrl = settings.ProxyUrl;
    }

    public void LoadInitialPayloads(IEnumerable<string> payloads)
    {
        var links = new List<string>();
        string? torrentPath = null;

        foreach (var raw in payloads)
        {
            var payload = raw.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(payload)) continue;
            if (Path.GetExtension(payload).Equals(".torrent", StringComparison.OrdinalIgnoreCase) && File.Exists(payload))
            {
                torrentPath ??= payload;
            }
            else
            {
                links.Add(payload);
            }
        }

        if (links.Count > 0)
        {
            UriText = string.IsNullOrWhiteSpace(UriText)
                ? string.Join(Environment.NewLine, links)
                : UriText.TrimEnd() + Environment.NewLine + string.Join(Environment.NewLine, links);
            ModeIndex = 0;
        }

        if (torrentPath is not null)
        {
            LoadTorrentFile(torrentPath);
            ModeIndex = 1;
        }
    }

    public void LoadTorrentFile(string path)
    {
        ErrorMessage = string.Empty;
        try
        {
            var bytes = File.ReadAllBytes(path);
            var metadata = _torrentParser.ParseFile(path);

            _torrentBytes = bytes;
            TorrentFilePath = path;
            TorrentName = metadata.Name;
            TorrentTotalSizeText = FormatHelpers.FormatBytes(metadata.TotalSize);
            TorrentInfoHash = metadata.InfoHash;
            HasParsedTorrent = true;

            TorrentFiles.Clear();
            foreach (var file in metadata.Files)
            {
                TorrentFiles.Add(new TorrentFileSelectionItem(file));
            }
        }
        catch (Exception ex)
        {
            _torrentBytes = null;
            HasParsedTorrent = false;
            TorrentFiles.Clear();
            ErrorMessage = $"无法解析种子文件：{ex.Message}";
        }
    }

    [RelayCommand]
    private void SelectAllFiles()
    {
        foreach (var item in TorrentFiles) item.IsSelected = true;
    }

    [RelayCommand]
    private void UnselectAllFiles()
    {
        foreach (var item in TorrentFiles) item.IsSelected = false;
    }

    public async Task<bool> SubmitAsync()
    {
        ErrorMessage = string.Empty;
        if (!_rpcClient.IsConnected)
        {
            ErrorMessage = "Aria2 引擎尚未连接，请等待引擎就绪。";
            return false;
        }

        IsSubmitting = true;
        try
        {
            var options = new AddTaskOptions
            {
                Dir = string.IsNullOrWhiteSpace(DownloadDirectory) ? null : DownloadDirectory.Trim(),
                Out = string.IsNullOrWhiteSpace(OutFileName) ? null : OutFileName.Trim(),
                Split = Math.Clamp((int)Math.Round(Split), 1, 64),
                UserAgent = string.IsNullOrWhiteSpace(UserAgent) ? null : UserAgent.Trim(),
                Referer = string.IsNullOrWhiteSpace(Referer) ? null : Referer.Trim(),
                AllProxy = string.IsNullOrWhiteSpace(ProxyUrl) ? null : ProxyUrl.Trim(),
                PauseAfterAdd = PauseAfterAdd
            };

            if (ModeIndex == 0)
            {
                var lines = UriText
                    .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(l => !string.IsNullOrWhiteSpace(l))
                    .ToArray();

                if (lines.Length == 0)
                {
                    ErrorMessage = "请输入至少一个有效的下载链接。";
                    return false;
                }

                if (lines.Length == 1)
                {
                    await _rpcClient.AddUriAsync(new[] { lines[0] }, options);
                }
                else
                {
                    // Treat each line as an independent download task (consistent with AriaNg / standard downloaders)
                    foreach (var line in lines)
                    {
                        var perLineOptions = new AddTaskOptions
                        {
                            Dir = options.Dir,
                            Out = null,
                            Split = options.Split,
                            UserAgent = options.UserAgent,
                            Referer = options.Referer,
                            AllProxy = options.AllProxy,
                            PauseAfterAdd = options.PauseAfterAdd
                        };
                        await _rpcClient.AddUriAsync(new[] { line }, perLineOptions);
                    }
                }
                return true;
            }
            else
            {
                if (_torrentBytes is null || !HasParsedTorrent)
                {
                    ErrorMessage = "请先选择一个有效的 .torrent 种子文件。";
                    return false;
                }

                var selected = TorrentFiles.Where(f => f.IsSelected).Select(f => f.Index).ToArray();
                if (TorrentFiles.Count > 0 && selected.Length == 0)
                {
                    ErrorMessage = "请至少勾选一个要下载的文件。";
                    return false;
                }

                if (TorrentFiles.Count > 0 && selected.Length < TorrentFiles.Count)
                {
                    options.SelectFile = string.Join(",", selected);
                }

                options.Out = null; // 'out' is not applicable to multi-file torrents
                await _rpcClient.AddTorrentAsync(_torrentBytes, options);
                return true;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"添加任务失败：{ex.Message}";
            return false;
        }
        finally
        {
            IsSubmitting = false;
        }
    }
}
