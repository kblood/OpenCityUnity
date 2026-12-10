using System;
using System.Runtime.InteropServices;

namespace OpenCity.Smoke
{
    /// <summary>
    /// This process's video memory as DXGI reports it (IDXGIAdapter3.QueryVideoMemoryInfo, summed over the adapters).
    /// Release players have no "Gfx Used Memory" profiler counter (its recorder is never valid there), so the smoke
    /// reads the OS figure instead: the same number Task Manager shows as the process's dedicated GPU memory.
    /// Windows only; elsewhere, or when DXGI cannot say, the figures are -1.
    /// </summary>
    static class GpuMemory
    {
        public struct Sample { public long LocalBytes, NonLocalBytes, BudgetBytes; }

        [StructLayout(LayoutKind.Sequential)]
        struct VideoMemoryInfo { public ulong Budget, CurrentUsage, AvailableForReservation, CurrentReservation; }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int QueryInterfaceFn(IntPtr self, ref Guid riid, out IntPtr obj);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint ReleaseFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumAdapters1Fn(IntPtr self, uint index, out IntPtr adapter);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int QueryVideoMemoryInfoFn(IntPtr self, uint node, int group, out VideoMemoryInfo info);

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);
#else
        static int CreateDXGIFactory1(ref Guid riid, out IntPtr factory) { factory = IntPtr.Zero; return -1; }
#endif

        // Vtable slots: IUnknown 0-2, IDXGIObject 3-6, IDXGIFactory 7-11, IDXGIFactory1.EnumAdapters1 12;
        // IDXGIAdapter 7-9, IDXGIAdapter1 10, IDXGIAdapter2 11, IDXGIAdapter3 12-13 then QueryVideoMemoryInfo 14.
        const int QueryInterfaceSlot = 0, ReleaseSlot = 2, EnumAdapters1Slot = 12, QueryVideoMemoryInfoSlot = 14;
        const int LocalGroup = 0, NonLocalGroup = 1;

        static T Slot<T>(IntPtr com, int index) where T : class =>
            Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(com), index * IntPtr.Size), typeof(T)) as T;

        static void Release(IntPtr com) { if (com != IntPtr.Zero) Slot<ReleaseFn>(com, ReleaseSlot)(com); }

        static bool unavailable;

        /// <summary>The process's current video memory use; all -1 when it cannot be read (and from then on).</summary>
        public static Sample Read()
        {
            var none = new Sample { LocalBytes = -1, NonLocalBytes = -1, BudgetBytes = -1 };
            if (unavailable) return none;
            IntPtr factory = IntPtr.Zero;
            try
            {
                var factoryId = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
                var adapter3Id = new Guid("645967a4-1392-4310-a798-8053ce3e93fd"); // IDXGIAdapter3
                if (CreateDXGIFactory1(ref factoryId, out factory) < 0 || factory == IntPtr.Zero) { unavailable = true; return none; }
                var enumAdapters = Slot<EnumAdapters1Fn>(factory, EnumAdapters1Slot);
                var sum = new Sample();
                bool any = false;
                for (uint i = 0; i < 16 && enumAdapters(factory, i, out IntPtr adapter) >= 0; i++)
                {
                    try
                    {
                        if (Slot<QueryInterfaceFn>(adapter, QueryInterfaceSlot)(adapter, ref adapter3Id, out IntPtr adapter3) < 0) continue;
                        try
                        {
                            var query = Slot<QueryVideoMemoryInfoFn>(adapter3, QueryVideoMemoryInfoSlot);
                            if (query(adapter3, 0, LocalGroup, out var local) >= 0)
                            {
                                sum.LocalBytes += (long)local.CurrentUsage;
                                sum.BudgetBytes = Math.Max(sum.BudgetBytes, (long)local.Budget);
                                any = true;
                            }
                            if (query(adapter3, 0, NonLocalGroup, out var nonLocal) >= 0) sum.NonLocalBytes += (long)nonLocal.CurrentUsage;
                        }
                        finally { Release(adapter3); }
                    }
                    finally { Release(adapter); }
                }
                if (!any) { unavailable = true; return none; }
                return sum;
            }
            catch (Exception) { unavailable = true; return none; }
            finally { Release(factory); }
        }
    }
}
