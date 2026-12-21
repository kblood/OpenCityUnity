using System;
using GameSystems.Weather;
using OpenCity.Look;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// The one clock of a play session (BACKLOG 35, 38; GameSystems <see cref="DayClock"/>): a game minute a second unless the
    /// player chose another day length (<see cref="ClockSettings"/>). It alone moves the time, by telling the city's look
    /// (<see cref="CityLook.SetClock"/>); the light, the lamps, the shops' hours, the kerb's parked cars, the ambience, the police's
    /// eyes and the HUD all read it there or here, and none counts for itself. It runs on game time, so the pause menu, the map
    /// and a shop's counter stop it.
    ///
    /// It also sets how many people and cars are out (<see cref="CityRhythm"/>: fewer at night and in rain) and how the rain
    /// hurries the walkers. Both kits bring people and cars in, and take them away, only where the camera does not look.
    ///
    /// A person's game runs it. An unattended session (a test, a smoke) stands at its pinned hour with the full street, exactly as
    /// before there was a clock, until a leg asks for it: <see cref="Run"/>, <see cref="Pin(double)"/> (the clock's light at a
    /// fixed hour), <see cref="Release"/> (back to the pinned session). A mission may pin the hour the same way.
    /// </summary>
    [DefaultExecutionOrder(-200)] // before anything that reads the time this frame
    public sealed class SessionClock : MonoBehaviour
    {
        /// <summary>The hour a new game starts at: morning, with a day ahead.</summary>
        public const double StartHour = 10;

        PlaySession session;
        DayClock clock;
        int labelMinute = -1;
        string label = "";

        /// <summary>The time is the clock's (running or pinned by <see cref="Pin(double)"/>); false: the session's pinned hour.</summary>
        public bool Following { get; private set; }
        /// <summary>The clock stands at an hour a leg or a mission asked for.</summary>
        public bool Pinned { get; private set; }
        /// <summary>The time of day, 0-24.</summary>
        public double Hour => Following ? clock.Hour : PinnedHour;
        /// <summary>"HH:MM", for the HUD.</summary>
        public string Label
        {
            get
            {
                int minute = (int)Math.Floor(Hour * 60);
                if (minute != labelMinute) { labelMinute = minute; label = SkyClock.ClockLabel(Hour); }
                return label;
            }
        }
        /// <summary>The share of the tier's full crowd and traffic asked for now.</summary>
        public double Walkers { get; private set; } = 1;
        public double Cars { get; private set; } = 1;

        CityLook Look => session != null && session.City != null ? session.City.Look : null;
        double PinnedHour => Look != null ? Look.ClockHour : session != null && session.Setup.Hour >= 0f ? session.Setup.Hour : SkyClock.DefaultHour;

        public static SessionClock Create(PlaySession session, bool run)
        {
            var go = new GameObject("Session clock");
            go.transform.SetParent(session.transform, false);
            var c = go.AddComponent<SessionClock>();
            c.session = session;
            c.clock = new DayClock(session.Setup.Hour >= 0f ? session.Setup.Hour : StartHour, ClockSettings.Day * 60.0);
            ClockSettings.Changed += c.OnSettings;
            if (run) c.Run(c.clock.Hour);
            return c;
        }

        void OnDestroy() => ClockSettings.Changed -= OnSettings;

        void OnSettings()
        {
            clock.SetDaySeconds(ClockSettings.Day * 60.0);
            ApplyWeather(SettingSeconds);
        }

        /// <summary>A change on the settings page blends in this fast (s).</summary>
        public const double SettingSeconds = 12;
        string appliedWeather = ClockSettings.Changing;

        /// <summary>The chosen weather: it comes over <paramref name="seconds"/> and stays, or the schedule takes over again.</summary>
        public void ApplyWeather(double seconds)
        {
            string want = ClockSettings.Weather;
            var w = session.Weather;
            if (want == appliedWeather || w == null || w.Weather == null) return;
            appliedWeather = want;
            if (want == ClockSettings.Changing)
            {
                w.Weather.SetAuto(true);
                w.Weather.ReleaseOverride();
            }
            else w.Bring(want, seconds);
        }

        /// <summary>The clock runs from <paramref name="hour"/> (the time jumps there).</summary>
        public void Run(double hour)
        {
            Following = true;
            Pinned = false;
            Jump(hour);
        }

        /// <summary>The clock runs on from where it stands.</summary>
        public void Run()
        {
            if (!Following) { Run(clock.Hour); return; }
            Pinned = false;
        }

        /// <summary>The time jumps to <paramref name="hour"/> and stands there, in the clock's own light.</summary>
        public void Pin(double hour)
        {
            Following = Pinned = true;
            Jump(hour);
        }

        /// <summary>The time jumps to <paramref name="hour"/> (a save loaded); not in a session without the clock.</summary>
        public void SetHour(double hour)
        {
            if (Following) Jump(hour);
        }

        /// <summary>The clock lets go of the city: the hour, the light and the street the session was started with.</summary>
        public void Release()
        {
            Following = Pinned = false;
            float night = session.Setup.Night;
            Look?.StopClock(night, session.Setup.Hour >= 0f ? session.Setup.Hour : night >= 0.5f ? 0f : 12f);
            Populate();
        }

        void Jump(double hour)
        {
            clock.SetHour(hour);
            Look?.SetClock(clock.Hour, jump: true);
            Populate();
        }

        void Update()
        {
            if (!Following) return;
            if (!Pinned && session.Ready)
            {
                clock.Tick(Time.deltaTime);
                Look?.SetClock(clock.Hour);
            }
            Populate();
        }

        void Populate()
        {
            var weather = Following && session.Weather != null ? session.Weather.Weather : null;
            double shelter = weather != null ? weather.ShelterUrgency() : 0;
            if (weather != null && Math.Abs(weather.Hour - clock.Hour) > 1.0 / 60) weather.SetTimeOfDay(clock.Hour); // the temperature's
            Walkers = Following ? CityRhythm.Walkers(clock.Hour, shelter) : 1;
            Cars = Following ? CityRhythm.Cars(clock.Hour, shelter) : 1;
            if (session.Runner != null) session.Runner.Density = Cars;
            if (session.Crowd == null) return;
            session.Crowd.Share = Walkers;
            session.Crowd.Hurry = weather != null ? PlayWeather.Clamp01(weather.RainIntensity / PlayWeather.RainPreset) : 0;
        }
    }
}
