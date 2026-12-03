using FluentAria.App.Contracts;
using FluentAria.Core.Models;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
    private Brush? _previousRootBackground;
    private readonly SolidColorBrush _fallbackBackground = new();
    private bool _usesFallbackBackground;
    private bool _hasAppliedOnce;
    private bool? _lastCaptionDark;
    private bool _disposed;

    public ThemePreference CurrentTheme { get; private set; } = ThemePreference.Default;
    public bool ReduceMotion { get; private set; }
    public event EventHandler? ThemeChanged;

    public void Initialize(Window window, FrameworkElement rootElement)
    {
        if (_disposed) return;
        _uiSettings.ColorValuesChanged -= OnColorValuesChanged;
        if (_rootElement is not null) _rootElement.ActualThemeChanged -= OnActualThemeChanged;
        ApplyFallbackBackground(false);
        _window = window;
        _rootElement = rootElement;
        _dispatcher = window.DispatcherQueue;
        _lastCaptionDark = null;
        _uiSettings.ColorValuesChanged += OnColorValuesChanged;
        rootElement.ActualThemeChanged += OnActualThemeChanged;
        ApplyCurrentTheme();
    }

    public void ApplyTheme(ThemePreference theme, bool reduceMotion)
    {
        if (_disposed) return;
        if (_hasAppliedOnce && CurrentTheme == theme && ReduceMotion == reduceMotion) return;
        CurrentTheme = theme;
        ReduceMotion = reduceMotion;
        Dispatch(ApplyCurrentTheme);
    }

    private void OnColorValuesChanged(UISettings sender, object args) => Dispatch(() =>
    {
        _lastCaptionDark = null;
        ApplyCurrentTheme();
    });

    private void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        if (_usesFallbackBackground) ApplyFallbackBackground(true);
        UpdateCaptionColors();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyCurrentTheme()
    {
        if (_disposed || _window is null || _rootElement is null) return;
        _hasAppliedOnce = true;
        var targetTheme = CurrentTheme switch
        {
            ThemePreference.Light => ElementTheme.Light,
            ThemePreference.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        if (_rootElement.RequestedTheme != targetTheme) _rootElement.RequestedTheme = targetTheme;

        ApplySystemBackdrop();

        UpdateCaptionColors();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplySystemBackdrop()
    {
        if (_window is null) return;
        try
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || !MicaController.IsSupported())
            {
                _window.SystemBackdrop = null;
                ApplyFallbackBackground(true);
                return;
            }

            if (_window.SystemBackdrop is not MicaBackdrop { Kind: MicaKind.BaseAlt })
                _window.SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
            ApplyFallbackBackground(false);
        }
        catch (Exception ex)
        {
            Serilog.Log.Debug(ex, "Mica BaseAlt is unavailable; trying Mica Base");
            _window.SystemBackdrop = null;
            try
            {
                _window.SystemBackdrop = new MicaBackdrop { Kind = MicaKind.Base };
                ApplyFallbackBackground(false);
            }
            catch (Exception fallbackException)
            {
                Serilog.Log.Debug(fallbackException, "Mica is unavailable; using a solid background");
                _window.SystemBackdrop = null;
                ApplyFallbackBackground(true);
            }
        }
    }

    private void ApplyFallbackBackground(bool useFallback)
    {
        if (_rootElement is not Panel panel) return;
        if (useFallback)
        {
            if (!_usesFallbackBackground) _previousRootBackground = panel.Background;
            _fallbackBackground.Color = IsDarkTheme()
                ? Color.FromArgb(255, 32, 32, 32) : Color.FromArgb(255, 243, 243, 243);
            panel.Background = _fallbackBackground;
            _usesFallbackBackground = true;
        }
        else if (_usesFallbackBackground)
        {
            if (panel.Background == _fallbackBackground) panel.Background = _previousRootBackground;
            _previousRootBackground = null;
            _usesFallbackBackground = false;
        }
    }

    private bool IsDarkTheme()
    {
        var foreground = _uiSettings.GetColorValue(UIColorType.Foreground);
        return CurrentTheme == ThemePreference.Dark
            || (CurrentTheme == ThemePreference.Default && (foreground.R + foreground.G + foreground.B > 382));
    }

    private void UpdateCaptionColors()
    {
        if (_disposed || _window is null || _rootElement is null
            || !Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported()) return;

        bool dark = IsDarkTheme();
        if (_lastCaptionDark == dark) return;
        var titleBar = _window.AppWindow.TitleBar;
        titleBar.ButtonForegroundColor = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        titleBar.ButtonHoverForegroundColor = titleBar.ButtonForegroundColor;
        titleBar.ButtonPressedForegroundColor = titleBar.ButtonForegroundColor;
        titleBar.ButtonInactiveForegroundColor = dark
            ? Color.FromArgb(255, 160, 160, 160) : Color.FromArgb(255, 110, 110, 110);
        titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonHoverBackgroundColor = dark
            ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0);
        titleBar.ButtonPressedBackgroundColor = dark
            ? Color.FromArgb(16, 255, 255, 255) : Color.FromArgb(12, 0, 0, 0);
        _lastCaptionDark = dark;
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
        ApplyFallbackBackground(false);
        _rootElement = null;
        _window = null;
    }
}
