using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using FluentAria.Core.Contracts;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Power;
using Windows.Win32.System.Threading;

namespace FluentAria.Core.SystemIntegration;

public sealed class PowerManagementService : IPowerManagementService
{
    // Execution state belongs to the calling thread, not the process. Keep one thread alive for the entire request.
    private readonly BlockingCollection<(bool KeepAwake, TaskCompletionSource Completion)> _requests = new();
    private readonly object _stateGate = new();
    private readonly Thread _thread;
    private HANDLE _powerRequest;
    private bool _systemRequestSet;
    private bool _executionRequestSet;
    private bool _disposed;
    public bool IsKeepingAwake { get; private set; }
    public string? ActiveReason { get; private set; }
    public event EventHandler<bool>? KeepAwakeChanged;

    public PowerManagementService()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "FluentAria Power Management" };
        _thread.Start();
    }

    public void UpdateDownloadActivity(bool hasActiveDownloads, bool preventSleepEnabled) =>
        UpdateDownloadActivity(hasActiveDownloads ? 1 : 0, 0, preventSleepEnabled);

    public void UpdateDownloadActivity(int activeCount, int waitingCount, bool preventSleepEnabled)
    {
        var keepAwake = (activeCount > 0 || waitingCount > 0) && preventSleepEnabled;
        lock (_stateGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var reason = keepAwake ? $"正在阻止系统休眠（{activeCount} 个下载中 · {waitingCount} 个排队）" : null;
            if (IsKeepingAwake == keepAwake)
            {
                ActiveReason = reason;
                return;
            }
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _requests.Add((keepAwake, completion));
            completion.Task.GetAwaiter().GetResult();
            IsKeepingAwake = keepAwake;
            ActiveReason = reason;
        }
        KeepAwakeChanged?.Invoke(this, keepAwake);
    }

    private void Run()
    {
        try
        {
            foreach (var (keepAwake, completion) in _requests.GetConsumingEnumerable())
            {
                try
                {
                    if (keepAwake) SetPowerRequests();
                    else ClearPowerRequests();
                    var flags = EXECUTION_STATE.ES_CONTINUOUS | (keepAwake
                        ? EXECUTION_STATE.ES_SYSTEM_REQUIRED | EXECUTION_STATE.ES_AWAYMODE_REQUIRED : 0);
                    if (PInvoke.SetThreadExecutionState(flags) == 0)
                        throw new Win32Exception("Unable to update the system execution state.");
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    ClearPowerRequests();
                    PInvoke.SetThreadExecutionState(EXECUTION_STATE.ES_CONTINUOUS);
                    completion.SetException(exception);
                }
            }
        }
        finally
        {
            ClearPowerRequests();
            PInvoke.SetThreadExecutionState(EXECUTION_STATE.ES_CONTINUOUS);
            if (_powerRequest != default)
            {
                PInvoke.CloseHandle(_powerRequest);
                _powerRequest = default;
            }
        }
    }

    private unsafe void SetPowerRequests()
    {
        if (_powerRequest == default)
        {
            const string reason = "FluentAria 正在下载任务，完成前保持系统唤醒";
            fixed (char* reasonPointer = reason)
            {
                var context = new REASON_CONTEXT
                {
                    Version = 0,
                    Flags = POWER_REQUEST_CONTEXT_FLAGS.POWER_REQUEST_CONTEXT_SIMPLE_STRING
                };
                // Windows copies the reason during this call; no unmanaged string allocation is retained.
                context.Reason.SimpleReasonString = new PWSTR(reasonPointer);
                var request = PInvoke.PowerCreateRequest(&context);
                if (request == (HANDLE)(nint)(-1) || request == default)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Unable to create a power request.");
                _powerRequest = request;
            }
        }
        if (!PInvoke.PowerSetRequest(_powerRequest, POWER_REQUEST_TYPE.PowerRequestSystemRequired))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Unable to keep the system awake.");
        _systemRequestSet = true;
        if (PInvoke.PowerSetRequest(_powerRequest, POWER_REQUEST_TYPE.PowerRequestExecutionRequired))
            _executionRequestSet = true;
        else
        {
            var error = Marshal.GetLastWin32Error();
            // Older Windows versions may not implement execution-required requests. System-required remains active.
            if (error is not (50 or 87 or 120))
                throw new Win32Exception(error, "Unable to keep the download process executing.");
        }
    }

    private void ClearPowerRequests()
    {
        if (_executionRequestSet)
        {
            PInvoke.PowerClearRequest(_powerRequest, POWER_REQUEST_TYPE.PowerRequestExecutionRequired);
            _executionRequestSet = false;
        }
        if (_systemRequestSet)
        {
            PInvoke.PowerClearRequest(_powerRequest, POWER_REQUEST_TYPE.PowerRequestSystemRequired);
            _systemRequestSet = false;
        }
    }

    public void Dispose()
    {
        bool changed;
        lock (_stateGate)
        {
            if (_disposed) return;
            _disposed = true;
            _requests.CompleteAdding();
            _thread.Join();
            _requests.Dispose();
            changed = IsKeepingAwake;
            IsKeepingAwake = false;
            ActiveReason = null;
        }
        if (changed) KeepAwakeChanged?.Invoke(this, false);
    }
}
