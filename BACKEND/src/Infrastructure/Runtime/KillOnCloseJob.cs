using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LocalAiServer.Infrastructure.Runtime;

/// <summary>
/// Ties the engine process to the server process with a Windows job object (JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE): if the server exits or
/// crashes, Windows kills the engine too, so no orphaned llama-server keeps holding gigabytes of memory.
/// </summary>
internal static class KillOnCloseJob
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimit
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimit
    {
        public BasicLimit Basic;
        public IoCounters Io;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimit info, uint length);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    private const uint KillOnJobClose = 0x2000;
    private const int ExtendedLimitInformation = 9;
    private static IntPtr _job;
    private static readonly Lock Gate = new();

    public static void Assign(Process p)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            lock (Gate)
            {
                if (_job == IntPtr.Zero)
                {
                    var job = CreateJobObject(IntPtr.Zero, null);
                    if (job == IntPtr.Zero) return;
                    var info = new ExtendedLimit { Basic = new BasicLimit { LimitFlags = KillOnJobClose } };
                    if (!SetInformationJobObject(job, ExtendedLimitInformation, ref info, (uint)Marshal.SizeOf<ExtendedLimit>())) return;
                    _job = job; // intentionally never closed: it closes with this process, which is exactly when the engine must die
                }
                AssignProcessToJobObject(_job, p.Handle);
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException) { }
    }
}
