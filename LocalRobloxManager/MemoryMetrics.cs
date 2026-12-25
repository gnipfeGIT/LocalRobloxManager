using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LocalRobloxManager;

public sealed record MemoryMetrics(double WorkingSetMb, double? PrivateWorkingSetMb, double PrivateCommitMb)
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Counters
    {
        public uint Size, PageFaults;
        public nuint PeakWorkingSet, WorkingSet, PeakPagedPool, PagedPool, PeakNonPagedPool, NonPagedPool,
            Pagefile, PeakPagefile, PrivateCommit, PrivateWorkingSet;
        public ulong SharedCommit;
    }
    public static MemoryMetrics Read(SafeProcessHandle handle)
    {
        var counters = new Counters { Size = (uint)Marshal.SizeOf<Counters>() };
        if (K32GetProcessMemoryInfo(handle, ref counters, counters.Size))
            return new((double)counters.WorkingSet / 1048576, (double)counters.PrivateWorkingSet / 1048576, (double)counters.PrivateCommit / 1048576);
        // EX2 requires a recent Windows release. Older systems can still report total WS and commit.
        counters.Size = 80;
        if (K32GetProcessMemoryInfo(handle, ref counters, counters.Size))
            return new((double)counters.WorkingSet / 1048576, null, (double)counters.PrivateCommit / 1048576);
        throw new Core.UserMessageException("Windows could not read this client's memory counters.");
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool K32GetProcessMemoryInfo(SafeProcessHandle process, ref Counters counters, uint size);
}
