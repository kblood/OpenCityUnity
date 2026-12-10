using System;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenCity.Smoke
{
    /// <summary>
    /// Is this player on a private desktop? gpu-run (OpenCity scripts/lib/private-desktop.ps1) starts a headless smoke on
    /// a desktop of its own, named <see cref="Prefix"/>&lt;pid&gt;, in the user's window station. A window there is never
    /// drawn on the screen, and Windows keeps one foreground window per desktop, so nothing the player does (Unity shows
    /// and activates its window during start-up) can take the focus from the user's desktop. The player then renders
    /// exactly as windowed (its own shown window, back buffer, present), and the headless shots are the windowed pixels.
    /// On the user's desktop ("Default") an --offscreen smoke falls back to the hidden window, <see cref="SmokeWindowGuard"/>
    /// and <see cref="SmokeDisplay"/>. Windows standalone only; elsewhere <see cref="Name"/> is null.
    /// </summary>
    public static class SmokeDesktop
    {
        /// <summary>The name gpu-run gives a private smoke desktop, followed by the launcher's pid.</summary>
        public const string Prefix = "OpenCitySmoke-";

        /// <summary>
        /// Forces the off-screen render texture (<see cref="SmokeDisplay"/>) on a private desktop too, to test that
        /// fallback where it cannot take the focus: environment variable OPENCITY_SMOKE_OFFSCREEN=rt.
        /// </summary>
        public const string ForceRtVariable = "OPENCITY_SMOKE_OFFSCREEN";

        /// <summary>Is <paramref name="name"/> a private smoke desktop (gpu-run's), not the user's or another one?</summary>
        public static bool IsPrivateName(string name) => name != null && name.StartsWith(Prefix, StringComparison.Ordinal) && name.Length > Prefix.Length;

        static bool read;
        static string name;

        /// <summary>The desktop of the calling (main) thread, e.g. "Default"; null where it cannot tell (not Windows).</summary>
        public static string Name
        {
            get
            {
                if (!read) { read = true; name = ReadName(); }
                return name;
            }
        }

        /// <summary>Is this player on gpu-run's private desktop?</summary>
        public static bool Private => IsPrivateName(Name);

        /// <summary>Should an --offscreen smoke render to its own window on the private desktop (else the render texture)?</summary>
        public static bool RenderToWindow => Private && Environment.GetEnvironmentVariable(ForceRtVariable) != "rt";

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint threadId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetUserObjectInformationW(IntPtr handle, int index, StringBuilder info, int length, out int needed);
        const int UOI_NAME = 2;

        static string ReadName()
        {
            try
            {
                IntPtr desktop = GetThreadDesktop(GetCurrentThreadId()); // not to be closed
                if (desktop == IntPtr.Zero) return null;
                var buffer = new StringBuilder(256);
                return GetUserObjectInformationW(desktop, UOI_NAME, buffer, buffer.Capacity * 2, out _) ? buffer.ToString() : null;
            }
            catch { return null; }
        }
#else
        static string ReadName() => null;
#endif
    }
}
