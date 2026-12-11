using System;
using System.Globalization;

namespace OpenCity.CrowdData
{
    /// <summary>
    /// A fixed-bin histogram for per-frame smoke measures (lane U7b: the near rigs' gait, a few hundred values a frame for minutes):
    /// constant memory, percentiles to a bin's width, the exact largest value and mean. Values past the range land in the end bins.
    /// </summary>
    public sealed class CrowdHistogram
    {
        public readonly double Min, Max, Step;
        private readonly long[] bins;

        public long Count { get; private set; }
        public double Sum { get; private set; }
        public double Largest { get; private set; } = double.NegativeInfinity;
        public double Mean => Count > 0 ? Sum / Count : 0;

        public CrowdHistogram(double min, double max, double step)
        {
            Min = min; Max = max; Step = step;
            bins = new long[Math.Max(1, (int)Math.Ceiling((max - min) / step))];
        }

        public void Add(double v)
        {
            if (double.IsNaN(v)) return;
            int b = (int)((v - Min) / Step);
            bins[b < 0 ? 0 : b >= bins.Length ? bins.Length - 1 : b]++;
            Count++;
            Sum += v;
            if (v > Largest) Largest = v;
        }

        /// <summary>The value under which a fraction <paramref name="q"/> of the values fall (the bin's upper edge; 0 when empty).</summary>
        public double Percentile(double q)
        {
            if (Count == 0) return 0;
            long want = (long)Math.Ceiling(q * Count), seen = 0;
            if (want < 1) want = 1;
            for (int b = 0; b < bins.Length; b++)
            {
                seen += bins[b];
                if (seen >= want) return Math.Min(Min + (b + 1) * Step, Math.Max(Largest, Min + b * Step));
            }
            return Largest;
        }

        /// <summary>The share of values under <paramref name="v"/> (by bins).</summary>
        public double ShareBelow(double v)
        {
            if (Count == 0) return 0;
            long n = 0;
            for (int b = 0; b < bins.Length && Min + (b + 1) * Step <= v; b++) n += bins[b];
            return (double)n / Count;
        }

        public void Clear()
        {
            Array.Clear(bins, 0, bins.Length);
            Count = 0; Sum = 0; Largest = double.NegativeInfinity;
        }

        /// <summary>{"n", "mean", "p50", "p95", "p99", "max"} (values to 2 decimals).</summary>
        public string Json() => string.Format(CultureInfo.InvariantCulture,
            "{{\"n\": {0}, \"mean\": {1:0.00}, \"p50\": {2:0.00}, \"p95\": {3:0.00}, \"p99\": {4:0.00}, \"max\": {5:0.00}}}",
            Count, Mean, Percentile(0.5), Percentile(0.95), Percentile(0.99), Count > 0 ? Largest : 0);
    }
}
