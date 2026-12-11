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
            // The browser's skylight (hemisphere plus environment, 'realistic' sky 1.0): an up-facing white surface gets
            // sky / pi of the sky colour, a down-facing one the ground's bounce. Colours are given in gamma, as the
            // Lighting window takes them.
            float k = BrowserSky / Mathf.PI;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = (new Color(0.56f, 0.72f, 0.94f) * k).gamma;
            RenderSettings.ambientEquatorColor = (new Color(0.52f, 0.56f, 0.6f) * k).gamma;
            RenderSettings.ambientGroundColor = (new Color(0.27f, 0.22f, 0.16f) * k).gamma;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 1f;
            // Aerial haze like the browser's far field on a clear day (1 - exp(-d / 5200 m)), paler than the sky.
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogDensity = 1f / 5200f;
            RenderSettings.fogColor = new Color(0.68f, 0.775f, 0.85f);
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
