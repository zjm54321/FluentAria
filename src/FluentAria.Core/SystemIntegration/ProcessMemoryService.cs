using System.Diagnostics;
using System.Runtime;
using FluentAria.Core.Contracts;
using Windows.Win32;

namespace FluentAria.Core.SystemIntegration;

public sealed class ProcessMemoryService : IProcessMemoryService
{
    public void TrimCurrentProcessWorkingSet()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        using var process = Process.GetCurrentProcess();
        PInvoke.EmptyWorkingSet(process.SafeHandle);
    }
}
