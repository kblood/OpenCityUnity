using System;
using System.Collections.Generic;

namespace OpenCity.Smoke
{
    /// <summary>Percentiles and hitch counts over a series of frame times in milliseconds. Engine-free.</summary>
    public static class FrameStats
    {
        public struct Summary
        {
            public int Count;
            public double P50, P95, P99, Max, Mean;
            public int Over33Ms, Over50Ms, Over100Ms;
        }

        /// <summary>Nearest-rank percentile (p in 0..100) of an already sorted list.</summary>
        public static double Percentile(IReadOnlyList<double> sorted, double p)
        {
            if (sorted == null || sorted.Count == 0) return double.NaN;
            if (p <= 0) return sorted[0];
            if (p >= 100) return sorted[sorted.Count - 1];
            int rank = (int)Math.Ceiling(p / 100.0 * sorted.Count);
            return sorted[Math.Max(0, Math.Min(sorted.Count - 1, rank - 1))];
        }

        public static Summary Summarize(IEnumerable<double> values)
        {
            var list = new List<double>();
            foreach (double v in values) if (!double.IsNaN(v) && !double.IsInfinity(v)) list.Add(v);
            var s = new Summary { Count = list.Count };
            if (list.Count == 0) { s.P50 = s.P95 = s.P99 = s.Max = s.Mean = double.NaN; return s; }
            list.Sort();
            double sum = 0;
            foreach (double v in list)
            {
                sum += v;
                if (v > 33.3) s.Over33Ms++;
                if (v > 50) s.Over50Ms++;
                if (v > 100) s.Over100Ms++;
            }
            s.Mean = sum / list.Count;
            s.P50 = Percentile(list, 50);
            s.P95 = Percentile(list, 95);
            s.P99 = Percentile(list, 99);
            s.Max = list[list.Count - 1];
            return s;
        }
    }
}
