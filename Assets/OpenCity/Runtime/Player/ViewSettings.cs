using System;
using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// The player's view settings (BACKLOG 73, part): look sensitivity (mouse and right stick), invert Y, and the field of
    /// view. The on-foot camera uses <see cref="Fov"/>; the car and bike chase cameras add <see cref="FovOffset"/> to their own
    /// base. Kept in PlayerPrefs ("opencity.view.*") when <see cref="Begin"/> is told so; an unattended session runs at the
    /// defaults (sensitivity 1, not inverted, 59 degrees) and writes nothing.
    /// </summary>
    public static class ViewSettings
    {
        public const string SensitivityKey = "opencity.view.sensitivity", InvertKey = "opencity.view.invertY", FovKey = "opencity.view.fov";
        public const float DefaultSensitivity = 1f, MinSensitivity = 0.3f, MaxSensitivity = 3f, SensitivityStep = 0.1f;
        public const float DefaultFov = 59f, MinFov = 49f, MaxFov = 79f, FovStep = 2f;

        static float sensitivity = DefaultSensitivity, fov = DefaultFov;
        static bool invertY;

        public static bool Persist { get; private set; }

        /// <summary>Domain reload is off: a new Play Mode session starts at the defaults and writes nothing until <see cref="Begin"/> says so.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Persist = false;
            sensitivity = DefaultSensitivity; invertY = false; fov = DefaultFov;
        }

        /// <summary>A setting changed (the cameras pick up a new field of view).</summary>
        public static event Action Changed;
        /// <summary>Counts changes, so a camera can see one it missed.</summary>
        public static int Version { get; private set; }

        public static float Sensitivity
        {
            get => sensitivity;
            set { sensitivity = Mathf.Round(Mathf.Clamp(value, MinSensitivity, MaxSensitivity) * 10f) / 10f; Store(); }
        }

        public static bool InvertY
        {
            get => invertY;
            set { invertY = value; Store(); }
        }

        /// <summary>The on-foot vertical field of view (degrees).</summary>
        public static float Fov
        {
            get => fov;
            set { fov = Mathf.Round(Mathf.Clamp(value, MinFov, MaxFov)); Store(); }
        }

        /// <summary>How far the field of view is from the default (degrees), for the chase cameras.</summary>
        public static float FovOffset => fov - DefaultFov;

        /// <summary>A frame's look input (mouse pixels, or a stick scaled to them) with the sensitivity and the Y inversion.</summary>
        public static Vector2 Shape(Vector2 look) => new Vector2(look.x * sensitivity, (invertY ? -look.y : look.y) * sensitivity);

        /// <summary>The saved settings when <paramref name="persist"/>, else the defaults.</summary>
        public static void Begin(bool persist)
        {
            Persist = false;
            sensitivity = DefaultSensitivity; invertY = false; fov = DefaultFov;
            if (persist)
            {
                Sensitivity = PlayerPrefs.GetFloat(SensitivityKey, DefaultSensitivity);
                InvertY = PlayerPrefs.GetInt(InvertKey, 0) != 0;
                Fov = PlayerPrefs.GetFloat(FovKey, DefaultFov);
            }
            Persist = persist;
            Version++;
            Changed?.Invoke();
        }

        static void Store()
        {
            Version++;
            if (Persist && !OpenCity.Audio.AutomationMute.Active) // a test or smoke never writes a person's settings
            {
                PlayerPrefs.SetFloat(SensitivityKey, sensitivity);
                PlayerPrefs.SetInt(InvertKey, invertY ? 1 : 0);
                PlayerPrefs.SetFloat(FovKey, fov);
                PlayerPrefs.Save();
            }
            Changed?.Invoke();
        }
    }
}
