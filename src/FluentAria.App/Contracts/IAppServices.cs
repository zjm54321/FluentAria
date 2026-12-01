using FluentAria.Core.Models;
using Microsoft.UI.Xaml;

namespace FluentAria.App.Contracts;

public enum TaskbarProgressState
{
    None,
    Normal,
    Paused,
    Error,
    Indeterminate
}

public interface IAppThemeService
{
    ThemePreference CurrentTheme { get; }
    bool ReduceMotion { get; }
    event EventHandler? ThemeChanged;
    void Initialize(Window window, FrameworkElement rootElement);
    void ApplyTheme(ThemePreference theme, bool reduceMotion);
}

public interface ITrayService : IDisposable
{
    void Initialize(IMainWindowController windowController);
    void UpdateStatus(Aria2GlobalStat stat, bool isKeepingAwake);
}

public interface INotificationAndSoundService : IDisposable
{
    void Initialize();
    void NotifyDownloadCompleted(string title, string? filePath, AppSettings settings);
    void NotifyDownloadFailed(string title, string? errorMessage, AppSettings settings);
    void PlayTestSound(AppSettings settings);
}

public interface ITaskbarProgressService : IDisposable
{
    void Initialize(IntPtr windowHandle);
    void UpdateProgress(TaskbarProgressState state, ulong completed, ulong total);
}

public interface IActivationQueueService
{
    event EventHandler<IReadOnlyList<string>>? ActivationPayloadReceived;
    void EnqueuePayloads(IEnumerable<string> payloads);
    IReadOnlyList<string> DrainPending();
}

public interface IMainWindowController
{
    bool IsWindowVisibleToUser { get; }
    event EventHandler<bool>? WindowVisibilityForUiChanged;
    void ShowAndActivate();
    void HideToTray();
    void RequestNewTaskDialog(string? initialPayload = null);
    void RequestExit();
    void PauseAllDownloads();
    void ResumeAllDownloads();
    void TogglePreventSleep();
}
