using System.Collections.Concurrent;
using System.ComponentModel;
using FluentAria.Core.Contracts;
using Windows.Win32;
using Windows.Win32.System.Power;

namespace FluentAria.Core.SystemIntegration;

public sealed class PowerManagementService : IPowerManagementService
{
    // Execution state belongs to the calling thread, not the process. Keep one thread alive for the entire request.
    private readonly BlockingCollection<(bool KeepAwake, TaskCompletionSource Completion)> _requests = new();
    private readonly Thread _thread;
    private bool _disposed;
    public bool IsKeepingAwake { get; private set; }
    public event EventHandler<bool>? KeepAwakeChanged;

    public PowerManagementService()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "FluentAria Power Management" };
        _thread.Start();
    }

    public void UpdateDownloadActivity(bool hasActiveDownloads, bool preventSleepEnabled)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var keepAwake = hasActiveDownloads && preventSleepEnabled;
        if (IsKeepingAwake == keepAwake) return;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _requests.Add((keepAwake, completion));
        completion.Task.GetAwaiter().GetResult();
        IsKeepingAwake = keepAwake;
        KeepAwakeChanged?.Invoke(this, keepAwake);
    }

    private void Run()
    {
        try
        {
            foreach (var (keepAwake, completion) in _requests.GetConsumingEnumerable())
            {
                var flags = EXECUTION_STATE.ES_CONTINUOUS | (keepAwake ? EXECUTION_STATE.ES_SYSTEM_REQUIRED : 0);
                if (PInvoke.SetThreadExecutionState(flags) == 0)
                    completion.SetException(new Win32Exception("Unable to update the system execution state."));
                else completion.SetResult();
            }
        }
        finally { PInvoke.SetThreadExecutionState(EXECUTION_STATE.ES_CONTINUOUS); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _requests.CompleteAdding();
        _thread.Join();
        _requests.Dispose();
        if (IsKeepingAwake)
        {
            IsKeepingAwake = false;
            KeepAwakeChanged?.Invoke(this, false);
        }
    }
}
