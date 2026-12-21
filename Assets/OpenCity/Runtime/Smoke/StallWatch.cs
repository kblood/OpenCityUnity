using System;
using System.Diagnostics;
using System.Threading;
using Debug = UnityEngine.Debug;

namespace OpenCity.Smoke
{
    /// <summary>
    /// A hang watchdog for smoke runs (lane mission-objectives): a background thread that notices when the main thread stops
    /// beating (<see cref="Beat"/> each frame) and logs the last breadcrumbs the main thread and the crowd worker left
    /// (<see cref="Main"/>, <see cref="Worker"/>). After <see cref="KillAfterSeconds"/> without a beat it ends the process, so a
    /// frozen player does not hold the shared GPU lock for the rest of the job's time. Off unless <see cref="Start"/> was called;
    /// costs a volatile write per beat and per crumb.
    /// </summary>
    public static class StallWatch
    {
        public const double ReportSeconds = 20, KillAfterSeconds = 120;

        static long beat;
        static volatile string main = "", worker = "";
        static Thread thread;

        /// <summary>The main thread's last breadcrumb.</summary>
        public static string Main { get => main; set => main = value ?? ""; }
        /// <summary>The crowd worker's last breadcrumb (set inside the mission walkers' pass).</summary>
        public static string Worker { get => worker; set => worker = value ?? ""; }

        /// <summary>The main thread is alive (call once a frame).</summary>
        public static void Beat() => Interlocked.Increment(ref beat);

        /// <summary>Starts the watchdog once (smoke runs only); <paramref name="kill"/> lets it end a frozen process.</summary>
        public static void Start(bool kill)
        {
            if (thread != null) return;
            thread = new Thread(() => Watch(kill)) { IsBackground = true, Name = "OpenCity stall watch" };
            thread.Start();
        }

        static void Watch(bool kill)
        {
            long last = Interlocked.Read(ref beat);
            var still = Stopwatch.StartNew();
            double reported = 0;
            while (true)
            {
                Thread.Sleep(1000);
                long now = Interlocked.Read(ref beat);
                if (now != last)
                {
                    if (reported > 0) Debug.Log($"[stall] the main thread beats again after {still.Elapsed.TotalSeconds:0} s");
                    last = now;
                    still.Restart();
                    reported = 0;
                    continue;
                }
                double s = still.Elapsed.TotalSeconds;
                if (s >= ReportSeconds && s - reported >= ReportSeconds)
                {
                    reported = s;
                    Debug.LogError($"[stall] no main-thread frame for {s:0} s; main at \"{main}\", crowd worker at \"{worker}\"");
                }
                if (kill && s >= KillAfterSeconds)
                {
                    Debug.LogError($"[stall] ending the frozen player after {s:0} s (main at \"{main}\", worker at \"{worker}\")");
                    Thread.Sleep(500);
                    Process.GetCurrentProcess().Kill();
                    return;
                }
            }
        }
    }
}
