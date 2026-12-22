using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAria.App.Controls;
using FluentAria.Core.Contracts;
using FluentAria.Core.Formatting;
using FluentAria.Core.Models;
using LiveChartsCore;
using LiveChartsCore.Kernel.Sketches;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace FluentAria.App.ViewModels;

public sealed partial class EngineStatusViewModel : ObservableObject
{
    private const int HistoryCapacity = 60;

    private readonly IAria2EngineManager _engineManager;
    private readonly IAria2RpcClient _rpcClient;
    private readonly IAria2ReleaseUpdater _releaseUpdater;
    private readonly ISettingsStore _settingsStore;
    private readonly SemaphoreSlim _updateGate = new(1, 1);

    private readonly ObservableCollection<double> _downloadSeriesValues = [];
    private readonly ObservableCollection<double> _uploadSeriesValues = [];
    private readonly Queue<(double Down, double Up)> _pendingBuffer = new(HistoryCapacity);
    private EngineReleaseInfo? _latestRelease;
    private EngineReleaseInfo? _pendingAutoInstallRelease;
    private string _cachedFeatures = "—";

    [ObservableProperty] private EngineLifecycleState _lifecycleState = EngineLifecycleState.Stopped;
    [ObservableProperty] private string _engineStateLabel = "未启动";
    [ObservableProperty] private BadgeTone _engineStateTone = BadgeTone.Neutral;
    [ObservableProperty] private string _productName = "aria2-next";
    [ObservableProperty] private string _engineVersion = "—";
    [ObservableProperty] private string _installedVersionDisplay = "未检测";
    [ObservableProperty] private string _latestVersionDisplay = "未检查";
    [ObservableProperty] private string _updateButtonLabel = "更新到最新版";
    [ObservableProperty] private string _rpcPortText = "—";
    [ObservableProperty] private string _enabledFeaturesText = "—";
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _isEngineRunning;

    [ObservableProperty] private string _globalDownloadSpeedText = "0 B/s";
    [ObservableProperty] private string _globalUploadSpeedText = "0 B/s";
    [ObservableProperty] private int _activeCount;
    [ObservableProperty] private int _waitingCount;
    [ObservableProperty] private int _stoppedCount;
    public int DownloadingCount { get; private set; }
    public int QueuedWaitingCount { get; private set; }

    [ObservableProperty] private bool _isCheckingUpdate;
    [ObservableProperty] private bool _isInstallingUpdate;
    [ObservableProperty] private double _updateProgress;
    [ObservableProperty] private bool _hasUpdateAvailable;
    [ObservableProperty] private string _latestReleaseVersion = string.Empty;
    [ObservableProperty] private string _lastUpdateCheckText = "尚未检查";
    [ObservableProperty] private string _updateStatusMessage = "点击“检查更新”获取 GitHub 最新发行版";

    public ISeries[] Series { get; }
    public ICartesianAxis[] XAxes { get; }
    public ICartesianAxis[] YAxes { get; }

    public EngineStatusViewModel(
        IAria2EngineManager engineManager,
        IAria2RpcClient rpcClient,
        IAria2ReleaseUpdater releaseUpdater,
        ISettingsStore settingsStore)
    {
        _engineManager = engineManager;
        _rpcClient = rpcClient;
        _releaseUpdater = releaseUpdater;
        _settingsStore = settingsStore;
        LastUpdateCheckText = settingsStore.Current.LastEngineUpdateCheckUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "尚未检查";

        for (int i = 0; i < HistoryCapacity; i++)
        {
            _downloadSeriesValues.Add(0);
            _uploadSeriesValues.Add(0);
        }

        var downStroke = new SKColor(0x00, 0x78, 0xD4);
        var upStroke = new SKColor(0x10, 0x89, 0x3E);

        Series =
        [
            new LineSeries<double>
            {
                Name = "下载速度",
                Values = _downloadSeriesValues,
                GeometrySize = 0,
                LineSmoothness = 0.35,
                Stroke = new SolidColorPaint(downStroke, 2.5f),
                Fill = new LinearGradientPaint(
                    [downStroke.WithAlpha(72), downStroke.WithAlpha(4)],
                    new SKPoint(0.5f, 0f),
                    new SKPoint(0.5f, 1f)),
                AnimationsSpeed = TimeSpan.FromMilliseconds(180)
            },
            new LineSeries<double>
            {
                Name = "上传速度",
                Values = _uploadSeriesValues,
                GeometrySize = 0,
                LineSmoothness = 0.35,
                Stroke = new SolidColorPaint(upStroke, 2.0f),
                Fill = new LinearGradientPaint(
                    [upStroke.WithAlpha(48), upStroke.WithAlpha(2)],
                    new SKPoint(0.5f, 0f),
                    new SKPoint(0.5f, 1f)),
                AnimationsSpeed = TimeSpan.FromMilliseconds(180)
            }
        ];

        XAxes =
        [
            new Axis
            {
                IsVisible = false,
                ShowSeparatorLines = false
            }
        ];

        YAxes =
        [
            new Axis
            {
                MinLimit = 0,
                TextSize = 11,
                LabelsPaint = new SolidColorPaint(new SKColor(140, 140, 140)),
                SeparatorsPaint = new SolidColorPaint(new SKColor(128, 128, 128, 36)),
                Labeler = value => FormatHelpers.FormatSpeed((long)Math.Max(0, value))
            }
        ];

        ApplyEngineStatus(engineManager.Status);
    }

    public void ApplyEngineStatus(EngineStatus status)
    {
        LifecycleState = status.State;
        IsEngineRunning = status.State == EngineLifecycleState.Running;
        ProductName = string.IsNullOrWhiteSpace(status.Product) ? "aria2-next" : status.Product!;
        EngineVersion = string.IsNullOrWhiteSpace(status.Version) ? "—" : status.Version!;
        if (!string.IsNullOrWhiteSpace(status.Version))
            InstalledVersionDisplay = FormatVersionTag(status.Version);
        RpcPortText = status.RpcPort > 0 ? status.RpcPort.ToString() : "—";
        StatusMessage = status.Message ?? string.Empty;

        (EngineStateLabel, EngineStateTone) = status.State switch
        {
            EngineLifecycleState.Running => ("运行中", BadgeTone.Success),
            EngineLifecycleState.Starting => ("正在启动", BadgeTone.Caution),
            EngineLifecycleState.Provisioning => ("准备引擎", BadgeTone.Caution),
            EngineLifecycleState.Error => ("异常", BadgeTone.Critical),
            _ => ("已停止", BadgeTone.Neutral)
        };
    }

    public async Task RefreshVersionDetailsAsync()
    {
        if (!_rpcClient.IsConnected) return;
        try
        {
            var ver = await _rpcClient.GetVersionAsync();
            ProductName = string.IsNullOrWhiteSpace(ver.Product) ? "aria2-next" : ver.Product;
            EngineVersion = ver.Version;
            InstalledVersionDisplay = FormatVersionTag(ver.Version);
            _cachedFeatures = ver.EnabledFeatures.Count > 0 ? string.Join(" · ", ver.EnabledFeatures) : "—";
            EnabledFeaturesText = _cachedFeatures;
        }
        catch
        {
        }
    }

    public void UpdateStats(Aria2GlobalStat stat, DownloadActivitySummary activity, bool updateChartVisuals)
    {
        GlobalDownloadSpeedText = FormatHelpers.FormatSpeed(stat.DownloadSpeed);
        GlobalUploadSpeedText = FormatHelpers.FormatSpeed(stat.UploadSpeed);
        ActiveCount = stat.NumActive;
        WaitingCount = stat.NumWaiting;
        StoppedCount = stat.NumStopped;
        DownloadingCount = activity.DownloadingCount;
        QueuedWaitingCount = activity.QueuedWaitingCount;

        if (updateChartVisuals)
        {
            FlushBufferedSamples();
            AppendChartPoint(stat.DownloadSpeed, stat.UploadSpeed);
        }
        else
        {
            if (_pendingBuffer.Count >= HistoryCapacity) _pendingBuffer.Dequeue();
            _pendingBuffer.Enqueue((stat.DownloadSpeed, stat.UploadSpeed));
        }
    }

    public void FlushBufferedSamples()
    {
        while (_pendingBuffer.Count > 0)
        {
            var (down, up) = _pendingBuffer.Dequeue();
            AppendChartPoint(down, up);
        }
    }

    private void AppendChartPoint(double down, double up)
    {
        _downloadSeriesValues.Add(down);
        if (_downloadSeriesValues.Count > HistoryCapacity) _downloadSeriesValues.RemoveAt(0);

        _uploadSeriesValues.Add(up);
        if (_uploadSeriesValues.Count > HistoryCapacity) _uploadSeriesValues.RemoveAt(0);
    }

    [RelayCommand]
    private async Task StartEngineAsync()
    {
        await _engineManager.EnsureAndStartAsync(_settingsStore.Current);
        await RefreshVersionDetailsAsync();
    }

    [RelayCommand]
    private async Task RestartEngineAsync()
    {
        await _engineManager.RestartAsync(_settingsStore.Current);
        await RefreshVersionDetailsAsync();
    }

    [RelayCommand]
    public Task CheckUpdateAsync() => CheckUpdateInternalAsync(autoInstall: false, canInstallNow: null);

    public Task CheckForScheduledUpdateAsync(bool autoInstall, Func<bool> canInstallNow)
        => CheckUpdateInternalAsync(autoInstall, canInstallNow);

    private async Task CheckUpdateInternalAsync(bool autoInstall, Func<bool>? canInstallNow)
    {
        if (!await _updateGate.WaitAsync(0)) return;
        try
        {
            IsCheckingUpdate = true;
            UpdateStatusMessage = "正在查询 GitHub 最新 aria2-next 发行版…";
            var shouldAutoInstall = false;
            try
            {
                var installed = await _releaseUpdater.GetInstalledVersionAsync(_engineManager.EngineExecutablePath);
                if (string.IsNullOrWhiteSpace(installed) && EngineVersion != "—")
                    installed = EngineVersion;

                InstalledVersionDisplay = string.IsNullOrWhiteSpace(installed) ? "未安装" : FormatVersionTag(installed);

                var release = await _releaseUpdater.CheckLatestReleaseAsync();
                if (release is null)
                {
                    HasUpdateAvailable = false;
                    LatestVersionDisplay = "获取失败";
                    UpdateStatusMessage = "未能获取 GitHub 发行版信息。";
                    return;
                }

                _latestRelease = release;
                LatestReleaseVersion = release.Version;
                LatestVersionDisplay = FormatVersionTag(release.Version);

                if (_releaseUpdater.IsUpdateAvailable(installed, release.Version))
                {
                    HasUpdateAvailable = true;
                    UpdateButtonLabel = $"立即更新到 {LatestVersionDisplay}";
                    UpdateStatusMessage = $"发现新版本 {LatestVersionDisplay}（当前已安装 {InstalledVersionDisplay}）";
                    shouldAutoInstall = autoInstall;
                }
                else
                {
                    _pendingAutoInstallRelease = null;
                    HasUpdateAvailable = false;
                    LatestVersionDisplay = $"{FormatVersionTag(release.Version)}（已是最新）";
                    UpdateStatusMessage = $"当前已安装：{InstalledVersionDisplay}，已是最新版本。";
                }
            }
            catch (Exception ex)
            {
                HasUpdateAvailable = false;
                UpdateStatusMessage = $"检查更新失败：{ex.Message}";
            }
            finally
            {
                _settingsStore.Current.LastEngineUpdateCheckUtc = DateTimeOffset.UtcNow;
                LastUpdateCheckText = _settingsStore.Current.LastEngineUpdateCheckUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "尚未检查";
                try
                {
                    await _settingsStore.SaveAsync(_settingsStore.Current);
                }
                catch (Exception ex)
                {
                    UpdateStatusMessage += $"（检查时间保存失败：{ex.Message}）";
                }
                IsCheckingUpdate = false;
            }

            if (shouldAutoInstall && _settingsStore.Current.AutoCheckEngineUpdates && _settingsStore.Current.AutoInstallEngineUpdates)
            {
                if (await CanAutoInstallAsync(canInstallNow))
                {
                    _pendingAutoInstallRelease = null;
                    await InstallUpdateInternalAsync();
                }
                else
                {
                    _pendingAutoInstallRelease = _latestRelease;
                    UpdateStatusMessage = $"已发现新版 {LatestVersionDisplay}，将在下载完成后自动更新";
                }
            }
        }
        finally
        {
            _updateGate.Release();
        }
    }

    public async Task TryInstallPendingUpdateAsync(int activeCount)
    {
        if (_pendingAutoInstallRelease is null || activeCount != 0 || IsInstallingUpdate) return;
        if (!await _updateGate.WaitAsync(0)) return;
        try
        {
            if (_pendingAutoInstallRelease is null) return;
            if (!_settingsStore.Current.AutoCheckEngineUpdates || !_settingsStore.Current.AutoInstallEngineUpdates)
            {
                _pendingAutoInstallRelease = null;
                return;
            }
            if (!await CanAutoInstallAsync(() => activeCount == 0)) return;

            _latestRelease = _pendingAutoInstallRelease;
            _pendingAutoInstallRelease = null;
            await InstallUpdateInternalAsync();
        }
        finally
        {
            _updateGate.Release();
        }
    }

    private async Task<bool> CanAutoInstallAsync(Func<bool>? canInstallNow)
    {
        if (canInstallNow?.Invoke() != true || !_rpcClient.IsConnected) return false;
        try
        {
            // Startup badges may not yet reflect downloads restored from the engine session.
            // Pure seeding tasks resume automatically from aria2.session and should not block engine updates.
            var stat = await _rpcClient.GetGlobalStatAsync();
            if (stat.NumActive > 0)
            {
                var active = await _rpcClient.TellActiveAsync();
                if (active.Any(static item => item.Status == DownloadTaskStatus.Active && !item.IsSeeding))
                    return false;
            }
            return canInstallNow();
        }
        catch
        {
            return false;
        }
    }

    [RelayCommand]
    public async Task InstallUpdateAsync()
    {
        if (!await _updateGate.WaitAsync(0)) return;
        try
        {
            _pendingAutoInstallRelease = null;
            await InstallUpdateInternalAsync();
        }
        finally
        {
            _updateGate.Release();
        }
    }

    private async Task InstallUpdateInternalAsync()
    {
        if (_latestRelease is null || IsInstallingUpdate) return;
        IsInstallingUpdate = true;
        UpdateProgress = 0;
        var targetTag = FormatVersionTag(_latestRelease.Version);
        UpdateStatusMessage = $"正在下载并校验 {targetTag} (SHA-256)…";
        try
        {
            await _engineManager.StopAsync();
            var progress = new Progress<double>(ratio => UpdateProgress = Math.Clamp(ratio * 100.0, 0, 100));
            await _releaseUpdater.DownloadAndInstallAsync(_latestRelease, _engineManager.EngineExecutablePath, progress);
            var restarted = await _engineManager.EnsureAndStartAsync(_settingsStore.Current);
            await RefreshVersionDetailsAsync();
            HasUpdateAvailable = false;
            InstalledVersionDisplay = targetTag;
            LatestVersionDisplay = $"{targetTag}（已是最新）";
            UpdateStatusMessage = restarted
                ? $"已更新到 {targetTag} 并完成 SHA-256 校验，引擎已重新启动。"
                : $"已更新到 {targetTag} 并完成 SHA-256 校验，但引擎未能重新启动：{_engineManager.Status.Message}";
        }
        catch (Exception ex)
        {
            UpdateStatusMessage = $"更新引擎失败：{ex.Message}";
            try
            {
                if (!await _engineManager.EnsureAndStartAsync(_settingsStore.Current))
                    UpdateStatusMessage += $"；引擎未能重新启动：{_engineManager.Status.Message}";
            }
            catch (Exception restartException)
            {
                UpdateStatusMessage += $"；重新启动失败：{restartException.Message}";
            }
        }
        finally
        {
            IsInstallingUpdate = false;
        }
    }

    private static string FormatVersionTag(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return "未知";
        var trimmed = version.Trim();
        return trimmed.StartsWith('v') || trimmed.StartsWith('V')
            ? "v" + trimmed[1..]
            : "v" + trimmed;
    }
}
