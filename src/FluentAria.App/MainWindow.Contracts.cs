using FluentAria.App.Contracts;
using Microsoft.UI.Xaml;

namespace FluentAria.App;

public sealed partial class MainWindow : IMainWindowController
{
    public bool IsWindowVisibleToUser { get; private set; } = true;
    public event EventHandler<bool>? WindowVisibilityForUiChanged;

    // Implemented by Lane B (MainWindow.TitleBar.cs / MainWindow.Tray.cs)
    partial void InitializeHostIntegration();
    partial void SetTitleBarDragElement(FrameworkElement element);
    partial void RequestHideToTray();
    partial void RequestShowAndActivate();
    partial void RequestHostExit();

    // Implemented by Lane C (MainWindow.xaml.cs)
    partial void OnCaptionInsetChanged(double rightInset);
    partial void OnNewTaskRequested(string? initialPayload);
    partial void OnPauseAllRequested();
    partial void OnResumeAllRequested();
    partial void OnTogglePreventSleepRequested();

    public void ShowAndActivate() => RequestShowAndActivate();
    public void HideToTray() => RequestHideToTray();
    public void RequestNewTaskDialog(string? initialPayload = null) => OnNewTaskRequested(initialPayload);
    public void RequestExit() => RequestHostExit();
    public void PauseAllDownloads() => OnPauseAllRequested();
    public void ResumeAllDownloads() => OnResumeAllRequested();
    public void TogglePreventSleep() => OnTogglePreventSleepRequested();
}
