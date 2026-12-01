using FluentAria.App.Contracts;
using FluentAria.App.Services;
using FluentAria.Core.Contracts;
using FluentAria.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using WinUIEx;

namespace FluentAria.App;

public sealed partial class MainWindow
{
    private FrameworkElement? _hostRoot;
    private FrameworkElement? _hostDragElement;
    private XamlRoot? _hostXamlRoot;
    private bool _hostInitialized;
    private bool _hostHasActivated;
    private bool _hostInitialBoundsAdjusted;
    private bool _hostCaptionInsetPending;
    private bool _hostClosed;

    partial void InitializeHostIntegration()
    {
        if (_hostInitialized) return;
        _hostInitialized = true;
        var settings = App.Services.GetRequiredService<ISettingsStore>().Current;
        MinWidth = 920;
        MinHeight = 600;
        PersistenceId = "FluentAria.MainWindow";
        ApplyHostBounds(settings.WindowWidth, settings.WindowHeight);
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

    private void ApplyHostBounds(double width, double height)
    {
        if (DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary)?.WorkArea is not { } workArea)
        {
            Width = Math.Max(MinWidth, width);
            Height = Math.Max(MinHeight, height);
            return;
        }

        // The HWND DPI is available before Loaded, unlike XamlRoot.RasterizationScale.
        double scale = this.GetDpiForWindow() / 96d;
        if (!double.IsFinite(scale) || scale <= 0) return;
        double workWidth = workArea.Width / scale;
        double workHeight = workArea.Height / scale;
        double clampedW = Math.Clamp(width, MinWidth, Math.Max(MinWidth, workWidth - 40));
        double clampedH = Math.Clamp(height, MinHeight, Math.Max(MinHeight, workHeight - 40));
        Width = clampedW;
        Height = clampedH;

        var size = AppWindow.Size;
        if (size.Width > workArea.Width || size.Height > workArea.Height)
        {
            AppWindow.Resize(new SizeInt32((int)Math.Round(clampedW * scale), (int)Math.Round(clampedH * scale)));
            size = AppWindow.Size;
        }
        var position = AppWindow.Position;
        int right = workArea.X + workArea.Width;
        int bottom = workArea.Y + workArea.Height;
        if (position.X < workArea.X || position.Y < workArea.Y
            || position.X + size.Width > right || position.Y + size.Height > bottom)
        {
            AppWindow.Move(new PointInt32(
                Math.Clamp(workArea.X + (workArea.Width - size.Width) / 2,
                    workArea.X, Math.Max(workArea.X, right - size.Width)),
                Math.Clamp(workArea.Y + (workArea.Height - size.Height) / 2,
                    workArea.Y, Math.Max(workArea.Y, bottom - size.Height))));
        }
    }

    private void CompleteHostBoundsInitialization()
    {
        // WinUIEx can restore persisted placement on Loaded or activation; validate both.
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
            ApplyHostBounds(Width, Height);
    }

    partial void SetTitleBarDragElement(FrameworkElement element)
    {
        if (!AppWindowTitleBar.IsCustomizationSupported())
        {
            OnCaptionInsetChanged(0);
            return;
        }
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        if (_hostDragElement != element)
        {
            if (_hostDragElement is not null) _hostDragElement.Loaded -= OnHostDragElementLoaded;
            _hostDragElement = element;
            element.Loaded += OnHostDragElementLoaded;
        }
        SetTitleBar(element);
        ScheduleHostCaptionInsetUpdate();
    }

    private void OnHostRootLoaded(object sender, RoutedEventArgs args)
    {
        if (!_hostInitialBoundsAdjusted)
        {
            _hostInitialBoundsAdjusted = true;
            CompleteHostBoundsInitialization();
        }
        if (_hostDragElement is not null) SetTitleBar(_hostDragElement);
        ScheduleHostCaptionInsetUpdate();
    }

    private void OnHostDragElementLoaded(object sender, RoutedEventArgs args)
    {
        if (_hostDragElement is not null) SetTitleBar(_hostDragElement);
        ScheduleHostCaptionInsetUpdate();
    }

    private void OnHostXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => ScheduleHostCaptionInsetUpdate();

    private void OnHostActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated && !_hostHasActivated)
        {
            _hostHasActivated = true;
            CompleteHostBoundsInitialization();
        }
        UpdateHostVisibility();
        ScheduleHostCaptionInsetUpdate();
    }

    private void OnHostAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        UpdateHostVisibility();
        ScheduleHostCaptionInsetUpdate();
    }

    private void OnHostSizeChanged(object sender, WindowSizeChangedEventArgs args)
    {
        UpdateHostVisibility();
        ScheduleHostCaptionInsetUpdate();
    }

    private void ScheduleHostCaptionInsetUpdate()
    {
        if (_hostClosed || _hostCaptionInsetPending) return;
        _hostCaptionInsetPending = true;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            _hostCaptionInsetPending = false;
            if (!_hostClosed) UpdateHostCaptionInset();
        })) _hostCaptionInsetPending = false;
    }

    private void UpdateHostCaptionInset()
    {
        var xamlRoot = _hostDragElement?.XamlRoot ?? _hostRoot?.XamlRoot;
        if (_hostXamlRoot != xamlRoot)
        {
            if (_hostXamlRoot is not null) _hostXamlRoot.Changed -= OnHostXamlRootChanged;
            _hostXamlRoot = xamlRoot;
            if (_hostXamlRoot is not null) _hostXamlRoot.Changed += OnHostXamlRootChanged;
        }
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
        _hostClosed = true;
        SetHostVisibility(false);
        AppWindow.Closing -= OnHostClosing;
        AppWindow.Changed -= OnHostAppWindowChanged;
        SizeChanged -= OnHostSizeChanged;
        Activated -= OnHostActivated;
        Closed -= OnHostClosed;
        if (_hostRoot is not null) _hostRoot.Loaded -= OnHostRootLoaded;
        if (_hostDragElement is not null) _hostDragElement.Loaded -= OnHostDragElementLoaded;
        if (_hostXamlRoot is not null) _hostXamlRoot.Changed -= OnHostXamlRootChanged;
        App.Services.GetRequiredService<ISettingsStore>().SettingsChanged -= OnHostSettingsChanged;
        WindowPersistenceStore.Save();
        if (!App.Current.IsExiting) _ = App.Current.RequestExitAsync();
    }
}
