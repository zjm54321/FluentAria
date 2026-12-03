using System.ComponentModel;
using CommunityToolkit.WinUI.Controls;
using FluentAria.App.Controls;
using FluentAria.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace FluentAria.App.Views;

public sealed partial class AppSettingsPage : Page
{
    private sealed record CategoryEntry(string Glyph, string Title, UIElement Content);

    private readonly List<CategoryEntry> _categories = [];
    private readonly List<NavigationViewItem> _categoryItems = [];
    private NavigationView _navigation = null!;
    private TextBlock _categoryTitle = null!;
    private ContentControl _categoryContentHost = null!;
    private ScrollViewer _categoryScroll = null!;
    private bool _suppressUiEvents;

    // Reactive UI refs
    private TextBlock _keepAwakeNote = null!;
    private TextBlock _customSoundDesc = null!;
    private SettingsCard _customSoundCard = null!;
    private TextBlock _assocNote = null!;

    private StatusBadge _engineStateBadge = null!;
    private TextBlock _engineUpdateNote = null!;
    private TextBlock _installedVersionText = null!;
    private TextBlock _rpcPortText = null!;
    private TextBlock _latestVersionText = null!;
    private TextBlock _lastUpdateCheckNote = null!;
    private Button _checkUpdateBtn = null!;
    private SettingsCard _installUpdateCard = null!;
    private Button _installUpdateBtn = null!;
    private TextBlock _installUpdateNote = null!;
    private SettingsCard _updateProgressCard = null!;
    private ProgressBar _updateProgressBar = null!;

    public AppSettingsViewModel ViewModel { get; }

    public AppSettingsPage()
    {
        ViewModel = App.Services.GetRequiredService<AppSettingsViewModel>();
        InitializeComponent();

        BuildTwoColumnLayout();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.Engine.PropertyChanged += OnEnginePropertyChanged;
        ViewModel.CategoryNavigationRequested += OnCategoryNavigationRequested;
        if (ViewModel.RequestedCategoryIndex >= 0)
        {
            SelectCategory(ViewModel.RequestedCategoryIndex);
            ViewModel.RequestedCategoryIndex = -1;
        }
        SyncDynamicTexts();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.Engine.PropertyChanged -= OnEnginePropertyChanged;
        ViewModel.CategoryNavigationRequested -= OnCategoryNavigationRequested;
    }

    private void OnCategoryNavigationRequested(object? sender, int index)
    {
        SelectCategory(index);
        ViewModel.RequestedCategoryIndex = -1;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(SyncDynamicTexts);
    }

    private void OnEnginePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName is
            nameof(EngineStatusViewModel.EngineStateLabel) or
            nameof(EngineStatusViewModel.EngineStateTone) or
            nameof(EngineStatusViewModel.UpdateStatusMessage) or
            nameof(EngineStatusViewModel.InstalledVersionDisplay) or
            nameof(EngineStatusViewModel.RpcPortText) or
            nameof(EngineStatusViewModel.LatestVersionDisplay) or
            nameof(EngineStatusViewModel.IsCheckingUpdate) or
            nameof(EngineStatusViewModel.IsInstallingUpdate) or
            nameof(EngineStatusViewModel.HasUpdateAvailable) or
            nameof(EngineStatusViewModel.UpdateButtonLabel) or
            nameof(EngineStatusViewModel.UpdateProgress) or
            nameof(EngineStatusViewModel.LastUpdateCheckText))
        {
            DispatcherQueue.TryEnqueue(SyncDynamicTexts);
        }
    }

    private void SyncDynamicTexts()
    {
        if (_keepAwakeNote is not null)
            SettingsCardHelper.SetNote(_keepAwakeNote, ViewModel.KeepAwakeStatusNote);

        if (_customSoundDesc is not null)
            SettingsCardHelper.SetNote(_customSoundDesc, ViewModel.CustomSoundDisplay);

        if (_customSoundCard is not null && _customSoundCard.IsEnabled != ViewModel.IsCustomSoundMode)
            _customSoundCard.IsEnabled = ViewModel.IsCustomSoundMode;

        if (_assocNote is not null)
            SettingsCardHelper.SetNote(_assocNote, ViewModel.AssociationStatusText);
        if (_lastUpdateCheckNote is not null)
            SettingsCardHelper.SetNote(_lastUpdateCheckNote, $"上次检查：{ViewModel.LastEngineUpdateCheckDisplay}");

        var eng = ViewModel.Engine;
        if (_engineStateBadge is not null)
        {
            if (_engineStateBadge.Text != eng.EngineStateLabel) _engineStateBadge.Text = eng.EngineStateLabel;
            if (_engineStateBadge.Tone != eng.EngineStateTone) _engineStateBadge.Tone = eng.EngineStateTone;
        }
        if (_engineUpdateNote is not null)
            SettingsCardHelper.SetNote(_engineUpdateNote, eng.UpdateStatusMessage);
        if (_installedVersionText is not null && _installedVersionText.Text != eng.InstalledVersionDisplay)
            _installedVersionText.Text = eng.InstalledVersionDisplay;
        var rpcPortText = $"RPC 端口 :{eng.RpcPortText}";
        if (_rpcPortText is not null && _rpcPortText.Text != rpcPortText)
            _rpcPortText.Text = rpcPortText;
        if (_latestVersionText is not null && _latestVersionText.Text != eng.LatestVersionDisplay)
            _latestVersionText.Text = eng.LatestVersionDisplay;
        var canCheckUpdate = !eng.IsCheckingUpdate && !eng.IsInstallingUpdate;
        if (_checkUpdateBtn is not null && _checkUpdateBtn.IsEnabled != canCheckUpdate)
            _checkUpdateBtn.IsEnabled = canCheckUpdate;
        var installVisibility = eng.HasUpdateAvailable ? Visibility.Visible : Visibility.Collapsed;
        if (_installUpdateCard is not null && _installUpdateCard.Visibility != installVisibility)
            _installUpdateCard.Visibility = installVisibility;
        if (_installUpdateBtn is not null)
        {
            if (!Equals(_installUpdateBtn.Content, eng.UpdateButtonLabel)) _installUpdateBtn.Content = eng.UpdateButtonLabel;
            if (_installUpdateBtn.IsEnabled != !eng.IsInstallingUpdate) _installUpdateBtn.IsEnabled = !eng.IsInstallingUpdate;
        }
        if (_installUpdateNote is not null)
            SettingsCardHelper.SetNote(_installUpdateNote, eng.UpdateStatusMessage);
        var progressVisibility = eng.IsInstallingUpdate ? Visibility.Visible : Visibility.Collapsed;
        if (_updateProgressCard is not null && _updateProgressCard.Visibility != progressVisibility)
            _updateProgressCard.Visibility = progressVisibility;
        if (_updateProgressBar is not null && !_updateProgressBar.Value.Equals(eng.UpdateProgress))
            _updateProgressBar.Value = eng.UpdateProgress;
    }

    private void BuildTwoColumnLayout()
    {
        _suppressUiEvents = true;
        try
        {
        _categories.Add(new CategoryEntry("\uE790", "外观与显示", BuildAppearanceSection()));
        _categories.Add(new CategoryEntry("\uE8FD", "任务与界面", BuildTasksUiSection()));
        _categories.Add(new CategoryEntry("\uE713", "后台与托盘", BuildBackgroundTraySection()));
        _categories.Add(new CategoryEntry("\uE7F4", "电源与通知提醒", BuildPowerAlertsSection()));
        _categories.Add(new CategoryEntry("\uE71B", "文件与协议关联", BuildAssociationsSection()));
        _categories.Add(new CategoryEntry("\uE950", "内置引擎管理", BuildEngineSection()));

        _navigation = new NavigationView
        {
            PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
            IsPaneOpen = true,
            OpenPaneLength = 220,
            IsSettingsVisible = false,
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsPaneToggleButtonVisible = false,
            IsTitleBarAutoPaddingEnabled = false,
            SelectionFollowsFocus = NavigationViewSelectionFollowsFocus.Disabled,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };

        // 透明叠加：复用宿主 NavigationView 的原生 LayerFillColorDefaultBrush 与分隔（保留 HighContrast 默认值）
        var transparent = new SolidColorBrush(Colors.Transparent);
        SettingsCardHelper.Override(_navigation, "NavigationViewContentBackground", transparent, includeHighContrast: false);
        SettingsCardHelper.Override(_navigation, "NavigationViewContentGridBorderThickness", new Thickness(0), includeHighContrast: false);
        SettingsCardHelper.Override(_navigation, "NavigationViewContentGridCornerRadius", new CornerRadius(0), includeHighContrast: false);
        SettingsCardHelper.Override(_navigation, "NavigationViewBorderThickness", new Thickness(0), includeHighContrast: false);
        SettingsCardHelper.Override(_navigation, "NavigationViewDefaultPaneBackground", transparent, includeHighContrast: false);

        _navigation.PaneHeader = SettingsCardHelper.Styled(
            new TextBlock { Text = "应用设置", Margin = new Thickness(16, 16, 0, 12) },
            "SubtitleTextBlockStyle");

        for (int i = 0; i < _categories.Count; i++)
        {
            var cat = _categories[i];
            var item = new NavigationViewItem
            {
                Content = cat.Title,
                Icon = new FontIcon { Glyph = cat.Glyph, FontSize = 16 },
                Tag = cat
            };
            _categoryItems.Add(item);
            _navigation.MenuItems.Add(item);
        }

        _navigation.SelectionChanged += (_, args) =>
        {
            if (args.SelectedItem is NavigationViewItem { Tag: CategoryEntry entry })
                SelectCategory(_categories.IndexOf(entry));
        };

        _categoryTitle = SettingsCardHelper.Styled(
            new TextBlock { Margin = new Thickness(0, 0, 0, 20) },
            "TitleTextBlockStyle");

        _categoryContentHost = new ContentControl
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            ContentTransitions = new TransitionCollection
            {
                new ContentThemeTransition { VerticalOffset = 10 }
            }
        };

        var right = new StackPanel { Padding = new Thickness(0, 20, 0, 36) };
        right.Children.Add(_categoryTitle);
        right.Children.Add(_categoryContentHost);

        _categoryScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(24, 0, 24, 0),
            Content = SettingsCardHelper.CenteredColumn(right, 960)
        };
        _navigation.Content = _categoryScroll;

        RootHost.Children.Add(_navigation);
        SelectCategory(0);
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void SelectCategory(int index)
    {
        if (index < 0 || index >= _categories.Count) return;
        if (!ReferenceEquals(_navigation.SelectedItem, _categoryItems[index]))
            _navigation.SelectedItem = _categoryItems[index];

        var cat = _categories[index];
        _categoryTitle.Text = cat.Title;
        _categoryContentHost.Content = cat.Content;
        _categoryScroll?.ChangeView(null, 0, null, disableAnimation: true);
    }

    private UIElement BuildAppearanceSection()
    {
        var themeCombo = SettingsCardHelper.Sized(new ComboBox());
        themeCombo.Items.Add("跟随系统");
        themeCombo.Items.Add("浅色");
        themeCombo.Items.Add("深色");
        themeCombo.SelectedIndex = ViewModel.SelectedThemeIndex;
        themeCombo.SelectionChanged += (_, _) =>
        {
            if (!_suppressUiEvents && themeCombo.SelectedIndex >= 0)
                ViewModel.SelectedThemeIndex = themeCombo.SelectedIndex;
        };

        var motionToggle = new ToggleSwitch { IsOn = ViewModel.ReduceMotion };
        motionToggle.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.ReduceMotion = motionToggle.IsOn;
        };

        var pieceThresholdBox = SettingsCardHelper.Sized(new NumberBox
        {
            Minimum = 512,
            Maximum = 100000,
            Value = ViewModel.PieceMapDisplayThreshold,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact
        });
        pieceThresholdBox.ValueChanged += (_, args) =>
        {
            if (!_suppressUiEvents && !double.IsNaN(args.NewValue))
                ViewModel.PieceMapDisplayThreshold = args.NewValue;
        };

        return SettingsCardHelper.Group(null,
            SettingsCardHelper.Card("\uE790", "应用主题", "选择界面配色模式（支持运行时即时切换与 Mica 材质）", themeCombo),
            SettingsCardHelper.Card("\uE8AB", "减弱动态效果", "减少页面切换与展开过渡动画", motionToggle),
            SettingsCardHelper.Card("\uE8A9", "分片区块显示阈值", "分片数量超过该阈值时暂停绘制区块图以节省渲染开销", pieceThresholdBox));
    }

    private UIElement BuildTasksUiSection()
    {
        var sortCombo = SettingsCardHelper.Sized(new ComboBox());
        sortCombo.Items.Add("默认顺序");
        sortCombo.Items.Add("按文件名");
        sortCombo.Items.Add("按文件大小");
        sortCombo.Items.Add("按完成进度");
        sortCombo.Items.Add("按剩余时间");
        sortCombo.Items.Add("按下载速度");
        sortCombo.Items.Add("按上传速度");
        sortCombo.SelectedIndex = ViewModel.SelectedTaskDisplayOrderIndex;
        sortCombo.SelectionChanged += (_, _) =>
        {
            if (!_suppressUiEvents && sortCombo.SelectedIndex >= 0)
                ViewModel.SelectedTaskDisplayOrderIndex = sortCombo.SelectedIndex;
        };

        var refreshCombo = SettingsCardHelper.Sized(new ComboBox());
        refreshCombo.Items.Add("500 毫秒（极快）");
        refreshCombo.Items.Add("1000 毫秒（推荐）");
        refreshCombo.Items.Add("2000 毫秒（省电）");
        refreshCombo.Items.Add("5000 毫秒（极省电）");
        refreshCombo.SelectedIndex = ViewModel.SelectedTaskRefreshIntervalIndex;
        refreshCombo.SelectionChanged += (_, _) =>
        {
            if (!_suppressUiEvents && refreshCombo.SelectedIndex >= 0)
                ViewModel.SelectedTaskRefreshIntervalIndex = refreshCombo.SelectedIndex;
        };

        var navAfterCreate = new ToggleSwitch { IsOn = ViewModel.NavigateToDownloadingAfterCreate };
        navAfterCreate.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.NavigateToDownloadingAfterCreate = navAfterCreate.IsOn;
        };

        var confirmRemove = new ToggleSwitch { IsOn = ViewModel.ConfirmTaskRemoval };
        confirmRemove.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.ConfirmTaskRemoval = confirmRemove.IsOn;
        };

        var removeOldRetry = new ToggleSwitch { IsOn = ViewModel.RemoveOldAfterRetry };
        removeOldRetry.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.RemoveOldAfterRetry = removeOldRetry.IsOn;
        };

        var copyPrefix = new ToggleSwitch { IsOn = ViewModel.CopyWithFieldNamePrefix };
        copyPrefix.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.CopyWithFieldNamePrefix = copyPrefix.IsOn;
        };

        return SettingsCardHelper.Group(null,
            SettingsCardHelper.Card("\uE8CB", "默认任务列表排序", "控制任务列表的默认排列字段", sortCombo),
            SettingsCardHelper.Card("\uE916", "任务状态刷新间隔", "前台可见时的 Aria2 状态轮询频率（托盘隐藏时自动降频）", refreshCombo),
            SettingsCardHelper.Card("\uE8AD", "创建下载后自动跳转到下载列表", "提交新任务后自动切换到正在下载或等待视图", navAfterCreate),
            SettingsCardHelper.Card("\uE74D", "移除任务前显示确认对话框", "防止误删活动或已完成下载记录", confirmRemove),
            SettingsCardHelper.Card("\uE72C", "重试失败任务后自动清理旧记录", "成功重新提交失败任务后移除原来的错误条目", removeOldRetry),
            SettingsCardHelper.Card("\uE8C8", "复制任务详情字段时携带字段名前缀", "例如“任务 GID: ...”，未开启时仅复制字段值", copyPrefix));
    }

    private UIElement BuildBackgroundTraySection()
    {
        var minTray = new ToggleSwitch { IsOn = ViewModel.MinimizeToTrayOnClose };
        minTray.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.MinimizeToTrayOnClose = minTray.IsOn;
        };

        var startupToggle = new ToggleSwitch { IsOn = ViewModel.LaunchAtStartup };
        startupToggle.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.LaunchAtStartup = startupToggle.IsOn;
        };

        var startMinToggle = new ToggleSwitch { IsOn = ViewModel.StartMinimized };
        startMinToggle.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.StartMinimized = startMinToggle.IsOn;
        };

        var trimMemToggle = new ToggleSwitch { IsOn = ViewModel.TrimMemoryOnTrayHide };
        trimMemToggle.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.TrimMemoryOnTrayHide = trimMemToggle.IsOn;
        };

        return SettingsCardHelper.Group(null,
            SettingsCardHelper.Card("\uE8BB", "关闭窗口时最小化到托盘", "点击关闭按钮时隐藏到系统托盘继续后台下载", minTray),
            SettingsCardHelper.Expander("\uE7B5", "开机自启动", "登录 Windows 时自动运行 FluentAria", startupToggle,
                SettingsCardHelper.ItemCard("启动时静默最小化到托盘", "开机自启时不弹出主窗口，直接缩进托盘", startMinToggle)),
            SettingsCardHelper.Card("\uE9D9", "隐藏到托盘时自动释放内存", "缩进托盘时暂停界面列表轮询并修剪工作集内存", trimMemToggle));
    }

    private UIElement BuildPowerAlertsSection()
    {
        var keepAwakeToggle = new ToggleSwitch { IsOn = ViewModel.PreventSleepWhileDownloading };
        keepAwakeToggle.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.PreventSleepWhileDownloading = keepAwakeToggle.IsOn;
        };

        var toastToggle = new ToggleSwitch { IsOn = ViewModel.EnableToastNotifications };
        toastToggle.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.EnableToastNotifications = toastToggle.IsOn;
        };

        var soundToggle = new ToggleSwitch { IsOn = ViewModel.EnableCompletionSound };
        soundToggle.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.EnableCompletionSound = soundToggle.IsOn;
        };

        var testBtn = new Button
        {
            Content = "试听提示音",
            Command = ViewModel.PlayTestSoundCommand
        };

        var soundModeCombo = SettingsCardHelper.Sized(new ComboBox());
        soundModeCombo.Items.Add("系统默认提示音");
        soundModeCombo.Items.Add("自定义音频文件");
        soundModeCombo.SelectedIndex = ViewModel.SelectedSoundModeIndex;
        soundModeCombo.SelectionChanged += (_, _) =>
        {
            if (!_suppressUiEvents && soundModeCombo.SelectedIndex >= 0)
                ViewModel.SelectedSoundModeIndex = soundModeCombo.SelectedIndex;
        };

        var pickSoundBtn = new Button { Content = "选择音频文件…" };
        pickSoundBtn.Click += OnPickSoundFileClick;

        _customSoundCard = new SettingsCard
        {
            Header = "自定义音频文件",
            Content = pickSoundBtn,
            IsEnabled = ViewModel.IsCustomSoundMode
        };
        _customSoundDesc = new TextBlock { TextWrapping = TextWrapping.Wrap };
        _customSoundCard.Description = _customSoundDesc;
        SettingsCardHelper.SetNote(_customSoundDesc, ViewModel.CustomSoundDisplay);

        var keepAwakeCard = SettingsCardHelper.Card(
            "\uE7E8",
            "下载期间阻止电脑休眠",
            out _keepAwakeNote,
            keepAwakeToggle);
        SettingsCardHelper.SetNote(_keepAwakeNote, ViewModel.KeepAwakeStatusNote);

        return SettingsCardHelper.Group(null,
            keepAwakeCard,
            SettingsCardHelper.Card("\uEA8F", "下载完成或失败系统通知", "发送 Windows 通知提醒", toastToggle),
            SettingsCardHelper.Expander("\uE767", "下载完成声音提醒", "任务完成时播放提示音（托盘后台状态下同样生效）", soundToggle,
                SettingsCardHelper.ItemCard("试听当前提示音", "立即播放一次当前配置的完成提示音", testBtn),
                SettingsCardHelper.ItemCard("提示音来源", "选择系统默认通知音或自定义本地音频", soundModeCombo),
                _customSoundCard));
    }

    private UIElement BuildAssociationsSection()
    {
        var applyBtn = SettingsCardHelper.Styled(
            new Button { Content = "应用关联", Command = ViewModel.ApplyAssociationsCommand },
            "AccentButtonStyle");

        var torrentToggle = new ToggleSwitch { IsOn = ViewModel.AssociateTorrentFiles };
        torrentToggle.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.AssociateTorrentFiles = torrentToggle.IsOn;
        };

        var magnetToggle = new ToggleSwitch { IsOn = ViewModel.AssociateMagnetLinks };
        magnetToggle.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.AssociateMagnetLinks = magnetToggle.IsOn;
        };

        var ed2kToggle = new ToggleSwitch { IsOn = ViewModel.AssociateEd2kLinks };
        ed2kToggle.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.AssociateEd2kLinks = ed2kToggle.IsOn;
        };

        var expander = SettingsCardHelper.Expander(
            "\uE71B",
            "接管下载文件与链接协议（当前用户无需管理员权限）",
            out _assocNote,
            applyBtn,
            SettingsCardHelper.ItemCard("关联 .torrent 种子文件", "双击种子文件时由 FluentAria 打开", torrentToggle),
            SettingsCardHelper.ItemCard("关联 magnet: 磁力链接", "点击磁力链接时唤起 FluentAria", magnetToggle),
            SettingsCardHelper.ItemCard("关联 ed2k: 电驴链接", "点击 ed2k 链接时唤起 FluentAria", ed2kToggle));
        SettingsCardHelper.SetNote(_assocNote, ViewModel.AssociationStatusText);
        expander.IsExpanded = true;

        return SettingsCardHelper.Group(null, expander);
    }

    private UIElement BuildEngineSection()
    {
        var autoCheckToggle = new ToggleSwitch { IsOn = ViewModel.AutoCheckEngineUpdates };
        autoCheckToggle.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.AutoCheckEngineUpdates = autoCheckToggle.IsOn;
        };

        var autoInstallToggle = new ToggleSwitch { IsOn = ViewModel.AutoInstallEngineUpdates };
        autoInstallToggle.Toggled += (_, _) =>
        {
            if (!_suppressUiEvents) ViewModel.AutoInstallEngineUpdates = autoInstallToggle.IsOn;
        };

        var updateIntervalCombo = SettingsCardHelper.Sized(new ComboBox());
        updateIntervalCombo.Items.Add("每 6 小时");
        updateIntervalCombo.Items.Add("每 12 小时");
        updateIntervalCombo.Items.Add("每 24 小时（推荐）");
        updateIntervalCombo.Items.Add("每 3 天");
        updateIntervalCombo.SelectedIndex = ViewModel.SelectedUpdateIntervalIndex;
        updateIntervalCombo.SelectionChanged += (_, _) =>
        {
            if (!_suppressUiEvents && updateIntervalCombo.SelectedIndex >= 0)
                ViewModel.SelectedUpdateIntervalIndex = updateIntervalCombo.SelectedIndex;
        };
        var updateIntervalCard = SettingsCardHelper.Card(
            "\uE787", "后台检查更新频率", out _lastUpdateCheckNote, updateIntervalCombo);

        _engineStateBadge = new StatusBadge
        {
            Shape = BadgeShape.Pill,
            Text = ViewModel.Engine.EngineStateLabel,
            Tone = ViewModel.Engine.EngineStateTone
        };

        _installedVersionText = SettingsCardHelper.Styled(
            new TextBlock { VerticalAlignment = VerticalAlignment.Center },
            "CodeTextBlockStyle");
        _rpcPortText = SettingsCardHelper.Styled(
            new TextBlock { VerticalAlignment = VerticalAlignment.Center },
            "CaptionSubtleTextBlockStyle");
        var installedPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        installedPanel.Children.Add(_installedVersionText);
        installedPanel.Children.Add(_rpcPortText);

        _latestVersionText = SettingsCardHelper.Styled(
            new TextBlock { VerticalAlignment = VerticalAlignment.Center },
            "CodeTextBlockStyle");
        _checkUpdateBtn = new Button
        {
            Content = "检查更新",
            Command = ViewModel.Engine.CheckUpdateCommand
        };
        var latestPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        latestPanel.Children.Add(_latestVersionText);
        latestPanel.Children.Add(_checkUpdateBtn);

        _installUpdateBtn = SettingsCardHelper.Styled(
            new Button { Content = ViewModel.Engine.UpdateButtonLabel, Command = ViewModel.Engine.InstallUpdateCommand },
            "AccentButtonStyle");
        _installUpdateNote = new TextBlock { TextWrapping = TextWrapping.Wrap };
        _installUpdateCard = new SettingsCard
        {
            Header = "发现可用新版本",
            Description = _installUpdateNote,
            Content = _installUpdateBtn
        };

        _updateProgressBar = SettingsCardHelper.Sized(new ProgressBar { Minimum = 0, Maximum = 100 });
        _updateProgressCard = SettingsCardHelper.ItemCard(
            "正在下载并验证 SHA-256",
            "校验通过后将自动替换二进制并重启引擎",
            _updateProgressBar);

        var restartBtn = new Button
        {
            Content = "重启引擎",
            Command = ViewModel.Engine.RestartEngineCommand
        };

        var engineExpander = SettingsCardHelper.Expander(
            "\uE950",
            "Aria2 Next 引擎版本与维护",
            out _engineUpdateNote,
            _engineStateBadge,
            SettingsCardHelper.ItemCard("当前已安装版本", ViewModel.EngineExecutablePath, installedPanel),
            SettingsCardHelper.ItemCard("GitHub 最新发行版", "对比本地版本与 GitHub Releases 最新版本", latestPanel),
            _installUpdateCard,
            _updateProgressCard,
            SettingsCardHelper.ItemCard("重启本地 Aria2 Next 引擎", "优雅停止当前进程并重新启动", restartBtn));
        engineExpander.IsExpanded = true;

        var group = SettingsCardHelper.Group(null,
            SettingsCardHelper.Card("\uE895", "自动检查引擎更新", "启动时及运行期间按设定频率在后台检查 GitHub 最新发行版", autoCheckToggle),
            SettingsCardHelper.Card("\uE896", "自动下载并安装引擎更新", "发现新版后自动更新；正在下载时等待下载完成，暂停或排队任务不影响更新", autoInstallToggle),
            updateIntervalCard,
            engineExpander);

        SyncDynamicTexts();
        return group;
    }

    private async void OnPickSoundFileClick(object sender, RoutedEventArgs e)
    {
        var window = App.Current.MainWindow;
        if (window is null) return;

        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
        picker.FileTypeFilter.Add(".wav");
        picker.FileTypeFilter.Add(".mp3");
        picker.FileTypeFilter.Add(".m4a");
        picker.FileTypeFilter.Add(".wma");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));

        var file = await picker.PickSingleFileAsync();
        if (file is not null)
            ViewModel.SetCustomSoundFile(file.Path);
    }
}
