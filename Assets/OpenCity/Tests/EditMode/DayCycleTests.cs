using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameSystems.Weather;
using NUnit.Framework;
using OpenCity.Look;
using OpenCity.Session;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>The day/night clock's light, lamps and settings (lane day-cycle, BACKLOG 35, 38, 74).</summary>
    public class DayCycleTests
    {
        Light sun;
        CityLight light;
        Material wasSky;
        Light wasSun;
        Color wasFog, wasA, wasB, wasC;
        AmbientMode wasMode;
        float wasReflection, wasDensity;
        bool wasFogOn;

        [SetUp]
        public void Sky()
        {
            wasSky = RenderSettings.skybox; wasSun = RenderSettings.sun; wasFog = RenderSettings.fogColor; wasFogOn = RenderSettings.fog; wasDensity = RenderSettings.fogDensity;
            wasA = RenderSettings.ambientSkyColor; wasB = RenderSettings.ambientEquatorColor; wasC = RenderSettings.ambientGroundColor;
            wasMode = RenderSettings.ambientMode; wasReflection = RenderSettings.reflectionIntensity;
            sun = new GameObject("test sun").AddComponent<Light>();
            LookEnvironment.Apply(sun, AssetDatabase.LoadAssetAtPath<Material>("Assets/OpenCity/Look/Settings/Sky.mat"), 12f);
            light = CityLight.Capture();
        }

        [TearDown]
        public void Clear()
        {
            Object.DestroyImmediate(sun.gameObject);
            foreach (var v in Object.FindObjectsByType<Volume>(FindObjectsSortMode.None)) if (v.name == "night exposure") Object.DestroyImmediate(v.gameObject);
            RenderSettings.skybox = wasSky; RenderSettings.sun = wasSun; RenderSettings.fogColor = wasFog; RenderSettings.fog = wasFogOn; RenderSettings.fogDensity = wasDensity;
            RenderSettings.ambientMode = wasMode; RenderSettings.ambientSkyColor = wasA; RenderSettings.ambientEquatorColor = wasB; RenderSettings.ambientGroundColor = wasC;
            RenderSettings.reflectionIntensity = wasReflection;
            LookGlobals.SetSpread(false);
        }

        /// <summary>What lights the scene, as numbers.</summary>
        float[] State()
        {
            var f = sun.transform.forward;
            var list = new List<float> { sun.intensity, sun.shadowStrength, RenderSettings.reflectionIntensity, light.NightExposureWeight, light.SkyDisplay };
            foreach (var c in new[] { sun.color, RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor, RenderSettings.fogColor, light.CloudSky })
                list.AddRange(new[] { c.r, c.g, c.b });
            list.AddRange(new[] { f.x, f.y, f.z });
            return list.ToArray();
        }

        static void Same(float[] a, float[] b, float within, string what)
        {
            for (int i = 0; i < a.Length; i++) Assert.That(b[i], Is.EqualTo(a[i]).Within(within), $"{what}, value {i}");
        }

        [TestCase(0f, 12.0)]
        [TestCase(1f, 0.0)]
        public void TheClockMeetsThePinnedLightAtNoonAndAtMidnight(float night, double hour)
        {
            light.SetNight(night, null);
            var pinned = State();
            light.StartClock(hour);
            Same(pinned, State(), 2e-3f, "at " + hour);
            light.StopClock(night, null);
            Same(pinned, State(), 1e-5f, "back from the clock");
        }

        [TestCase(0.0, 0.0)]
        [TestCase(1.0, 1.0)]
        public void NoFrameOfTheDayShowsAStep(double gloom, double cover)
        {
            light.StartClock(0);
            light.SetWeather((float)gloom, gloom > 0 ? 0.15f : 1f, 0f, null);
            light.SetCover((float)cover, null);
            light.StepClock(0);
            var last = State();
            int dir = last.Length - 3;
            const double frame = 24.0 / 1440 / 60; // a 60th of a second on a 24 minute day
            float worst = 0f, worstTurn = 0f;
            double worstAt = 0;
            for (double h = frame; h <= 24; h += frame)
            {
                light.StepClock(h);
                var now = State();
                // the sun's colour may change at once only when it gives no light (the moon takes over)
                bool lit = now[0] > 0.004f || last[0] > 0.004f;
                for (int i = 0; i < dir; i++)
                {
                    if (i >= 5 && i < 8 && !lit || i == 1 && !lit) continue;
                    float d = Mathf.Abs(now[i] - last[i]);
                    if (d > worst) { worst = d; worstAt = h; }
                }
                if (lit) worstTurn = Mathf.Max(worstTurn, Vector3.Angle(new Vector3(now[dir], now[dir + 1], now[dir + 2]), new Vector3(last[dir], last[dir + 1], last[dir + 2])));
                last = now;
            }
            Assert.That(worst, Is.LessThan(0.004f), $"the largest change in a frame, at {worstAt:0.00} h");
            Assert.That(worstTurn, Is.LessThan(0.15f), "the largest turn of the light in a frame (degrees)");
        }

        [Test]
        public void TheSkylightFollowsWithoutAnEnvironmentRender()
        {
            light.StartClock(12);
            float day = Up();
            light.StepClock(17.8);
            float dusk = Up();
            light.StepClock(0);
            float night = Up();
            Assert.That(dusk, Is.LessThan(day * 0.75f).And.GreaterThan(night * 1.5f), "the ambient probe follows the colours by itself");
            Assert.That(night, Is.GreaterThan(0.02f), "the night keeps its skylight");

            static float Up()
            {
                var c = new Color[1];
                RenderSettings.ambientProbe.Evaluate(new[] { Vector3.up }, c);
                return c[0].grayscale;
            }
        }

        [Test]
        public void TheReflectionIsRenderedAgainOnlyNowAndThen()
        {
            light.StartClock(0);
            light.SkyRendered();
            int renders = 0;
            for (double h = 0; h < 24; h += 1.0 / 60)
            {
                light.StepClock(h);
                Assert.That(light.ReflectionScale, Is.InRange(0.5f, 2f), $"at {h:0.00} h");
                if (!light.SkyStale) continue;
                light.SkyRendered();
                renders++;
            }
            TestContext.WriteLine($"{renders} sky renders a day");
            Assert.That(renders, Is.InRange(40, 320), "of 1440 game minutes");
        }

        [TestCase(0f, 12.0)]
        [TestCase(1f, 0.0)]
        public void TheClocksSkyIsTheProceduralSkyAtNoonAndAtMidnight(float night, double hour)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("no graphics device");
            light.SetNight(night, null);
            var pinned = Shoot();
            light.StartClock(hour);
            Assert.That(RenderSettings.skybox.shader.name, Is.EqualTo("OpenCity/ClockSky"));
            var clock = Shoot();
            float worst = 0f, brightest = pinned.Max(c => c.maxColorComponent);
            Assert.That(brightest, Is.GreaterThan(0.01f), "the sky was drawn");
            for (int i = 0; i < pinned.Length; i++)
                for (int k = 0; k < 3; k++)
                    worst = Mathf.Max(worst, Mathf.Abs(pinned[i][k] - clock[i][k]) / Mathf.Max(Mathf.Max(pinned[i][k], clock[i][k]), 0.02f));
            TestContext.WriteLine($"at {hour} h the skies differ by at most {worst * 100f:0.0} % (brightest {brightest:0.00})");
            Assert.That(worst, Is.LessThan(0.03f));
        }

        [Test]
        public void TheSkysMeanOnTheProcessorIsTheShaders()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("no graphics device");
            light.StartClock(9);
            var sky = RenderSettings.skybox;
            Vector4 tint = sky.GetVector("_DayTint");
            Vector3 eye = Quaternion.Euler(-60f, 40f, 0f) * Vector3.forward, toSun = sky.GetVector("_DayDir");
            var want = CityLight.SkyScatter(eye, toSun, tint, sky.GetVector("_Ground").w) * tint.w;
            var got = Shoot(eye, 10f);
            var middle = got[got.Length / 2 + 32];
            for (int k = 0; k < 3; k++) Assert.That(middle[k], Is.EqualTo(want[k]).Within(want[k] * 0.06f + 0.004f), "channel " + k);
        }

        Color[] Shoot() => Shoot(new Vector3(0.3f, 0.35f, 1f), 100f).Concat(Shoot(new Vector3(0f, 0.8f, -0.4f), 70f)).ToArray();

        /// <summary>64 x 64 of the sky alone, linear, looking along <paramref name="along"/>.</summary>
        static Color[] Shoot(Vector3 along, float fov)
        {
            var go = new GameObject("sky camera");
            var rt = new RenderTexture(64, 64, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var tex = new Texture2D(64, 64, TextureFormat.RGBAFloat, false, true);
            try
            {
                var cam = go.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.Skybox;
                cam.cullingMask = 0;
                cam.fieldOfView = fov;
                cam.allowHDR = true;
                cam.targetTexture = rt;
                cam.transform.SetPositionAndRotation(new Vector3(0f, 500f, 0f), Quaternion.LookRotation(along));
                cam.Render();
                var was = RenderTexture.active;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
                RenderTexture.active = was;
                return tex.GetPixels();
            }
            finally { Object.DestroyImmediate(go); rt.Release(); Object.DestroyImmediate(rt); Object.DestroyImmediate(tex); }
        }

        [Test]
        public void TheShadersLampPhaseIsTheKits()
        {
            string hlsl = File.ReadAllText("Assets/OpenCity/Look/Shaders/OpenCityLook.hlsl");
            Assert.That(hlsl, Does.Contain("0.5 + 0.25 * sin(xz.x * 0.013 + xz.y * 0.007) + 0.25 * sin(xz.y * 0.017 - xz.x * 0.005 + 1.3)"), "OCLampAt's phase");
            Assert.That(hlsl, Does.Contain("OCSpread(_OC_Lamps.z, phase, 0.75)"));
            Assert.That(LampSpread.Spread, Is.EqualTo(0.75));
            Assert.That(LampSpread.Phase(310, 270), Is.EqualTo(0.5 + 0.25 * Math.Sin(310 * 0.013 + 270 * 0.007) + 0.25 * Math.Sin(270 * 0.017 - 310 * 0.005 + 1.3)).Within(1e-12));
        }

        [Test]
        public void TheLightGroupsFollowTheClockAFewAtATime()
        {
            var stub = LookStub.LoadDefault();
            var pinned = new LightGroups(stub);
            var live = new LightGroups(stub);
            try
            {
                foreach (var (dark, hour) in new[] { (0f, 12.4f), (1f, 0.4f), (0f, 13.4f) })
                {
                    pinned.Update(dark, hour, force: true);
                    for (int f = 0; f < LightGroups.Slices; f++) live.Follow(dark, hour);
                    int differ = 0;
                    for (int i = 0; i < live.Count; i++) if (Mathf.Abs(live.LevelOf(i) - pinned.LevelOf(i)) > 0.0201f) differ++;
                    Assert.That(differ, Is.LessThan(live.Count / 20 + 1), $"at {hour} h all but a shop near its hours stand where the pinned look has them ({differ} of {live.Count})");
                }
                Assert.That(live.Uploads, Is.LessThanOrEqualTo(3 * LightGroups.Slices / LightGroups.UploadEvery));
                // half dark: some are lit, some not yet
                for (int f = 0; f < LightGroups.Slices; f++) live.Follow(0.5f, 18f);
                Assert.That(Enumerable.Range(0, live.Count).Select(i => Mathf.Round(live.LevelOf(i) * 20f)).Distinct().Count(), Is.GreaterThan(3));
            }
            finally { Object.DestroyImmediate(pinned.Texture); Object.DestroyImmediate(live.Texture); }
        }

        [Test]
        public void TheDayLengthAndTheWeatherStepThroughTheirChoicesAndAnAutomatedRunKeepsNone()
        {
            try
            {
                ClockSettings.Begin(false);
                Assert.That((ClockSettings.Day, ClockSettings.Weather), Is.EqualTo((24, ClockSettings.Changing)), "a game minute a second, changing weather");
                int stored = PlayerPrefs.GetInt(ClockSettings.DayKey, -1), told = 0;
                void Told() => told++;
                ClockSettings.Changed += Told;
                ClockSettings.StepDay(1); Assert.That(ClockSettings.DayText, Is.EqualTo("48 min"));
                for (int i = 0; i < 5; i++) ClockSettings.StepDay(1);
                Assert.That(ClockSettings.Day, Is.EqualTo(96), "it stops at the longest");
                var seen = new List<string>();
                for (int i = 0; i < 4; i++) { ClockSettings.StepWeather(1); seen.Add(ClockSettings.WeatherText); }
                Assert.That(seen, Is.EqualTo(new[] { "Clear", "Overcast", "Rain", "Changing" }));
                ClockSettings.StepWeather(-1); Assert.That(ClockSettings.Weather, Is.EqualTo("rain"));
                ClockSettings.Weather = "hail"; Assert.That(ClockSettings.Weather, Is.EqualTo(ClockSettings.Changing));
                ClockSettings.Changed -= Told;
                Assert.That(told, Is.GreaterThan(8));
                Assert.That(PlayerPrefs.GetInt(ClockSettings.DayKey, -1), Is.EqualTo(stored), "nothing was written");
            }
            finally { ClockSettings.Begin(false); }
        }
    }
}
