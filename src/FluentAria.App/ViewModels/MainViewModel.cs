using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAria.App.Contracts;
using FluentAria.App.Controls;
using FluentAria.Core.Contracts;
using FluentAria.Core.Formatting;
using FluentAria.Core.Models;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace FluentAria.App.ViewModels;

public enum AppNavigationSection
{
    Downloading,
    Waiting,
    Stopped,
    EngineStatus,
    Aria2Basic,
    Aria2HttpFtpSftp,
    Aria2Http,
    Aria2FtpSftp,
    Aria2BitTorrent,
    Aria2Metalink,
    Aria2Rpc,
    Aria2Advanced,
    AppSettings
}

public enum TaskSortField
{
    Default,
    Name,
    Size,
    Progress,
    Eta,
    DownloadSpeed,
    UploadSpeed
}

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private static readonly HashSet<string> VideoExts = [".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v", ".ts", ".rmvb"];
    private static readonly HashSet<string> AudioExts = [".mp3", ".flac", ".wav", ".aac", ".ogg", ".m4a", ".opus", ".wma", ".ape"];
    private static readonly HashSet<string> ImageExts = [".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".svg", ".tiff", ".avif"];
    private static readonly HashSet<string> DocExts = [".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".md", ".epub"];
    private static readonly HashSet<string> ArchiveExts = [".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso"];

    private readonly IAria2EngineManager _engineManager;
    private readonly IAria2RpcClient _rpcClient;
    private readonly ISettingsStore _settingsStore;
    private readonly IPowerManagementService _powerService;
    private readonly ITrayService _trayService;
    private readonly ITaskbarProgressService _taskbarService;
    private readonly INotificationAndSoundService _notificationService;
    private readonly IActivationQueueService _activationQueue;

    private IMainWindowController? _windowController;
    private DispatcherQueue? _dispatcher;
    private CancellationTokenSource? _loopCts;
    private bool _initialized;
    private bool _disposed;
    private string? _lastDetailOptionsGid;
    private DateTimeOffset _lastScheduledUpdateClockCheckUtc = DateTimeOffset.UtcNow;

    private readonly List<TaskItemViewModel> _activeTasks = [];
    private readonly List<TaskItemViewModel> _waitingTasks = [];
    private readonly List<TaskItemViewModel> _stoppedTasks = [];
    private readonly Dictionary<string, TaskItemViewModel> _taskCache = new(StringComparer.Ordinal);
    private readonly List<TaskItemViewModel> _selectedTasks = [];
    private readonly HashSet<string> _seenStoppedGids = new(StringComparer.Ordinal);
    private readonly HashSet<string> _completedSinceLaunchGids = new(StringComparer.Ordinal);
    private bool _hasSeededStoppedGids;
    private int _downloadingCount;
    private int _seedingCount;
    private int _queuedWaitingCount;

    private readonly record struct ConnectionSnapshot(
        string Key,
        string Endpoint,
        string ClientOrSource,
        string ProgressText,
        string DownloadSpeedText,
        string UploadSpeedText,
        string RoleLabel,
        BadgeTone RoleTone);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDownloadingSelected))]
    [NotifyPropertyChangedFor(nameof(IsWaitingSelected))]
    [NotifyPropertyChangedFor(nameof(IsStoppedSelected))]
    [NotifyPropertyChangedFor(nameof(IsDownloadingSection))]
    [NotifyPropertyChangedFor(nameof(IsWaitingSection))]
    [NotifyPropertyChangedFor(nameof(IsCompletedSection))]
    [NotifyPropertyChangedFor(nameof(SectionHeaderTitle))]
    [NotifyPropertyChangedFor(nameof(SectionSummarySubtitle))]
    [NotifyPropertyChangedFor(nameof(SizeColumnHeader))]
    [NotifyPropertyChangedFor(nameof(ProgressOrLocationColumnHeader))]
    [NotifyPropertyChangedFor(nameof(SearchPlaceholderText))]
    [NotifyPropertyChangedFor(nameof(IsEngineStatusSelected))]
    [NotifyPropertyChangedFor(nameof(IsAria2SettingsSelected))]
    [NotifyPropertyChangedFor(nameof(IsAppSettingsSelected))]
    private AppNavigationSection _selectedSection = AppNavigationSection.Downloading;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private TaskSortField _sortField = TaskSortField.Default;
    [ObservableProperty] private bool _sortDescending;
    [ObservableProperty] private string _sortLabel = "排序：默认";

    [ObservableProperty] private string _globalDownloadSpeedText = "↓ 0 B/s";
    [ObservableProperty] private string _globalUploadSpeedText = "↑ 0 B/s";
    [ObservableProperty] private string _quickMaxDownloadLimit = "0";
    [ObservableProperty] private string _quickMaxUploadLimit = "0";

    [ObservableProperty] private bool _isKeepingAwake;
    [ObservableProperty] private string _keepAwakeStatusText = "下载时阻止休眠";
    [ObservableProperty] private string _keepAwakeTooltip = "已开启下载期间阻止电脑休眠（当前无活动或排队任务，系统可正常休眠）\n点击前往设置";
    [ObservableProperty] private string _enginePillText = "正在初始化…";
    [ObservableProperty] private BadgeTone _enginePillTone = BadgeTone.Caution;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveTasks))]
    [NotifyPropertyChangedFor(nameof(DownloadingTooltip))]
    [NotifyPropertyChangedFor(nameof(TasksSummaryText))]
    [NotifyPropertyChangedFor(nameof(SectionSummarySubtitle))]
    private int _activeBadgeCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWaitingTasks))]
    [NotifyPropertyChangedFor(nameof(WaitingTooltip))]
    [NotifyPropertyChangedFor(nameof(TasksSummaryText))]
    [NotifyPropertyChangedFor(nameof(SectionSummarySubtitle))]
    private int _waitingBadgeCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStoppedTasks))]
    [NotifyPropertyChangedFor(nameof(StoppedTooltip))]
    [NotifyPropertyChangedFor(nameof(TasksSummaryText))]
    [NotifyPropertyChangedFor(nameof(SectionSummarySubtitle))]
    private int _stoppedBadgeCount;

    [ObservableProperty] private bool _hasUnseenCompletedTasks;
    [ObservableProperty] private bool _isTaskListEmpty = true;
    [ObservableProperty] private bool _hasDetailConnections;
    [ObservableProperty] private string _emptyStateTitle = "暂无下载任务";
    [ObservableProperty] private string _emptyStateDescription = "点击“新建下载”，支持 HTTP / HTTPS / FTP / Magnet / ED2K 与 BT / Metalink 文件。";

    // Multi-selection state
    [ObservableProperty] private TaskItemViewModel? _selectedTask;
    [ObservableProperty] private bool _hasSelectedTasks;
    [ObservableProperty] private bool _canStartSelected;
    [ObservableProperty] private bool _canPauseSelected;
    [ObservableProperty] private bool _canRetrySelected;
    [ObservableProperty] private int _selectedTaskCount;
    [ObservableProperty] private string _selectedSummaryText = string.Empty;

    // Detail drawer state (5 AriaNg tabs: 0 Overview, 1 Pieces, 2 Files, 3 Peers, 4 Task Options)
    [ObservableProperty] private bool _isDetailPaneOpen;
    [ObservableProperty] private int _selectedDetailTabIndex;
    [ObservableProperty] private int _pieceMapThreshold = 10240;
    [ObservableProperty] private bool _detailHasFiles;
    [ObservableProperty] private bool _detailIsBitTorrent;
    [ObservableProperty] private string _detailDir = string.Empty;
    [ObservableProperty] private string _detailMaxDownloadLimit = "0";
    [ObservableProperty] private string _detailMaxUploadLimit = "0";
    [ObservableProperty] private double _detailSplit = 16;
    [ObservableProperty] private string _detailMinSplitSize = "20M";
    [ObservableProperty] private double _detailMaxConnectionPerServer = 16;
    [ObservableProperty] private string _detailLowestSpeedLimit = "0";
    [ObservableProperty] private string _detailAllProxy = string.Empty;
    [ObservableProperty] private string _detailReferer = string.Empty;
    [ObservableProperty] private string _detailUserAgent = string.Empty;
    [ObservableProperty] private string _detailBtMaxPeers = "55";
    [ObservableProperty] private string _detailBtRequestPeerSpeedLimit = "50K";
    [ObservableProperty] private bool _detailBtRemoveUnselectedFile;
    [ObservableProperty] private string _detailSeedRatio = "1.0";
    [ObservableProperty] private string _detailSeedTime = "0";
    [ObservableProperty] private string _detailOptionStatusMessage = string.Empty;
    [ObservableProperty] private bool _isDetailTaskInactive = true;

    [ObservableProperty] private bool _isBannerOpen;
    [ObservableProperty] private string _bannerMessage = string.Empty;
    [ObservableProperty] private InfoBarSeverity _bannerSeverity = InfoBarSeverity.Informational;

    public ObservableCollection<TaskItemViewModel> VisibleTasks { get; } = [];
    public ObservableCollection<TaskDetailFileViewModel> DetailFiles { get; } = [];
    public ObservableCollection<TaskDetailConnectionViewModel> DetailConnections { get; } = [];

    public EngineStatusViewModel EngineStatus { get; }
    public Aria2SettingsViewModel Aria2Settings { get; }
    public AppSettingsViewModel AppSettings { get; }

    public IReadOnlyList<TaskItemViewModel> SelectedTasks => _selectedTasks;
    public bool ConfirmTaskRemoval => _settingsStore.Current.ConfirmTaskRemoval;
    public bool CopyWithFieldNamePrefix => _settingsStore.Current.CopyWithFieldNamePrefix;

    public bool IsDownloadingSelected => SelectedSection == AppNavigationSection.Downloading;
    public bool IsWaitingSelected => SelectedSection == AppNavigationSection.Waiting;
    public bool IsStoppedSelected => SelectedSection == AppNavigationSection.Stopped;
    public bool IsDownloadingSection => SelectedSection == AppNavigationSection.Downloading;
    public bool IsWaitingSection => SelectedSection == AppNavigationSection.Waiting;
    public bool IsCompletedSection => SelectedSection == AppNavigationSection.Stopped;
    public bool IsEngineStatusSelected => SelectedSection == AppNavigationSection.EngineStatus;
    public bool IsAria2SettingsSelected => SelectedSection is >= AppNavigationSection.Aria2Basic and <= AppNavigationSection.Aria2Advanced;
    public bool IsAppSettingsSelected => SelectedSection == AppNavigationSection.AppSettings;

    public string SectionHeaderTitle => SelectedSection switch
    {
        AppNavigationSection.Waiting => "等待中",
        AppNavigationSection.Stopped => "已完成",
        _ => "下载中"
    };

    public string SectionSummarySubtitle => SelectedSection switch
    {
        AppNavigationSection.Waiting => WaitingBadgeCount > 0 ? $"{WaitingBadgeCount} 个排队或已暂停" : "暂无等待任务",
        AppNavigationSection.Stopped => StoppedBadgeCount > 0 ? $"{StoppedBadgeCount} 条记录" : "暂无历史记录",
        _ => ActiveBadgeCount > 0 ? $"{ActiveBadgeCount} 个正在传输" : "暂无进行中任务"
    };

    public string SizeColumnHeader => IsCompletedSection ? "文件大小" : "大小";
    public string ProgressOrLocationColumnHeader => IsCompletedSection ? "保存目录" : "进度";

    public string SearchPlaceholderText => SelectedSection switch
    {
        AppNavigationSection.Waiting => "搜索等待中的任务...",
        AppNavigationSection.Stopped => "搜索已完成或失败记录...",
        _ => "搜索正在下载的任务..."
    };

    public bool HasActiveTasks => ActiveBadgeCount > 0;
    public bool HasWaitingTasks => WaitingBadgeCount > 0;
    public bool HasStoppedTasks => StoppedBadgeCount > 0;
    public string DownloadingTooltip => $"正在下载 ({ActiveBadgeCount})";
    public string WaitingTooltip => $"正在等待 / 暂停 ({WaitingBadgeCount})";
    public string StoppedTooltip => $"已完成 / 已停止 ({StoppedBadgeCount})";
    public string TasksSummaryText => $"活动 {ActiveBadgeCount} · 等待 {WaitingBadgeCount} · 已完成 {StoppedBadgeCount}";

    public event EventHandler<IReadOnlyList<string>>? NewTaskRequested;
    public event EventHandler<AppNavigationSection>? NavigationRequested;

    public MainViewModel(
        IAria2EngineManager engineManager,
        IAria2RpcClient rpcClient,
        ISettingsStore settingsStore,
        IPowerManagementService powerService,
        ITrayService trayService,
        ITaskbarProgressService taskbarService,
        INotificationAndSoundService notificationService,
        IActivationQueueService activationQueue,
        EngineStatusViewModel engineStatus,
        Aria2SettingsViewModel aria2Settings,
        AppSettingsViewModel appSettings)
    {
        _engineManager = engineManager;
        _rpcClient = rpcClient;
        _settingsStore = settingsStore;
        _powerService = powerService;
        _trayService = trayService;
        _taskbarService = taskbarService;
        _notificationService = notificationService;
        _activationQueue = activationQueue;
        EngineStatus = engineStatus;
        Aria2Settings = aria2Settings;
        AppSettings = appSettings;

        var s = _settingsStore.Current;
        QuickMaxDownloadLimit = s.DefaultMaxDownloadLimit;
        QuickMaxUploadLimit = s.DefaultMaxUploadLimit;
        PieceMapThreshold = s.PieceMapDisplayThreshold;
        RestoreSortOrder(s.TaskDisplayOrder);

        IsKeepingAwake = _powerService.IsKeepingAwake;
        RefreshKeepAwakeDisplay();
        UpdateEnginePill(_engineManager.Status);
    }

    public async Task InitializeAsync(IMainWindowController windowController, DispatcherQueue dispatcher)
    {
        if (_initialized || _disposed) return;
        _initialized = true;
        _windowController = windowController;
        _dispatcher = dispatcher;

        _engineManager.StatusChanged += OnEngineStatusChanged;
        _rpcClient.TaskEvent += OnAria2TaskEvent;
        _powerService.KeepAwakeChanged += OnKeepAwakeChanged;
        _settingsStore.SettingsChanged += OnSettingsChanged;
        _windowController.WindowVisibilityForUiChanged += OnWindowVisibilityChanged;
        _activationQueue.ActivationPayloadReceived += OnActivationPayloadReceived;

        _loopCts = new CancellationTokenSource();
        _ = RunPollingLoopAsync(_loopCts.Token);

        var initialPayloads = _activationQueue.DrainPending();
        if (initialPayloads.Count > 0)
        {
            NewTaskRequested?.Invoke(this, initialPayloads);
        }

        await StartEngineAndAutoCheckAsync();
    }

    private async Task StartEngineAndAutoCheckAsync()
    {
        var ok = await _engineManager.EnsureAndStartAsync(_settingsStore.Current);
        if (ok)
        {
            await EngineStatus.RefreshVersionDetailsAsync();
            await Aria2Settings.RefreshLiveOptionsAsync();
            CheckForScheduledEngineUpdate();
        }
    }

    private void CheckForScheduledEngineUpdate()
    {
        var settings = _settingsStore.Current;
        if (!settings.AutoCheckEngineUpdates) return;
        var interval = TimeSpan.FromHours(Math.Max(1, settings.EngineUpdateCheckIntervalHours));
        if (settings.LastEngineUpdateCheckUtc is not { } last || DateTimeOffset.UtcNow - last >= interval)
        {
            _ = EngineStatus.CheckForScheduledUpdateAsync(settings.AutoInstallEngineUpdates, () => _downloadingCount == 0);
        }
    }

    private async Task RunPollingLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var isVisible = _windowController?.IsWindowVisibleToUser ?? true;
            try
            {
                if (_rpcClient.IsConnected)
                {
                    await PollOnceAsync(isVisible, token);
                    var now = DateTimeOffset.UtcNow;
                    if (now - _lastScheduledUpdateClockCheckUtc >= TimeSpan.FromMinutes(1))
                    {
                        _lastScheduledUpdateClockCheckUtc = now;
                        CheckForScheduledEngineUpdate();
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch
            {
            }

            try
            {
                var interval = isVisible
                    ? Math.Clamp(_settingsStore.Current.TaskRefreshIntervalMs, 300, 10000)
                    : 2500;
                await Task.Delay(interval, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task PollOnceAsync(bool isVisible, CancellationToken token)
    {
        var stat = await _rpcClient.GetGlobalStatAsync(token);

        IReadOnlyList<Aria2TaskItem> activeItems = [];
        IReadOnlyList<Aria2TaskItem> waitingItems = [];
        IReadOnlyList<Aria2TaskItem> stoppedItems = [];

        if (isVisible)
        {
            activeItems = await _rpcClient.TellActiveAsync(token);
            waitingItems = await _rpcClient.TellWaitingAsync(0, Math.Max(200, stat.NumWaiting), token);
            stoppedItems = await _rpcClient.TellStoppedAsync(0, 200, token);
        }
        else
        {
            if (stat.NumActive > 0)
                activeItems = await _rpcClient.TellActiveAsync(token);
            if (stat.NumWaiting > 0)
                waitingItems = await _rpcClient.TellWaitingAsync(0, Math.Max(200, stat.NumWaiting), token);
        }

        var activity = DownloadActivitySummary.From(activeItems, waitingItems);
        _powerService.UpdateDownloadActivity(activity.DownloadingCount, activity.QueuedWaitingCount, _settingsStore.Current.PreventSleepWhileDownloading);
        _trayService.UpdateStatus(stat, _powerService.IsKeepingAwake);

        UpdateTaskbarProgress(activity, activeItems);

        if (_dispatcher is not null)
        {
            _dispatcher.TryEnqueue(() =>
            {
                if (_disposed) return;

                GlobalDownloadSpeedText = $"↓ {FormatHelpers.FormatSpeed(stat.DownloadSpeed)}";
                GlobalUploadSpeedText = $"↑ {FormatHelpers.FormatSpeed(stat.UploadSpeed)}";
                ActiveBadgeCount = stat.NumActive;
                WaitingBadgeCount = stat.NumWaiting;
                StoppedBadgeCount = stat.NumStopped;
                _downloadingCount = activity.DownloadingCount;
                _seedingCount = activity.SeedingCount;
                _queuedWaitingCount = activity.QueuedWaitingCount;
                IsKeepingAwake = _powerService.IsKeepingAwake;
                RefreshKeepAwakeDisplay();

                EngineStatus.UpdateStats(stat, activity, isVisible);

                if (isVisible)
                {
                    ReconcileLists(activeItems, waitingItems, stoppedItems);
                    RefreshVisibleTasks();
                    UpdateSelectionCapabilities();
                }

                if (activity.DownloadingCount == 0)
                    _ = EngineStatus.TryInstallPendingUpdateAsync(activity.DownloadingCount);
            });
        }

        if (isVisible && IsDetailPaneOpen && SelectedTask is { } selected)
        {
            await RefreshSelectedTaskDetailsAsync(selected, token);
        }
    }

    private void UpdateTaskbarProgress(DownloadActivitySummary activity, IReadOnlyList<Aria2TaskItem> activeItems)
    {
        if (activity.DownloadingCount == 0)
        {
            _taskbarService.UpdateProgress(TaskbarProgressState.None, 0, 0);
            return;
        }

        ulong total = 0;
        ulong completed = 0;
        foreach (var item in activeItems)
        {
            if (item.Status != DownloadTaskStatus.Active || item.IsSeeding) continue;
            if (item.TotalLength > 0)
            {
                total += (ulong)item.TotalLength;
                completed += (ulong)Math.Clamp(item.CompletedLength, 0, item.TotalLength);
            }
        }

        _taskbarService.UpdateProgress(
            total > 0 ? TaskbarProgressState.Normal : TaskbarProgressState.Indeterminate,
            completed,
            total);
    }

    private void ReconcileLists(
        IReadOnlyList<Aria2TaskItem> active,
        IReadOnlyList<Aria2TaskItem> waiting,
        IReadOnlyList<Aria2TaskItem> stopped)
    {
        _activeTasks.Clear();
        _waitingTasks.Clear();
        _stoppedTasks.Clear();

        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Populate(IReadOnlyList<Aria2TaskItem> source, List<TaskItemViewModel> target)
        {
            foreach (var item in source)
            {
                seen.Add(item.Gid);
                if (!_taskCache.TryGetValue(item.Gid, out var vm))
                {
                    vm = new TaskItemViewModel(item);
                    _taskCache[item.Gid] = vm;
                }
                else
                {
                    vm.UpdateFrom(item);
                }
                target.Add(vm);
            }
        }

        Populate(active, _activeTasks);
        Populate(waiting, _waitingTasks);
        Populate(stopped, _stoppedTasks);

        foreach (var staleKey in _taskCache.Keys.Where(k => !seen.Contains(k)).ToArray())
        {
            _taskCache.Remove(staleKey);
        }

        UpdateUnseenCompletedState();
    }

    private void UpdateUnseenCompletedState()
    {
        var currentStoppedGids = _stoppedTasks.Select(t => t.Gid).ToHashSet(StringComparer.Ordinal);
        _seenStoppedGids.IntersectWith(currentStoppedGids);
        _completedSinceLaunchGids.IntersectWith(currentStoppedGids);

        if (!_hasSeededStoppedGids)
        {
            foreach (var gid in currentStoppedGids)
            {
                if (!_completedSinceLaunchGids.Contains(gid))
                    _seenStoppedGids.Add(gid);
            }
            _hasSeededStoppedGids = true;
        }

        if (SelectedSection == AppNavigationSection.Stopped)
        {
            _seenStoppedGids.UnionWith(currentStoppedGids);
            _completedSinceLaunchGids.Clear();
            HasUnseenCompletedTasks = false;
            return;
        }

        HasUnseenCompletedTasks = currentStoppedGids.Any(gid => !_seenStoppedGids.Contains(gid));
    }

    private void MarkStoppedTasksAsSeen()
    {
        foreach (var task in _stoppedTasks)
        {
            _seenStoppedGids.Add(task.Gid);
        }
        _completedSinceLaunchGids.Clear();
        HasUnseenCompletedTasks = false;
    }

    public void RefreshVisibleTasks()
    {
        var source = SelectedSection switch
        {
            AppNavigationSection.Downloading => _activeTasks,
            AppNavigationSection.Waiting => _waitingTasks,
            AppNavigationSection.Stopped => _stoppedTasks,
            _ => _activeTasks
        };

        var query = SearchQuery.Trim();
        IEnumerable<TaskItemViewModel> filtered = string.IsNullOrEmpty(query)
            ? source
            : source.Where(t =>
                t.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                t.Gid.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (t.PrimaryUri?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (t.Dir?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));

        filtered = ApplySort(filtered);
        var targetList = filtered.ToList();

        // Sync VisibleTasks in-place so ListView selection & scroll position don't jump
        var desiredGids = targetList.Select(x => x.Gid).ToHashSet(StringComparer.Ordinal);
        for (int i = VisibleTasks.Count - 1; i >= 0; i--)
        {
            if (!desiredGids.Contains(VisibleTasks[i].Gid))
                VisibleTasks.RemoveAt(i);
        }

        for (int i = 0; i < targetList.Count; i++)
        {
            var item = targetList[i];
            if (i < VisibleTasks.Count && ReferenceEquals(VisibleTasks[i], item))
                continue;

            var existingIndex = VisibleTasks.IndexOf(item);
            if (existingIndex >= 0)
                VisibleTasks.Move(existingIndex, i);
            else
                VisibleTasks.Insert(i, item);
        }

        IsTaskListEmpty = VisibleTasks.Count == 0;
        (EmptyStateTitle, EmptyStateDescription) = SelectedSection switch
        {
            AppNavigationSection.Waiting => ("没有等待或暂停的任务", "暂停的任务或队列中排队等待的任务会显示在这里。"),
            AppNavigationSection.Stopped => ("没有已完成或停止的任务", "已完成或失败的任务会保留在此列表中，方便打开目录、重试或清理记录。"),
            _ => ("暂无正在下载的任务", "点击“新建下载”添加 HTTP / Magnet / ED2K 链接、BT 种子或 Metalink 文件。")
        };
    }

    private IEnumerable<TaskItemViewModel> ApplySort(IEnumerable<TaskItemViewModel> items)
    {
        if (SortField == TaskSortField.Default)
            return SortDescending ? items.Reverse() : items;

        return (SortField, SortDescending) switch
        {
            (TaskSortField.Name, false) => items.OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            (TaskSortField.Name, true) => items.OrderByDescending(t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            (TaskSortField.Size, false) => items.OrderBy(t => t.TotalLength),
            (TaskSortField.Size, true) => items.OrderByDescending(t => t.TotalLength),
            (TaskSortField.Progress, false) => items.OrderBy(t => t.ProgressPercent),
            (TaskSortField.Progress, true) => items.OrderByDescending(t => t.ProgressPercent),
            (TaskSortField.Eta, false) => items.OrderBy(t => t.EtaSecondsSortKey),
            (TaskSortField.Eta, true) => items.OrderByDescending(t => t.EtaSecondsSortKey),
            (TaskSortField.DownloadSpeed, false) => items.OrderBy(t => t.DownloadSpeed),
            (TaskSortField.DownloadSpeed, true) => items.OrderByDescending(t => t.DownloadSpeed),
            (TaskSortField.UploadSpeed, false) => items.OrderBy(t => t.UploadSpeed),
            (TaskSortField.UploadSpeed, true) => items.OrderByDescending(t => t.UploadSpeed),
            _ => items
        };
    }

    public void SetSort(TaskSortField field, bool? descending = null)
    {
        if (descending.HasValue)
        {
            SortDescending = descending.Value;
        }
        else if (SortField == field && field != TaskSortField.Default)
        {
            SortDescending = !SortDescending;
        }
        else
        {
            SortDescending = field is TaskSortField.Size or TaskSortField.Progress or TaskSortField.DownloadSpeed or TaskSortField.UploadSpeed;
        }

        SortField = field;
        UpdateSortLabel();
        _settingsStore.Current.TaskDisplayOrder = $"{field}:{(SortDescending ? "Desc" : "Asc")}";
        _ = _settingsStore.SaveAsync(_settingsStore.Current);
        RefreshVisibleTasks();
    }

    private void RestoreSortOrder(string? raw)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            var parts = raw.Split(':');
            if (Enum.TryParse<TaskSortField>(parts[0], true, out var field))
                SortField = field;
            SortDescending = parts.Length > 1 && parts[1].Equals("Desc", StringComparison.OrdinalIgnoreCase);
        }
        UpdateSortLabel();
    }

    private void UpdateSortLabel()
    {
        var name = SortField switch
        {
            TaskSortField.Name => "名称",
            TaskSortField.Size => "大小",
            TaskSortField.Progress => "进度",
            TaskSortField.Eta => "剩余时间",
            TaskSortField.DownloadSpeed => "下载速度",
            TaskSortField.UploadSpeed => "上传速度",
            _ => "默认"
        };
        var dir = SortField == TaskSortField.Default ? "" : (SortDescending ? " ↓" : " ↑");
        SortLabel = $"排序：{name}{dir}";
    }

    public void UpdateSelectedTasks(IReadOnlyList<TaskItemViewModel> selected)
    {
        _selectedTasks.Clear();
        _selectedTasks.AddRange(selected);
        UpdateSelectionCapabilities();

        if (_selectedTasks.Count > 0)
        {
            var primary = _selectedTasks[^1];
            if (!ReferenceEquals(SelectedTask, primary))
                SelectedTask = primary;
        }
        else
        {
            SelectedTask = null;
        }
    }

    private void UpdateSelectionCapabilities()
    {
        SelectedTaskCount = _selectedTasks.Count;
        HasSelectedTasks = _selectedTasks.Count > 0;
        CanStartSelected = _selectedTasks.Any(t => t.CanResume);
        CanPauseSelected = _selectedTasks.Any(t => t.CanPause);
        CanRetrySelected = _selectedTasks.Any(t => t.CanRetry);
        SelectedSummaryText = _selectedTasks.Count > 1 ? $"已选 {_selectedTasks.Count} 项" : string.Empty;
        IsDetailTaskInactive = SelectedTask is not null && SelectedTask.Status != DownloadTaskStatus.Active;
    }

    private async Task RefreshSelectedTaskDetailsAsync(TaskItemViewModel task, CancellationToken token)
    {
        try
        {
            var tab = SelectedDetailTabIndex;
            // Tab 0 = Overview, Tab 1 = Pieces, Tab 2 = Files, Tab 3 = Peers/Connections, Tab 4 = Options
            if (tab == 2)
            {
                var files = await _rpcClient.GetFilesAsync(task.Gid, token);
                _dispatcher?.TryEnqueue(() =>
                {
                    if (SelectedTask?.Gid != task.Gid) return;
                    DetailIsBitTorrent = task.IsBitTorrent || files.Count > 1;
                    DetailHasFiles = files.Count > 0;

                    if (DetailFiles.Count == files.Count)
                    {
                        for (int i = 0; i < files.Count; i++)
                        {
                            if (DetailFiles[i].Index == files[i].Index)
                            {
                                DetailFiles[i].UpdateFrom(files[i], preserveSelection: task.IsBitTorrent);
                            }
                            else
                            {
                                DetailFiles[i] = new TaskDetailFileViewModel(files[i], task.Dir);
                            }
                        }
                    }
                    else
                    {
                        DetailFiles.Clear();
                        foreach (var f in files) DetailFiles.Add(new TaskDetailFileViewModel(f, task.Dir));
                    }
                });
            }
            else if (tab == 3)
            {
                var rows = new List<ConnectionSnapshot>();
                var keyCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                string NextKey(string baseKey)
                {
                    var count = keyCounts.TryGetValue(baseKey, out var current) ? current : 0;
                    keyCounts[baseKey] = count + 1;
                    return count == 0 ? baseKey : $"{baseKey}#{count}";
                }

                if (task.IsBitTorrent && task.Status == DownloadTaskStatus.Active)
                {
                    var peers = await _rpcClient.GetPeersAsync(task.Gid, token);
                    foreach (var p in peers)
                    {
                        var pct = ComputePeerProgress(p.Bitfield, task.NumPieces);
                        var endpoint = $"{p.Ip}:{p.Port}";
                        var baseKey = !string.IsNullOrWhiteSpace(p.PeerId)
                            ? $"peer:{p.PeerId}:{endpoint}"
                            : $"peer:{endpoint}";
                        rows.Add(new ConnectionSnapshot(
                            Key: NextKey(baseKey),
                            Endpoint: endpoint,
                            ClientOrSource: string.IsNullOrWhiteSpace(p.ClientName) ? "未知 BT 客户端" : p.ClientName!,
                            ProgressText: pct,
                            DownloadSpeedText: $"↓ {FormatHelpers.FormatSpeed(p.DownloadSpeed)}",
                            UploadSpeedText: $"↑ {FormatHelpers.FormatSpeed(p.UploadSpeed)}",
                            RoleLabel: p.Seeder ? "做种" : "对等节点",
                            RoleTone: p.Seeder ? BadgeTone.Success : BadgeTone.Attention));
                    }
                }
                else if (task.Status == DownloadTaskStatus.Active)
                {
                    var groups = await _rpcClient.GetServersAsync(task.Gid, token);
                    foreach (var g in groups)
                    {
                        foreach (var s in g.Servers)
                        {
                            var baseKey = $"srv:{g.Index}:{s.CurrentUri}|{s.Uri}";
                            rows.Add(new ConnectionSnapshot(
                                Key: NextKey(baseKey),
                                Endpoint: s.CurrentUri,
                                ClientOrSource: s.Uri,
                                ProgressText: task.FormattedPercentText,
                                DownloadSpeedText: $"↓ {FormatHelpers.FormatSpeed(s.DownloadSpeed)}",
                                UploadSpeedText: "—",
                                RoleLabel: "HTTP/镜像",
                                RoleTone: BadgeTone.Attention));
                        }
                    }
                }

                _dispatcher?.TryEnqueue(() =>
                {
                    if (_disposed || SelectedTask?.Gid != task.Gid) return;
                    ReconcileDetailConnections(rows);
                });
            }
            else if (tab == 4 && _lastDetailOptionsGid != task.Gid)
            {
                var opts = await _rpcClient.GetOptionAsync(task.Gid, token);
                _dispatcher?.TryEnqueue(() =>
                {
                    if (SelectedTask?.Gid != task.Gid) return;
                    _lastDetailOptionsGid = task.Gid;
                    DetailDir = opts.TryGetValue("dir", out var d) ? d : task.Dir ?? string.Empty;
                    DetailMaxDownloadLimit = opts.TryGetValue("max-download-limit", out var dl) ? dl : "0";
                    DetailMaxUploadLimit = opts.TryGetValue("max-upload-limit", out var ul) ? ul : "0";
                    DetailSplit = opts.TryGetValue("split", out var sp) && int.TryParse(sp, out var spv) ? Math.Clamp(spv, 1, 128) : 16;
                    DetailMinSplitSize = opts.TryGetValue("min-split-size", out var mss) ? mss : "20M";
                    DetailMaxConnectionPerServer = opts.TryGetValue("max-connection-per-server", out var mcps) && int.TryParse(mcps, out var mcpsv) ? Math.Clamp(mcpsv, 1, 128) : 16;
                    DetailLowestSpeedLimit = opts.TryGetValue("lowest-speed-limit", out var lsl) ? lsl : "0";
                    DetailAllProxy = opts.TryGetValue("all-proxy", out var px) ? px : string.Empty;
                    DetailReferer = opts.TryGetValue("referer", out var rf) ? rf : string.Empty;
                    DetailUserAgent = opts.TryGetValue("user-agent", out var ua) ? ua : string.Empty;
                    DetailBtMaxPeers = opts.TryGetValue("bt-max-peers", out var bmp) ? bmp : "55";
                    DetailBtRequestPeerSpeedLimit = opts.TryGetValue("bt-request-peer-speed-limit", out var brp) ? brp : "50K";
                    DetailBtRemoveUnselectedFile = opts.TryGetValue("bt-remove-unselected-file", out var bru) && bru.Equals("true", StringComparison.OrdinalIgnoreCase);
                    DetailSeedRatio = opts.TryGetValue("seed-ratio", out var sr) ? sr : "1.0";
                    DetailSeedTime = opts.TryGetValue("seed-time", out var st) ? st : "0";
                    IsDetailTaskInactive = task.Status != DownloadTaskStatus.Active;
                    DetailOptionStatusMessage = string.Empty;
                });
            }
        }
        catch
        {
        }
    }

    private void ReconcileDetailConnections(IReadOnlyList<ConnectionSnapshot> rows)
    {
        var desiredKeys = new HashSet<string>(rows.Count, StringComparer.Ordinal);
        foreach (var row in rows)
            desiredKeys.Add(row.Key);

        for (int i = DetailConnections.Count - 1; i >= 0; i--)
        {
            if (!desiredKeys.Contains(DetailConnections[i].Key))
                DetailConnections.RemoveAt(i);
        }

        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            int existingIndex = -1;
            for (int j = i; j < DetailConnections.Count; j++)
            {
                if (string.Equals(DetailConnections[j].Key, row.Key, StringComparison.Ordinal))
                {
                    existingIndex = j;
                    break;
                }
            }

            if (existingIndex >= 0)
            {
                var existing = DetailConnections[existingIndex];
                existing.Update(
                    row.Endpoint,
                    row.ClientOrSource,
                    row.ProgressText,
                    row.DownloadSpeedText,
                    row.UploadSpeedText,
                    row.RoleLabel,
                    row.RoleTone);
                if (existingIndex != i)
                    DetailConnections.Move(existingIndex, i);
            }
            else
            {
                DetailConnections.Insert(i, new TaskDetailConnectionViewModel(
                    row.Key,
                    row.Endpoint,
                    row.ClientOrSource,
                    row.ProgressText,
                    row.DownloadSpeedText,
                    row.UploadSpeedText,
                    row.RoleLabel,
                    row.RoleTone));
            }
        }

        HasDetailConnections = DetailConnections.Count > 0;
    }

    private static string ComputePeerProgress(string? bitfield, int totalPieces)
    {
        if (string.IsNullOrEmpty(bitfield) || totalPieces <= 0) return "—";
        int completed = 0;
        for (int i = 0; i < totalPieces; i++)
        {
            if (PieceMapControl.IsPieceCompleted(bitfield, i)) completed++;
        }
        return $"{100.0 * completed / totalPieces:0.0}%";
    }

    partial void OnSelectedSectionChanged(AppNavigationSection value)
    {
        if (value == AppNavigationSection.Stopped)
        {
            MarkStoppedTasksAsSeen();
        }

        if (value is AppNavigationSection.Downloading or AppNavigationSection.Waiting or AppNavigationSection.Stopped)
        {
            _selectedTasks.Clear();
            SelectedTask = null;
            IsDetailPaneOpen = false;
            RefreshVisibleTasks();
            UpdateSelectionCapabilities();
        }
    }

    partial void OnSearchQueryChanged(string value) => RefreshVisibleTasks();

    partial void OnSelectedTaskChanged(TaskItemViewModel? value)
    {
        _lastDetailOptionsGid = null;
        DetailFiles.Clear();
        DetailConnections.Clear();
        HasDetailConnections = false;
        DetailOptionStatusMessage = string.Empty;
        IsDetailTaskInactive = value is not null && value.Status != DownloadTaskStatus.Active;
        if (value is not null)
        {
            _ = RefreshSelectedTaskDetailsAsync(value, CancellationToken.None);
        }
    }

    partial void OnSelectedDetailTabIndexChanged(int value)
    {
        if (SelectedTask is { } task)
            _ = RefreshSelectedTaskDetailsAsync(task, CancellationToken.None);
    }

    private void OnEngineStatusChanged(object? sender, EngineStatus status)
    {
        _dispatcher?.TryEnqueue(() =>
        {
            if (_disposed) return;
            UpdateEnginePill(status);
            EngineStatus.ApplyEngineStatus(status);
        });
    }

    private void UpdateEnginePill(EngineStatus status)
    {
        switch (status.State)
        {
            case EngineLifecycleState.Running:
                var ver = string.IsNullOrWhiteSpace(status.Version) ? "" : $" {status.Version}";
                EnginePillText = $"Aria2 Next{ver} · :{status.RpcPort}";
                EnginePillTone = BadgeTone.Success;
                break;
            case EngineLifecycleState.Provisioning:
                EnginePillText = "准备引擎…";
                EnginePillTone = BadgeTone.Caution;
                break;
            case EngineLifecycleState.Starting:
                EnginePillText = "正在启动…";
                EnginePillTone = BadgeTone.Caution;
                break;
            case EngineLifecycleState.Error:
                EnginePillText = "引擎异常";
                EnginePillTone = BadgeTone.Critical;
                break;
            default:
                EnginePillText = "引擎已停止";
                EnginePillTone = BadgeTone.Neutral;
                break;
        }
    }

    private void OnKeepAwakeChanged(object? sender, bool keepingAwake)
    {
        _dispatcher?.TryEnqueue(() =>
        {
            if (_disposed) return;
            IsKeepingAwake = keepingAwake;
            RefreshKeepAwakeDisplay();
        });
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        _dispatcher?.TryEnqueue(() =>
        {
            if (_disposed) return;
            PieceMapThreshold = settings.PieceMapDisplayThreshold;
            QuickMaxDownloadLimit = settings.DefaultMaxDownloadLimit;
            QuickMaxUploadLimit = settings.DefaultMaxUploadLimit;
            RestoreSortOrder(settings.TaskDisplayOrder);
            RefreshVisibleTasks();
            RefreshKeepAwakeDisplay();
        });
    }

    private void RefreshKeepAwakeDisplay()
    {
        var enabled = _settingsStore.Current.PreventSleepWhileDownloading;
        if (!enabled)
        {
            KeepAwakeStatusText = "未开启阻止休眠";
            KeepAwakeTooltip = "下载期间阻止电脑休眠已关闭（点击前往设置开启）";
        }
        else if (_powerService.IsKeepingAwake)
        {
            KeepAwakeStatusText = "阻止休眠中";
            KeepAwakeTooltip = $"正在阻止系统休眠（{_downloadingCount} 个下载中 · {_queuedWaitingCount} 个排队）\n点击前往设置";
        }
        else if (_seedingCount > 0)
        {
            KeepAwakeStatusText = "下载时阻止休眠";
            KeepAwakeTooltip = $"已开启下载期间阻止电脑休眠（当前仅 {_seedingCount} 个任务做种中，不阻止系统休眠）\n点击前往设置";
        }
        else
        {
            KeepAwakeStatusText = "下载时阻止休眠";
            KeepAwakeTooltip = "已开启下载期间阻止电脑休眠（当前无下载或排队任务，系统可正常休眠）\n点击前往设置";
        }
    }

    private void OnWindowVisibilityChanged(object? sender, bool visible)
    {
        if (visible)
        {
            _dispatcher?.TryEnqueue(() =>
            {
                if (_disposed) return;
                EngineStatus.FlushBufferedSamples();
            });
        }
    }

    private void OnActivationPayloadReceived(object? sender, IReadOnlyList<string> _)
    {
        var drained = _activationQueue.DrainPending();
        if (drained.Count > 0)
        {
            _dispatcher?.TryEnqueue(() => NewTaskRequested?.Invoke(this, drained));
        }
    }

    private async void OnAria2TaskEvent(object? sender, Aria2TaskEventArgs e)
    {
        if (_disposed || e.EventType is not (Aria2TaskEventType.Complete or Aria2TaskEventType.BtComplete or Aria2TaskEventType.Error))
            return;

        _dispatcher?.TryEnqueue(() =>
        {
            if (_disposed) return;
            if (SelectedSection == AppNavigationSection.Stopped)
            {
                _seenStoppedGids.Add(e.Gid);
                HasUnseenCompletedTasks = false;
            }
            else
            {
                _completedSinceLaunchGids.Add(e.Gid);
                if (!_seenStoppedGids.Contains(e.Gid))
                    HasUnseenCompletedTasks = true;
            }
        });

        try
        {
            var item = await _rpcClient.TellStatusAsync(e.Gid);
            var settings = _settingsStore.Current;
            if (e.EventType is Aria2TaskEventType.Complete or Aria2TaskEventType.BtComplete)
            {
                var path = item.Files.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f.Path))?.Path ?? item.Dir;
                _notificationService.NotifyDownloadCompleted(item.Title, path, settings);
            }
            else if (e.EventType == Aria2TaskEventType.Error)
            {
                _notificationService.NotifyDownloadFailed(item.Title, item.ErrorMessage, settings);
            }
        }
        catch
        {
        }
    }

    public void RequestNewTask(string? initialPayload = null)
    {
        var payloads = string.IsNullOrWhiteSpace(initialPayload) ? Array.Empty<string>() : new[] { initialPayload };
        NewTaskRequested?.Invoke(this, payloads);
    }

    public void NavigateTo(AppNavigationSection section) => NavigationRequested?.Invoke(this, section);

    [RelayCommand]
    private void TriggerNewTask() => RequestNewTask();

    [RelayCommand]
    private async Task PauseTaskAsync(TaskItemViewModel? task)
    {
        if (task is null || !_rpcClient.IsConnected) return;
        try { await _rpcClient.PauseAsync(task.Gid); }
        catch (Exception ex) { ShowBanner($"暂停失败：{ex.Message}", InfoBarSeverity.Error); }
    }

    [RelayCommand]
    private async Task ResumeTaskAsync(TaskItemViewModel? task)
    {
        if (task is null || !_rpcClient.IsConnected) return;
        try { await _rpcClient.UnpauseAsync(task.Gid); }
        catch (Exception ex) { ShowBanner($"继续失败：{ex.Message}", InfoBarSeverity.Error); }
    }

    [RelayCommand]
    public async Task RetryTaskAsync(TaskItemViewModel? task)
    {
        if (task is null || !_rpcClient.IsConnected || !task.CanRetry || string.IsNullOrWhiteSpace(task.PrimaryUri))
            return;

        try
        {
            IReadOnlyDictionary<string, string>? prevOpts = null;
            try { prevOpts = await _rpcClient.GetOptionAsync(task.Gid); } catch { }

            var addOpts = new AddTaskOptions
            {
                Dir = prevOpts is not null && prevOpts.TryGetValue("dir", out var d) ? d : task.Dir,
                Out = prevOpts is not null && prevOpts.TryGetValue("out", out var o) && !string.IsNullOrWhiteSpace(o) ? o : null,
                UserAgent = prevOpts is not null && prevOpts.TryGetValue("user-agent", out var ua) ? ua : null,
                Referer = prevOpts is not null && prevOpts.TryGetValue("referer", out var rf) ? rf : null,
                AllProxy = prevOpts is not null && prevOpts.TryGetValue("all-proxy", out var px) ? px : null,
                Split = prevOpts is not null && prevOpts.TryGetValue("split", out var sp) && int.TryParse(sp, out var spv) ? spv : null
            };
            await _rpcClient.AddUriAsync(new[] { task.PrimaryUri }, addOpts);

            if (_settingsStore.Current.RemoveOldAfterRetry)
            {
                try { await _rpcClient.RemoveDownloadResultAsync(task.Gid); } catch { }
            }
            ShowBanner($"已重新提交任务：{task.Title}", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowBanner($"重试失败：{ex.Message}", InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    public async Task RemoveTaskAsync(TaskItemViewModel? task)
    {
        if (task is null || !_rpcClient.IsConnected) return;
        await RemoveTasksAsync(new[] { task });
    }

    public async Task RemoveTasksAsync(IReadOnlyList<TaskItemViewModel> tasks)
    {
        if (tasks.Count == 0 || !_rpcClient.IsConnected) return;
        try
        {
            foreach (var task in tasks.ToArray())
            {
                if (task.Status is DownloadTaskStatus.Complete or DownloadTaskStatus.Error or DownloadTaskStatus.Removed)
                    await _rpcClient.RemoveDownloadResultAsync(task.Gid);
                else
                    await _rpcClient.RemoveAsync(task.Gid, force: true);

                if (ReferenceEquals(SelectedTask, task))
                {
                    SelectedTask = null;
                    IsDetailPaneOpen = false;
                }
            }
        }
        catch (Exception ex)
        {
            ShowBanner($"删除任务失败：{ex.Message}", InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    private async Task StartSelectedAsync()
    {
        if (!_rpcClient.IsConnected) return;
        var targets = _selectedTasks.Where(t => t.CanResume).ToArray();
        if (targets.Length == 0 && SelectedTask is { CanResume: true } single) targets = [single];
        foreach (var t in targets)
        {
            try { await _rpcClient.UnpauseAsync(t.Gid); }
            catch (Exception ex) { ShowBanner($"开始任务失败：{ex.Message}", InfoBarSeverity.Error); }
        }
    }

    [RelayCommand]
    private async Task PauseSelectedAsync()
    {
        if (!_rpcClient.IsConnected) return;
        var targets = _selectedTasks.Where(t => t.CanPause).ToArray();
        if (targets.Length == 0 && SelectedTask is { CanPause: true } single) targets = [single];
        foreach (var t in targets)
        {
            try { await _rpcClient.PauseAsync(t.Gid); }
            catch (Exception ex) { ShowBanner($"暂停任务失败：{ex.Message}", InfoBarSeverity.Error); }
        }
    }

    [RelayCommand]
    private async Task RetrySelectedAsync()
    {
        var targets = _selectedTasks.Where(t => t.CanRetry).ToArray();
        if (targets.Length == 0 && SelectedTask is { CanRetry: true } single) targets = [single];
        foreach (var t in targets)
            await RetryTaskAsync(t);
    }

    public async Task MoveTaskPositionAsync(TaskItemViewModel? task, int pos, string how)
    {
        if (task is null || !_rpcClient.IsConnected) return;
        try
        {
            await _rpcClient.ChangePositionAsync(task.Gid, pos, how);
        }
        catch (Exception ex)
        {
            ShowBanner($"调整队列位置失败：{ex.Message}", InfoBarSeverity.Warning);
        }
    }

    [RelayCommand]
    private void OpenTaskFolder(TaskItemViewModel? task)
    {
        if (task is null) return;
        try
        {
            if (!string.IsNullOrWhiteSpace(task.PrimaryFilePath) && File.Exists(task.PrimaryFilePath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{task.PrimaryFilePath}\"") { UseShellExecute = true });
            }
            else if (!string.IsNullOrWhiteSpace(task.Dir) && task.Dir != "—" && Directory.Exists(task.Dir))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{task.Dir}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            ShowBanner($"无法打开所在目录：{ex.Message}", InfoBarSeverity.Warning);
        }
    }

    [RelayCommand]
    public async Task PauseAllAsync()
    {
        if (!_rpcClient.IsConnected) return;
        try { await _rpcClient.PauseAllAsync(); }
        catch (Exception ex) { ShowBanner($"全部暂停失败：{ex.Message}", InfoBarSeverity.Error); }
    }

    [RelayCommand]
    public async Task ResumeAllAsync()
    {
        if (!_rpcClient.IsConnected) return;
        try { await _rpcClient.UnpauseAllAsync(); }
        catch (Exception ex) { ShowBanner($"全部开始失败：{ex.Message}", InfoBarSeverity.Error); }
    }

    [RelayCommand]
    private async Task PurgeStoppedAsync()
    {
        if (!_rpcClient.IsConnected) return;
        try
        {
            await _rpcClient.PurgeDownloadResultAsync();
            _stoppedTasks.Clear();
            _seenStoppedGids.Clear();
            _completedSinceLaunchGids.Clear();
            HasUnseenCompletedTasks = false;
            RefreshVisibleTasks();
        }
        catch (Exception ex)
        {
            ShowBanner($"清除已完成记录失败：{ex.Message}", InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    public void TogglePreventSleep()
    {
        var settings = _settingsStore.Current;
        settings.PreventSleepWhileDownloading = !settings.PreventSleepWhileDownloading;
        _powerService.UpdateDownloadActivity(_downloadingCount, _queuedWaitingCount, settings.PreventSleepWhileDownloading);
        IsKeepingAwake = _powerService.IsKeepingAwake;
        RefreshKeepAwakeDisplay();
        _ = _settingsStore.SaveAsync(settings);
    }

    [RelayCommand]
    private async Task ApplyQuickSpeedLimitAsync()
    {
        var dl = string.IsNullOrWhiteSpace(QuickMaxDownloadLimit) ? "0" : QuickMaxDownloadLimit.Trim();
        var ul = string.IsNullOrWhiteSpace(QuickMaxUploadLimit) ? "0" : QuickMaxUploadLimit.Trim();
        _settingsStore.Current.DefaultMaxDownloadLimit = dl;
        _settingsStore.Current.DefaultMaxUploadLimit = ul;
        await _settingsStore.SaveAsync(_settingsStore.Current);
        if (_rpcClient.IsConnected)
        {
            try
            {
                await _rpcClient.ChangeGlobalOptionAsync(new Dictionary<string, string>
                {
                    ["max-overall-download-limit"] = dl,
                    ["max-overall-upload-limit"] = ul
                });
                ShowBanner($"全局限速已应用（下载 {dl} / 上传 {ul}）。", InfoBarSeverity.Success);
            }
            catch (Exception ex)
            {
                ShowBanner($"应用全局限速失败：{ex.Message}", InfoBarSeverity.Error);
            }
        }
    }

    [RelayCommand]
    private void CloseDetailPane() => IsDetailPaneOpen = false;

    public void OpenTaskDetails(TaskItemViewModel? task)
    {
        if (task is null) return;
        SelectedTask = task;
        IsDetailPaneOpen = true;
    }

    // Detail Files quick-selection commands
    [RelayCommand]
    private void SelectAllDetailFiles()
    {
        foreach (var f in DetailFiles) f.IsSelected = true;
    }

    [RelayCommand]
    private void UnselectAllDetailFiles()
    {
        foreach (var f in DetailFiles) f.IsSelected = false;
    }

    [RelayCommand]
    private void InvertDetailFiles()
    {
        foreach (var f in DetailFiles) f.IsSelected = !f.IsSelected;
    }

    [RelayCommand]
    private void FilterDetailFilesByCategory(string category)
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
        foreach (var f in DetailFiles)
            f.IsSelected = set.Contains(f.Extension);
    }

    public void FilterDetailFilesByExtension(string extensionText)
    {
        var exts = extensionText
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.StartsWith('.') ? e.ToLowerInvariant() : "." + e.ToLowerInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (exts.Count == 0) return;
        foreach (var f in DetailFiles)
            f.IsSelected = exts.Contains(f.Extension);
    }

    [RelayCommand]
    private async Task ApplyFileSelectionAsync()
    {
        if (SelectedTask is not { } task || !_rpcClient.IsConnected) return;
        var indices = DetailFiles.Where(f => f.IsSelected).Select(f => f.Index).ToArray();
        if (indices.Length == 0)
        {
            ShowBanner("请至少保留一个选中的文件。", InfoBarSeverity.Warning);
            return;
        }
        try
        {
            await _rpcClient.ChangeOptionAsync(task.Gid, new Dictionary<string, string>
            {
                ["select-file"] = string.Join(",", indices)
            });
            ShowBanner("已应用文件选择。", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowBanner($"更新文件选择失败：{ex.Message}", InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    private async Task SaveTaskOptionsAsync()
    {
        if (SelectedTask is not { } task || !_rpcClient.IsConnected) return;
        try
        {
            var opts = new Dictionary<string, string>
            {
                ["max-download-limit"] = string.IsNullOrWhiteSpace(DetailMaxDownloadLimit) ? "0" : DetailMaxDownloadLimit.Trim(),
                ["max-upload-limit"] = string.IsNullOrWhiteSpace(DetailMaxUploadLimit) ? "0" : DetailMaxUploadLimit.Trim(),
                ["lowest-speed-limit"] = string.IsNullOrWhiteSpace(DetailLowestSpeedLimit) ? "0" : DetailLowestSpeedLimit.Trim(),
                ["bt-max-peers"] = string.IsNullOrWhiteSpace(DetailBtMaxPeers) ? "55" : DetailBtMaxPeers.Trim(),
                ["bt-request-peer-speed-limit"] = string.IsNullOrWhiteSpace(DetailBtRequestPeerSpeedLimit) ? "50K" : DetailBtRequestPeerSpeedLimit.Trim(),
                ["bt-remove-unselected-file"] = DetailBtRemoveUnselectedFile ? "true" : "false"
            };

            if (!string.IsNullOrWhiteSpace(DetailAllProxy)) opts["all-proxy"] = DetailAllProxy.Trim();
            if (!string.IsNullOrWhiteSpace(DetailReferer)) opts["referer"] = DetailReferer.Trim();
            if (!string.IsNullOrWhiteSpace(DetailUserAgent)) opts["user-agent"] = DetailUserAgent.Trim();

            if (task.Status != DownloadTaskStatus.Active)
            {
                if (!string.IsNullOrWhiteSpace(DetailDir) && DetailDir != "—")
                    opts["dir"] = DetailDir.Trim();
                opts["split"] = Math.Clamp((int)Math.Round(DetailSplit), 1, 128).ToString(CultureInfo.InvariantCulture);
                opts["max-connection-per-server"] = Math.Clamp((int)Math.Round(DetailMaxConnectionPerServer), 1, 128).ToString(CultureInfo.InvariantCulture);
                if (!string.IsNullOrWhiteSpace(DetailMinSplitSize))
                    opts["min-split-size"] = DetailMinSplitSize.Trim();
                if (!string.IsNullOrWhiteSpace(DetailSeedRatio))
                    opts["seed-ratio"] = DetailSeedRatio.Trim();
                if (!string.IsNullOrWhiteSpace(DetailSeedTime))
                    opts["seed-time"] = DetailSeedTime.Trim();
            }

            await _rpcClient.ChangeOptionAsync(task.Gid, opts);
            DetailOptionStatusMessage = "任务选项已应用。";
        }
        catch (Exception ex)
        {
            DetailOptionStatusMessage = $"应用失败：{ex.Message}";
        }
    }

    public void ShowBanner(string message, InfoBarSeverity severity)
    {
        BannerMessage = message;
        BannerSeverity = severity;
        IsBannerOpen = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _loopCts?.Cancel();
        _loopCts?.Dispose();
        _engineManager.StatusChanged -= OnEngineStatusChanged;
        _rpcClient.TaskEvent -= OnAria2TaskEvent;
        _powerService.KeepAwakeChanged -= OnKeepAwakeChanged;
        _settingsStore.SettingsChanged -= OnSettingsChanged;
        if (_windowController is not null)
            _windowController.WindowVisibilityForUiChanged -= OnWindowVisibilityChanged;
        _activationQueue.ActivationPayloadReceived -= OnActivationPayloadReceived;
    }
}
