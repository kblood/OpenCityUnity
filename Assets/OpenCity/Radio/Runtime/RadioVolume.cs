using OpenCity.Audio;
using UnityEngine;

namespace OpenCity.Radio
{
    /// <summary>
    /// The player's master and music volumes (0..1, kept in PlayerPrefs; the browser's mixer defaults: master 0.7, radio 0.6).
    /// Master is all game audio: it goes to <see cref="AutomationMute.SetMasterVolume"/> (the listener, which keeps an automated
    /// run at 0). Music is the radio's own share on top of it.
    /// </summary>
    public static class RadioVolume
    {
        public const string MasterKey = "opencity.volume.master", MusicKey = "opencity.volume.music";
        public const float DefaultMaster = 0.7f, DefaultMusic = 0.6f, Step = 0.1f;

        public static float Master
        {
            get => PlayerPrefs.GetFloat(MasterKey, DefaultMaster);
            set { PlayerPrefs.SetFloat(MasterKey, Round(value)); PlayerPrefs.Save(); Apply(); }
        }

        /// <summary>Puts the saved master volume on the listener (at the start of a session and on every change).</summary>
        public static void Apply() => AutomationMute.SetMasterVolume(Master);

        public static float Music
        {
            get => PlayerPrefs.GetFloat(MusicKey, DefaultMusic);
            set { PlayerPrefs.SetFloat(MusicKey, Round(value)); PlayerPrefs.Save(); }
        }

        /// <summary>The radio's gain under the listener's master volume.</summary>
        public static float Radio => Music;

        static float Round(float v) => Mathf.Round(Mathf.Clamp01(v) * 20f) / 20f;
    }
}
