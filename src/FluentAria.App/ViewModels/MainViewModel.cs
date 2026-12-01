using System.Collections.ObjectModel;
using System.Diagnostics;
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
    Aria2Settings,
    AppSettings
}

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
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

    private readonly List<TaskItemViewModel> _activeTasks = [];
    private readonly List<TaskItemViewModel> _waitingTasks = [];
    private readonly List<TaskItemViewModel> _stoppedTasks = [];
    private readonly Dictionary<string, TaskItemViewModel> _taskCache = new(StringComparer.Ordinal);

    [ObservableProperty] private AppNavigationSection _selectedSection = AppNavigationSection.Downloading;
    [ObservableProperty] private string _searchQuery = string.Empty;

    [ObservableProperty] private string _globalDownloadSpeedText = "↓ 0 B/s";
    [ObservableProperty] private string _globalUploadSpeedText = "↑ 0 B/s";
    [ObservableProperty] private bool _isKeepingAwake;
    [ObservableProperty] private string _enginePillText = "正在初始化…";
    [ObservableProperty] private BadgeTone _enginePillTone = BadgeTone.Caution;

    [ObservableProperty] private int _activeBadgeCount;
    [ObservableProperty] private int _waitingBadgeCount;
    [ObservableProperty] private int _stoppedBadgeCount;
    [ObservableProperty] private bool _isStoppedSection;
    [ObservableProperty] private bool _isTaskListEmpty = true;
    [ObservableProperty] private string _emptyStateTitle = "暂无下载任务";
    [ObservableProperty] private string _emptyStateDescription = "点击右上角或工具栏的“新建任务”，支持 HTTP / HTTPS / Magnet / ED2K 与 BT 种子。";

    [ObservableProperty] private TaskItemViewModel? _selectedTask;
    [ObservableProperty] private bool _isDetailPaneOpen;
    [ObservableProperty] private int _selectedDetailTabIndex;
    [ObservableProperty] private bool _detailHasFiles;
    [ObservableProperty] private bool _detailIsBitTorrent;
    [ObservableProperty] private string _detailMaxDownloadLimit = "0";
    [ObservableProperty] private double _detailSplit = 8;
    [ObservableProperty] private string _detailOptionStatusMessage = string.Empty;

    [ObservableProperty] private bool _isBannerOpen;
    [ObservableProperty] private string _bannerMessage = string.Empty;
    [ObservableProperty] private InfoBarSeverity _bannerSeverity = InfoBarSeverity.Informational;

    public ObservableCollection<TaskItemViewModel> VisibleTasks { get; } = [];
    public ObservableCollection<TaskDetailFileViewModel> DetailFiles { get; } = [];
    public ObservableCollection<TaskDetailConnectionViewModel> DetailConnections { get; } = [];

    public EngineStatusViewModel EngineStatus { get; }
    public Aria2SettingsViewModel Aria2Settings { get; }
    public AppSettingsViewModel AppSettings { get; }

    public event EventHandler<IReadOnlyList<string>>? NewTaskDialogRequested;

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

        IsKeepingAwake = _powerService.IsKeepingAwake;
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
        _windowController.WindowVisibilityForUiChanged += OnWindowVisibilityChanged;
        _activationQueue.ActivationPayloadReceived += OnActivationPayloadReceived;

        _loopCts = new CancellationTokenSource();
        _ = RunPollingLoopAsync(_loopCts.Token);

        var initialPayloads = _activationQueue.DrainPending();
        if (initialPayloads.Count > 0)
        {
            NewTaskDialogRequested?.Invoke(this, initialPayloads);
        }

        await StartEngineAndAutoCheckAsync();
    }

    private async Task StartEngineAndAutoCheckAsync()
    {
        var ok = await _engineManager.EnsureAndStartAsync(_settingsStore.Current);
        if (ok)
        {
            await EngineStatus.RefreshVersionDetailsAsync();
            if (_settingsStore.Current.AutoCheckEngineUpdates)
            {
                _ = EngineStatus.CheckUpdateAsync();
            }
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
                await Task.Delay(isVisible ? 1000 : 2500, token);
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
        var hasActive = stat.NumActive > 0;
        _powerService.UpdateDownloadActivity(hasActive, _settingsStore.Current.PreventSleepWhileDownloading);
        _trayService.UpdateStatus(stat, _powerService.IsKeepingAwake);

        IReadOnlyList<Aria2TaskItem> activeItems = [];
        IReadOnlyList<Aria2TaskItem> waitingItems = [];
        IReadOnlyList<Aria2TaskItem> stoppedItems = [];

        if (isVisible)
        {
            activeItems = await _rpcClient.TellActiveAsync(token);
            waitingItems = await _rpcClient.TellWaitingAsync(0, 200, token);
            stoppedItems = await _rpcClient.TellStoppedAsync(0, 200, token);
        }
        else if (hasActive)
        {
            // Minimal query when hidden only to drive Windows Taskbar progress cleanly
            activeItems = await _rpcClient.TellActiveAsync(token);
        }

        UpdateTaskbarProgress(stat, activeItems);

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

                EngineStatus.UpdateStats(stat, isVisible);

                if (isVisible)
                {
                    ReconcileLists(activeItems, waitingItems, stoppedItems);
                    RefreshVisibleTasks();
                }
            });
        }

        if (isVisible && IsDetailPaneOpen && SelectedTask is { } selected)
        {
            await RefreshSelectedTaskDetailsAsync(selected, token);
        }
    }

    private void UpdateTaskbarProgress(Aria2GlobalStat stat, IReadOnlyList<Aria2TaskItem> activeItems)
    {
        if (stat.NumActive == 0)
        {
            _taskbarService.UpdateProgress(TaskbarProgressState.None, 0, 0);
            return;
        }

        ulong total = 0;
        ulong completed = 0;
        foreach (var item in activeItems)
        {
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
    }

    private void RefreshVisibleTasks()
    {
        var source = SelectedSection switch
        {
            AppNavigationSection.Downloading => _activeTasks,
            AppNavigationSection.Waiting => _waitingTasks,
            AppNavigationSection.Stopped => _stoppedTasks,
            _ => _activeTasks
        };

        var query = SearchQuery.Trim();
        var filtered = string.IsNullOrEmpty(query)
            ? source
            : source.Where(t =>
                t.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                t.Gid.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        // Sync VisibleTasks in-place so ListView selection & scroll position don't jump
        var desiredGids = filtered.Select(x => x.Gid).ToHashSet(StringComparer.Ordinal);
        for (int i = VisibleTasks.Count - 1; i >= 0; i--)
        {
            if (!desiredGids.Contains(VisibleTasks[i].Gid))
            {
                VisibleTasks.RemoveAt(i);
            }
        }

        for (int i = 0; i < filtered.Count; i++)
        {
            var item = filtered[i];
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
            AppNavigationSection.Stopped => ("没有已完成或停止的任务", "已完成或失败的任务会保留在此列表中，方便打开目录或清理记录。"),
            _ => ("暂无正在下载的任务", "点击“新建任务”添加下载链接或 BT 种子文件。")
        };
    }

    private async Task RefreshSelectedTaskDetailsAsync(TaskItemViewModel task, CancellationToken token)
    {
        try
        {
            var tab = SelectedDetailTabIndex;
            if (tab == 1)
            {
                var files = await _rpcClient.GetFilesAsync(task.Gid, token);
                _dispatcher?.TryEnqueue(() =>
                {
                    if (SelectedTask?.Gid != task.Gid) return;
                    DetailIsBitTorrent = task.IsBitTorrent;
                    DetailHasFiles = files.Count > 0;

                    if (DetailFiles.Count == files.Count)
                    {
                        for (int i = 0; i < files.Count; i++)
                        {
                            if (DetailFiles[i].Index == files[i].Index)
                            {
                                // Preserve pending checkbox edits for BT tasks unless first load
                                var wasSelected = DetailFiles[i].IsSelected;
                                DetailFiles[i].UpdateFrom(files[i]);
                                if (task.IsBitTorrent) DetailFiles[i].IsSelected = wasSelected;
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
            else if (tab == 2)
            {
                var rows = new List<TaskDetailConnectionViewModel>();
                if (task.IsBitTorrent && task.Status == DownloadTaskStatus.Active)
                {
                    var peers = await _rpcClient.GetPeersAsync(task.Gid, token);
                    foreach (var p in peers)
                    {
                        rows.Add(new TaskDetailConnectionViewModel
                        {
                            Endpoint = $"{p.Ip}:{p.Port}",
                            ClientOrSource = string.IsNullOrWhiteSpace(p.ClientName) ? "未知 BT 客户端" : p.ClientName!,
                            SpeedText = $"↓ {FormatHelpers.FormatSpeed(p.DownloadSpeed)} · ↑ {FormatHelpers.FormatSpeed(p.UploadSpeed)}",
                            RoleLabel = p.Seeder ? "做种" : "对等节点",
                            RoleTone = p.Seeder ? BadgeTone.Success : BadgeTone.Attention
                        });
                    }
                }
                else if (task.Status == DownloadTaskStatus.Active)
                {
                    var groups = await _rpcClient.GetServersAsync(task.Gid, token);
                    foreach (var g in groups)
                    {
                        foreach (var s in g.Servers)
                        {
                            rows.Add(new TaskDetailConnectionViewModel
                            {
                                Endpoint = s.CurrentUri,
                                ClientOrSource = s.Uri,
                                SpeedText = $"↓ {FormatHelpers.FormatSpeed(s.DownloadSpeed)}",
                                RoleLabel = "HTTP/镜像",
                                RoleTone = BadgeTone.Attention
                            });
                        }
                    }
                }

                _dispatcher?.TryEnqueue(() =>
                {
                    if (SelectedTask?.Gid != task.Gid) return;
                    DetailConnections.Clear();
                    foreach (var r in rows) DetailConnections.Add(r);
                });
            }
            else if (tab == 3 && _lastDetailOptionsGid != task.Gid)
            {
                var opts = await _rpcClient.GetOptionAsync(task.Gid, token);
                _dispatcher?.TryEnqueue(() =>
                {
                    if (SelectedTask?.Gid != task.Gid) return;
                    _lastDetailOptionsGid = task.Gid;
                    DetailMaxDownloadLimit = opts.TryGetValue("max-download-limit", out var lim) ? lim : "0";
                    DetailSplit = opts.TryGetValue("split", out var sp) && int.TryParse(sp, out var val)
                        ? Math.Clamp(val, 1, 64) : 8;
                    DetailOptionStatusMessage = string.Empty;
                });
            }
        }
        catch
        {
        }
    }

    partial void OnSelectedSectionChanged(AppNavigationSection value)
    {
        IsStoppedSection = value == AppNavigationSection.Stopped;
        if (value is AppNavigationSection.Downloading or AppNavigationSection.Waiting or AppNavigationSection.Stopped)
        {
            RefreshVisibleTasks();
        }
    }

    partial void OnSearchQueryChanged(string value) => RefreshVisibleTasks();

    partial void OnSelectedTaskChanged(TaskItemViewModel? value)
    {
        _lastDetailOptionsGid = null;
        DetailFiles.Clear();
        DetailConnections.Clear();
        DetailOptionStatusMessage = string.Empty;
        if (value is not null)
        {
            IsDetailPaneOpen = true;
            _ = RefreshSelectedTaskDetailsAsync(value, CancellationToken.None);
        }
    }

    partial void OnSelectedDetailTabIndexChanged(int value)
    {
        if (SelectedTask is { } task)
        {
            _ = RefreshSelectedTaskDetailsAsync(task, CancellationToken.None);
        }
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
            if (!_disposed) IsKeepingAwake = keepingAwake;
        });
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
            _dispatcher?.TryEnqueue(() => NewTaskDialogRequested?.Invoke(this, drained));
        }
    }

    private async void OnAria2TaskEvent(object? sender, Aria2TaskEventArgs e)
    {
        if (_disposed || e.EventType is not (Aria2TaskEventType.Complete or Aria2TaskEventType.BtComplete or Aria2TaskEventType.Error))
            return;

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
        var payloads = string.IsNullOrWhiteSpace(initialPayload) ? Array.Empty<string>() : [initialPayload];
        NewTaskDialogRequested?.Invoke(this, payloads);
    }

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
    private async Task RemoveTaskAsync(TaskItemViewModel? task)
    {
        if (task is null || !_rpcClient.IsConnected) return;
        try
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
        catch (Exception ex)
        {
            ShowBanner($"删除任务失败：{ex.Message}", InfoBarSeverity.Error);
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
            else if (!string.IsNullOrWhiteSpace(task.Dir) && Directory.Exists(task.Dir))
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
    private Task StartSelectedAsync() => ResumeTaskAsync(SelectedTask);

    [RelayCommand]
    private Task PauseSelectedAsync() => PauseTaskAsync(SelectedTask);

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
        _powerService.UpdateDownloadActivity(ActiveBadgeCount > 0, settings.PreventSleepWhileDownloading);
        _ = _settingsStore.SaveAsync(settings);
    }

    [RelayCommand]
    private void CloseDetailPane() => IsDetailPaneOpen = false;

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
            ShowBanner("已应用 BT 文件选择。", InfoBarSeverity.Success);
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
                ["max-download-limit"] = string.IsNullOrWhiteSpace(DetailMaxDownloadLimit) ? "0" : DetailMaxDownloadLimit.Trim()
            };
            if (task.Status != DownloadTaskStatus.Active)
            {
                opts["split"] = Math.Clamp((int)Math.Round(DetailSplit), 1, 64).ToString();
            }
            await _rpcClient.ChangeOptionAsync(task.Gid, opts);
            DetailOptionStatusMessage = "任务选项已应用。";
        }
        catch (Exception ex)
        {
            DetailOptionStatusMessage = $"应用失败：{ex.Message}";
        }
    }

    private void ShowBanner(string message, InfoBarSeverity severity)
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
        if (_windowController is not null)
            _windowController.WindowVisibilityForUiChanged -= OnWindowVisibilityChanged;
        _activationQueue.ActivationPayloadReceived -= OnActivationPayloadReceived;
    }
}
