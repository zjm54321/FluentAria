using FluentAria.Core.Contracts;
using Microsoft.Win32;

namespace FluentAria.Core.SystemIntegration;

public sealed class StartupService : IStartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("FluentAria") is string value && !string.IsNullOrWhiteSpace(value);
    }

    public void SetEnabled(string executablePath, bool enabled, bool startMinimized)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
            key.SetValue("FluentAria", $"\"{Path.GetFullPath(executablePath)}\"" + (startMinimized ? " --minimized" : ""));
        }
        else key.DeleteValue("FluentAria", throwOnMissingValue: false);
    }
}
