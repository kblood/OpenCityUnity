using System;
using GameSystems.Crowd;

namespace OpenCity.CrowdData
{
    /// <summary>
    /// The crowd of a quality tier (SLICE_PLAN 3.1): how many walkers draw as full rigs (near), as cheaper rigs (mid) and as
    /// instanced bodies (far), and the simulation behind them. The browser tiers (combat/quality.js COMBAT_QUALITY: 56/36/18/8
    /// people) scale up: the radii grow with the square root of the count, the update rate stays the browser's.
    /// </summary>
    public sealed class CrowdTier
    {
        public string Name;
        public int Near, Mid, Far;
        /// <summary>Walkers within this many metres move every crowd tick (CrowdQuality.Near).</summary>
        public double SimRadius;
        /// <summary>Walkers within this many metres are drawn (CrowdQuality.Far).</summary>
        public double DrawRadius;
        public double Hz;
        /// <summary>Walkers placed per population tick while the crowd fills up.</summary>
        public int Refill;

        public int Total => Near + Mid + Far;

        public CrowdQuality Quality() => new CrowdQuality(Name, Total, SimRadius, DrawRadius, Hz);

        public static readonly CrowdTier Minimal = new CrowdTier { Name = "MINIMAL", Near = 15, Mid = 60, Far = 200, SimRadius = 30, DrawRadius = 150, Hz = 8, Refill = 10 };
        public static readonly CrowdTier Low = new CrowdTier { Name = "LOW", Near = 25, Mid = 100, Far = 300, SimRadius = 36, DrawRadius = 180, Hz = 12, Refill = 12 };
        public static readonly CrowdTier Medium = new CrowdTier { Name = "MEDIUM", Near = 40, Mid = 200, Far = 800, SimRadius = 48, DrawRadius = 260, Hz = 16, Refill = 16 };
        public static readonly CrowdTier High = new CrowdTier { Name = "HIGH", Near = 60, Mid = 300, Far = 1500, SimRadius = 60, DrawRadius = 330, Hz = 24, Refill = 24 };

        public static readonly CrowdTier[] All = { Minimal, Low, Medium, High };

        public static CrowdTier For(string tier)
        {
            foreach (var t in All) if (string.Equals(t.Name, tier, StringComparison.OrdinalIgnoreCase)) return t;
            return High;
        }

        /// <summary>The band of the walker at distance rank <paramref name="rank"/> among the visible ones: 0 near, 1 mid, 2 far, 3 not drawn.</summary>
        public int Band(int rank) => rank < Near ? 0 : rank < Near + Mid ? 1 : rank < Total ? 2 : 3;
    }
}
