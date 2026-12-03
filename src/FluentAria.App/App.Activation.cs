using System.Runtime.InteropServices;
using FluentAria.App.Contracts;
using FluentAria.App.Services;
using FluentAria.Core.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;
using Windows.Storage;

namespace FluentAria.App;

public partial class App
{
    private AppInstance? _primaryInstance;
    private AppActivationArguments? _initialActivation;
    private readonly object _activationGate = new();
    private readonly Queue<ActivationRequest> _pendingActivations = new();
    private bool _activationReady;

    private sealed record ActivationRequest(IReadOnlyList<string> Payloads, bool StartMinimized);

    private async Task<bool> BecomePrimaryInstanceAsync()
    {
        var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
        var instance = AppInstance.FindOrRegisterForKey("FluentAria.Main");
        if (!instance.IsCurrent)
        {
            await instance.RedirectActivationToAsync(activatedArgs);
            return false;
        }

        _primaryInstance = instance;
        _initialActivation = activatedArgs;
        instance.Activated += OnRedirectedActivation;
        return true;
    }

    private void OnRedirectedActivation(object? sender, AppActivationArguments args)
    {
        if (IsExiting) return;
        try
        {
            // Snapshot WinRT activation data on the callback thread before crossing to UI.
            var request = ExtractActivation(args, coldStart: false);
            lock (_activationGate)
            {
                if (!_activationReady)
                {
                    _pendingActivations.Enqueue(request);
                    return;
                }
            }
            _dispatcher?.TryEnqueue(() => RouteActivation(request));
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Unable to redirect activation"); }
    }

    private void RouteInitialAndPendingActivations()
    {
        var requests = new List<ActivationRequest>();
        if (_initialActivation is not null) requests.Add(ExtractActivation(_initialActivation, coldStart: true));
        _initialActivation = null;
        lock (_activationGate)
        {
            while (_pendingActivations.TryDequeue(out var request)) requests.Add(request);
            _activationReady = true;
        }
        foreach (var request in requests) RouteActivation(request);
        if (requests.Count == 0) _window?.ShowAndActivate();
    }

    private void RouteActivation(ActivationRequest request)
    {
        if (IsExiting || _window is null) return;
        Services.GetRequiredService<IActivationQueueService>().EnqueuePayloads(request.Payloads);
        if (request.StartMinimized && request.Payloads.Count == 0) _window.HideToTray();
        else _window.ShowAndActivate();
    }

    private static ActivationRequest ExtractActivation(AppActivationArguments activation, bool coldStart)
    {
        IEnumerable<string> candidates = [];
        bool minimized = false;
        switch (activation.Kind)
        {
            case ExtendedActivationKind.Launch:
                var arguments = activation.Data is ILaunchActivatedEventArgs launch
                    ? ParseCommandLine(launch.Arguments) : [];
                if (arguments.Count == 0 && coldStart) arguments = Environment.GetCommandLineArgs().Skip(1).ToArray();
                minimized = arguments.Any(value => value.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
                candidates = arguments.Where(value => !value.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
                break;
            case ExtendedActivationKind.StartupTask:
                minimized = Services.GetRequiredService<ISettingsStore>().Current.StartMinimized;
                break;
            case ExtendedActivationKind.File:
                if (activation.Data is IFileActivatedEventArgs files)
                    candidates = files.Files.OfType<StorageFile>().Select(file => file.Path).ToArray();
                break;
            case ExtendedActivationKind.Protocol:
                if (activation.Data is IProtocolActivatedEventArgs protocol)
                    candidates = new[] { protocol.Uri.OriginalString };
                break;
        }
        return new ActivationRequest(candidates.Where(ActivationQueueService.IsSupportedPayload).ToArray(), minimized);
    }

    private static IReadOnlyList<string> ParseCommandLine(string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments)) return [];
        // Prefix a dummy executable: CommandLineToArgvW treats its first argument specially.
        var buffer = CommandLineToArgvW("FluentAria.exe " + arguments, out var count);
        if (buffer == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var result = new List<string>(Math.Max(0, count - 1));
            for (int index = 1; index < count; index++)
            {
                var value = Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer, index * IntPtr.Size));
                if (value is not null) result.Add(value);
            }
            return result;
        }
        finally { LocalFree(buffer); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int argumentCount);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
