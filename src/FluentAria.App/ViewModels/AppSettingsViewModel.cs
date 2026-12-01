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

    [ObservableProperty] private int _selectedThemeIndex;
    [ObservableProperty] private bool _reduceMotion;

    [ObservableProperty] private bool _minimizeToTrayOnClose = true;
    [ObservableProperty] private bool _launchAtStartup;
    [ObservableProperty] private bool _startMinimized;
    [ObservableProperty] private bool _trimMemoryOnTrayHide = true;

    [ObservableProperty] private bool _preventSleepWhileDownloading = true;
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
    [ObservableProperty] private string _engineExecutablePath = string.Empty;

    public EngineStatusViewModel Engine { get; }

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

        EngineExecutablePath = _engineManager.EngineExecutablePath;
        LoadFromSettings(_settingsStore.Current);
        RefreshAssociationStatus();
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
        }
        finally
        {
            _loading = false;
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
        _powerService.UpdateDownloadActivity(Engine.ActiveCount > 0, value);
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
