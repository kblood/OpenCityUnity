using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine.LowLevel;

namespace OpenCity.Smoke
{
    /// <summary>
    /// Main-thread time per engine subsystem, for a smoke's cost windows (lane U7b follow-up: where the crowd's frame goes in a
    /// player build, without a profiler attached). <see cref="Install"/> puts a stopwatch mark before and after every
    /// subsystem of the player loop (PreLateUpdate.DirectorUpdateAnimationBegin, PostLateUpdate.UpdateAllSkinnedMeshes,
    /// PostLateUpdate.FinishFrameRendering, the scripts' Update and so on); <see cref="Mark"/> takes the running totals, and two
    /// marks give the mean per frame between them. The marks cost about 0.1 microseconds each (two per subsystem, ~200 a
    /// frame). A smoke installs it; nothing else does.
    /// </summary>
    public static class LoopTimer
    {
        static string[] names = new string[0];
        static long[] ticks = new long[0];
        static long frames, begun;

        public static bool Installed { get; private set; }

        /// <summary>The running totals: ticks per subsystem and the frames counted.</summary>
        public readonly struct Totals
        {
            public readonly long[] Ticks;
            public readonly long Frames;
            public Totals(long[] t, long f) { Ticks = t; Frames = f; }
        }

        public static void Install()
        {
            if (Installed) return;
            var root = PlayerLoop.GetCurrentPlayerLoop();
            var found = new List<string>();
            var top = root.subSystemList;
            for (int t = 0; t < top.Length; t++)
            {
                var phase = top[t];
                if (phase.subSystemList == null || phase.subSystemList.Length == 0) continue;
                var wrapped = new List<PlayerLoopSystem>(phase.subSystemList.Length * 3);
                for (int s = 0; s < phase.subSystemList.Length; s++)
                {
                    var sub = phase.subSystemList[s];
                    int index = found.Count;
                    found.Add((phase.type != null ? phase.type.Name : "?") + "." + (sub.type != null ? sub.type.Name : "?"));
                    wrapped.Add(new PlayerLoopSystem { type = typeof(LoopTimer), updateDelegate = () => begun = Stopwatch.GetTimestamp() });
                    wrapped.Add(sub);
                    wrapped.Add(new PlayerLoopSystem { type = typeof(LoopTimer), updateDelegate = () => ticks[index] += Stopwatch.GetTimestamp() - begun });
                }
                if (t == 0) wrapped.Insert(0, new PlayerLoopSystem { type = typeof(LoopTimer), updateDelegate = () => frames++ });
                phase.subSystemList = wrapped.ToArray();
                top[t] = phase;
            }
            names = found.ToArray();
            ticks = new long[names.Length];
            root.subSystemList = top;
            PlayerLoop.SetPlayerLoop(root);
            Installed = true;
        }

        /// <summary>The subsystem that took longest since <paramref name="mark"/> was last filled, which is filled again (no allocation after the first).</summary>
        public static string Longest(ref long[] mark, out double ms)
        {
            ms = 0;
            int worst = -1;
            bool filled = mark != null && mark.Length == ticks.Length;
            if (!filled) mark = new long[ticks.Length];
            for (int i = 0; i < ticks.Length; i++)
            {
                double took = filled ? (ticks[i] - mark[i]) * 1000.0 / Stopwatch.Frequency : 0;
                if (took > ms) { ms = took; worst = i; }
                mark[i] = ticks[i];
            }
            return worst < 0 ? "" : names[worst];
        }

        public static Totals Mark() => new Totals((long[])ticks.Clone(), frames);

        /// <summary>Mean ms per frame per subsystem between two marks.</summary>
        public static Dictionary<string, double> Between(Totals a, Totals b)
        {
            var ms = new Dictionary<string, double>();
            long n = b.Frames - a.Frames;
            if (n <= 0 || a.Ticks == null || b.Ticks == null) return ms;
            for (int i = 0; i < names.Length && i < a.Ticks.Length && i < b.Ticks.Length; i++)
                ms[names[i]] = (b.Ticks[i] - a.Ticks[i]) * 1000.0 / Stopwatch.Frequency / n;
            return ms;
        }

        /// <summary>{"Subsystem": ms, ...} of the subsystems at or over <paramref name="floor"/> ms, largest first.</summary>
        public static string Json(Dictionary<string, double> ms, double floor = 0.005)
        {
            var sb = new StringBuilder("{");
            bool first = true;
            foreach (var kv in ms.Where(kv => System.Math.Abs(kv.Value) >= floor).OrderByDescending(kv => System.Math.Abs(kv.Value)))
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append('"').Append(kv.Key).Append("\":").Append(kv.Value.ToString("0.000", CultureInfo.InvariantCulture));
            }
            return sb.Append('}').ToString();
        }

        /// <summary>Per subsystem: <paramref name="on"/> less <paramref name="off"/>.</summary>
        public static Dictionary<string, double> Difference(Dictionary<string, double> on, Dictionary<string, double> off)
        {
            var d = new Dictionary<string, double>();
            foreach (var kv in on) d[kv.Key] = kv.Value - (off.TryGetValue(kv.Key, out double o) ? o : 0);
            return d;
        }
    }
}
