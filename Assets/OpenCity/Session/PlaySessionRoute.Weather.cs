using System;
using System.Collections;
using OpenCity.Look;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    public static partial class PlaySessionRoute
    {
        sealed partial class Play
        {
            /// <summary>
            /// Lane weather (BACKLOG 36, 37, 39), the route's last leg (--skip=weather leaves it out), about 15 s: where the player
            /// stands, a clear sky (a shot), then rain brought over 10 s (a shot at 8 s, as the cloud closes and the lamps come on, one
            /// once it rains, and one turned to the street with its lamps lit): the weather is rain, the streaks fall (a few on MINIMAL too), the lamps are switched on and lit (the
            /// street lamps' lenses, the traffic's head and tail lamps), the day dims. Then five minutes of rain at once: the street
            /// wet and puddled and the tyres' grip down to 0.70-0.80 (a shot). Last, Y brings the next weather of the cycle (clear).
            /// </summary>
            IEnumerator WeatherLeg()
            {
                meter.Begin("weather");
                var weather = s.Weather;
                var look = s.City.Look;
                if (weather == null || weather.Weather == null || look == null || !look.LiveWeather) { Fail("the session has no live weather"); yield break; }
                var w = weather.Weather;
                bool day = look.Night < 0.35f;
                var sun = RenderSettings.sun;
                float sunClear = sun != null ? sun.intensity : 0f;
                if (w.Kind != "clear" || w.Auto) Fail($"a smoke's weather starts clear and unscheduled ({w.Kind}, scheduled {w.Auto})");
                if (day && CityWeather.LampsOn) Fail("the lamps are on under a clear day sky");
                if (CityWeather.Grip < 0.999f) Fail(FormattableString.Invariant($"the dry road's grip is {CityWeather.Grip:0.000}"));
                s.Motor.cameraPitch = -0.02f; // some sky in the frames
                yield return rig.Seconds(0.6f);
                yield return Shot("50-weather-clear");

                weather.Bring("rain", 10);
                yield return rig.Seconds(8f); // the gloom builds late in the blend (cloud cover over 0.45): at 8 s it is about 0.7
                Say(Report("weather: the rain arriving"));
                yield return Shot("51-weather-arriving");
                for (float until = Time.time + 8f; (w.Transitioning || CityWeather.LampLevel < 1f) && Time.time < until;) yield return null;
                yield return rig.Seconds(1.5f);
                Say(Report("weather: rain"));
                if (w.Kind != "rain" || w.RainIntensity < 0.54) Fail(FormattableString.Invariant($"the rain did not come: {w.Kind}, rain {w.RainIntensity:0.00}"));
                if (look.Rain == null || look.Rain.Drawn == 0) Fail("no rain streaks fall");
                if (!CityWeather.LampsOn || LookGlobals.LampLevel < 0.99f) Fail(FormattableString.Invariant($"the lamps are not on in the rain (switch {CityWeather.LampsOn}, level {LookGlobals.LampLevel:0.00})"));
                if (day && sun != null && sun.intensity > sunClear * 0.4f) Fail(FormattableString.Invariant($"the sun is not behind the rain cloud: {sun.intensity:0.00} of {sunClear:0.00}"));
                yield return Shot("52-weather-rain");
                float yaw = s.Motor.cameraYaw, pitch = s.Motor.cameraPitch;
                s.Motor.cameraYaw = Mathf.Repeat(yaw - 40f, 360f); // to the street: its lamps and the traffic's lamps
                s.Motor.cameraPitch = 0.05f;
                yield return rig.Seconds(0.6f);
                yield return Shot("52b-weather-lamps");
                s.Motor.cameraYaw = yaw;
                s.Motor.cameraPitch = pitch;

                // five minutes of rain at once: the street runs wet and the puddles stand
                w.Step(300);
                yield return rig.Seconds(0.6f);
                Say(Report("weather: five minutes of rain later"));
                if (CityWeather.Grip < 0.7f || CityWeather.Grip > 0.8f) Fail(FormattableString.Invariant($"the wet road's grip is {CityWeather.Grip:0.000}, not 0.70-0.80"));
                yield return Shot("53-weather-wet");

                yield return rig.Tap(Key.Y);
                if (weather.Cycles != 1 || w.Kind != "clear") Fail($"Y did not bring the next weather (cycles {weather.Cycles}, {w.Kind})");
                else Say("weather: Y brings " + w.Kind);
            }

            string Report(string what)
            {
                var w = s.Weather.Weather;
                var look = s.City.Look;
                var sky = CityWeather.Sky;
                var lights = look.Lights;
                return FormattableString.Invariant($"{what}: {w.Kind} ({w.Transition:0.00} blended), cloud {w.CloudCover:0.00}, rain {w.RainIntensity:0.00}, gloom {sky.Gloom:0.00}, sun share {sky.Sun:0.00} (sun {(RenderSettings.sun != null ? RenderSettings.sun.intensity : 0f):0.00}), lamps {(CityWeather.LampsOn ? "on" : "off")} {CityWeather.LampLevel:0.00} ({(lights != null ? lights.LampsOn : 0)} lamp lights lit), streaks {(look.Rain != null ? look.Rain.Drawn : 0)}, wet {w.Wetness:0.00}, puddles {w.Puddles:0.00}, grip {CityWeather.Grip:0.000}, fog {RenderSettings.fogDensity * 1000f:0.00}/km");
            }
        }
    }
}
