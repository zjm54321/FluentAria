using FluentAria.Core.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using WinUIEx;

namespace FluentAria.App;

public sealed partial class MainWindow
{
    private bool _isExplicitExit;
    private bool _isHiddenToTray;

    public bool IsMinimized { get; private set; }

    private void OnHostClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (App.Current.IsExiting)
        {
            // Keep the dispatcher/window alive until the engine has actually stopped.
            args.Cancel = !App.Current.CanCloseWindow;
            return;
        }
        var settings = App.Services.GetRequiredService<ISettingsStore>().Current;
        args.Cancel = true;
        if (!_isExplicitExit && settings.MinimizeToTrayOnClose) RequestHideToTray();
        else RequestHostExit();
    }

    partial void RequestHideToTray()
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => RequestHideToTray());
            return;
        }
        _isHiddenToTray = true;
        SetHostVisibility(false);
        this.Hide();
        var settings = App.Services.GetRequiredService<ISettingsStore>().Current;
        if (settings.TrimMemoryOnTrayHide)
            App.Services.GetRequiredService<IProcessMemoryService>().TrimCurrentProcessWorkingSet();
    }

    partial void RequestShowAndActivate()
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => RequestShowAndActivate());
            return;
        }
        if (App.Current.IsExiting) return;
        _isHiddenToTray = false;
        this.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized })
            this.Restore();
        Activate();
        this.SetForegroundWindow();
        IsMinimized = false;
        SetHostVisibility(true);
        ScheduleHostCaptionInsetUpdate();
    }

    partial void RequestHostExit()
    {
        _isExplicitExit = true;
        _ = App.Current.RequestExitAsync();
    }

    private void UpdateHostVisibility()
    {
        IsMinimized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        SetHostVisibility(!_isHiddenToTray && AppWindow.IsVisible && !IsMinimized);
    }

    private void SetHostVisibility(bool visible)
    {
        if (IsWindowVisibleToUser == visible) return;
        IsWindowVisibleToUser = visible;
        WindowVisibilityForUiChanged?.Invoke(this, visible);
    }
}
