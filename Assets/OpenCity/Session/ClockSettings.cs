using System;
using GameSystems.Weather;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// The settings page's time and weather (BACKLOG 74): how long a day lasts, and whether the weather changes by itself or
    /// stays as chosen. Kept in PlayerPrefs ("opencity.clock.*") when <see cref="Begin"/> is told so; an unattended session runs
    /// at the defaults and writes nothing.
    /// </summary>
    public static class ClockSettings
    {
        public const string DayKey = "opencity.clock.dayMinutes", WeatherKey = "opencity.clock.weather";
        /// <summary>Real minutes a day lasts; 24 is a game minute a second.</summary>
        public static readonly int[] DayMinutes = { 12, 24, 48, 96 };
        public const int DefaultDayMinutes = 24;
        /// <summary>The weather that changes on its schedule; the other choices are <see cref="PlayWeather.Kinds"/>.</summary>
        public const string Changing = "changing";

        static int day = DefaultDayMinutes;
        static string weather = Changing;

        public static bool Persist { get; private set; }
        /// <summary>The day length or the weather was chosen anew.</summary>
        public static event Action Changed;

        /// <summary>Domain reload is off: a new Play Mode session starts at the defaults and writes nothing until <see cref="Begin"/> says so.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Persist = false;
            day = DefaultDayMinutes; weather = Changing;
            Changed = null;
        }

        /// <summary>Real minutes a day lasts (one of <see cref="DayMinutes"/>; another value takes the nearest).</summary>
        public static int Day
        {
            get => day;
            set
            {
                int best = DayMinutes[0];
                foreach (int m in DayMinutes) if (Math.Abs(m - value) < Math.Abs(best - value)) best = m;
                day = best;
                Store();
            }
        }

        /// <summary><see cref="Changing"/> or a kind of <see cref="PlayWeather.Kinds"/> that stays (another value reads as changing).</summary>
        public static string Weather
        {
            get => weather;
            set { weather = Array.IndexOf(PlayWeather.Kinds, value) >= 0 ? value : Changing; Store(); }
        }

        /// <summary>The next shorter (-1) or longer (+1) day; it stops at the ends.</summary>
        public static void StepDay(int by) => Day = DayMinutes[Mathf.Clamp(Array.IndexOf(DayMinutes, day) + by, 0, DayMinutes.Length - 1)];

        /// <summary>The next choice of weather, round and round: changing, clear, overcast, rain.</summary>
        public static void StepWeather(int by)
        {
            int n = PlayWeather.Kinds.Length + 1, at = Array.IndexOf(PlayWeather.Kinds, weather) + 1; // 0: changing
            at = ((at + by) % n + n) % n;
            Weather = at == 0 ? Changing : PlayWeather.Kinds[at - 1];
        }

        public static string DayText => day + " min";
        public static string WeatherText => char.ToUpperInvariant(weather[0]) + weather.Substring(1);

        /// <summary>The saved settings when <paramref name="persist"/>, else the defaults.</summary>
        public static void Begin(bool persist)
        {
            Persist = false;
            day = DefaultDayMinutes; weather = Changing;
            if (persist)
            {
                Day = PlayerPrefs.GetInt(DayKey, DefaultDayMinutes);
                Weather = PlayerPrefs.GetString(WeatherKey, Changing);
            }
            Persist = persist;
        }

        static void Store()
        {
            if (Persist && !OpenCity.Audio.AutomationMute.Active) // a test or smoke never writes a person's settings
            {
                PlayerPrefs.SetInt(DayKey, day);
                PlayerPrefs.SetString(WeatherKey, weather);
                PlayerPrefs.Save();
            }
            Changed?.Invoke();
        }
    }
}
