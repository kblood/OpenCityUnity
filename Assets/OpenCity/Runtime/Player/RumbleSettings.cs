using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// Lane street-reactions: the gamepad's rumble on or off (Settings, "Gamepad rumble"; on by default). Kept in PlayerPrefs beside
    /// the view settings under <see cref="Key"/>; an automated run never writes it.
    /// </summary>
    public static class RumbleSettings
    {
        public const string Key = "opencity.view.rumble";
        static bool? run;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => run = null;

        public static bool On => run ?? PlayerPrefs.GetInt(Key, 1) == 1;

        public static void Set(bool on)
        {
            if (OpenCity.Audio.AutomationMute.Active) { run = on; return; } // a test or smoke never writes a person's settings
            PlayerPrefs.SetInt(Key, on ? 1 : 0);
            PlayerPrefs.Save();
        }
    }
}
