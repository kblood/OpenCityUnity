using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace OpenCity.Smoke
{
    /// <summary>
    /// Keeps the window of an off-screen smoke (--offscreen after "--") hidden and out of the foreground, from the first
    /// script that runs until the player quits.
    ///
    /// Starting the process hidden (SW_HIDE) is not enough on its own: the Unity player creates its window hidden, then
    /// shows it itself once its first frame is drawn, and that show briefly made the window visible and the foreground
    /// window (measured with tools/window-watch). So before the first frame this guard:
    ///   - subclasses the player's top-level windows and clears SWP_SHOWWINDOW (adding SWP_NOACTIVATE) in every
    ///     WM_WINDOWPOSCHANGING, which is how ShowWindow and SetWindowPos show a window: the show never happens;
    ///   - installs a thread CBT hook that subclasses any top-level window the main thread creates later and refuses to
    ///     activate the player's windows (HCBT_ACTIVATE), so the desktop's focus never moves.
    /// Each frame <see cref="Tick"/> hides a window that is visible anyway (ShowWindow SW_HIDE), as a last resort, and the
    /// counts go to results.json ("display.guard"). Windows standalone only; elsewhere it does nothing.
    ///
    /// This is the fallback for a player on the user's desktop. It cannot stop the foreground switch itself: on an idle
    /// desktop (foreground lock timeout expired) Unity's activation of its window first takes the foreground from the
    /// user's window and only then reaches HCBT_ACTIVATE, so refusing it leaves no foreground window at all (measured
    /// 2026-12-10, 7 of 7 launches). gpu-run therefore starts headless players on a private desktop (<see cref="SmokeDesktop"/>),
    /// where the guard stands down.
    /// </summary>
    public static class SmokeWindowGuard
    {
        public static bool Installed { get; private set; }
        /// <summary>Was the guard installed in this run (it stays true after <see cref="Release"/>)?</summary>
        public static bool Used { get; private set; }
        public static int HookedWindows { get; private set; }
        public static int BlockedShows { get; private set; }
        public static int BlockedActivations { get; private set; }
        public static int HiddenAfterShow { get; private set; }

        /// <summary>Is --offscreen among the smoke args (after "--", or anywhere without one)?</summary>
        public static bool Requested(string[] argv)
        {
            int cut = Array.IndexOf(argv, "--");
            for (int i = cut < 0 ? 0 : cut + 1; i < argv.Length; i++)
                if (argv[i] == "--offscreen") return true;
            return false;
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        const int GWLP_WNDPROC = -4;
        const uint WM_WINDOWPOSCHANGING = 0x0046, WM_NCDESTROY = 0x0082;
        const int SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040;
        const int WH_CBT = 5, HCBT_ACTIVATE = 5, HCBT_CREATEWND = 3, SW_HIDE = 0;
        const int GWL_STYLE = -16;
        const long WS_CHILD = 0x40000000L;

        delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
        delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern IntPtr CallWindowProcW(IntPtr previous, IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookExW(int idHook, HookProc proc, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr hwnd, System.Text.StringBuilder name, int max);
        [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);

        // The delegates stay referenced for the life of the process: native code holds pointers to them.
        static readonly WndProc wndProc = GuardProc;
        static readonly HookProc cbtProc = CbtProc;
        static readonly EnumWindowsProc visit = Visit;
        static IntPtr wndProcPtr, cbtHook;
        static readonly Dictionary<IntPtr, IntPtr> previous = new Dictionary<IntPtr, IntPtr>();
        static uint ownPid, mainThread;
        static bool hideVisible;
        static readonly System.Text.StringBuilder className = new System.Text.StringBuilder(64);

        // Before any scene loads, so before the player's first frame (when it would show its window).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Early()
        {
            if (!Requested(Environment.GetCommandLineArgs())) return;
            // On gpu-run's private desktop nothing the window does reaches the user's desktop: it may show and render.
            if (SmokeDesktop.RenderToWindow) { Debug.Log($"[smoke] window guard: not needed on private desktop {SmokeDesktop.Name}"); return; }
            try
            {
                ownPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
                mainThread = GetCurrentThreadId();
                wndProcPtr = Marshal.GetFunctionPointerForDelegate(wndProc);
                cbtHook = SetWindowsHookExW(WH_CBT, cbtProc, IntPtr.Zero, GetCurrentThreadId());
                hideVisible = true;
                EnumWindows(visit, IntPtr.Zero);
                Installed = Used = true;
                Application.quitting += Release;
                Debug.Log($"[smoke] window guard: {HookedWindows} window(s) subclassed, CBT hook {(cbtHook != IntPtr.Zero ? "on" : "failed")}");
            }
            catch (Exception e) { Debug.LogWarning($"[smoke] window guard failed: {e.Message}"); }
        }

        /// <summary>
        /// Puts the original window procs back and removes the CBT hook. Call before quitting (also on
        /// Application.quitting): the windows are destroyed after the managed runtime shuts down, and a window proc or hook
        /// left pointing into it then crashes the player on exit (0xC000041D).
        /// </summary>
        public static void Release()
        {
            if (!Installed) return;
            Installed = false;
            foreach (var pair in previous) SetWindowLongPtr(pair.Key, GWLP_WNDPROC, pair.Value);
            previous.Clear();
            if (cbtHook != IntPtr.Zero) { UnhookWindowsHookEx(cbtHook); cbtHook = IntPtr.Zero; }
        }

        /// <summary>Hooks new top-level windows and hides any that is visible anyway. Call once per frame.</summary>
        public static void Tick()
        {
            if (!Installed) return;
            hideVisible = true;
            EnumWindows(visit, IntPtr.Zero);
        }

        [AOT.MonoPInvokeCallback(typeof(EnumWindowsProc))]
        static bool Visit(IntPtr hwnd, IntPtr lParam)
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid != ownPid) return true;
            Subclass(hwnd);
            if (hideVisible && IsWindowVisible(hwnd)) { ShowWindow(hwnd, SW_HIDE); HiddenAfterShow++; }
            return true;
        }

        /// <summary>Subclasses a top-level Unity window of the main thread (the window proc then runs on that thread only).</summary>
        static void Subclass(IntPtr hwnd)
        {
            if (previous.ContainsKey(hwnd)) return;
            if (GetWindowThreadProcessId(hwnd, out _) != mainThread) return;
            if ((GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64() & WS_CHILD) != 0) return;
            className.Length = 0;
            if (GetClassNameW(hwnd, className, className.Capacity) <= 0 || className.ToString() != "UnityWndClass") return;
            IntPtr old = SetWindowLongPtr(hwnd, GWLP_WNDPROC, wndProcPtr);
            if (old == IntPtr.Zero || old == wndProcPtr) return;
            previous[hwnd] = old;
            HookedWindows++;
        }

        [AOT.MonoPInvokeCallback(typeof(WndProc))]
        static IntPtr GuardProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero)
            {
                // WINDOWPOS: hwnd, hwndInsertAfter, x, y, cx, cy, flags.
                int offset = 2 * IntPtr.Size + 16;
                int flags = Marshal.ReadInt32(lParam, offset);
                if ((flags & SWP_SHOWWINDOW) != 0)
                {
                    Marshal.WriteInt32(lParam, offset, (flags & ~SWP_SHOWWINDOW) | SWP_NOACTIVATE);
                    BlockedShows++;
                }
            }
            IntPtr prev = previous.TryGetValue(hwnd, out var p) ? p : IntPtr.Zero;
            if (msg == WM_NCDESTROY) previous.Remove(hwnd);
            return prev != IntPtr.Zero ? CallWindowProcW(prev, hwnd, msg, wParam, lParam) : DefWindowProcW(hwnd, msg, wParam, lParam);
        }

        [AOT.MonoPInvokeCallback(typeof(HookProc))]
        static IntPtr CbtProc(int code, IntPtr wParam, IntPtr lParam)
        {
            // wParam is the window in both cases; a non-zero return refuses the activation. The hook sees this (main)
            // thread's windows only, which are the player's.
            if (code == HCBT_ACTIVATE) { BlockedActivations++; return (IntPtr)1; }
            IntPtr result = CallNextHookEx(cbtHook, code, wParam, lParam);
            if (code == HCBT_CREATEWND) Subclass(wParam);
            return result;
        }
#else
        public static void Tick() { }
        public static void Release() { }
#endif
    }
}
