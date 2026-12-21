using System;
using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// Lane car-damage: the reduced-motion setting. On, nothing shakes the camera (an explosion's <see cref="CameraShake"/> does
    /// nothing). Kept in PlayerPrefs under <see cref="Key"/> (1 on); <c>--reduced-motion</c> on the command line turns it on for one run.
    /// </summary>
    public static class ReducedMotion
    {
        public const string Key = "opencity.reduced-motion";
        static bool? arg;
        /// <summary>A test's override (null: the setting).</summary>
        public static bool? Override;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { arg = null; Override = null; }

        public static bool On
        {
            get
            {
                if (Override.HasValue) return Override.Value;
                arg ??= Array.IndexOf(Environment.GetCommandLineArgs(), "--reduced-motion") >= 0;
                return arg.Value || PlayerPrefs.GetInt(Key, 0) == 1;
            }
        }

        public static void Set(bool on)
        {
            if (OpenCity.Audio.AutomationMute.Active) { Override = on; return; } // a test or smoke never writes a person's settings
            PlayerPrefs.SetInt(Key, on ? 1 : 0);
            PlayerPrefs.Save();
        }
    }
}
