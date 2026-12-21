using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// CPU time beside wall time (lane U5 polish 2: the PhysX step spikes): the calling thread's and the whole process's CPU
    /// cycles (Windows QueryThreadCycleTime / QueryProcessCycleTime) as milliseconds at the cycle counter's measured rate, and
    /// what the host does to the process (its priority class, a job object's CPU rate cap: the farm runner's governor). A step
    /// whose wall time is long while neither the thread nor the process used the CPU for it was not running: the OS held it.
    /// Elsewhere (no kernel32) every reading is 0 and <see cref="Available"/> false.
    /// </summary>
    public static class CpuClock
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [DllImport("kernel32.dll")] static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);
        [DllImport("kernel32.dll")] static extern bool QueryProcessCycleTime(IntPtr process, out ulong cycles);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern uint GetPriorityClass(IntPtr process);
        [DllImport("kernel32.dll")] static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool result);
        [DllImport("kernel32.dll")] static extern bool QueryInformationJobObject(IntPtr job, int infoClass, out CpuRateInfo info, int length, IntPtr returned);

        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        /// <summary>CPU time the whole PC has used so far, every core and every program (ms; the idle time taken off the kernel's).</summary>
        public static double MachineMs() => GetSystemTimes(out long idle, out long kernel, out long user) ? (kernel + user - idle) / 1e4 : 0;

        [StructLayout(LayoutKind.Sequential)]
        struct CpuRateInfo { public uint ControlFlags, Rate; }

        public static bool Available => true;
        public static ulong Thread() => QueryThreadCycleTime(GetCurrentThread(), out ulong c) ? c : 0;
        public static ulong Process() => QueryProcessCycleTime(GetCurrentProcess(), out ulong c) ? c : 0;

        /// <summary>The process's priority class as Windows names it (0x40 idle .. 0x80 high), or 0.</summary>
        public static uint PriorityClass() => GetPriorityClass(GetCurrentProcess());

        /// <summary>Whether the process runs in a job object, and the job's CPU rate control (flags, rate in 1/100 % or weight).</summary>
        public static (bool inJob, uint flags, uint rate) Job()
        {
            if (!IsProcessInJob(GetCurrentProcess(), IntPtr.Zero, out bool inJob) || !inJob) return (false, 0, 0);
            // JobObjectCpuRateControlInformation = 15; NULL = the job of the calling process
            return QueryInformationJobObject(IntPtr.Zero, 15, out CpuRateInfo info, Marshal.SizeOf<CpuRateInfo>(), IntPtr.Zero)
                ? (true, info.ControlFlags, info.Rate) : (true, 0, 0);
        }
#else
        public static bool Available => false;
        public static ulong Thread() => 0;
        public static ulong Process() => 0;
        public static double MachineMs() => 0;
        public static uint PriorityClass() => 0;
        public static (bool inJob, uint flags, uint rate) Job() => (false, 0, 0);
#endif

        static double cyclesPerMs;

        /// <summary>Cycle counter ticks per millisecond, measured once by spinning (the fastest of three 8 ms spins).</summary>
        public static double CyclesPerMs
        {
            get
            {
                if (cyclesPerMs > 0 || !Available) return cyclesPerMs;
                double best = 0;
                for (int k = 0; k < 3; k++)
                {
                    long w0 = Stopwatch.GetTimestamp();
                    ulong c0 = Thread();
                    while ((Stopwatch.GetTimestamp() - w0) * 1000.0 / Stopwatch.Frequency < 8.0) { }
                    ulong c1 = Thread();
                    double ms = (Stopwatch.GetTimestamp() - w0) * 1000.0 / Stopwatch.Frequency;
                    best = Math.Max(best, (c1 - c0) / ms);
                }
                cyclesPerMs = best;
                return cyclesPerMs;
            }
        }

        /// <summary>A cycle count as milliseconds at <see cref="CyclesPerMs"/>.</summary>
        public static float Ms(ulong cycles) => CyclesPerMs > 0 ? (float)(cycles / CyclesPerMs) : 0f;
    }
}
