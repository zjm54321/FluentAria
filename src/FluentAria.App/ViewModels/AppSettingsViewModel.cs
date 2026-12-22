using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAria.App.Contracts;
using FluentAria.Core.Contracts;
using FluentAria.Core.Models;

namespace FluentAria.App.ViewModels;

public sealed partial class AppSettingsViewModel : ObservableObject
{
    private readonly ISettingsStore _settingsStore;
    private readonly IAppThemeService _themeService;
    private readonly IStartupService _startupService;
    private readonly IFileProtocolAssociationService _associationService;
    private readonly INotificationAndSoundService _notificationService;
    private readonly IPowerManagementService _powerService;
    private readonly IAria2EngineManager _engineManager;
    private bool _loading;
    private int _requestedCategoryIndex = -1;

    [ObservableProperty] private int _selectedThemeIndex;
    [ObservableProperty] private bool _reduceMotion;
    [ObservableProperty] private double _pieceMapDisplayThreshold = 10240;

    [ObservableProperty] private int _selectedTaskDisplayOrderIndex;
    [ObservableProperty] private int _selectedTaskRefreshIntervalIndex = 1;
    [ObservableProperty] private bool _navigateToDownloadingAfterCreate = true;
    [ObservableProperty] private bool _confirmTaskRemoval = true;
    [ObservableProperty] private bool _removeOldAfterRetry = true;
    [ObservableProperty] private bool _copyWithFieldNamePrefix;

    [ObservableProperty] private bool _minimizeToTrayOnClose = true;
    [ObservableProperty] private bool _launchAtStartup;
    [ObservableProperty] private bool _startMinimized;
    [ObservableProperty] private bool _trimMemoryOnTrayHide = true;

    [ObservableProperty] private bool _preventSleepWhileDownloading = true;
    [ObservableProperty] private string _keepAwakeStatusNote = "待命中";
    [ObservableProperty] private bool _enableToastNotifications = true;
    [ObservableProperty] private bool _enableCompletionSound = true;
    [ObservableProperty] private int _selectedSoundModeIndex;
    [ObservableProperty] private string _customSoundPath = string.Empty;
    [ObservableProperty] private string _customSoundDisplay = "未选择自定义音频";
    [ObservableProperty] private bool _isCustomSoundMode;

    [ObservableProperty] private bool _associateTorrentFiles;
    [ObservableProperty] private bool _associateMagnetLinks;
    [ObservableProperty] private bool _associateEd2kLinks;
    [ObservableProperty] private string _associationStatusText = string.Empty;

    [ObservableProperty] private bool _autoCheckEngineUpdates = true;
    [ObservableProperty] private bool _autoInstallEngineUpdates = true;
    [ObservableProperty] private int _selectedUpdateIntervalIndex = 2;
    [ObservableProperty] private string _lastEngineUpdateCheckDisplay = "尚未检查";
    [ObservableProperty] private string _engineExecutablePath = string.Empty;

    public EngineStatusViewModel Engine { get; }

    public event EventHandler<int>? CategoryNavigationRequested;

    public int RequestedCategoryIndex
    {
        get => _requestedCategoryIndex;
        set
        {
            _requestedCategoryIndex = value;
            if (value >= 0) CategoryNavigationRequested?.Invoke(this, value);
        }
    }

    public AppSettingsViewModel(
        ISettingsStore settingsStore,
        IAppThemeService themeService,
        IStartupService startupService,
        IFileProtocolAssociationService associationService,
        INotificationAndSoundService notificationService,
        IPowerManagementService powerService,
        IAria2EngineManager engineManager,
        EngineStatusViewModel engineStatusViewModel)
    {
        _settingsStore = settingsStore;
        _themeService = themeService;
        _startupService = startupService;
        _associationService = associationService;
        _notificationService = notificationService;
        _powerService = powerService;
        _engineManager = engineManager;
        Engine = engineStatusViewModel;
        Engine.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EngineStatusViewModel.LastUpdateCheckText))
                LastEngineUpdateCheckDisplay = Engine.LastUpdateCheckText;
        };

        EngineExecutablePath = _engineManager.EngineExecutablePath;
        _powerService.KeepAwakeChanged += (_, _) => RefreshKeepAwakeStatusNote();
        LoadFromSettings(_settingsStore.Current);
        RefreshAssociationStatus();
        RefreshKeepAwakeStatusNote();
    }

    public void LoadFromSettings(AppSettings s)
    {
        _loading = true;
        try
        {
            SelectedThemeIndex = s.Theme switch
            {
                ThemePreference.Light => 1,
                ThemePreference.Dark => 2,
                _ => 0
            };
            ReduceMotion = s.ReduceMotion;
            PieceMapDisplayThreshold = Math.Clamp(s.PieceMapDisplayThreshold, 512, 100000);

            var orderField = (s.TaskDisplayOrder ?? "Default").Split(':')[0];
            SelectedTaskDisplayOrderIndex = orderField switch
            {
                "Name" => 1,
                "Size" => 2,
                "Progress" => 3,
                "Eta" => 4,
                "DownloadSpeed" => 5,
                "UploadSpeed" => 6,
                _ => 0
            };
            SelectedTaskRefreshIntervalIndex = s.TaskRefreshIntervalMs switch
            {
                <= 500 => 0,
                <= 1000 => 1,
                <= 2000 => 2,
                _ => 3
            };
            NavigateToDownloadingAfterCreate = s.NavigateToDownloadingAfterCreate;
            ConfirmTaskRemoval = s.ConfirmTaskRemoval;
            RemoveOldAfterRetry = s.RemoveOldAfterRetry;
            CopyWithFieldNamePrefix = s.CopyWithFieldNamePrefix;

            MinimizeToTrayOnClose = s.MinimizeToTrayOnClose;
            LaunchAtStartup = _startupService.IsEnabled() || s.LaunchAtStartup;
            StartMinimized = s.StartMinimized;
            TrimMemoryOnTrayHide = s.TrimMemoryOnTrayHide;

            PreventSleepWhileDownloading = s.PreventSleepWhileDownloading;
            EnableToastNotifications = s.EnableToastNotifications;
            EnableCompletionSound = s.EnableCompletionSound;
            SelectedSoundModeIndex = s.CompletionSoundMode == CompletionSoundMode.CustomFile ? 1 : 0;
            IsCustomSoundMode = SelectedSoundModeIndex == 1;
            CustomSoundPath = s.CustomSoundPath ?? string.Empty;
            CustomSoundDisplay = string.IsNullOrWhiteSpace(s.CustomSoundPath)
                ? "未选择自定义音频（支持 .wav / .mp3 / .m4a）"
                : Path.GetFileName(s.CustomSoundPath);

            AssociateTorrentFiles = _associationService.IsTorrentAssociated();
            AssociateMagnetLinks = _associationService.IsMagnetAssociated();
            AssociateEd2kLinks = _associationService.IsEd2kAssociated();

            AutoCheckEngineUpdates = s.AutoCheckEngineUpdates;
            AutoInstallEngineUpdates = s.AutoInstallEngineUpdates;
            SelectedUpdateIntervalIndex = s.EngineUpdateCheckIntervalHours switch
            {
                6 => 0,
                12 => 1,
                72 => 3,
                _ => 2
            };
            LastEngineUpdateCheckDisplay = s.LastEngineUpdateCheckUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "尚未检查";
        }
        finally
        {
            _loading = false;
        }
        RefreshKeepAwakeStatusNote();
    }

    public void RefreshKeepAwakeStatusNote()
    {
        if (!PreventSleepWhileDownloading)
        {
            KeepAwakeStatusNote = "已关闭：下载期间系统将按正常电源计划进入睡眠。";
        }
        else if (_powerService.IsKeepingAwake)
        {
            var reason = string.IsNullOrWhiteSpace(_powerService.ActiveReason)
                ? "正在阻止系统休眠"
                : _powerService.ActiveReason;
            KeepAwakeStatusNote = $"已激活：{reason}";
        }
        else
        {
            KeepAwakeStatusNote = "已开启：仅在下载或排队时自动阻止电脑休眠；纯做种和已暂停任务不会阻止系统睡眠。";
        }
    }

    partial void OnSelectedThemeIndexChanged(int value)
    {
        if (_loading) return;
        var theme = value switch
        {
            1 => ThemePreference.Light,
            2 => ThemePreference.Dark,
            _ => ThemePreference.Default
        };
        _settingsStore.Current.Theme = theme;
        _themeService.ApplyTheme(theme, ReduceMotion);
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnReduceMotionChanged(bool value)
    {
        if (_loading) return;
        _settingsStore.Current.ReduceMotion = value;
        _themeService.ApplyTheme(_settingsStore.Current.Theme, value);
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnPieceMapDisplayThresholdChanged(double value)
    {
        if (_loading) return;
        _settingsStore.Current.PieceMapDisplayThreshold = Math.Clamp((int)Math.Round(value), 512, 100000);
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnSelectedTaskDisplayOrderIndexChanged(int value)
    {
        if (_loading) return;
        var field = value switch
        {
            1 => "Name",
            2 => "Size",
            3 => "Progress",
            4 => "Eta",
            5 => "DownloadSpeed",
            6 => "UploadSpeed",
            _ => "Default"
        };
        var parts = (_settingsStore.Current.TaskDisplayOrder ?? string.Empty).Split(':');
        var hasSuffix = parts.Length > 1 &&
                        (parts[1].Equals("Asc", StringComparison.OrdinalIgnoreCase) ||
                         parts[1].Equals("Desc", StringComparison.OrdinalIgnoreCase));
        var direction = hasSuffix
            ? parts[1]
            : (value is 2 or 3 or 5 or 6 ? "Desc" : "Asc");
        _settingsStore.Current.TaskDisplayOrder = field == "Default" ? "Default" : $"{field}:{direction}";
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnSelectedTaskRefreshIntervalIndexChanged(int value)
    {
        if (_loading) return;
        _settingsStore.Current.TaskRefreshIntervalMs = value switch
        {
            0 => 500,
            1 => 1000,
            2 => 2000,
            _ => 5000
        };
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnNavigateToDownloadingAfterCreateChanged(bool value)
    {
        if (_loading) return;
        _settingsStore.Current.NavigateToDownloadingAfterCreate = value;
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnConfirmTaskRemovalChanged(bool value)
    {
        if (_loading) return;
        _settingsStore.Current.ConfirmTaskRemoval = value;
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnRemoveOldAfterRetryChanged(bool value)
    {
        if (_loading) return;
        _settingsStore.Current.RemoveOldAfterRetry = value;
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnCopyWithFieldNamePrefixChanged(bool value)
    {
        if (_loading) return;
        _settingsStore.Current.CopyWithFieldNamePrefix = value;
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnMinimizeToTrayOnCloseChanged(bool value)
    {
        if (_loading) return;
        _settingsStore.Current.MinimizeToTrayOnClose = value;
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnLaunchAtStartupChanged(bool value)
    {
        if (_loading) return;
        _settingsStore.Current.LaunchAtStartup = value;
        _startupService.SetEnabled(GetExecutablePath(), value, StartMinimized);
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnStartMinimizedChanged(bool value)
    {
        if (_loading) return;
        _settingsStore.Current.StartMinimized = value;
        if (LaunchAtStartup)
            _startupService.SetEnabled(GetExecutablePath(), true, value);
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnTrimMemoryOnTrayHideChanged(bool value)
    {
        if (_loading) return;
        _settingsStore.Current.TrimMemoryOnTrayHide = value;
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnPreventSleepWhileDownloadingChanged(bool value)
    {
        if (_loading) return;
        _settingsStore.Current.PreventSleepWhileDownloading = value;
        _powerService.UpdateDownloadActivity(Engine.DownloadingCount, Engine.QueuedWaitingCount, value);
        RefreshKeepAwakeStatusNote();
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnEnableToastNotificationsChanged(bool value)
    {
        if (_loading) return;
        _settingsStore.Current.EnableToastNotifications = value;
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnEnableCompletionSoundChanged(bool value)
    {
        if (_loading) return;
        _settingsStore.Current.EnableCompletionSound = value;
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnSelectedSoundModeIndexChanged(int value)
    {
        IsCustomSoundMode = value == 1;
        if (_loading) return;
        _settingsStore.Current.CompletionSoundMode = value == 1
            ? CompletionSoundMode.CustomFile
            : CompletionSoundMode.SystemDefault;
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnAutoCheckEngineUpdatesChanged(bool value)
    {
        if (_loading) return;
        _settingsStore.Current.AutoCheckEngineUpdates = value;
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnAutoInstallEngineUpdatesChanged(bool value)
    {
        if (_loading) return;
        _settingsStore.Current.AutoInstallEngineUpdates = value;
        _ = SaveSettingsSilentlyAsync();
    }

    partial void OnSelectedUpdateIntervalIndexChanged(int value)
    {
        if (_loading || value is < 0 or > 3) return;
        _settingsStore.Current.EngineUpdateCheckIntervalHours = value switch
        {
            0 => 6,
            1 => 12,
            3 => 72,
            _ => 24
        };
        _ = SaveSettingsSilentlyAsync();
    }

    public void SetCustomSoundFile(string filePath)
    {
        CustomSoundPath = filePath;
        CustomSoundDisplay = Path.GetFileName(filePath);
        _settingsStore.Current.CustomSoundPath = filePath;
        _settingsStore.Current.CompletionSoundMode = CompletionSoundMode.CustomFile;
        _loading = true;
        SelectedSoundModeIndex = 1;
        IsCustomSoundMode = true;
        _loading = false;
        _ = SaveSettingsSilentlyAsync();
    }

    [RelayCommand]
    private void PlayTestSound() => _notificationService.PlayTestSound(_settingsStore.Current);

    [RelayCommand]
    private async Task ApplyAssociationsAsync()
    {
        try
        {
            _associationService.ApplyAssociations(
                GetExecutablePath(),
                AssociateTorrentFiles,
                AssociateMagnetLinks,
                AssociateEd2kLinks);

            _settingsStore.Current.AssociateTorrentFiles = AssociateTorrentFiles;
            _settingsStore.Current.AssociateMagnetLinks = AssociateMagnetLinks;
            _settingsStore.Current.AssociateEd2kLinks = AssociateEd2kLinks;
            await _settingsStore.SaveAsync(_settingsStore.Current);

            _loading = true;
            AssociateTorrentFiles = _associationService.IsTorrentAssociated();
            AssociateMagnetLinks = _associationService.IsMagnetAssociated();
            AssociateEd2kLinks = _associationService.IsEd2kAssociated();
            _loading = false;

            RefreshAssociationStatus("已写入当前用户文件与协议关联。");
        }
        catch (Exception ex)
        {
            AssociationStatusText = $"应用关联失败：{ex.Message}";
        }
    }

    private void RefreshAssociationStatus(string? prefix = null)
    {
        var active = new List<string>();
        if (_associationService.IsTorrentAssociated()) active.Add(".torrent");
        if (_associationService.IsMagnetAssociated()) active.Add("magnet:");
        if (_associationService.IsEd2kAssociated()) active.Add("ed2k:");
        var summary = active.Count > 0 ? $"当前已关联：{string.Join("、", active)}" : "当前未关联任何文件或协议";
        AssociationStatusText = string.IsNullOrWhiteSpace(prefix) ? summary : $"{prefix}（{summary}）";
    }

    private async Task SaveSettingsSilentlyAsync()
    {
        try { await _settingsStore.SaveAsync(_settingsStore.Current); }
        catch { }
    }

    private static string GetExecutablePath()
        => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "FluentAria.exe");
}
