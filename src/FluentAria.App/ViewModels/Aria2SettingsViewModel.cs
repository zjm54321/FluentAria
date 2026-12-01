using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAria.Core.Contracts;
using FluentAria.Core.Engine;
using FluentAria.Core.Models;

namespace FluentAria.App.ViewModels;

public sealed partial class Aria2SettingsViewModel : ObservableObject
{
    private readonly ISettingsStore _settingsStore;
    private readonly IAria2EngineManager _engineManager;
    private readonly IAria2RpcClient _rpcClient;

    [ObservableProperty] private string _downloadDirectory = string.Empty;
    [ObservableProperty] private double _defaultMaxConcurrentDownloads = 5;
    [ObservableProperty] private double _defaultSplit = 8;
    [ObservableProperty] private double _defaultMaxConnectionPerServer = 8;
    [ObservableProperty] private string _defaultMaxDownloadLimit = "0";
    [ObservableProperty] private string _defaultMaxUploadLimit = "0";
    [ObservableProperty] private double _btPort = 51413;
    [ObservableProperty] private bool _enableDht = true;
    [ObservableProperty] private string _seedRatio = "1.0";
    [ObservableProperty] private string _userAgent = string.Empty;
    [ObservableProperty] private string _proxyUrl = string.Empty;
    [ObservableProperty] private string _btTrackers = string.Empty;
    [ObservableProperty] private double _preferredRpcPort = 6800;
    [ObservableProperty] private bool _autoFallbackRpcPort = true;

    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _hasStatusMessage;
    [ObservableProperty] private bool _isStatusError;
    [ObservableProperty] private bool _hasLegacyDefaultConf;

    public string LegacyDefaultConfPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".aria2-next", "aria2.conf");

    public Aria2SettingsViewModel(
        ISettingsStore settingsStore,
        IAria2EngineManager engineManager,
        IAria2RpcClient rpcClient)
    {
        _settingsStore = settingsStore;
        _engineManager = engineManager;
        _rpcClient = rpcClient;

        HasLegacyDefaultConf = File.Exists(LegacyDefaultConfPath);
        LoadFromSettings(_settingsStore.Current);
    }

    public void LoadFromSettings(AppSettings s)
    {
        DownloadDirectory = s.DownloadDirectory;
        DefaultMaxConcurrentDownloads = Math.Clamp(s.DefaultMaxConcurrentDownloads, 1, 64);
        DefaultSplit = Math.Clamp(s.DefaultSplit, 1, 64);
        DefaultMaxConnectionPerServer = Math.Clamp(s.DefaultMaxConnectionPerServer, 1, 16);
        DefaultMaxDownloadLimit = s.DefaultMaxDownloadLimit;
        DefaultMaxUploadLimit = s.DefaultMaxUploadLimit;
        BtPort = Math.Clamp(s.BtPort, 1024, 65535);
        EnableDht = s.EnableDht;
        SeedRatio = s.SeedRatio;
        UserAgent = s.UserAgent;
        ProxyUrl = s.ProxyUrl;
        BtTrackers = s.BtTrackers;
        PreferredRpcPort = Math.Clamp(s.PreferredRpcPort, 1024, 65535);
        AutoFallbackRpcPort = s.AutoFallbackRpcPort;
    }

    public void ImportFromFile(string confPath)
    {
        try
        {
            if (!File.Exists(confPath))
            {
                ShowStatus($"找不到配置文件：{confPath}", isError: true);
                return;
            }

            var snapshot = CloneSettings(_settingsStore.Current);
            Aria2EngineManager.ImportLegacyConfig(confPath, snapshot);
            LoadFromSettings(snapshot);
            ShowStatus($"已从 {Path.GetFileName(confPath)} 导入配置，点击“应用并保存”即可生效。", isError: false);
        }
        catch (Exception ex)
        {
            ShowStatus($"导入配置失败：{ex.Message}", isError: true);
        }
    }

    [RelayCommand]
    private void ImportLegacyDefault() => ImportFromFile(LegacyDefaultConfPath);

    [RelayCommand]
    private async Task SaveAndApplyAsync()
    {
        if (IsSaving) return;
        IsSaving = true;
        try
        {
            var s = _settingsStore.Current;
            var needRestart =
                s.PreferredRpcPort != (int)Math.Round(PreferredRpcPort) ||
                s.AutoFallbackRpcPort != AutoFallbackRpcPort ||
                s.BtPort != (int)Math.Round(BtPort) ||
                s.EnableDht != EnableDht;

            s.DownloadDirectory = string.IsNullOrWhiteSpace(DownloadDirectory) ? s.DownloadDirectory : DownloadDirectory.Trim();
            s.DefaultMaxConcurrentDownloads = Math.Clamp((int)Math.Round(DefaultMaxConcurrentDownloads), 1, 64);
            s.DefaultSplit = Math.Clamp((int)Math.Round(DefaultSplit), 1, 64);
            s.DefaultMaxConnectionPerServer = Math.Clamp((int)Math.Round(DefaultMaxConnectionPerServer), 1, 16);
            s.DefaultMaxDownloadLimit = string.IsNullOrWhiteSpace(DefaultMaxDownloadLimit) ? "0" : DefaultMaxDownloadLimit.Trim();
            s.DefaultMaxUploadLimit = string.IsNullOrWhiteSpace(DefaultMaxUploadLimit) ? "0" : DefaultMaxUploadLimit.Trim();
            s.BtPort = Math.Clamp((int)Math.Round(BtPort), 1024, 65535);
            s.EnableDht = EnableDht;
            s.SeedRatio = string.IsNullOrWhiteSpace(SeedRatio) ? "1.0" : SeedRatio.Trim();
            s.UserAgent = UserAgent?.Trim() ?? string.Empty;
            s.ProxyUrl = ProxyUrl?.Trim() ?? string.Empty;
            s.BtTrackers = BtTrackers?.Trim() ?? string.Empty;
            s.PreferredRpcPort = Math.Clamp((int)Math.Round(PreferredRpcPort), 1024, 65535);
            s.AutoFallbackRpcPort = AutoFallbackRpcPort;

            await _settingsStore.SaveAsync(s);

            if (needRestart)
            {
                await _engineManager.RestartAsync(s);
                ShowStatus("已保存设置并重启 Aria2 引擎使端口 / DHT 变更生效。", isError: false);
            }
            else if (_rpcClient.IsConnected)
            {
                await _engineManager.ApplyGlobalOptionsAsync(s);
                ShowStatus("Aria2 全局配置已应用并保存。", isError: false);
            }
            else
            {
                ShowStatus("配置已保存，将在引擎启动后生效。", isError: false);
            }
        }
        catch (Exception ex)
        {
            ShowStatus($"保存或应用配置失败：{ex.Message}", isError: true);
        }
        finally
        {
            IsSaving = false;
        }
    }

    private void ShowStatus(string message, bool isError)
    {
        StatusMessage = message;
        IsStatusError = isError;
        HasStatusMessage = !string.IsNullOrWhiteSpace(message);
    }

    private static AppSettings CloneSettings(AppSettings source) => new()
    {
        DownloadDirectory = source.DownloadDirectory,
        PreferredRpcPort = source.PreferredRpcPort,
        AutoFallbackRpcPort = source.AutoFallbackRpcPort,
        RpcSecret = source.RpcSecret,
        MinimizeToTrayOnClose = source.MinimizeToTrayOnClose,
        StartMinimized = source.StartMinimized,
        LaunchAtStartup = source.LaunchAtStartup,
        TrimMemoryOnTrayHide = source.TrimMemoryOnTrayHide,
        PreventSleepWhileDownloading = source.PreventSleepWhileDownloading,
        EnableToastNotifications = source.EnableToastNotifications,
        EnableCompletionSound = source.EnableCompletionSound,
        CompletionSoundMode = source.CompletionSoundMode,
        CustomSoundPath = source.CustomSoundPath,
        AutoCheckEngineUpdates = source.AutoCheckEngineUpdates,
        AssociateTorrentFiles = source.AssociateTorrentFiles,
        AssociateMagnetLinks = source.AssociateMagnetLinks,
        AssociateEd2kLinks = source.AssociateEd2kLinks,
        Theme = source.Theme,
        ReduceMotion = source.ReduceMotion,
        DefaultMaxConcurrentDownloads = source.DefaultMaxConcurrentDownloads,
        DefaultSplit = source.DefaultSplit,
        DefaultMaxConnectionPerServer = source.DefaultMaxConnectionPerServer,
        DefaultMaxDownloadLimit = source.DefaultMaxDownloadLimit,
        DefaultMaxUploadLimit = source.DefaultMaxUploadLimit,
        SeedRatio = source.SeedRatio,
        BtPort = source.BtPort,
        EnableDht = source.EnableDht,
        UserAgent = source.UserAgent,
        ProxyUrl = source.ProxyUrl,
        BtTrackers = source.BtTrackers,
        WindowWidth = source.WindowWidth,
        WindowHeight = source.WindowHeight
    };
}
