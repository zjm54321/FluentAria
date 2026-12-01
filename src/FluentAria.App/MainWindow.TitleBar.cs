using FluentAria.App.Contracts;
using FluentAria.App.Services;
using FluentAria.Core.Contracts;
using FluentAria.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace FluentAria.App;

public sealed partial class MainWindow
{
    private FrameworkElement? _hostRoot;
    private FrameworkElement? _hostDragElement;
    private XamlRoot? _hostXamlRoot;
    private bool _hostInitialized;

    partial void InitializeHostIntegration()
    {
        if (_hostInitialized) return;
        _hostInitialized = true;
        var settings = App.Services.GetRequiredService<ISettingsStore>().Current;
        MinWidth = 880;
        MinHeight = 600;
        Width = Math.Max(MinWidth, settings.WindowWidth);
        Height = Math.Max(MinHeight, settings.WindowHeight);
        PersistenceId = "FluentAria.MainWindow";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon", "app.ico"));

        AppWindow.Closing += OnHostClosing;
        AppWindow.Changed += OnHostAppWindowChanged;
        SizeChanged += OnHostSizeChanged;
        Activated += OnHostActivated;
        Closed += OnHostClosed;
        App.Services.GetRequiredService<ISettingsStore>().SettingsChanged += OnHostSettingsChanged;

        _hostRoot = Content as FrameworkElement
            ?? throw new InvalidOperationException("MainWindow content must be a FrameworkElement.");
        _hostRoot.Loaded += OnHostRootLoaded;
        var theme = App.Services.GetRequiredService<IAppThemeService>();
        theme.Initialize(this, _hostRoot);
        theme.ApplyTheme(settings.Theme, settings.ReduceMotion);
        App.Services.GetRequiredService<ITaskbarProgressService>()
            .Initialize(WinRT.Interop.WindowNative.GetWindowHandle(this));
        App.Services.GetRequiredService<ITrayService>().Initialize(this);
    }

    partial void SetTitleBarDragElement(FrameworkElement element)
    {
        if (!AppWindowTitleBar.IsCustomizationSupported())
        {
            OnCaptionInsetChanged(0);
            return;
        }
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        _hostDragElement = element;
        SetTitleBar(element);
        UpdateHostCaptionInset();
    }

    private void OnHostRootLoaded(object sender, RoutedEventArgs args)
    {
        if (_hostXamlRoot != _hostRoot?.XamlRoot)
        {
            if (_hostXamlRoot is not null) _hostXamlRoot.Changed -= OnHostXamlRootChanged;
            _hostXamlRoot = _hostRoot?.XamlRoot;
            if (_hostXamlRoot is not null) _hostXamlRoot.Changed += OnHostXamlRootChanged;
        }
        if (_hostDragElement is not null) SetTitleBar(_hostDragElement);
        UpdateHostCaptionInset();
    }

    private void OnHostXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => UpdateHostCaptionInset();

    private void OnHostActivated(object sender, WindowActivatedEventArgs args)
    {
        UpdateHostVisibility();
        UpdateHostCaptionInset();
    }

    private void OnHostAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        UpdateHostVisibility();
        UpdateHostCaptionInset();
    }

    private void OnHostSizeChanged(object sender, WindowSizeChangedEventArgs args)
    {
        UpdateHostVisibility();
        UpdateHostCaptionInset();
    }

    private void UpdateHostCaptionInset()
    {
        var xamlRoot = _hostDragElement?.XamlRoot ?? _hostRoot?.XamlRoot;
        if (xamlRoot is null || !AppWindowTitleBar.IsCustomizationSupported()) return;
        double scale = xamlRoot.RasterizationScale;
        if (!double.IsFinite(scale) || scale <= 0) return;
        double inset = AppWindow.TitleBar.RightInset / scale;
        if (double.IsFinite(inset) && inset >= 0) OnCaptionInsetChanged(inset);
    }

    private void OnHostSettingsChanged(object? sender, AppSettings settings)
    {
        void Apply() => App.Services.GetRequiredService<IAppThemeService>()
            .ApplyTheme(settings.Theme, settings.ReduceMotion);
        if (DispatcherQueue.HasThreadAccess) Apply();
        else DispatcherQueue.TryEnqueue(Apply);
    }

    private void OnHostClosed(object sender, WindowEventArgs args)
    {
        SetHostVisibility(false);
        AppWindow.Closing -= OnHostClosing;
        AppWindow.Changed -= OnHostAppWindowChanged;
        SizeChanged -= OnHostSizeChanged;
        Activated -= OnHostActivated;
        Closed -= OnHostClosed;
        if (_hostRoot is not null) _hostRoot.Loaded -= OnHostRootLoaded;
        if (_hostXamlRoot is not null) _hostXamlRoot.Changed -= OnHostXamlRootChanged;
        App.Services.GetRequiredService<ISettingsStore>().SettingsChanged -= OnHostSettingsChanged;
        WindowPersistenceStore.Save();
        if (!App.Current.IsExiting) _ = App.Current.RequestExitAsync();
    }
}
