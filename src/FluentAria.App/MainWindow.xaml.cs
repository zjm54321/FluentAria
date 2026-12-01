using FluentAria.App.Contracts;
using FluentAria.App.ViewModels;
using FluentAria.App.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using WinUIEx;

namespace FluentAria.App;

public sealed partial class MainWindow : WindowEx
{
    private bool _shellInitialized;
    private bool _suppressNavSelection;

    public MainViewModel ViewModel { get; }

    public MainWindow() : this(App.Services.GetRequiredService<MainViewModel>())
    {
    }

    public MainWindow(MainViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        RootElement.DataContext = ViewModel;

        InitializeHostIntegration();
        SetTitleBarDragElement(TitleBarDragRegion);

        RootElement.Loaded += OnShellLoaded;
        Closed += OnShellClosed;
        ViewModel.NewTaskRequested += OnViewModelNewTaskRequested;
        ViewModel.NavigationRequested += OnViewModelNavigationRequested;

        DispatcherQueue.TryEnqueue(() => _ = ViewModel.InitializeAsync(this, DispatcherQueue));
    }

    public Visibility CountToVisibility(int count) => count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility BoolToVisibility(bool flag) => flag ? Visibility.Visible : Visibility.Collapsed;

    private void OnShellLoaded(object sender, RoutedEventArgs e)
    {
        if (_shellInitialized) return;
        _shellInitialized = true;

        SelectNavItemByTag("Downloading");
        NavigateToSection(AppNavigationSection.Downloading);

        _ = ViewModel.InitializeAsync(this, DispatcherQueue);
    }

    private void OnShellClosed(object sender, WindowEventArgs args)
    {
        ViewModel.NewTaskRequested -= OnViewModelNewTaskRequested;
        ViewModel.NavigationRequested -= OnViewModelNavigationRequested;
    }

    private void OnPaneToggleClick(object sender, RoutedEventArgs e)
    {
        MainNavView.IsPaneOpen = !MainNavView.IsPaneOpen;
    }

    private void OnTitleBackClick(object sender, RoutedEventArgs e)
    {
        if (ContentFrame.CanGoBack)
        {
            ContentFrame.GoBack();
        }
    }

    private void OnEngineStatusPillClick(object sender, RoutedEventArgs e)
    {
        NavigateAndSyncMenu(AppNavigationSection.EngineStatus);
    }

    private void OnKeepAwakeStatusClick(object sender, RoutedEventArgs e)
    {
        ViewModel.TogglePreventSleep();
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressNavSelection) return;
        if (args.SelectedItem is not NavigationViewItem item || item.Tag is not string tag) return;
        if (Enum.TryParse<AppNavigationSection>(tag, out var section))
        {
            NavigateToSection(section);
        }
    }

    private void NavigateAndSyncMenu(AppNavigationSection section, object? parameter = null)
    {
        SelectNavItemByTag(section.ToString());
        NavigateToSection(section, parameter);
    }

    private void SelectNavItemByTag(string tag)
    {
        var match = FindNavItem(MainNavView.MenuItems, tag)
            ?? FindNavItem(MainNavView.FooterMenuItems, tag);
        if (match is null || ReferenceEquals(MainNavView.SelectedItem, match)) return;

        _suppressNavSelection = true;
        try
        {
            MainNavView.SelectedItem = match;
        }
        finally
        {
            _suppressNavSelection = false;
        }
    }

    private static NavigationViewItem? FindNavItem(IList<object> items, string tag)
    {
        foreach (var obj in items)
        {
            if (obj is NavigationViewItem item)
            {
                if (item.Tag is string s && string.Equals(s, tag, StringComparison.Ordinal))
                    return item;

                if (item.MenuItems.Count > 0)
                {
                    var child = FindNavItem(item.MenuItems, tag);
                    if (child is not null) return child;
                }
            }
        }
        return null;
    }

    private void NavigateToSection(AppNavigationSection section, object? parameter = null)
    {
        ViewModel.SelectedSection = section;

        if (section is >= AppNavigationSection.Aria2Basic and <= AppNavigationSection.Aria2Advanced)
        {
            var aria2Section = MapAria2Section(section);
            if (ContentFrame.CurrentSourcePageType == typeof(Aria2SettingsPage) &&
                ContentFrame.Content is Aria2SettingsPage activeAria2Page)
            {
                activeAria2Page.LoadSection(aria2Section);
                return;
            }

            NavigateFrame(typeof(Aria2SettingsPage), aria2Section);
            return;
        }

        if (section == AppNavigationSection.NewTask)
        {
            if (ContentFrame.CurrentSourcePageType == typeof(NewTaskPage) &&
                ContentFrame.Content is NewTaskPage activeNewTaskPage)
            {
                if (parameter is IReadOnlyList<string> payloads && payloads.Count > 0)
                    activeNewTaskPage.ApplyPayloads(payloads);
                return;
            }

            NavigateFrame(typeof(NewTaskPage), parameter);
            return;
        }

        var targetPage = section switch
        {
            AppNavigationSection.Downloading or AppNavigationSection.Waiting or AppNavigationSection.Stopped => typeof(TasksPage),
            AppNavigationSection.EngineStatus => typeof(EngineStatusPage),
            AppNavigationSection.AppSettings => typeof(AppSettingsPage),
            _ => typeof(TasksPage)
        };

        if (ContentFrame.CurrentSourcePageType == targetPage) return;
        NavigateFrame(targetPage, parameter);
    }

    private void NavigateFrame(Type pageType, object? parameter)
    {
        var themeService = App.Services.GetRequiredService<IAppThemeService>();
        NavigationTransitionInfo transition = themeService.ReduceMotion
            ? new SuppressNavigationTransitionInfo()
            : new EntranceNavigationTransitionInfo();

        ContentFrame.Navigate(pageType, parameter, transition);
        ContentFrame.BackStack.Clear();
        if (TitleBackButton is not null)
        {
            TitleBackButton.Visibility = Visibility.Collapsed;
        }
    }

    private void OnContentFrameNavigated(object sender, NavigationEventArgs e)
    {
        if (TitleBackButton is not null)
        {
            TitleBackButton.Visibility = ContentFrame.CanGoBack ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static Aria2SettingsSection MapAria2Section(AppNavigationSection section) => section switch
    {
        AppNavigationSection.Aria2HttpFtpSftp => Aria2SettingsSection.HttpFtpSftp,
        AppNavigationSection.Aria2Http => Aria2SettingsSection.Http,
        AppNavigationSection.Aria2FtpSftp => Aria2SettingsSection.FtpSftp,
        AppNavigationSection.Aria2BitTorrent => Aria2SettingsSection.BitTorrent,
        AppNavigationSection.Aria2Metalink => Aria2SettingsSection.Metalink,
        AppNavigationSection.Aria2Rpc => Aria2SettingsSection.Rpc,
        AppNavigationSection.Aria2Advanced => Aria2SettingsSection.Advanced,
        _ => Aria2SettingsSection.Basic
    };

    private void OnViewModelNewTaskRequested(object? sender, IReadOnlyList<string> payloads)
    {
        if (!IsWindowVisibleToUser) ShowAndActivate();
        NavigateAndSyncMenu(AppNavigationSection.NewTask, payloads);
    }

    private void OnViewModelNavigationRequested(object? sender, AppNavigationSection section)
    {
        NavigateAndSyncMenu(section);
    }

    partial void OnCaptionInsetChanged(double rightInset)
    {
        if (CaptionInsetColumn is null) return;
        CaptionInsetColumn.Width = new GridLength(Math.Max(0, rightInset), GridUnitType.Pixel);
    }

    partial void OnNewTaskRequested(string? initialPayload)
    {
        DispatcherQueue.TryEnqueue(() => ViewModel.RequestNewTask(initialPayload));
    }

    partial void OnPauseAllRequested()
    {
        DispatcherQueue.TryEnqueue(() => _ = ViewModel.PauseAllAsync());
    }

    partial void OnResumeAllRequested()
    {
        DispatcherQueue.TryEnqueue(() => _ = ViewModel.ResumeAllAsync());
    }

    partial void OnTogglePreventSleepRequested()
    {
        DispatcherQueue.TryEnqueue(() => ViewModel.TogglePreventSleep());
    }
}
