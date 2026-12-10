using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Look
{
    /// <summary>
    /// Day to night for the look scene and the street lamps, after the browser (src/game/time-weather.js with the GameSystems
    /// sky kit's 'realistic' preset, src/game/city/view.js). By day the scene keeps its own calibration (sun, trilight ambient,
    /// sky); by night the sun becomes the moon (0.45 against the sun's 3.8, #a5bdff), the skylight drops to 0.2 of the day's
    /// plus the preset's 0.08 ambient (#a6b6d5), and the sky, its reflection and the glass skyline go dark. Every night value is
    /// derived from the day state captured once, so the day calibration stays the single source.
    ///
    /// Street lamps: one downward spot light per lamp (Forward+, no shadows) within a tier radius of the camera, faded out over
    /// its last fifth so lamps never pop; past it the lamp's glowing lens (SG_Painted's glow) carries the lamp, as the browser's
    /// far lamps do. The browser lights only the nearest two bulbs and paints additive pools; real lights give the wet street
    /// its reflections and light facades and trees too.
    /// </summary>
    public sealed class CityLight
    {
        const float MoonShare = 0.45f / 3.8f, SkyNight = 0.2f, SkyExposureNight = 0.04f, ReflectionNight = 0.1f;
        static readonly Color MoonColour = new Color(0xa5 / 255f, 0xbd / 255f, 1f);
        // The preset's night ambient (0.08 x #a6b6d5) against its day skylight (1.0 x #e0eef0), on the scene's trilight scale.
        static readonly Color NightAmbient = new Color(0.030f, 0.037f, 0.053f) * (1f / 0.84f);
        // Night sky for the glass skyline band: the browser's night sky #14213e, a city-glow horizon, the unlit street.
        static readonly Color NightZenith = new Color(0.007f, 0.015f, 0.048f), NightHorizon = new Color(0.03f, 0.03f, 0.04f),
            NightGround = new Color(0.012f, 0.010f, 0.008f);
        static readonly Color DayZenith = new Color(0.18f, 0.32f, 0.62f), DayHorizon = new Color(0.62f, 0.68f, 0.74f), DayGround = new Color(0.16f, 0.15f, 0.14f);

        // Street lamps: the browser's lamp colour (#ffcd8b); about 0.2 linear on pale pavement under a lamp, fading to a fifth
        // of that midway between lamps 30 m apart (the browser's pools meet there).
        public static readonly Color LampColour = new Color(1f, 0xcd / 255f, 0x8b / 255f);
        public const float LampIntensity = 18f, LampRange = 28f, LampOuterAngle = 140f, LampInnerAngle = 80f;
        /// <summary>Lamp light radius per tier (MINIMAL, LOW, MEDIUM, HIGH), metres from the camera.</summary>
        public static readonly float[] LampRadius = { 40f, 70f, 110f, 160f };

        readonly Light sun;
        readonly float sunIntensity;
        readonly Color sunColour;
        readonly Color ambientSky, ambientEquator, ambientGround;
        readonly float reflection, skyExposure;
        readonly Material skybox;
        readonly List<Light> lamps = new List<Light>();
        float night = -1f;
        int tier = -1;
        Vector3 lastCamera = new Vector3(float.MaxValue, 0f, 0f);

        public int LampCount => lamps.Count;
        public int LampsOn { get; private set; }

        CityLight(Light sun)
        {
            this.sun = sun;
            if (sun != null) { sunIntensity = sun.intensity; sunColour = sun.color; }
            ambientSky = RenderSettings.ambientSkyColor;
            ambientEquator = RenderSettings.ambientEquatorColor;
            ambientGround = RenderSettings.ambientGroundColor;
            reflection = RenderSettings.reflectionIntensity;
            // An instance, so dimming the sky never edits the Sky material asset.
            if (RenderSettings.skybox != null)
            {
                skybox = new Material(RenderSettings.skybox) { name = RenderSettings.skybox.name + " (night)" };
                RenderSettings.skybox = skybox;
                skyExposure = skybox.HasProperty("_Exposure") ? skybox.GetFloat("_Exposure") : 1f;
            }
        }

        /// <summary>Captures the scene's day light and adds a lamp light (off) per stub lamp under <paramref name="parent"/>.</summary>
        public static CityLight Build(LookStub stub, Transform parent)
        {
            var city = Capture();
            city.AddLamps(stub, parent);
            return city;
        }

        /// <summary>Captures the scene's day light (the sun, ambient, reflection and sky exposure) with no lamps yet.</summary>
        public static CityLight Capture()
        {
            Light sun = RenderSettings.sun;
            if (sun == null)
                foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (light.type == LightType.Directional) { sun = light; break; }
            return new CityLight(sun);
        }

        /// <summary>
        /// Adds a lamp light (off) per stub lamp under a "street lights" child of <paramref name="parent"/> (a city tile adds
        /// its own). Lamps are tracked by their transforms, so a floating-origin shift or an unloaded tile needs nothing here.
        /// </summary>
        public void AddLamps(LookStub stub, Transform parent)
        {
            var root = new GameObject("street lights").transform;
            root.SetParent(parent, false);
            var rows = new Rows(stub.lamps, stub.fields.lamps);
            int b = rows.Field("bulbX");
            for (int i = 0; i < rows.Count; i++)
            {
                // Just under the lens, so the housing never catches its own light.
                var at = KitMesh.Mirror(new Vector3(rows[i, b], rows[i, b + 1] - 0.08f, rows[i, b + 2]));
                var go = new GameObject("lamp " + i);
                go.transform.SetParent(root, false);
                go.transform.localPosition = at;
                go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                var light = go.AddComponent<Light>();
                light.type = LightType.Spot;
                light.color = LampColour;
                light.intensity = 0f;
                light.range = LampRange;
                light.spotAngle = LampOuterAngle;
                light.innerSpotAngle = LampInnerAngle;
                light.shadows = LightShadows.None;
                light.renderMode = LightRenderMode.ForcePixel;
                light.enabled = false;
                lamps.Add(light);
            }
            lastCamera = new Vector3(float.MaxValue, 0f, 0f);
        }

        /// <summary>Sets the current night level again (after <see cref="LookGlobals.Load"/> reset the look's sky globals).</summary>
        public void Reapply(System.Action refreshSky)
        {
            float k = Mathf.Max(night, 0f);
            night = -1f;
            SetNight(k, refreshSky);
        }

        /// <summary>Sets the light for night 0 (the scene's day) .. 1; re-renders the sky probe through <paramref name="refreshSky"/>.</summary>
        public void SetNight(float k, System.Action refreshSky)
        {
            k = Mathf.Clamp01(k);
            if (Mathf.Approximately(k, night)) return;
            night = k;
            if (sun != null)
            {
                sun.intensity = sunIntensity * Mathf.Lerp(1f, MoonShare, k);
                sun.color = Color.Lerp(sunColour, MoonColour, k);
            }
            float sky = Mathf.Lerp(1f, SkyNight, k);
            var add = NightAmbient * k;
            RenderSettings.ambientSkyColor = ambientSky * sky + add;
            RenderSettings.ambientEquatorColor = ambientEquator * sky + add;
            RenderSettings.ambientGroundColor = ambientGround * sky + add;
            // The default reflection (what MINIMAL, which renders no realtime probe, reflects) is the day sky: dim it with the sky.
            RenderSettings.reflectionIntensity = reflection * Mathf.Lerp(1f, ReflectionNight, k);
            if (skybox != null && skybox.HasProperty("_Exposure")) skybox.SetFloat("_Exposure", skyExposure * Mathf.Lerp(1f, SkyExposureNight, k));
            LookGlobals.SetSky(Color.Lerp(DayZenith, NightZenith, k), Color.Lerp(DayHorizon, NightHorizon, k), Color.Lerp(DayGround, NightGround, k));
            refreshSky?.Invoke();
            lastCamera = new Vector3(float.MaxValue, 0f, 0f);
        }

        /// <summary>Lamp lights near <paramref name="camera"/> on, faded by distance; all off by day. Cheap: one pass over the lamps when the camera moved.</summary>
        public void UpdateLamps(Vector3 camera, int tierIndex)
        {
            if (tierIndex != tier) { tier = tierIndex; lastCamera = new Vector3(float.MaxValue, 0f, 0f); }
            if ((camera - lastCamera).sqrMagnitude < 1f) return;
            lastCamera = camera;
            float radius = LampRadius[Mathf.Clamp(tier, 0, LampRadius.Length - 1)];
            float level = night <= 0.001f ? 0f : night;
            int on = 0;
            lamps.RemoveAll(l => l == null);
            for (int i = 0; i < lamps.Count; i++)
            {
                var d = lamps[i].transform.position - camera;
                d.y = 0f;
                float fade = level > 0f ? Mathf.Clamp01((radius - d.magnitude) / (radius * 0.2f)) : 0f;
                var light = lamps[i];
                bool lit = fade > 0f;
                if (light.enabled != lit) light.enabled = lit;
                if (lit) { light.intensity = LampIntensity * level * fade; on++; }
            }
            LampsOn = on;
        }
    }
}
