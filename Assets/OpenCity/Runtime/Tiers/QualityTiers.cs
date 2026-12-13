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
            FitPixels();
            return true;
        }

        // Browser src/game/quality.js: MINIMAL draws at a pixel ratio of 0.8, capped so the drawing buffer holds at most 1.4e6
        // pixels. Its own 0.5 render scale left MINIMAL thinner than that at 1440p (0.92e6 pixels against the browser's 1.4e6)
        // and panel seams broke into dashes under the FSR upscale. The other tiers keep their asset's scale.
        public const float MinimalPixels = 0.8f;
        public const float MinimalBudgetPixels = 1.4e6f;

        /// <summary>The browser's ratio for a tier: `pixels`, lowered until width x height x ratio^2 fits `budget`.</summary>
        public static float BudgetScale(float pixels, float budget, int width, int height)
        {
            if (width <= 0 || height <= 0) return pixels;
            return Mathf.Min(pixels, Mathf.Sqrt(budget / ((float)width * height)));
        }

        /// <summary>
        /// Sets the MINIMAL pipeline asset's render scale from the screen size (the browser's budget). A player only: in the
        /// editor the asset on disk would change.
        /// </summary>
        public static void FitPixels()
        {
            if (Application.isEditor || Current != "MINIMAL") return;
            if (QualitySettings.renderPipeline is not UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp) return;
            urp.renderScale = BudgetScale(MinimalPixels, MinimalBudgetPixels, Screen.width, Screen.height);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void FitOnBoot() => FitPixels();
    }
}
