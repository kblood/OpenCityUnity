using UnityEngine;

namespace OpenCity.Radio
{
    /// <summary>
    /// The player's master and music volumes (0..1, kept in PlayerPrefs; the browser's mixer defaults: master 0.7, radio 0.6).
    /// The radio plays at master x music. Nothing here writes AudioListener.volume: the automation mute owns that.
    /// </summary>
    public static class RadioVolume
    {
        public const string MasterKey = "opencity.volume.master", MusicKey = "opencity.volume.music";
        public const float DefaultMaster = 0.7f, DefaultMusic = 0.6f, Step = 0.1f;

        public static float Master
        {
            get => PlayerPrefs.GetFloat(MasterKey, DefaultMaster);
            set { PlayerPrefs.SetFloat(MasterKey, Round(value)); PlayerPrefs.Save(); }
        }

        public static float Music
        {
            get => PlayerPrefs.GetFloat(MusicKey, DefaultMusic);
            set { PlayerPrefs.SetFloat(MusicKey, Round(value)); PlayerPrefs.Save(); }
        }

        /// <summary>The radio's share of full scale.</summary>
        public static float Radio => Master * Music;

        static float Round(float v) => Mathf.Round(Mathf.Clamp01(v) * 20f) / 20f;
    }
}
