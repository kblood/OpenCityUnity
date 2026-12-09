using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Tiers
{
    /// <summary>
    /// Keeps a global Volume on the profile of the active quality tier. Profiles are listed in QualityTiers.Names order
    /// (MINIMAL, LOW, MEDIUM, HIGH); a missing entry keeps the Volume's current profile.
    /// </summary>
    [RequireComponent(typeof(Volume))]
    public sealed class TierVolume : MonoBehaviour
    {
        public VolumeProfile[] profiles = new VolumeProfile[4];
        Volume volume;
        int applied = -1;

        void OnEnable()
        {
            volume = GetComponent<Volume>();
            Refresh();
        }

        void Update() => Refresh();

        void Refresh()
        {
            int level = QualitySettings.GetQualityLevel();
            if (level == applied || volume == null) return;
            applied = level;
            string name = QualitySettings.names[level];
            int tier = System.Array.FindIndex(QualityTiers.Names, n => n == name.ToUpperInvariant());
            if (tier >= 0 && tier < profiles.Length && profiles[tier] != null) volume.sharedProfile = profiles[tier];
        }
    }
}
