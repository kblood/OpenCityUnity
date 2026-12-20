using System;
using System.Collections.Generic;
using GameSystems.Weather;
using OpenCity.Look;
using OpenCity.TwoWheel.Ride;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane weather (BACKLOG 36, 37, 39): the session's weather changes while the player plays. The city look's weather runs on
    /// GameSystems PlayWeather's seeded schedule (clear, overcast, rain: clear 5-10 min, overcast 2.5-5, rain 3-6, each change
    /// blending over 40-80 s), and everything that follows the sky blends with it: the clouds, the rain streaks (a few on
    /// MINIMAL), the haze, the day light (greyer and dimmer under cloud), the wet street (<see cref="CityLook.StartWeather"/>).
    /// This adds the play side: the wet road's grip for the player's bikes (cars read <see cref="CityWeather.Grip"/> themselves),
    /// auto head lamps on the car or bike the player drives when the lamps switch on (night, overcast, rain; L still turns them
    /// off or on until the next switch), and Y, which brings the next weather of the cycle over <see cref="CycleSeconds"/> and
    /// holds it for <see cref="CycleHoldSeconds"/> before the schedule takes over again.
    /// A smoke (an unattended session) starts clear and stays clear unless told: the other legs' frames and drives do not
    /// change with a seed.
    /// </summary>
    public sealed class SessionWeather : MonoBehaviour
    {
        /// <summary>Y's change: blend seconds, and how long the schedule waits before it goes on.</summary>
        public const double CycleSeconds = 20, CycleHoldSeconds = 600;

        PlaySession session;
        readonly Dictionary<PlayerCar, bool> carLamps = new Dictionary<PlayerCar, bool>();
        readonly Dictionary<PlayerBike, bool> bikeLamps = new Dictionary<PlayerBike, bool>();

        /// <summary>The session's weather (the city look's clouds' system); null without a city look.</summary>
        public WeatherSystem Weather { get; private set; }
        public double Seed { get; private set; }
        /// <summary>Times the player cycled the weather with Y, and times the auto lamps switched a car or bike.</summary>
        public int Cycles { get; private set; }
        public int AutoLampSwitches { get; private set; }

        /// <summary>
        /// The session's weather from <paramref name="seed"/> (NaN: a new seed each game), starting as <paramref name="kind"/>, on
        /// the seeded schedule when <paramref name="scheduled"/>.
        /// </summary>
        public static SessionWeather Create(PlaySession session, double seed, string kind, bool scheduled)
        {
            var go = new GameObject("Session weather");
            go.transform.SetParent(session.transform, false);
            var w = go.AddComponent<SessionWeather>();
            w.session = session;
            w.Seed = double.IsNaN(seed) ? (Environment.TickCount & 0x7fffffff) : seed;
            var look = session.City != null ? session.City.Look : null;
            if (look != null && look.Ready) w.Weather = look.StartWeather(w.Seed, string.IsNullOrEmpty(kind) ? "clear" : kind, scheduled);
            return w;
        }

        /// <summary>Brings <paramref name="kind"/> over <paramref name="seconds"/> and holds it <paramref name="holdSeconds"/> (infinite: until told).</summary>
        public string Bring(string kind, double seconds, double holdSeconds = double.PositiveInfinity) =>
            Weather != null ? Weather.SetWeather(kind, seconds, holdSeconds) : "";

        /// <summary>Y: the next weather of the cycle (clear, overcast, rain, clear ...), held a while before the schedule goes on.</summary>
        public string Cycle()
        {
            if (Weather == null) return "";
            int i = Array.IndexOf(PlayWeather.Kinds, Weather.Kind);
            string next = PlayWeather.Kinds[(i + 1) % PlayWeather.Kinds.Length];
            Cycles++;
            Debug.Log($"[weather] Y: {Weather.Kind} -> {next}");
            return Bring(next, CycleSeconds, Weather.Auto ? CycleHoldSeconds : double.PositiveInfinity);
        }

        void Update()
        {
            if (session == null || !session.Ready) return;
            var kb = Keyboard.current;
            if (kb != null && kb.yKey.wasPressedThisFrame && !session.Held && !session.Paused) Cycle();

            float grip = CityWeather.Grip;
            bool lit = CityWeather.LampsOn;
            foreach (var bike in PlayerBike.All)
            {
                if (bike == null || bike.Rig == null) continue;
                bike.Rig.SurfaceGrip = grip;
                AutoLamps(bike, bike.Ridden && !bike.Data.IsBicycle, lit, bikeLamps, b => b.Lights = lit);
            }
            foreach (var car in session.Cars)
                if (car != null) AutoLamps(car, car.Running && car == session.Car, lit, carLamps, c => c.Lights = lit);
            // A driven car the session does not list (a mission car, a car a driver left) gets its lamps too.
            var driven = session.Car;
            if (driven != null && !session.Cars.Contains(driven)) AutoLamps(driven, driven.Running, lit, carLamps, c => c.Lights = lit);
        }

        /// <summary>A driven car or bike gets its lamps set when it is first driven and each time the switch flips; in between L is the player's.</summary>
        void AutoLamps<T>(T vehicle, bool driven, bool lit, Dictionary<T, bool> last, Action<T> set)
        {
            if (!driven) { last.Remove(vehicle); return; }
            if (last.TryGetValue(vehicle, out bool was) && was == lit) return;
            last[vehicle] = lit;
            set(vehicle);
            AutoLampSwitches++;
        }
    }
}
