using FluentAria.App.Contracts;
using FluentAria.Core.Models;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace FluentAria.App.Services;

public sealed class AppThemeService : IAppThemeService, IDisposable
{
    private readonly UISettings _uiSettings = new();
    private Window? _window;
    private FrameworkElement? _rootElement;
    private DispatcherQueue? _dispatcher;
    private bool _disposed;

    public ThemePreference CurrentTheme { get; private set; } = ThemePreference.Default;
    public bool ReduceMotion { get; private set; }
    public event EventHandler? ThemeChanged;

    public void Initialize(Window window, FrameworkElement rootElement)
    {
        if (_disposed) return;
        _uiSettings.ColorValuesChanged -= OnColorValuesChanged;
        if (_rootElement is not null) _rootElement.ActualThemeChanged -= OnActualThemeChanged;
        _window = window;
        _rootElement = rootElement;
        _dispatcher = window.DispatcherQueue;
        _uiSettings.ColorValuesChanged += OnColorValuesChanged;
        rootElement.ActualThemeChanged += OnActualThemeChanged;
        ApplyCurrentTheme();
    }

    public void ApplyTheme(ThemePreference theme, bool reduceMotion)
    {
        if (_disposed) return;
        CurrentTheme = theme;
        ReduceMotion = reduceMotion;
        Dispatch(ApplyCurrentTheme);
    }

    private void OnColorValuesChanged(UISettings sender, object args) => Dispatch(ApplyCurrentTheme);

    private void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        UpdateCaptionColors();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyCurrentTheme()
    {
        if (_disposed || _window is null || _rootElement is null) return;
        _rootElement.RequestedTheme = CurrentTheme switch
        {
            ThemePreference.Light => ElementTheme.Light,
            ThemePreference.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        try
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
                && Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported())
            {
                _window.SystemBackdrop ??= new MicaBackdrop
                {
                    Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.BaseAlt
                };
            }
            else
            {
                _window.SystemBackdrop = null;
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Debug(ex, "Mica is unavailable; using the XAML background");
            _window.SystemBackdrop = null;
        }

        UpdateCaptionColors();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateCaptionColors()
    {
        if (_disposed || _window is null || _rootElement is null
            || !Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported()) return;

        var foreground = _uiSettings.GetColorValue(UIColorType.Foreground);
        bool dark = CurrentTheme == ThemePreference.Dark
            || (CurrentTheme == ThemePreference.Default && (foreground.R + foreground.G + foreground.B > 382));
        var titleBar = _window.AppWindow.TitleBar;
        titleBar.ButtonForegroundColor = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        titleBar.ButtonHoverForegroundColor = titleBar.ButtonForegroundColor;
        titleBar.ButtonPressedForegroundColor = titleBar.ButtonForegroundColor;
        titleBar.ButtonInactiveForegroundColor = dark
            ? Color.FromArgb(255, 160, 160, 160) : Color.FromArgb(255, 110, 110, 110);
        titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonHoverBackgroundColor = dark
            ? Color.FromArgb(36, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0);
        titleBar.ButtonPressedBackgroundColor = dark
            ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0);
    }

    private void Dispatch(Action action)
    {
        if (_dispatcher is null || _dispatcher.HasThreadAccess) action();
        else _dispatcher.TryEnqueue(() => action());
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _uiSettings.ColorValuesChanged -= OnColorValuesChanged;
        if (_rootElement is not null) _rootElement.ActualThemeChanged -= OnActualThemeChanged;
        _rootElement = null;
        _window = null;
    }
}
