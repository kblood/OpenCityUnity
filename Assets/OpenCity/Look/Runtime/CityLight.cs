using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace OpenCity.Look
{
    /// <summary>
    /// Day to night for the look scene and the street lamps, after the browser (src/game/time-weather.js with the GameSystems
    /// sky kit's 'realistic' preset, src/game/city/view.js). By day the scene keeps its own calibration (sun, trilight ambient,
    /// sky); by night the sun becomes the moon (0.45 against the sun's 3.8, less 0.3 x the cloud cover, #a5bdff), the skylight
    /// becomes the browser's hemisphere light at 0.2 plus the preset's 0.08 ambient (#a6b6d5), near neutral, and the sky, its
    /// reflection and the glass skyline go dark. The other night values are derived from the day state captured once, so the
    /// day calibration stays their single source. After dark the fog turns from
    /// the day's blue haze to the browser's neutral night haze (its horizon band over the wet street reads dark grey, not
    /// blue), and the exposure follows time-weather.js (0.92 + 0.2 x daylight: a fifth of a stop under the day's 1.12) through
    /// one global volume of the look's own, weighted by the night level.
    ///
    /// Street lamps: every lamp paints the browser's two additive pools (StreetKit.LampPools, at LookGlobals.StreetPoolLevel),
    /// on every tier and at any distance, as the browser's one pool batch does. The tiers with dynamic light (MEDIUM, HIGH; the
    /// browser's shadow tiers, which light the nearest two bulbs) get one downward spot light per lamp (Forward+, no shadows)
    /// within a tier radius of the camera, faded out over its last fifth so lamps never pop: real lights give the wet street
    /// its reflections and light facades and trees too. The pools fade in over the same band (SG_Pool), so a lamp is lit by
    /// its spot light near the camera and by its pools past it, never by both. MINIMAL and LOW have no lamp lights, like the
    /// browser.
    /// </summary>
    public sealed partial class CityLight
    {
        const float SkyNight = 0.2f, SkyExposureNight = 0.04f, ReflectionNight = 0.1f;
        /// <summary>The moon against the sun under <paramref name="cover"/> cloud (sky core.js skyLighting, 'realistic': moon 0.45 less
        /// 0.3 x the cover, sun 3.8): a rainy night's moonlight is a third of a clear one's, so the street does not turn blue.</summary>
        public static float MoonShare(float cover) => Mathf.Max(0f, 0.45f - 0.3f * Mathf.Clamp01(cover)) / 3.8f;
        static readonly Color MoonColour = new Color(0xa5 / 255f, 0xbd / 255f, 1f);
        // The browser's night skylight (sky core.js 'realistic'): the 0.2 skylight on the hemisphere light (main.js #e0eef0 over
        // #8f7e68), which carries it once the night sky's environment is dark, plus the 0.08 ambient (#a6b6d5). Linear, in
        // Unity's units (three's diffuse is albedo / pi * E): a white floor under the open night sky reads 0.057, 0.066, 0.072,
        // near neutral. The day's trilight is the blue sky environment's, so scaling it down would leave the night street blue.
        const float AmbientNight = 0.08f;
        static readonly Color HemiSky = new Color(0.745f, 0.855f, 0.871f), HemiGround = new Color(0.275f, 0.209f, 0.138f),
            AmbientColour = new Color(0.381f, 0.468f, 0.665f);
        /// <summary>Scales the night skylight (a smoke's calibration override; 1 in the game).</summary>
        public static float NightSkyGain = 0.9f;
        /// <summary>
        /// How much brighter the night sky shows than its 0.04 exposure lights the reflections (a smoke's --night-sky-display):
        /// 1.8 puts MINIMAL's open sky and HIGH's gaps between the clouds at the browser's dark blue (wide anchor, hour 0, rain). The skybox's night exposure is scaled by it
        /// and the sky probe's intensity by its inverse (<see cref="SkyDisplay"/>), so the wet street's reflections keep their level.
        /// </summary>
        public static float NightSkyDisplay = 1.8f;
        /// <summary>The sky's display factor at the current night share: 1 by day, <see cref="NightSkyDisplay"/> at night.</summary>
        public float SkyDisplay { get; private set; } = 1f;
        /// <summary>The night skylight (linear, Unity units) on a surface facing <paramref name="up"/> (1 up .. 0 down).</summary>
        public static Color NightSkylight(float up) =>
            (SkyNight * Color.Lerp(HemiGround, HemiSky, up) + AmbientNight * AmbientColour) * (NightSkyGain / Mathf.PI);
        // Night sky for the glass skyline band: the browser's night sky #14213e, a city-glow horizon, the unlit street.
        static readonly Color NightZenith = new Color(0.007f, 0.015f, 0.048f), NightHorizon = new Color(0.03f, 0.03f, 0.04f),
            NightGround = new Color(0.012f, 0.010f, 0.008f);
        static readonly Color DayZenith = new Color(0.18f, 0.32f, 0.62f), DayHorizon = new Color(0.62f, 0.68f, 0.74f), DayGround = new Color(0.16f, 0.15f, 0.14f);
        /// <summary>
        /// The night fog (sRGB, as RenderSettings.fogColor): the browser's night horizon band, a dull warm grey (its haze
        /// mixes toward the city's glow, fog.js hazeColor). Brighter than the band on screen: URP fogs before the tone
        /// mapping and the night exposure, the browser after. The night clouds' haze starts from it too (CloudLayer), so it
        /// sets their colour: follow-up 4 calibrated it on the wide anchor, rain at hour 0, HIGH: cloud median 36,33,38 and
        /// horizon 40,35,33 in the browser (80,69,60 read 54,45,40 and a blue band at the horizon).
        /// </summary>
        public static Color NightFog = new Color(64 / 255f, 57 / 255f, 55 / 255f);
        /// <summary>The night's exposure against the day's, in stops: time-weather.js, log2(0.92 / 1.12).</summary>
        public static float NightExposureEv = -0.2838f;
        /// <summary>Scales <see cref="LampIntensity"/> (a smoke's calibration override; 1 in the game).</summary>
        public static float LampGain = 1f;
        /// <summary>The volume priority of the night exposure: above the tier volumes (priority 0).</summary>
        public const float NightVolumePriority = 50f;

        // Street lamps: the browser's lamp colour (#ffcd8b); about 0.2 linear on pale pavement under a lamp, fading to a fifth
        // of that midway between lamps 30 m apart (the browser's pools meet there).
        public static readonly Color LampColour = new Color(1f, 0xcd / 255f, 0x8b / 255f);
        public const float LampIntensity = 18f, LampRange = 28f, LampOuterAngle = 140f, LampInnerAngle = 80f;
        /// <summary>Lamp light radius per tier (MINIMAL, LOW, MEDIUM, HIGH), metres from the camera (0: no lamp lights).</summary>
        public static readonly float[] LampRadius = { 0f, 0f, 50f, 90f };

        /// <summary>The lamp light radius of tier <paramref name="tierIndex"/> (0 MINIMAL .. 3 HIGH).</summary>
        public static float RadiusAt(int tierIndex) => LampRadius[Mathf.Clamp(tierIndex, 0, LampRadius.Length - 1)];

        readonly Light sun;
        readonly float sunIntensity;
        readonly Color sunColour;
        readonly float sunShadow = 1f;
        Color ambientSky, ambientEquator, ambientGround;
        readonly float reflection, skyExposure, skySunSize;
        readonly Color skyTint;
        readonly Material skybox;
        readonly Color dayFog;
        readonly float dayExposure;
        Volume nightVolume;
        readonly List<Light> lamps = new List<Light>();
        float night = -1f, cover, gloom, sunShare = 1f, weatherLamps, appliedLamps = -1f;
        int tier = -1;
        Vector3 lastCamera = new Vector3(float.MaxValue, 0f, 0f);

        public int LampCount => lamps.Count;
        public int LampsOn { get; private set; }
        /// <summary>The sky's colour over the clouds (linear): the glass skyline band's zenith, day to night.</summary>
        public Color CloudSky => Live ? liveZenith : Color.Lerp(Color.Lerp(DayZenith, OvercastZenith, gloom), NightZenith, Mathf.Max(night, 0f));
        /// <summary>The weather's gloom the day light follows (0 clear .. 1 rain; <see cref="SetWeather"/>).</summary>
        public float Gloom => gloom;
        /// <summary>The street lamps' level from the weather (0..1, GameSystems LampSwitch): lit by day under overcast and rain.</summary>
        public float WeatherLamps => weatherLamps;
        /// <summary>The night exposure volume's weight (0 by day, the night level after dark).</summary>
        public float NightExposureWeight => nightVolume != null ? nightVolume.weight : 0f;

        CityLight(Light sun)
        {
            this.sun = sun;
            if (sun != null) { sunIntensity = sun.intensity; sunColour = sun.color; sunShadow = sun.shadowStrength; }
            ambientSky = RenderSettings.ambientSkyColor;
            ambientEquator = RenderSettings.ambientEquatorColor;
            ambientGround = RenderSettings.ambientGroundColor;
            reflection = RenderSettings.reflectionIntensity;
            dayFog = RenderSettings.fogColor;
            dayExposure = DayExposure();
            // An instance, so dimming the sky never edits the Sky material asset.
            if (RenderSettings.skybox != null)
            {
                skybox = new Material(RenderSettings.skybox) { name = RenderSettings.skybox.name + " (night)" };
                RenderSettings.skybox = skybox;
                skyExposure = skybox.HasProperty("_Exposure") ? skybox.GetFloat("_Exposure") : 1f;
                skyTint = skybox.HasProperty("_SkyTint") ? skybox.GetColor("_SkyTint") : Color.grey;
                skySunSize = skybox.HasProperty("_SunSize") ? skybox.GetFloat("_SunSize") : 0f;
            }
        }

        /// <summary>The post exposure (stops) of the highest global volume that sets one: the tier's calibration (0 without).</summary>
        static float DayExposure()
        {
            float ev = 0f, best = float.MinValue;
            foreach (var volume in Object.FindObjectsByType<Volume>(FindObjectsSortMode.None))
            {
                if (!volume.isGlobal || volume.priority <= best || volume.priority >= NightVolumePriority) continue;
                var profile = volume.sharedProfile;
                if (profile != null && profile.TryGet(out ColorAdjustments adjust) && adjust.postExposure.overrideState)
                {
                    ev = adjust.postExposure.value;
                    best = volume.priority;
                }
            }
            return ev;
        }

        void NightExposure(float k)
        {
            if (nightVolume == null)
            {
                if (k <= 0f) return;
                var go = new GameObject("night exposure");
                nightVolume = go.AddComponent<Volume>();
                nightVolume.isGlobal = true;
                nightVolume.priority = NightVolumePriority;
                var profile = ScriptableObject.CreateInstance<VolumeProfile>();
                profile.name = "night exposure";
                profile.Add<ColorAdjustments>().postExposure.Override(dayExposure + NightExposureEv);
                nightVolume.sharedProfile = profile;
            }
            nightVolume.weight = k;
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
        public void AddLamps(LookStub stub, Transform parent) => Register(MakeLamps(stub, parent));

        /// <summary>A lamp light (off) per stub lamp under a "street lights" child of <paramref name="parent"/>, not yet driven.</summary>
        public static List<Light> MakeLamps(LookStub stub, Transform parent)
        {
            var made = new List<Light>();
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
                made.Add(light);
            }
            return made;
        }

        /// <summary>Drives these lamp lights from now on (a tile's, built or baked).</summary>
        public void Register(IEnumerable<Light> more)
        {
            foreach (var light in more) if (light != null) lamps.Add(light);
            lastCamera = new Vector3(float.MaxValue, 0f, 0f);
        }

        /// <summary>Sets the current night level again (after <see cref="LookGlobals.Load"/> reset the look's sky globals).</summary>
        public void Reapply(System.Action refreshSky)
        {
            if (Live) { shown = Vector3.zero; renderedLevel = -1f; return; } // set again at the clock's next step
            float k = Mathf.Max(night, 0f);
            night = -1f;
            SetNight(k, refreshSky);
        }

        /// <summary>Sets the light for night 0 (the scene's day) .. 1; re-renders the sky probe through <paramref name="refreshSky"/>.</summary>
        public void SetNight(float k, System.Action refreshSky)
        {
            if (Live) return; // the clock has the light (CityLight.Clock.cs)
            k = Mathf.Clamp01(k);
            if (Mathf.Approximately(k, night)) return;
            night = k;
            // By day the weather's gloom (SetWeather) takes the sun behind the cloud, greys the skylight, the sky and the haze.
            float g = gloom;
            if (sun != null)
            {
                sun.intensity = sunIntensity * Mathf.Lerp(sunShare, MoonShare(cover), k);
                sun.color = Color.Lerp(Color.Lerp(sunColour, Color.white, g * 0.6f), MoonColour, k);
                // Under a closed deck the light is the sky's: the sun's shadows fade to a trace (contact shading stays).
                sun.shadowStrength = sunShadow * Mathf.Lerp(Mathf.Lerp(1f, OvercastShadow, g), 1f, k);
            }
            // The trilight colours are gamma (as the Lighting window takes them): blend day to night in linear.
            RenderSettings.ambientSkyColor = Color.Lerp(Overcast(ambientSky.linear, g), NightSkylight(1f), k).gamma;
            RenderSettings.ambientEquatorColor = Color.Lerp(Overcast(ambientEquator.linear, g), NightSkylight(0.5f), k).gamma;
            RenderSettings.ambientGroundColor = Color.Lerp(Overcast(ambientGround.linear, g), NightSkylight(0f), k).gamma;
            // The default reflection (what MINIMAL, which renders no realtime probe, reflects) is the day sky: dim it with the sky.
            RenderSettings.reflectionIntensity = reflection * Mathf.Lerp(Mathf.Lerp(1f, OvercastReflection, g), ReflectionNight, k);
            SkyDisplay = Mathf.Lerp(1f, Mathf.Max(NightSkyDisplay, 0.01f), k);
            if (skybox != null)
            {
                if (skybox.HasProperty("_Exposure")) skybox.SetFloat("_Exposure", skyExposure * Mathf.Lerp(Mathf.Lerp(1f, OvercastSkyExposure, g), SkyExposureNight, k) * SkyDisplay);
                if (skybox.HasProperty("_SkyTint")) skybox.SetColor("_SkyTint", Color.Lerp(skyTint, OvercastSkyTint, g * (1f - k))); // the night sky keeps its calibrated blue (NightSkyDisplay)
                if (skybox.HasProperty("_SunSize")) skybox.SetFloat("_SunSize", skySunSize * (1f - Mathf.Clamp01(g * 1.6f)));
            }
            RenderSettings.fogColor = Color.Lerp(Color.Lerp(dayFog, OvercastFog, g), NightFog, k);
            NightExposure(k);
            LookGlobals.SetSky(Color.Lerp(Color.Lerp(DayZenith, OvercastZenith, g), NightZenith, k), Color.Lerp(Color.Lerp(DayHorizon, OvercastHorizon, g), NightHorizon, k),
                Color.Lerp(DayGround, NightGround, k));
            refreshSky?.Invoke();
            lastCamera = new Vector3(float.MaxValue, 0f, 0f);
        }

        /// <summary>
        /// The day skylight of tier <paramref name="tier"/> (<see cref="LookEnvironment.DaySkylight"/>: MINIMAL has no sky
        /// environment, so the hemisphere light's): the day state the night blends from, applied at the current night level
        /// (<paramref name="refreshSky"/> re-renders the ambient from it).
        /// </summary>
        public void SetDaySkylight(int tier, System.Action refreshSky)
        {
            LookEnvironment.DaySkylight(tier, out ambientSky, out ambientEquator, out ambientGround);
            if (Live) { renderedLevel = -1f; return; }
            float k = Mathf.Max(night, 0f);
            night = -1f;
            SetNight(k, refreshSky);
        }

        /// <summary>The cloud cover the moon shines through (0 clear .. 1 overcast; the weather's CloudCover): dims the moon after dark.</summary>
        public void SetCover(float value, System.Action refreshSky)
        {
            value = Mathf.Clamp01(value);
            if (Live) { cover = value; return; }
            if (Mathf.Abs(value - cover) < 0.01f) return;
            cover = value;
            if (night > 0.001f) Reapply(refreshSky);
        }

        // ---- The day under cloud (lane weather, BACKLOG 36): GameSystems PlayWeather.Sky's gloom and sun share ----

        /// <summary>The overcast day's haze (sRGB, as RenderSettings.fogColor): a flat light grey.</summary>
        public static Color OvercastFog = new Color(0.6f, 0.625f, 0.65f);
        /// <summary>
        /// The procedural sky's tint under full gloom. Skybox/Procedural turns the tint into a scattering wavelength per channel
        /// (0.65, 0.57, 0.475 µm +- 0.15 at tint 0.5, the default blue sky); this tint gives all three 0.57 µm, so the sky scatters
        /// grey: an overcast sky on every tier (MINIMAL draws no cloud layer by day) and no blue between the clouds.
        /// </summary>
        public static Color OvercastSkyTint = new Color(0.767f, 0.5f, 0.183f);
        /// <summary>The overcast glass skyline band's sky (linear).</summary>
        static readonly Color OvercastZenith = new Color(0.30f, 0.32f, 0.35f), OvercastHorizon = new Color(0.46f, 0.48f, 0.5f);
        /// <summary>The sky's exposure and the default reflection under full gloom, against the clear day's.</summary>
        public const float OvercastSkyExposure = 0.6f, OvercastReflection = 0.7f;
        /// <summary>The sun's shadow strength under full gloom, against the clear day's.</summary>
        public const float OvercastShadow = 0.2f;
        /// <summary>How far the skylight turns grey under full gloom (its own luminance), and its brightness then.</summary>
        public const float OvercastGrey = 0.75f, OvercastSkylight = 0.9f;
        /// <summary>Gloom steps the sky probe and the ambient are re-rendered at (a blend refreshes about 25 times, not every frame).</summary>
        public const float GloomStep = 1f / 24f;

        static Color Overcast(Color day, float g)
        {
            float y = day.r * 0.2126f + day.g * 0.7152f + day.b * 0.0722f;
            return Color.Lerp(day, new Color(y, y, y * 1.04f), g * OvercastGrey) * Mathf.Lerp(1f, OvercastSkylight, g);
        }

        /// <summary>
        /// The weather's light: <paramref name="dayGloom"/> 0 (clear) .. 1 (rain) greys the day's sky, skylight and haze, and
        /// <paramref name="sun"/> (0.15..1) is the share of the sun the cloud lets through; both in steps of <see cref="GloomStep"/>
        /// (a step re-renders the sky probe through <paramref name="refreshSky"/>). <paramref name="lamps"/> 0..1 lights the street
        /// lamps by day (the night lights them anyway).
        /// </summary>
        public void SetWeather(float dayGloom, float sun, float lamps, System.Action refreshSky)
        {
            weatherLamps = Mathf.Clamp01(lamps);
            if (Mathf.Abs(weatherLamps - appliedLamps) > (Live && weatherLamps > 0f && weatherLamps < 1f ? 0.015f : 0.004f)) { appliedLamps = weatherLamps; lastCamera = new Vector3(float.MaxValue, 0f, 0f); }
            if (Live) { gloom = Mathf.Clamp01(dayGloom); sunShare = Mathf.Clamp01(sun); return; } // smooth: the next step shows it
            float g = Mathf.Round(Mathf.Clamp01(dayGloom) / GloomStep) * GloomStep;
            float s = Mathf.Round(Mathf.Clamp(sun, 0f, 1f) / GloomStep) * GloomStep;
            if (Mathf.Approximately(g, gloom) && Mathf.Approximately(s, sunShare)) return;
            gloom = g;
            sunShare = s;
            Reapply(refreshSky);
        }

        /// <summary>Lamp lights near <paramref name="camera"/> on, faded by distance; off by day unless the weather lights them. Cheap: one pass over the lamps when the camera moved.</summary>
        public void UpdateLamps(Vector3 camera, int tierIndex)
        {
            if (tierIndex != tier) { tier = tierIndex; lastCamera = new Vector3(float.MaxValue, 0f, 0f); }
            if ((camera - lastCamera).sqrMagnitude < 1f) return;
            lastCamera = camera;
            float radius = RadiusAt(tier);
            // With the clock running the lamps have a switch of their own, and each its moment of it (LampSpread; the shaders' OCLampAt).
            float level = Live ? weatherLamps : Mathf.Max(night <= 0.001f ? 0f : night, weatherLamps);
            bool spread = Live && level > 0f && level < 1f;
            var origin = LookGlobals.Origin;
            int on = 0;
            lamps.RemoveAll(l => l == null);
            for (int i = 0; i < lamps.Count; i++)
            {
                var d = lamps[i].transform.position - camera;
                d.y = 0f;
                float fade = level > 0f && radius > 0f ? Mathf.Clamp01((radius - d.magnitude) / (radius * 0.2f)) : 0f;
                var light = lamps[i];
                float own = level;
                if (spread && fade > 0f)
                {
                    var at = light.transform.position;
                    own = (float)GameSystems.Weather.LampSpread.Level(level, GameSystems.Weather.LampSpread.Phase(-(at.x + origin.x), at.z + origin.y));
                }
                bool lit = fade * own > 0f;
                if (light.enabled != lit) light.enabled = lit;
                if (lit) { light.intensity = LampIntensity * LampGain * own * fade; on++; }
            }
            LampsOn = on;
        }

        // ---- Car headlight beams (lane U5; browser src/game/vehicles/beams.js) ----
        // The pool's other half: a fixed set of spot lights the nearest lit cars borrow. As in the browser the tier alone sets how
        // many exist (HIGH 4, MEDIUM 2, LOW and MINIMAL none: a light-count change relinks lit programs there, and Forward+ here
        // keeps the per-tile light lists short), night only drives the intensity: lit when the lamps are (night above zero).
        // The browser's 205 cd beam is scaled by the same factor as the street lamps (its 29 cd bulb is LampIntensity here).

        /// <summary>A car whose head lamps can borrow a beam light: where the lamps are, which way they face, whether they are lit.</summary>
        public interface IBeamSource
        {
            bool BeamLit { get; }
            Vector3 BeamPoint { get; }
            Vector3 BeamForward { get; }
        }

        public static readonly List<IBeamSource> BeamSources = new List<IBeamSource>();
        public static readonly int[] BeamCount = { 0, 0, 2, 4 };
        public static readonly Color BeamColour = new Color(1f, 0xf0 / 255f, 0xcc / 255f);
        public const float BeamIntensity = 205f * LampIntensity / 29f, BeamRange = 24f, BeamAheadM = 14f, BeamDropM = 2.8f, BeamMaxM = 40f;
        /// <summary>three.js SpotLight angle 0.26 rad (half angle), penumbra 0.7.</summary>
        public const float BeamOuterAngle = 0.26f * 2f * Mathf.Rad2Deg, BeamInnerAngle = BeamOuterAngle * 0.3f;

        readonly List<Light> beams = new List<Light>();
        readonly List<(float d, IBeamSource s)> beamOrder = new List<(float, IBeamSource)>();
        Transform beamRoot;
        public int BeamsOn { get; private set; }

        public static int BeamsAt(int tierIndex) => BeamCount[Mathf.Clamp(tierIndex, 0, BeamCount.Length - 1)];

        /// <summary>The nearest lit cars (within <see cref="BeamMaxM"/> of the camera) get the tier's beam lights; the rest go dark.</summary>
        public void UpdateBeams(Vector3 camera, int tierIndex)
        {
            int count = BeamsAt(tierIndex);
            while (beams.Count < count)
            {
                if (beamRoot == null) beamRoot = new GameObject("car beams").transform;
                var go = new GameObject("beam " + beams.Count);
                go.transform.SetParent(beamRoot, false);
                var light = go.AddComponent<Light>();
                light.type = LightType.Spot;
                light.color = BeamColour;
                light.range = BeamRange;
                light.spotAngle = BeamOuterAngle;
                light.innerSpotAngle = BeamInnerAngle;
                light.shadows = LightShadows.None;
                light.renderMode = LightRenderMode.ForcePixel;
                light.intensity = 0f;
                light.enabled = false;
                beams.Add(light);
            }
            beamOrder.Clear();
            // A beam in the light of a low sun is barely seen: with the clock running it grows with the dark instead of coming on at once.
            float beam = Live ? Smooth(night, 0.12f, 0.6f) : night > 0.001f ? 1f : 0f;
            bool dark = beam > 0.001f;
            if (dark)
            {
                BeamSources.RemoveAll(s => s == null || s is Object o && o == null);
                foreach (var s in BeamSources)
                {
                    if (!s.BeamLit) continue;
                    float d = (s.BeamPoint - camera).magnitude;
                    if (d < BeamMaxM) beamOrder.Add((d, s));
                }
                beamOrder.Sort((a, b) => a.d.CompareTo(b.d));
            }
            int on = 0;
            for (int i = 0; i < beams.Count; i++)
            {
                var light = beams[i];
                bool lit = i < count && i < beamOrder.Count;
                if (light.enabled != lit) light.enabled = lit;
                if (!lit) continue;
                var s = beamOrder[i].s;
                Vector3 at = s.BeamPoint, target = at + s.BeamForward * BeamAheadM + Vector3.down * BeamDropM;
                light.transform.SetPositionAndRotation(at, Quaternion.LookRotation(target - at));
                light.intensity = BeamIntensity * beam;
                on++;
            }
            BeamsOn = on;
            UpdatePools(camera, beam);
        }

        // ---- Car headlight pools (beams.js 'Vehicle headlight pools') ----
        // Every lit car within 70 m paints an additive wedge on the street ahead, on every tier: a 4.6 x 12 m quad, 6 m ahead
        // of the lamps at 0.022 m over the ground, white #fff0cc at opacity 0.36 through a 32 x 32 alpha wedge (narrow and
        // bright at the bumper, widening and fading to nothing 12 m out). The spot lights above only reach the nearest cars on
        // MEDIUM and HIGH; the pools are what makes a beam read from the chase camera (and on LOW and MINIMAL at all). They draw
        // with the street pools' material (SG_Pool, OCPool's headlight branch: UV2.z 2), which adds the browser's display
        // colour x alpha on screen as the street pools do.

        /// <summary>The street pools' material (KitMaterials.Pool); without it no headlight pools are drawn.</summary>
        public Material PoolMaterial;
        public const float PoolMaxM = 70f, PoolAheadM = 6f, PoolWidthM = 4.6f, PoolLengthM = 12f, PoolLiftM = 0.022f, PoolOpacity = 0.36f;
        /// <summary>
        /// The pool's colour as the browser's frame shows it (display-encoded): #fff0cc through three's ACES filmic at the night
        /// exposure 0.92 (the alpha scales it after the tone mapping: AdditiveBlending, SrcAlpha One).
        /// </summary>
        public static readonly Color PoolDisplayColour = new Color(0.877f, 0.858f, 0.805f, 1f);
        /// <summary>
        /// Measured against the browser's night chase shots (docs/evidence/u5/followup, compare/night-browser-unity.jpg): at the
        /// browser's opacity the pool lifted the road ahead of the Mote by 6 to 8 grey levels against the browser's 8 to 17 over
        /// the road beside it (Unity's darker night road, and the browser's pool also brightening the lane lines it covers). Twice
        /// the opacity brings the pool to the browser's level.
        /// </summary>
        public const float PoolGain = 2f;
        public int PoolsOn { get; private set; }
        Mesh poolMesh;
        GameObject poolObject;
        readonly List<Vector3> poolPositions = new List<Vector3>(), poolNormals = new List<Vector3>();
        readonly List<Vector4> poolTangents = new List<Vector4>(), poolUv0 = new List<Vector4>(), poolUv2 = new List<Vector4>();
        readonly List<Color> poolColours = new List<Color>();
        readonly List<int> poolIndices = new List<int>();

        void UpdatePools(Vector3 camera, float beam)
        {
            bool dark = beam > 0.001f;
            int count = 0;
            poolPositions.Clear(); poolNormals.Clear(); poolTangents.Clear(); poolUv0.Clear(); poolUv2.Clear(); poolColours.Clear(); poolIndices.Clear();
            if (dark && PoolMaterial != null)
            {
                int mask = Physics.DefaultRaycastLayers & ~OpenCity.Tiers.PhysicsLayers.VehicleMask;
                foreach (var s in BeamSources)
                {
                    if (!s.BeamLit) continue;
                    Vector3 at = s.BeamPoint;
                    if ((at - camera).sqrMagnitude > PoolMaxM * PoolMaxM) continue;
                    Vector3 f = s.BeamForward; f.y = 0f;
                    if (f.sqrMagnitude < 1e-6f) continue;
                    f.Normalize();
                    Vector3 r = new Vector3(f.z, 0f, -f.x), c = at + f * PoolAheadM;
                    float ground = Physics.Raycast(new Vector3(c.x, at.y + 1f, c.z), Vector3.down, out RaycastHit hit, 8f, mask, QueryTriggerInteraction.Ignore)
                        ? hit.point.y : at.y - 0.72f;
                    c.y = ground + PoolLiftM;
                    int start = poolPositions.Count;
                    for (int corner = 0; corner < 4; corner++)
                    {
                        float u = corner == 1 || corner == 2 ? 1f : 0f, v = corner >= 2 ? 1f : 0f; // v 0 at the lamps, 1 out ahead
                        poolPositions.Add(c + r * ((u - 0.5f) * PoolWidthM) + f * ((v - 0.5f) * PoolLengthM));
                        poolNormals.Add(Vector3.up);
                        poolTangents.Add(new Vector4(r.x, r.y, r.z, -1f));
                        poolUv0.Add(new Vector4(u * PoolWidthM, v * PoolLengthM, PoolWidthM, PoolLengthM));
                        poolUv2.Add(new Vector4(0f, PoolOpacity * PoolGain * beam, 2f, 0f));
                        poolColours.Add(PoolDisplayColour);
                    }
                    // clockwise seen from above (Unity's front face)
                    poolIndices.Add(start); poolIndices.Add(start + 2); poolIndices.Add(start + 1);
                    poolIndices.Add(start); poolIndices.Add(start + 3); poolIndices.Add(start + 2);
                    count++;
                }
            }
            PoolsOn = count;
            if (count == 0)
            {
                if (poolObject != null && poolObject.activeSelf) poolObject.SetActive(false);
                return;
            }
            if (poolObject == null)
            {
                poolObject = new GameObject("car headlight pools");
                poolMesh = new Mesh { name = "car headlight pools" };
                poolMesh.MarkDynamic();
                poolObject.AddComponent<MeshFilter>().sharedMesh = poolMesh;
                var renderer = poolObject.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = PoolMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
            if (!poolObject.activeSelf) poolObject.SetActive(true);
            poolMesh.Clear();
            poolMesh.SetVertices(poolPositions);
            poolMesh.SetNormals(poolNormals);
            poolMesh.SetTangents(poolTangents);
            poolMesh.SetUVs(0, poolUv0);
            poolMesh.SetUVs(2, poolUv2);
            poolMesh.SetColors(poolColours);
            poolMesh.SetTriangles(poolIndices, 0, false);
            poolMesh.bounds = new Bounds(camera, Vector3.one * (PoolMaxM * 2f + PoolLengthM * 2f));
        }
    }
}
