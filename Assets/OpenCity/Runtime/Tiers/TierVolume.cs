using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace OpenCity.Tiers
{
    /// <summary>
    /// Keeps a global Volume on the profile of the active quality tier. Profiles are listed in QualityTiers.Names order
    /// (MINIMAL, LOW, MEDIUM, HIGH); a missing entry keeps the Volume's current profile.
    /// Also sets the main camera's Stop NaN on the tiers without temporal anti-aliasing (<see cref="StopNaN"/>).
    /// </summary>
    [RequireComponent(typeof(Volume))]
    public sealed class TierVolume : MonoBehaviour
    {
        public VolumeProfile[] profiles = new VolumeProfile[4];
        Volume volume;
        int applied = -1, cameraLevel = -1;
        Camera configured;

        /// <summary>
        /// LOW and MINIMAL upscale with FSR and have no temporal AA: STP on MEDIUM and HIGH drops a NaN or infinite pixel, but on these tiers
        /// one went through the bloom as a white blob over half the screen (lane U6: a car mesh's zero normals, repaired at the source).
        /// URP's Stop NaN pass turns such a pixel black before the post stack, so whatever a shader or mesh gets wrong stays one pixel.
        /// </summary>
        public static bool StopNaN(string tier) => tier == "LOW" || tier == "MINIMAL";

        void OnEnable()
        {
            volume = GetComponent<Volume>();
            Refresh();
        }

        void Update() => Refresh();

        void Refresh()
        {
            int level = QualitySettings.GetQualityLevel();
            string name = QualitySettings.names[level].ToUpperInvariant();
            var cam = Camera.main;
            if (cam != null && (cam != configured || level != cameraLevel))
            {
                configured = cam;
                cameraLevel = level;
                if (cam.TryGetComponent(out UniversalAdditionalCameraData data)) data.stopNaN = StopNaN(name);
            }
            if (level == applied || volume == null) return;
            applied = level;
            int tier = System.Array.FindIndex(QualityTiers.Names, n => n == name);
            if (tier >= 0 && tier < profiles.Length && profiles[tier] != null) volume.sharedProfile = profiles[tier];
        }
    }
}
