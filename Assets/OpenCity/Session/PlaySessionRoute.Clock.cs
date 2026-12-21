using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using OpenCity.Look;
using UnityEngine;

namespace OpenCity.Session
{
    public static partial class PlaySessionRoute
    {
        sealed partial class Play
        {
            /// <summary>
            /// Lane day-cycle (BACKLOG 35, 38, 74), the route's last leg (--skip=clock leaves it out), about 100 s. The session stood at
            /// its pinned noon until here; the leg takes the clock: one street in dry, clear weather at dawn, noon, dusk and midnight
            /// and at noon in the rain (a shot each), then half an hour of dusk running by on a 12 minute day (three shots), frame by
            /// frame: the time moves, the HUD tells it, the light never jumps, the lamps come on one after the other, fewer people and
            /// cars are asked for at night. At the end the clock lets go and the session is back at its pinned hour.
            /// </summary>
            IEnumerator ClockLeg()
            {
                meter.Begin("clock");
                var clock = s.Clock;
                var look = s.City.Look;
                var weather = s.Weather;
                if (clock == null || look == null || weather == null || weather.Weather == null) { Fail("the session has no clock"); yield break; }
                if (clock.Following || look.FollowClock) Fail("a smoke's clock runs before a leg asked for it");
                string pinned = clock.Label;
                float noonSun = RenderSettings.sun != null ? RenderSettings.sun.intensity : 0f;

                // a dry, clear street, seen along downtown.v2.0 from its west pavement
                weather.Bring("clear", 0);
                for (int i = 0; i < 6; i++) weather.Weather.Step(300);
                s.Motor.Teleport(s.City.Ground(296.4, 262) + Vector3.up * 0.05f, -16f);
                s.Motor.cameraYaw = -16f;
                s.Motor.cameraPitch = 0.02f;
                yield return rig.Seconds(0.5f);

                foreach (var (hour, name, wait) in new[] { (6.35, "54-clock-dawn", 4f), (12.0, "55-clock-noon", 3f), (17.7, "56-clock-dusk", 4f), (0.0, "57-clock-midnight", 14f) })
                {
                    clock.Pin(hour);
                    yield return rig.Seconds(wait);
                    Say(ClockReport(name.Substring(3)));
                    yield return Shot(name);
                    string hud = s.Missions != null ? s.Missions.Model.Clock : null;
                    if (hud != clock.Label) Fail($"the HUD's clock reads '{hud}' at {clock.Label}");
                }
                if (look.Night < 0.99f || LookGlobals.LampLevel < 0.99f) Fail(FormattableString.Invariant($"midnight is not dark with its lamps on (night {look.Night:0.00}, lamps {LookGlobals.LampLevel:0.00})"));
                if (clock.Walkers > 0.5 || clock.Cars > 0.6) Fail(FormattableString.Invariant($"midnight asks for {clock.Walkers:0.00} of the people and {clock.Cars:0.00} of the cars"));

                clock.Pin(12);
                weather.Bring("rain", 0.5);
                yield return rig.Seconds(1f);
                weather.Weather.Step(200);
                yield return rig.Seconds(13f);
                Say(ClockReport("clock-rain"));
                yield return Shot("58-clock-rain");
                weather.Bring("clear", 0);
                for (int i = 0; i < 6; i++) weather.Weather.Step(300);

                yield return RunDusk(clock, look);

                clock.Release();
                ClockSettings.Day = ClockSettings.DefaultDayMinutes;
                yield return rig.Seconds(0.5f);
                float sun = RenderSettings.sun != null ? RenderSettings.sun.intensity : 0f;
                if (look.FollowClock || clock.Label != pinned || Mathf.Abs(sun - noonSun) > 0.01f)
                    Fail(FormattableString.Invariant($"the session is not back at its pinned {pinned}: {clock.Label}, sun {sun:0.00} of {noonSun:0.00}"));
            }

            /// <summary>17:20 to 18:20 on a 12 minute day (30 s): every frame's change of the light, and the frame times.</summary>
            IEnumerator RunDusk(SessionClock clock, CityLook look)
            {
                ClockSettings.Day = 12;
                clock.Run(17.2);
                yield return rig.Seconds(4f); // the street fills up again, off the count
                double from = clock.Hour;
                float started = Time.time;
                int people = s.Crowd.Visible, refreshes = look.SkyRefreshes, steps = look.Lights.SunSteps, shots = 0;
                float worstLight = 0f, worstTurn = 0f, lampFrom = -1f, lampTo = -1f;
                var frames = new List<float>();
                var sun = RenderSettings.sun;
                var last = LightNow(sun);
                Vector3 lastDir = sun.transform.forward;
                bool skip = false;
                var at = new[] { 17.75, 17.95, 18.25 };
                for (float until = Time.realtimeSinceStartup + 90f; clock.Hour < 18.4 && Time.realtimeSinceStartup < until;)
                {
                    yield return null;
                    if (skip) { skip = false; last = LightNow(sun); lastDir = sun.transform.forward; continue; } // the frame after a shot
                    frames.Add(Time.unscaledDeltaTime * 1000f);
                    var now = LightNow(sun);
                    worstLight = Mathf.Max(worstLight, Mathf.Abs(now.x - last.x), Mathf.Abs(now.y - last.y), Mathf.Abs(now.z - last.z));
                    if (sun.intensity > 0.02f) worstTurn = Mathf.Max(worstTurn, Vector3.Angle(sun.transform.forward, lastDir));
                    last = now;
                    lastDir = sun.transform.forward;
                    float lamps = LookGlobals.LampLevel;
                    if (lamps > 0f && lampFrom < 0f) lampFrom = (float)clock.Hour;
                    if (lamps >= 1f && lampTo < 0f) lampTo = (float)clock.Hour;
                    if (shots < at.Length && clock.Hour >= at[shots]) { yield return Shot("59" + (char)('a' + shots) + "-clock-" + clock.Label.Replace(":", "")); shots++; skip = true; }
                }
                frames.Sort();
                float P(float q) => frames.Count > 0 ? frames[Mathf.Min(frames.Count - 1, (int)(frames.Count * q))] : 0f;
                Say(FormattableString.Invariant($"clock: {from:0.00} to {clock.Hour:0.00} h in {Time.time - started:0.0} s; lamps on from {lampFrom:0.00} to {lampTo:0.00} h; the light's largest change in a frame {worstLight * 100f:0.00} % of noon, its largest turn {worstTurn:0.000} deg in {look.Lights.SunSteps - steps} steps, {look.SkyRefreshes - refreshes} sky renders; people {people} to {s.Crowd.Visible}; frame ms p50 {P(0.5f):0.0}, p99 {P(0.99f):0.0}, worst {P(1f):0.0}"));
                if (clock.Hour < 18.4) Fail(FormattableString.Invariant($"the clock stands at {clock.Label}"));
                if (lampFrom < 0f || lampTo < 0f) Fail("the lamps did not come on at dusk");
                if (worstLight > 0.03f) Say(FormattableString.Invariant($"NOTE the light jumped by {worstLight * 100f:0.0} % of noon in one frame"));
            }

            /// <summary>The sun's light, the skylight and the haze as brightnesses against noon's.</summary>
            static Vector3 LightNow(Light sun) => new Vector3(sun.intensity / (LookEnvironment.BrowserSun / Mathf.PI), RenderSettings.ambientSkyColor.linear.grayscale / 0.31f, RenderSettings.fogColor.linear.grayscale / 0.56f);

            string ClockReport(string what)
            {
                var clock = s.Clock;
                var look = s.City.Look;
                var sun = RenderSettings.sun;
                var c = sun.color;
                return FormattableString.Invariant($"{what}: {clock.Label}, night {look.Night:0.00}, {(look.Lights.Day.Moon ? "moon" : "sun")} {sun.intensity:0.00} ({c.r:0.00}, {c.g:0.00}, {c.b:0.00}) {Mathf.Asin(-sun.transform.forward.y) * Mathf.Rad2Deg:0} deg high, lamps {LookGlobals.LampLevel:0.00} ({look.Lights.LampsOn} lamp lights), asks for {clock.Walkers:0.00} of the people ({s.Crowd.Visible} of {s.Crowd.PeopleCap} out) and {clock.Cars:0.00} of the cars ({s.Runner.Traffic.Cars.Count()} out), {s.Weather.Weather.Kind}");
            }
        }
    }
}
