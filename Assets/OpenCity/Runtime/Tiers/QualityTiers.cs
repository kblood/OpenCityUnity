using System;
using UnityEngine;

namespace OpenCity.Tiers
{
    /// <summary>
    /// The four quality tiers (docs/SLICE_PLAN.md 3.1). Each is a Quality level of the same name with its own URP
    /// Pipeline Asset; TierVolume swaps the Volume profile to match.
    /// </summary>
    public static class QualityTiers
    {
        public static readonly string[] Names = { "MINIMAL", "LOW", "MEDIUM", "HIGH" };
        public const string Default = "MEDIUM";

        /// <summary>Index of the quality level named `tier` (case-insensitive), or -1.</summary>
        public static int LevelIndex(string tier)
        {
            if (string.IsNullOrEmpty(tier)) return -1;
            string[] levels = QualitySettings.names;
            for (int i = 0; i < levels.Length; i++)
            {
                if (string.Equals(levels[i], tier, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        public static string Current => QualitySettings.names[QualitySettings.GetQualityLevel()];

        /// <summary>Switches to `tier` (expensive changes applied). Returns false when no such level exists.</summary>
        public static bool Apply(string tier)
        {
            int index = LevelIndex(tier);
            if (index < 0) return false;
            QualitySettings.SetQualityLevel(index, true);
            return true;
        }
    }
}
