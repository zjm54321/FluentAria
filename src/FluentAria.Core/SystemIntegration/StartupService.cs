using FluentAria.Core.Contracts;
using Microsoft.Win32;
using Windows.ApplicationModel;

namespace FluentAria.Core.SystemIntegration;

public sealed class StartupService : IStartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupTaskId = "FluentAriaStartup";

    public bool IsEnabled()
    {
        if (HasPackageIdentity())
        {
            try
            {
                return StartupTask.GetAsync(StartupTaskId).AsTask().GetAwaiter().GetResult().State
                    is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
            }
            catch { return false; }
        }

        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("FluentAria") is string value && !string.IsNullOrWhiteSpace(value);
    }

    public void SetEnabled(string executablePath, bool enabled, bool startMinimized)
    {
        if (HasPackageIdentity())
        {
            var task = StartupTask.GetAsync(StartupTaskId).AsTask().GetAwaiter().GetResult();
            if (enabled) task.RequestEnableAsync().AsTask().GetAwaiter().GetResult();
            else task.Disable();
            return;
        }

        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
            key.SetValue("FluentAria", $"\"{Path.GetFullPath(executablePath)}\"" + (startMinimized ? " --minimized" : ""));
        }
        else key.DeleteValue("FluentAria", throwOnMissingValue: false);
    }

    private static bool HasPackageIdentity()
    {
        try { _ = Package.Current.Id; return true; }
        catch { return false; }
    }
}
