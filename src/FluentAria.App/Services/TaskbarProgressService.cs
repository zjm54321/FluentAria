using System.Runtime.InteropServices;
using FluentAria.App.Contracts;
using Microsoft.UI.Dispatching;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;
using WinUIEx.Messaging;

namespace FluentAria.App.Services;

public sealed class TaskbarProgressService : ITaskbarProgressService
{
    private static readonly Guid TaskbarClassId = new("56FDF344-FD6D-11d0-958A-006097C9A090");
    private ITaskbarList3? _taskbar;
    private WindowMessageMonitor? _monitor;
    private DispatcherQueue? _dispatcher;
    private HWND _windowHandle;
    private uint _taskbarButtonCreated;
    private TaskbarProgressState _state;
    private ulong _completed;
    private ulong _total;
    private bool _disposed;

    public void Initialize(IntPtr windowHandle)
    {
        if (_disposed || windowHandle == IntPtr.Zero) return;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _windowHandle = new HWND(windowHandle);
        _monitor?.Dispose();
        try
        {
            _taskbarButtonCreated = RegisterWindowMessage("TaskbarButtonCreated");
            _monitor = new WindowMessageMonitor(windowHandle);
            _monitor.WindowMessageReceived += OnWindowMessage;
            ApplyProgress();
        }
        catch (Exception ex) { Serilog.Log.Debug(ex, "Taskbar progress integration is unavailable"); }
    }

    public void UpdateProgress(TaskbarProgressState state, ulong completed, ulong total)
    {
        if (_disposed) return;
        void Update()
        {
            if (_disposed) return;
            _state = state;
            _completed = Math.Min(completed, total);
            _total = total;
            ApplyProgress();
        }
        if (_dispatcher is null || _dispatcher.HasThreadAccess) Update();
        else _dispatcher.TryEnqueue(Update);
    }

    private void OnWindowMessage(object? sender, WindowMessageEventArgs args)
    {
        if (_taskbarButtonCreated != 0 && args.Message.MessageId == _taskbarButtonCreated)
        {
            ReleaseTaskbar();
            ApplyProgress();
        }
    }

    private void ApplyProgress()
    {
        if (_disposed || _windowHandle == default) return;
        try
        {
            if (_taskbar is null)
            {
                PInvoke.CoCreateInstance<ITaskbarList3>(TaskbarClassId, null,
                    CLSCTX.CLSCTX_INPROC_SERVER, out var instance).ThrowOnFailure();
                _taskbar = instance;
                _taskbar.HrInit();
            }
            var flag = _state switch
            {
                TaskbarProgressState.Normal when _total == 0 => TBPFLAG.TBPF_INDETERMINATE,
                TaskbarProgressState.Normal => TBPFLAG.TBPF_NORMAL,
                TaskbarProgressState.Paused => TBPFLAG.TBPF_PAUSED,
                TaskbarProgressState.Error => TBPFLAG.TBPF_ERROR,
                TaskbarProgressState.Indeterminate => TBPFLAG.TBPF_INDETERMINATE,
                _ => TBPFLAG.TBPF_NOPROGRESS
            };
            _taskbar.SetProgressState(_windowHandle, flag);
            if (flag is TBPFLAG.TBPF_NORMAL or TBPFLAG.TBPF_PAUSED or TBPFLAG.TBPF_ERROR)
                _taskbar.SetProgressValue(_windowHandle, _completed, Math.Max(1UL, _total));
        }
        catch (Exception ex)
        {
            // The shell may not have created its taskbar button yet, or Explorer restarted.
            Serilog.Log.Debug(ex, "Unable to update taskbar progress; retrying on the next update");
            ReleaseTaskbar();
        }
    }

    private void ReleaseTaskbar()
    {
        if (_taskbar is not null && Marshal.IsComObject(_taskbar))
        {
            try { Marshal.ReleaseComObject(_taskbar); }
            catch (Exception ex) { Serilog.Log.Debug(ex, "Unable to release the taskbar COM object"); }
        }
        _taskbar = null;
    }

    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    public void Dispose()
    {
        if (_disposed) return;
        if (_dispatcher is not null && !_dispatcher.HasThreadAccess)
        {
            _dispatcher.TryEnqueue(Dispose);
            return;
        }
        if (_taskbar is not null)
        {
            try { _taskbar.SetProgressState(_windowHandle, TBPFLAG.TBPF_NOPROGRESS); }
            catch (Exception ex) { Serilog.Log.Debug(ex, "Unable to clear taskbar progress"); }
        }
        _disposed = true;
        _monitor?.Dispose();
        _monitor = null;
        ReleaseTaskbar();
    }
}
