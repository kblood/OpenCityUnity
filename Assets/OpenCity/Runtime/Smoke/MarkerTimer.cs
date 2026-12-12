using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;

namespace OpenCity.Smoke
{
    /// <summary>
    /// Profiler marker time per frame for a smoke's cost windows, from ProfilerRecorders on every available marker whose name
    /// holds one of <see cref="Begin"/>'s patterns (all threads, the samples of a frame summed): in a development player the
    /// engine's own markers (Animator, skinning, IK, the director) are all there, so a crowd window less its "-off" window
    /// says what the animation and skinning of the crowd cost, thread by thread summed (lane U7b follow-up 2). A release
    /// player has few of them. Nothing runs unless a smoke asks.
    /// </summary>
    public sealed class MarkerTimer : IDisposable
    {
        readonly List<(string name, ProfilerRecorder rec)> recorders = new List<(string, ProfilerRecorder)>();
        readonly double[] sums;
        long frames;

        MarkerTimer(IEnumerable<(string, ProfilerRecorder)> list)
        {
            recorders.AddRange(list);
            sums = new double[recorders.Count];
        }

        /// <summary>Starts a recorder on each time marker whose name contains one of <paramref name="patterns"/> (ordinal,
        /// case-insensitive), at most <paramref name="most"/>.</summary>
        public static MarkerTimer Begin(string[] patterns, int most = 160)
        {
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            var list = new List<(string, ProfilerRecorder)>();
            var seen = new HashSet<string>();
            foreach (var h in handles)
            {
                var d = ProfilerRecorderHandle.GetDescription(h);
                if (d.UnitType != ProfilerMarkerDataUnit.TimeNanoseconds || string.IsNullOrEmpty(d.Name) || !seen.Add(d.Name)) continue;
                if (!patterns.Any(p => d.Name.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                // Started now (Default does not start a recorder: the first dev player's markers were all 0), every thread's
                // samples summed (the Animator and skinning run on job workers), as WalkProbe's.
                list.Add((d.Name, new ProfilerRecorder(h, 1, ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately)));
                if (list.Count >= most) break;
            }
            return new MarkerTimer(list);
        }

        /// <summary>How many markers are recorded.</summary>
        public int Count => recorders.Count;

        /// <summary>Adds last frame's time of every marker (call once a frame).</summary>
        public void Sample()
        {
            frames++;
            for (int i = 0; i < recorders.Count; i++)
            {
                var r = recorders[i].rec;
                if (r.Valid) sums[i] += r.LastValue;
            }
        }

        /// <summary>Mean ms a frame per marker so far.</summary>
        public Dictionary<string, double> Means()
        {
            var m = new Dictionary<string, double>();
            for (int i = 0; i < recorders.Count; i++) m[recorders[i].name] = frames > 0 ? sums[i] / frames / 1e6 : 0;
            return m;
        }

        public void Dispose()
        {
            foreach (var (_, r) in recorders) r.Dispose();
            recorders.Clear();
        }

        /// <summary>JSON object of the markers at or over <paramref name="min"/> ms, largest first.</summary>
        public static string Json(Dictionary<string, double> ms, double min)
        {
            var sb = new StringBuilder("{");
            bool first = true;
            foreach (var kv in ms.Where(kv => Math.Abs(kv.Value) >= min).OrderByDescending(kv => kv.Value))
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append('"').Append(kv.Key.Replace("\"", "'")).Append("\":").Append(kv.Value.ToString("0.000", CultureInfo.InvariantCulture));
            }
            return sb.Append('}').ToString();
        }

        /// <summary>on less off, per marker in either.</summary>
        public static Dictionary<string, double> Difference(Dictionary<string, double> on, Dictionary<string, double> off)
        {
            var d = new Dictionary<string, double>();
            foreach (var kv in on) d[kv.Key] = kv.Value - (off.TryGetValue(kv.Key, out var o) ? o : 0);
            foreach (var kv in off) if (!on.ContainsKey(kv.Key)) d[kv.Key] = -kv.Value;
            return d;
        }
    }
}
