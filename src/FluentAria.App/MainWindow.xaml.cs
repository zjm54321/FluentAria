using FluentAria.App.Contracts;
using FluentAria.App.Dialogs;
using FluentAria.App.ViewModels;
using FluentAria.App.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using WinUIEx;

namespace FluentAria.App;

public sealed partial class MainWindow : WindowEx
{
    private readonly SemaphoreSlim _dialogGate = new(1, 1);
    private bool _shellInitialized;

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
        ViewModel.NewTaskDialogRequested += OnViewModelNewTaskDialogRequested;

        DispatcherQueue.TryEnqueue(() => _ = ViewModel.InitializeAsync(this, DispatcherQueue));
    }

    public Visibility CountToVisibility(int count) => count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility BoolToVisibility(bool flag) => flag ? Visibility.Visible : Visibility.Collapsed;

    private void OnShellLoaded(object sender, RoutedEventArgs e)
    {
        if (_shellInitialized) return;
        _shellInitialized = true;

        MainNavView.SelectedItem = MainNavView.MenuItems[0];
        NavigateToSection(AppNavigationSection.Downloading);

        _ = ViewModel.InitializeAsync(this, DispatcherQueue);
    }

    private void OnShellClosed(object sender, WindowEventArgs args)
    {
        ViewModel.NewTaskDialogRequested -= OnViewModelNewTaskDialogRequested;
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item || item.Tag is not string tag) return;
        if (Enum.TryParse<AppNavigationSection>(tag, out var section))
        {
            NavigateToSection(section);
        }
    }

    private void NavigateToSection(AppNavigationSection section)
    {
        ViewModel.SelectedSection = section;

        var targetPage = section switch
        {
            AppNavigationSection.Downloading or AppNavigationSection.Waiting or AppNavigationSection.Stopped => typeof(TasksPage),
            AppNavigationSection.EngineStatus => typeof(EngineStatusPage),
            AppNavigationSection.Aria2Settings => typeof(Aria2SettingsPage),
            AppNavigationSection.AppSettings => typeof(AppSettingsPage),
            _ => typeof(TasksPage)
        };

        if (ContentFrame.CurrentSourcePageType == targetPage) return;

        var themeService = App.Services.GetRequiredService<IAppThemeService>();
        NavigationTransitionInfo transition = themeService.ReduceMotion
            ? new SuppressNavigationTransitionInfo()
            : new EntranceNavigationTransitionInfo();

        ContentFrame.Navigate(targetPage, null, transition);
    }

    private async void OnViewModelNewTaskDialogRequested(object? sender, IReadOnlyList<string> payloads)
    {
        await _dialogGate.WaitAsync();
        try
        {
            if (RootElement.XamlRoot is null)
            {
                ShowAndActivate();
                var loadedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnLoadedForDialog(object s, RoutedEventArgs args) => loadedTcs.TrySetResult();
                RootElement.Loaded += OnLoadedForDialog;
                try
                {
                    if (RootElement.IsLoaded || RootElement.XamlRoot is not null)
                    {
                        loadedTcs.TrySetResult();
                    }
                    else
                    {
                        await Task.WhenAny(loadedTcs.Task, Task.Delay(TimeSpan.FromSeconds(5)));
                    }
                }
                finally
                {
                    RootElement.Loaded -= OnLoadedForDialog;
                }
            }

            if (RootElement.XamlRoot is null) return;

            var dialog = new NewTaskDialog(payloads)
            {
                XamlRoot = RootElement.XamlRoot
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Unable to show NewTaskDialog");
        }
        finally
        {
            _dialogGate.Release();
        }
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
