using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Look
{
    /// <summary>
    /// The browser's daylight in Unity terms, shared by the look stub scene (written in the editor by Ci.LookScene) and the
    /// imported city (applied at runtime by <see cref="CityLook"/>): the sun, the trilight skylight, the sky material and the
    /// aerial haze. <see cref="CityLight"/> captures this as its day state and dims it for the night.
    /// </summary>
    public static class LookEnvironment
    {
        // The browser's noon light (src/game/time-weather.js, extensions/sky 'realistic' preset) in Unity units: three's
        // diffuse is albedo / pi * E, Unity's albedo * E, so intensities are divided by pi.
        public const float BrowserSun = 3.8f, BrowserSky = 1.0f;
        public static readonly Color SunColour = new Color(1f, 0.941f, 0.839f); // #fff0d6

        /// <summary>The browser's sun direction (towards the sun, browser frame) at an hour of the day.</summary>
        public static Vector3 BrowserSunDirection(float hour)
        {
            float angle = (hour - 6f) / 24f * Mathf.PI * 2f;
            return new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), -0.39f).normalized;
        }

        /// <summary>Sets <paramref name="sun"/> (a directional light) and the render settings to the browser's day at <paramref name="hour"/>.</summary>
        public static void Apply(Light sun, Material sky, float hour = 12f)
        {
            if (sun != null)
            {
                sun.type = LightType.Directional;
                sun.useColorTemperature = false;
                sun.color = SunColour;
                sun.intensity = BrowserSun / Mathf.PI;
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = 1f;
                Vector3 toSun = KitMesh.Mirror(BrowserSunDirection(hour));
                sun.transform.rotation = Quaternion.LookRotation(-toSun, Vector3.up);
                RenderSettings.sun = sun;
            }
            if (sky != null) RenderSettings.skybox = sky;
            ApplySkylight(EnvironmentTier);
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 1f;
            // Aerial haze like the browser's far field on a clear day (1 - exp(-d / 5200 m)), paler than the sky.
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogDensity = 1f / 5200f;
            RenderSettings.fogColor = new Color(0.68f, 0.775f, 0.85f);
        }

        /// <summary>A tier that bakes the browser's sky environment (LOW and up): the skylight <see cref="Apply"/> sets.</summary>
        public const int EnvironmentTier = 3;

        /// <summary>
        /// The browser's day skylight in Unity's trilight (linear, times BrowserSky / pi: sky, equator, ground) on the tiers that
        /// bake its sky environment (LOW, MEDIUM, HIGH: the 'realistic' preset's EnvFill puts 0.7 of the skylight on the blue
        /// sky dome, the rest on the hemisphere light). The browser's shade and rooms read sky-blue: follow-up 4 calibrated
        /// this on the police station's interior at noon (HIGH floor 96,109,118, ceiling 128,139,144) and the tree shade on the
        /// downtown street's paving (112,121,131); before, the trilight (0.56,0.72,0.94 / 0.52,0.56,0.6 / 0.27,0.22,0.16) left
        /// both a neutral grey. A smoke may override it (look route --day-ambient).
        /// </summary>
        public static Color[] EnvironmentSkylight =
        {
            new Color(0.694f, 1.0f, 1.513f), new Color(0.66f, 0.80f, 0.96f), new Color(0.351f, 0.323f, 0.254f),
        };

        /// <summary>
        /// MINIMAL's day skylight: the browser bakes no sky environment there, so its hemisphere light (main.js #e0eef0 over
        /// #8f7e68) carries the whole skylight; the equator is their mean. A smoke may override it (--day-ambient).
        /// </summary>
        public static Color[] HemisphereSkylight =
        {
            new Color(0.745f, 0.855f, 0.871f), new Color(0.51f, 0.532f, 0.505f), new Color(0.275f, 0.209f, 0.138f),
        };

        /// <summary>The day skylight of tier <paramref name="tier"/> (0 MINIMAL .. 3 HIGH) as the trilight takes it (gamma).</summary>
        public static void DaySkylight(int tier, out Color sky, out Color equator, out Color ground)
        {
            var c = tier <= 0 ? HemisphereSkylight : EnvironmentSkylight;
            float k = BrowserSky / Mathf.PI;
            sky = (c[0] * k).gamma;
            equator = (c[1] * k).gamma;
            ground = (c[2] * k).gamma;
        }

        /// <summary>
        /// The browser's skylight (hemisphere plus environment, 'realistic' sky 1.0) for tier <paramref name="tier"/>: an
        /// up-facing white surface gets sky / pi of the sky colour, a down-facing one the ground's. Colours are given in gamma,
        /// as the Lighting window takes them.
        /// </summary>
        public static void ApplySkylight(int tier)
        {
            DaySkylight(tier, out var sky, out var equator, out var ground);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = sky;
            RenderSettings.ambientEquatorColor = equator;
            RenderSettings.ambientGroundColor = ground;
        }

        /// <summary>The scene's sun: <see cref="RenderSettings.sun"/>, else the first directional light (null when there is none).</summary>
        public static Light FindSun()
        {
            if (RenderSettings.sun != null) return RenderSettings.sun;
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (light.type == LightType.Directional) return light;
            return null;
        }
    }
}
