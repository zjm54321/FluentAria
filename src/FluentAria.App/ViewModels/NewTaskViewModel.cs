using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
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
    public string Extension { get; }
    public string SizeText { get; }

    [ObservableProperty] private bool _isSelected;

    public TorrentFileSelectionItem(TorrentFileEntry entry)
    {
        Index = entry.Index;
        RelativePath = entry.RelativePath;
        Extension = Path.GetExtension(entry.RelativePath).ToLowerInvariant();
        SizeText = FormatHelpers.FormatBytes(entry.Size);
        IsSelected = entry.IsSelected;
    }
}

public sealed record CommandApiPreview(string CliCommand, string CurlCommand, string JsonRpcPayload);

public sealed partial class NewTaskViewModel : ObservableObject
{
    private static readonly HashSet<string> VideoExts = [".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v", ".ts", ".rmvb"];
    private static readonly HashSet<string> AudioExts = [".mp3", ".flac", ".wav", ".aac", ".ogg", ".m4a", ".opus", ".wma", ".ape"];
    private static readonly HashSet<string> ImageExts = [".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".svg", ".tiff", ".avif"];
    private static readonly HashSet<string> DocExts = [".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".md", ".epub"];
    private static readonly HashSet<string> ArchiveExts = [".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso"];

    private readonly IAria2RpcClient _rpcClient;
    private readonly IAria2EngineManager _engineManager;
    private readonly ITorrentParserService _torrentParser;
    private readonly ISettingsStore _settingsStore;

    // 0 = Links, 1 = Torrent, 2 = Metalink
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUriMode), nameof(IsTorrentMode), nameof(IsMetalinkMode))]
    private int _modeIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowGlobalOptions), nameof(ShowHttpOptions), nameof(ShowBtOptions))]
    private int _optionCategoryIndex; // 0 = All, 1 = Global, 2 = HTTP, 3 = BitTorrent
    [ObservableProperty] private string _uriText = string.Empty;

    [ObservableProperty] private string _torrentFilePath = string.Empty;
    [ObservableProperty] private string _torrentName = string.Empty;
    [ObservableProperty] private string _torrentTotalSizeText = string.Empty;
    [ObservableProperty] private string _torrentInfoHash = string.Empty;
    [ObservableProperty] private bool _hasParsedTorrent;

    [ObservableProperty] private string _metalinkFilePath = string.Empty;
    [ObservableProperty] private string _metalinkFileName = string.Empty;
    [ObservableProperty] private string _metalinkFileSizeText = string.Empty;
    [ObservableProperty] private bool _hasLoadedMetalink;

    // 32 AriaNg Task Options (+ User-Agent)
    [ObservableProperty] private string _downloadDirectory = string.Empty;                  // 1. dir
    [ObservableProperty] private string _outFileName = string.Empty;                        // 2. out
    [ObservableProperty] private bool _allowOverwrite;                                      // 3. allow-overwrite
    [ObservableProperty] private string _maxDownloadLimit = "0";                            // 4. max-download-limit
    [ObservableProperty] private string _maxUploadLimit = "0";                              // 5. max-upload-limit
    [ObservableProperty] private double _split = 16;                                        // 6. split
    [ObservableProperty] private string _minSplitSize = "20M";                              // 7. min-split-size
    [ObservableProperty] private double _maxConnectionPerServer = 16;                       // 8. max-connection-per-server
    [ObservableProperty] private string _lowestSpeedLimit = "0";                            // 9. lowest-speed-limit
    [ObservableProperty] private string _streamPieceSelector = "default";                   // 10. stream-piece-selector
    [ObservableProperty] private string _httpUser = string.Empty;                           // 11. http-user
    [ObservableProperty] private string _httpPasswd = string.Empty;                         // 12. http-passwd
    [ObservableProperty] private string _allProxy = string.Empty;                           // 13. all-proxy
    [ObservableProperty] private string _allProxyUser = string.Empty;                       // 14. all-proxy-user
    [ObservableProperty] private string _allProxyPasswd = string.Empty;                     // 15. all-proxy-passwd
    [ObservableProperty] private string _checksum = string.Empty;                           // 16. checksum
    [ObservableProperty] private bool _continueDownload = true;                             // 17. continue
    [ObservableProperty] private string _referer = string.Empty;                            // 18. referer
    [ObservableProperty] private string _customHeadersText = string.Empty;                  // 19. header
    [ObservableProperty] private string _btMaxPeers = "55";                                 // 20. bt-max-peers
    [ObservableProperty] private string _btRequestPeerSpeedLimit = "50K";                   // 21. bt-request-peer-speed-limit
    [ObservableProperty] private bool _btRemoveUnselectedFile;                              // 22. bt-remove-unselected-file
    [ObservableProperty] private string _btStopTimeout = "0";                               // 23. bt-stop-timeout
    [ObservableProperty] private string _btTracker = string.Empty;                          // 24. bt-tracker
    [ObservableProperty] private string _seedRatio = "1.0";                                 // 25. seed-ratio
    [ObservableProperty] private string _seedTime = string.Empty;                           // 26. seed-time
    [ObservableProperty] private bool _pauseMetadata;                                       // 27. pause-metadata
    [ObservableProperty] private bool _conditionalGet;                                      // 28. conditional-get
    [ObservableProperty] private bool _checkIntegrity;                                      // 29. check-integrity
    [ObservableProperty] private string _fileAllocation = "prealloc";                       // 30. file-allocation
    [ObservableProperty] private bool _parameterizedUri;                                    // 31. parameterized-uri
    [ObservableProperty] private bool _forceSave;                                           // 32. force-save
    [ObservableProperty] private string _userAgent = string.Empty;

    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private string _successMessage = string.Empty;
    [ObservableProperty] private bool _isSubmitting;

    private byte[]? _torrentBytes;
    private byte[]? _metalinkBytes;

    public ObservableCollection<TorrentFileSelectionItem> TorrentFiles { get; } = [];

    public bool IsUriMode => ModeIndex != 1 && ModeIndex != 2;
    public bool IsTorrentMode => ModeIndex == 1;
    public bool IsMetalinkMode => ModeIndex == 2;
    public bool ShowGlobalOptions => OptionCategoryIndex is <= 0 or 1;
    public bool ShowHttpOptions => OptionCategoryIndex is <= 0 or 2;
    public bool ShowBtOptions => OptionCategoryIndex is <= 0 or 3;

    public IReadOnlyList<string> StreamPieceSelectorChoices { get; } = new[] { "default", "inorder", "random", "geom" };
    public IReadOnlyList<string> FileAllocationChoices { get; } = new[] { "none", "prealloc", "trunc", "falloc" };

    partial void OnModeIndexChanged(int value)
    {
        if (value < 0) ModeIndex = 0;
    }

    partial void OnOptionCategoryIndexChanged(int value)
    {
        if (value < 0) OptionCategoryIndex = 0;
    }

    public NewTaskViewModel(
        IAria2RpcClient rpcClient,
        IAria2EngineManager engineManager,
        ITorrentParserService torrentParser,
        ISettingsStore settingsStore)
    {
        _rpcClient = rpcClient;
        _engineManager = engineManager;
        _torrentParser = torrentParser;
        _settingsStore = settingsStore;

        ResetDefaultsFromSettings();
    }

    public void ResetDefaultsFromSettings()
    {
        var s = _settingsStore.Current;
        DownloadDirectory = s.DownloadDirectory;
        Split = Math.Clamp(s.DefaultSplit, 1, 128);
        MaxConnectionPerServer = Math.Clamp(s.DefaultMaxConnectionPerServer, 1, 128);
        UserAgent = s.UserAgent;
        AllProxy = s.ProxyUrl;
        BtTracker = s.BtTrackers;
        SeedRatio = s.SeedRatio;
        MaxDownloadLimit = s.DefaultMaxDownloadLimit;
        MaxUploadLimit = s.DefaultMaxUploadLimit;

        if (s.ExtraAria2Options is not null)
        {
            if (s.ExtraAria2Options.TryGetValue("min-split-size", out var mss) && !string.IsNullOrWhiteSpace(mss)) MinSplitSize = mss;
            if (s.ExtraAria2Options.TryGetValue("file-allocation", out var fa) && FileAllocationChoices.Contains(fa)) FileAllocation = fa;
            if (s.ExtraAria2Options.TryGetValue("stream-piece-selector", out var sps) && StreamPieceSelectorChoices.Contains(sps)) StreamPieceSelector = sps;
            if (s.ExtraAria2Options.TryGetValue("allow-overwrite", out var ao)) AllowOverwrite = ao.Equals("true", StringComparison.OrdinalIgnoreCase);
            if (s.ExtraAria2Options.TryGetValue("continue", out var cont)) ContinueDownload = !cont.Equals("false", StringComparison.OrdinalIgnoreCase);
            if (s.ExtraAria2Options.TryGetValue("check-integrity", out var ci)) CheckIntegrity = ci.Equals("true", StringComparison.OrdinalIgnoreCase);
            if (s.ExtraAria2Options.TryGetValue("conditional-get", out var cg)) ConditionalGet = cg.Equals("true", StringComparison.OrdinalIgnoreCase);
            if (s.ExtraAria2Options.TryGetValue("bt-max-peers", out var bmp) && !string.IsNullOrWhiteSpace(bmp)) BtMaxPeers = bmp;
            if (s.ExtraAria2Options.TryGetValue("bt-request-peer-speed-limit", out var brp) && !string.IsNullOrWhiteSpace(brp)) BtRequestPeerSpeedLimit = brp;
            if (s.ExtraAria2Options.TryGetValue("bt-remove-unselected-file", out var bru)) BtRemoveUnselectedFile = bru.Equals("true", StringComparison.OrdinalIgnoreCase);
            if (s.ExtraAria2Options.TryGetValue("bt-stop-timeout", out var bst) && !string.IsNullOrWhiteSpace(bst)) BtStopTimeout = bst;
            if (s.ExtraAria2Options.TryGetValue("seed-time", out var st) && !string.IsNullOrWhiteSpace(st)) SeedTime = st;
        }
    }

    public void LoadInitialPayloads(IEnumerable<string> payloads)
    {
        ErrorMessage = string.Empty;
        SuccessMessage = string.Empty;
        var links = new List<string>();
        string? torrentPath = null;
        string? metalinkPath = null;

        foreach (var raw in payloads)
        {
            var payload = raw.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(payload)) continue;

            var ext = Path.GetExtension(payload);
            if (ext.Equals(".torrent", StringComparison.OrdinalIgnoreCase) && File.Exists(payload))
            {
                torrentPath ??= payload;
            }
            else if ((ext.Equals(".metalink", StringComparison.OrdinalIgnoreCase) || ext.Equals(".meta4", StringComparison.OrdinalIgnoreCase))
                     && File.Exists(payload))
            {
                metalinkPath ??= payload;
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
        else if (metalinkPath is not null)
        {
            LoadMetalinkFile(metalinkPath);
            ModeIndex = 2;
        }
    }

    public void LoadTorrentFile(string path)
    {
        ErrorMessage = string.Empty;
        SuccessMessage = string.Empty;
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
                TorrentFiles.Add(new TorrentFileSelectionItem(file));
        }
        catch (Exception ex)
        {
            _torrentBytes = null;
            HasParsedTorrent = false;
            TorrentFiles.Clear();
            ErrorMessage = $"无法解析种子文件：{ex.Message}";
        }
    }

    public void LoadMetalinkFile(string path)
    {
        ErrorMessage = string.Empty;
        SuccessMessage = string.Empty;
        try
        {
            var bytes = File.ReadAllBytes(path);
            _metalinkBytes = bytes;
            MetalinkFilePath = path;
            MetalinkFileName = Path.GetFileName(path);
            MetalinkFileSizeText = FormatHelpers.FormatBytes(bytes.Length);
            HasLoadedMetalink = true;
        }
        catch (Exception ex)
        {
            _metalinkBytes = null;
            HasLoadedMetalink = false;
            ErrorMessage = $"无法读取 Metalink 文件：{ex.Message}";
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

    [RelayCommand]
    private void InvertFilesSelection()
    {
        foreach (var item in TorrentFiles) item.IsSelected = !item.IsSelected;
    }

    [RelayCommand]
    private void FilterFilesByCategory(string category)
    {
        HashSet<string>? set = category switch
        {
            "video" => VideoExts,
            "audio" => AudioExts,
            "image" => ImageExts,
            "document" => DocExts,
            "archive" => ArchiveExts,
            _ => null
        };
        if (set is null) return;
        foreach (var item in TorrentFiles)
            item.IsSelected = set.Contains(item.Extension);
    }

    public AddTaskOptions BuildTaskOptions(bool pauseAfterAdd, bool includeOut)
    {
        var options = new AddTaskOptions
        {
            Dir = string.IsNullOrWhiteSpace(DownloadDirectory) ? null : DownloadDirectory.Trim(),
            Out = includeOut && !string.IsNullOrWhiteSpace(OutFileName) ? OutFileName.Trim() : null,
            Split = Math.Clamp((int)Math.Round(Split), 1, 128),
            MaxConnectionPerServer = Math.Clamp((int)Math.Round(MaxConnectionPerServer), 1, 128),
            MaxDownloadLimit = string.IsNullOrWhiteSpace(MaxDownloadLimit) ? null : MaxDownloadLimit.Trim(),
            UserAgent = string.IsNullOrWhiteSpace(UserAgent) ? null : UserAgent.Trim(),
            Referer = string.IsNullOrWhiteSpace(Referer) ? null : Referer.Trim(),
            AllProxy = string.IsNullOrWhiteSpace(AllProxy) ? null : AllProxy.Trim(),
            PauseAfterAdd = pauseAfterAdd
        };

        if (!string.IsNullOrWhiteSpace(CustomHeadersText))
        {
            foreach (var h in CustomHeadersText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                options.ExtraHeaders.Add(h);
            }
        }

        // All 32 AriaNg options mapped into CustomOptions
        void Put(string key, string? val)
        {
            if (!string.IsNullOrWhiteSpace(val))
                options.CustomOptions[key] = val.Trim();
        }
        void PutBool(string key, bool val) => options.CustomOptions[key] = val ? "true" : "false";

        PutBool("allow-overwrite", AllowOverwrite);
        Put("max-upload-limit", MaxUploadLimit);
        Put("min-split-size", MinSplitSize);
        Put("lowest-speed-limit", LowestSpeedLimit);
        Put("stream-piece-selector", StreamPieceSelector);
        Put("http-user", HttpUser);
        Put("http-passwd", HttpPasswd);
        Put("all-proxy-user", AllProxyUser);
        Put("all-proxy-passwd", AllProxyPasswd);
        Put("checksum", Checksum);
        PutBool("continue", ContinueDownload);
        PutBool("conditional-get", ConditionalGet);
        PutBool("check-integrity", CheckIntegrity);
        Put("file-allocation", FileAllocation);
        PutBool("parameterized-uri", ParameterizedUri);
        PutBool("force-save", ForceSave);

        // BT options (only include when torrent mode or magnet link or explicitly customized)
        bool isBtContext = ModeIndex == 1 || UriText.Contains("magnet:", StringComparison.OrdinalIgnoreCase);
        if (isBtContext)
        {
            Put("bt-max-peers", BtMaxPeers);
            Put("bt-request-peer-speed-limit", BtRequestPeerSpeedLimit);
            PutBool("bt-remove-unselected-file", BtRemoveUnselectedFile);
            Put("bt-stop-timeout", BtStopTimeout);
            if (!string.IsNullOrWhiteSpace(BtTracker))
                Put("bt-tracker", BtTracker.Replace("\r\n", ",").Replace('\n', ',').Replace('\r', ','));
            Put("seed-ratio", SeedRatio);
            Put("seed-time", SeedTime);
            PutBool("pause-metadata", PauseMetadata);
        }

        return options;
    }

    public async Task<(bool Success, bool Paused)> SubmitAsync(bool pauseAfterAdd)
    {
        ErrorMessage = string.Empty;
        SuccessMessage = string.Empty;

        if (!_rpcClient.IsConnected)
        {
            ErrorMessage = "Aria2 引擎尚未连接，请等待引擎就绪。";
            return (false, pauseAfterAdd);
        }

        IsSubmitting = true;
        try
        {
            if (ModeIndex == 0)
            {
                var lines = UriText
                    .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(l => !string.IsNullOrWhiteSpace(l))
                    .ToArray();

                if (lines.Length == 0)
                {
                    ErrorMessage = "请输入至少一个有效的下载链接。";
                    return (false, pauseAfterAdd);
                }

                if (lines.Length == 1)
                {
                    var options = BuildTaskOptions(pauseAfterAdd, includeOut: true);
                    await _rpcClient.AddUriAsync(new[] { lines[0] }, options);
                }
                else
                {
                    foreach (var line in lines)
                    {
                        var options = BuildTaskOptions(pauseAfterAdd, includeOut: false);
                        await _rpcClient.AddUriAsync(new[] { line }, options);
                    }
                }

                UriText = string.Empty;
                OutFileName = string.Empty;
                SuccessMessage = pauseAfterAdd
                    ? $"已添加 {lines.Length} 个暂停任务到等待队列。"
                    : $"已添加 {lines.Length} 个下载任务。";
                return (true, pauseAfterAdd);
            }
            else if (ModeIndex == 1)
            {
                if (_torrentBytes is null || !HasParsedTorrent)
                {
                    ErrorMessage = "请先选择一个有效的 .torrent 种子文件。";
                    return (false, pauseAfterAdd);
                }

                var selected = TorrentFiles.Where(f => f.IsSelected).Select(f => f.Index).ToArray();
                if (TorrentFiles.Count > 0 && selected.Length == 0)
                {
                    ErrorMessage = "请至少勾选一个要下载的文件。";
                    return (false, pauseAfterAdd);
                }

                var options = BuildTaskOptions(pauseAfterAdd, includeOut: false);
                if (TorrentFiles.Count > 0 && selected.Length < TorrentFiles.Count)
                {
                    options.SelectFile = string.Join(",", selected);
                }

                await _rpcClient.AddTorrentAsync(_torrentBytes, options);
                SuccessMessage = pauseAfterAdd ? "已添加 BT 暂停任务。" : "已添加 BT 下载任务。";
                return (true, pauseAfterAdd);
            }
            else
            {
                if (_metalinkBytes is null || !HasLoadedMetalink)
                {
                    ErrorMessage = "请先选择一个有效的 .metalink / .meta4 文件。";
                    return (false, pauseAfterAdd);
                }

                var options = BuildTaskOptions(pauseAfterAdd, includeOut: false);
                await _rpcClient.AddMetalinkAsync(_metalinkBytes, options);
                SuccessMessage = pauseAfterAdd ? "已添加 Metalink 暂停任务。" : "已添加 Metalink 下载任务。";
                return (true, pauseAfterAdd);
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"添加任务失败：{ex.Message}";
            return (false, pauseAfterAdd);
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    public CommandApiPreview BuildCommandPreview()
    {
        var opts = BuildTaskOptions(pauseAfterAdd: false, includeOut: ModeIndex == 0);
        var optDict = new Dictionary<string, object>(opts.CustomOptions.ToDictionary(k => k.Key, k => (object)k.Value));
        if (!string.IsNullOrWhiteSpace(opts.Dir)) optDict["dir"] = opts.Dir;
        if (!string.IsNullOrWhiteSpace(opts.Out)) optDict["out"] = opts.Out;
        if (opts.Split.HasValue) optDict["split"] = opts.Split.Value.ToString(CultureInfo.InvariantCulture);
        if (opts.MaxConnectionPerServer.HasValue) optDict["max-connection-per-server"] = opts.MaxConnectionPerServer.Value.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(opts.MaxDownloadLimit)) optDict["max-download-limit"] = opts.MaxDownloadLimit;
        if (!string.IsNullOrWhiteSpace(opts.UserAgent)) optDict["user-agent"] = opts.UserAgent;
        if (!string.IsNullOrWhiteSpace(opts.Referer)) optDict["referer"] = opts.Referer;
        if (!string.IsNullOrWhiteSpace(opts.AllProxy)) optDict["all-proxy"] = opts.AllProxy;
        if (opts.ExtraHeaders.Count > 0) optDict["header"] = opts.ExtraHeaders.ToArray();

        var cli = new StringBuilder("aria2c");
        foreach (var (k, v) in optDict)
        {
            if (v is string[] arr)
            {
                foreach (var item in arr) cli.Append($" --{k}=\"{item.Replace("\"", "\\\"")}\"");
            }
            else
            {
                cli.Append($" --{k}=\"{Convert.ToString(v, CultureInfo.InvariantCulture)?.Replace("\"", "\\\"")}\"");
            }
        }

        string method;
        object[] rpcParams;
        var tokenParam = string.IsNullOrEmpty(_engineManager.CurrentRpcSecret)
            ? null
            : "token:" + _engineManager.CurrentRpcSecret;

        if (ModeIndex == 1)
        {
            var path = string.IsNullOrWhiteSpace(TorrentFilePath) ? "example.torrent" : TorrentFilePath;
            cli.Append($" \"{path}\"");
            method = "aria2.addTorrent";
            var list = new List<object>();
            if (tokenParam is not null) list.Add(tokenParam);
            list.Add("<base64-torrent-content>");
            list.Add(Array.Empty<string>());
            list.Add(optDict);
            rpcParams = list.ToArray();
        }
        else if (ModeIndex == 2)
        {
            var path = string.IsNullOrWhiteSpace(MetalinkFilePath) ? "example.metalink" : MetalinkFilePath;
            cli.Append($" \"{path}\"");
            method = "aria2.addMetalink";
            var list = new List<object>();
            if (tokenParam is not null) list.Add(tokenParam);
            list.Add("<base64-metalink-content>");
            list.Add(optDict);
            rpcParams = list.ToArray();
        }
        else
        {
            var urls = UriText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (urls.Length == 0) urls = ["https://example.com/file.iso"];
            foreach (var u in urls) cli.Append($" \"{u}\"");
            method = "aria2.addUri";
            var list = new List<object>();
            if (tokenParam is not null) list.Add(tokenParam);
            list.Add(new[] { urls[0] });
            list.Add(optDict);
            rpcParams = list.ToArray();
        }

        var rpcObj = new Dictionary<string, object>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = "FluentAria",
            ["method"] = method,
            ["params"] = rpcParams
        };
        var jsonPayload = JsonSerializer.Serialize(rpcObj, new JsonSerializerOptions { WriteIndented = true });
        var compactJson = JsonSerializer.Serialize(rpcObj);
        var port = _engineManager.CurrentRpcPort > 0 ? _engineManager.CurrentRpcPort : _settingsStore.Current.PreferredRpcPort;
        var curl = $"curl -X POST http://127.0.0.1:{port}/jsonrpc -H \"Content-Type: application/json\" -d '{compactJson.Replace("'", "'\\''")}'";

        return new CommandApiPreview(cli.ToString(), curl, jsonPayload);
    }
}
