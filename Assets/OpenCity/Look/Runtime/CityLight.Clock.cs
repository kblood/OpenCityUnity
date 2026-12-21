using System;
using GameSystems.Weather;
using UnityEngine;

namespace OpenCity.Look
{
    /// <summary>
    /// The light while the day/night clock runs (lane day-cycle, BACKLOG 35). <see cref="CityLight.SetNight"/> knows two calibrated
    /// states, noon and midnight, and a blend for the pinned hours the tests use; here the sun and the moon really travel
    /// (GameSystems <see cref="DayLight"/>): the one directional light is the sun while it is up and the moon after, and its
    /// strength is nothing when one takes over from the other, so the shadows never swing round. At 12:00 and at 0:00 everything
    /// set here equals the calibrated state; the hours between are its own: a warm, dim, long-shadowed light round 6 and 18 h.
    ///
    /// What is cheap (the light, the skylight, the fog, the sky's colours) is set every frame, so nothing steps. The light only
    /// turns in steps of <see cref="SunStepDegrees"/>: the shadow maps stay still between two of them instead of crawling every
    /// frame. The sky's reflection is dear, so it is rendered again only when <see cref="SkyStale"/> says it shows
    /// (<see cref="CityLook"/> spreads that over frames), and <see cref="ReflectionScale"/> fades its brightness in between.
    /// </summary>
    public sealed partial class CityLight
    {
        /// <summary>How far the light turns at a time (degrees; the sun does 0.25 a second on a 24 minute day): under a shadow texel
        /// or so at the length of a street, so neither the step nor a crawl shows.</summary>
        public static float SunStepDegrees = 0.06f;
        /// <summary>The skylight's and the sky reflection's share of noon's when the sun is at the horizon (the night's own fades in over it).</summary>
        public const float DuskSkylight = 0.42f;
        /// <summary>The low sun (sky clock.js #ffd4a1, warmer: Unity's haze takes none of its blue), and the haze round it.</summary>
        static readonly Color LowSun = new Color(1f, 0.70f, 0.42f), LowFog = new Color(0.78f, 0.60f, 0.50f);
        static readonly Color LowHorizon = new Color(0.72f, 0.40f, 0.24f), LowEquator = new Color(1.22f, 0.95f, 0.74f), LowZenith = new Color(0.92f, 0.94f, 1.02f);
        /// <summary>When the sky's reflection is out of date: its brightness by this share, or the sun moved by this many degrees (the moon by three times it), or the gloom by a step.</summary>
        public const float StaleLevel = 0.06f, StaleSunDegrees = 2.5f;
        const float LeastLight = 0.0015f; // never quite 0: without a main light URP switches shader variants

        /// <summary>The clock has the light (<see cref="StartClock"/>); else it is pinned to <see cref="SetNight"/>'s states.</summary>
        public bool Live { get; private set; }
        /// <summary>Where the sun or the moon stands (while <see cref="Live"/>).</summary>
        public DayLight Day { get; private set; }
        /// <summary>The sky's mean brightness now against the last render of its reflection.</summary>
        public float ReflectionScale { get; private set; } = 1f;
        /// <summary>How often the light turned a step.</summary>
        public int SunSteps { get; private set; }

        Material clockSky;
        Quaternion pinnedSun;
        Vector3 shown, renderedDir;
        float renderedLevel = -1f, renderedGloom, skyLevel;
        Color liveZenith;
        float thickness = 1f, convergence = 5f;
        Vector3 skyTintGamma, overcastTintGamma, groundLinear;
        static readonly int DayDirId = Shader.PropertyToID("_DayDir"), NightDirId = Shader.PropertyToID("_NightDir"), MoonDirId = Shader.PropertyToID("_MoonDir"),
            DayTintId = Shader.PropertyToID("_DayTint"), NightTintId = Shader.PropertyToID("_NightTint"), GroundId = Shader.PropertyToID("_Ground"),
            SunDiscId = Shader.PropertyToID("_SunDisc"), MoonDiscId = Shader.PropertyToID("_MoonDisc"), DiscId = Shader.PropertyToID("_Disc");
        public const string ClockSkyShader = "OpenCityLook/Shaders/ClockSky";

        /// <summary>The clock takes the light over at <paramref name="hour"/>.</summary>
        public void StartClock(double hour)
        {
            if (!Live)
            {
                Live = true;
                if (sun != null) pinnedSun = sun.transform.rotation;
                var shader = Resources.Load<Shader>(ClockSkyShader);
                if (clockSky == null && skybox != null && shader != null)
                {
                    clockSky = new Material(shader) { name = "Clock sky" };
                    if (skybox.HasProperty("_AtmosphereThickness")) thickness = skybox.GetFloat("_AtmosphereThickness");
                    if (skybox.HasProperty("_SunSizeConvergence")) convergence = skybox.GetFloat("_SunSizeConvergence");
                    skyTintGamma = TintGamma(skyTint);
                    overcastTintGamma = TintGamma(OvercastSkyTint);
                    var ground = (skybox.HasProperty("_GroundColor") ? skybox.GetColor("_GroundColor") : Color.grey).linear;
                    groundLinear = new Vector3(ground.r, ground.g, ground.b);
                    // where the night light has always stood (the noon sun's place, where the moon is at midnight)
                    Vector3 nightDir = sun != null ? pinnedSun * Vector3.back : Vector3.up;
                    clockSky.SetVector(NightDirId, nightDir);
                    clockSky.SetVector(GroundId, new Vector4(groundLinear.x, groundLinear.y, groundLinear.z, thickness));
                }
                if (clockSky != null) RenderSettings.skybox = clockSky;
            }
            shown = Vector3.zero;
            StepClock(hour);
        }

        /// <summary>Back to the pinned states: the light where the scene put it and <see cref="SetNight"/> at <paramref name="k"/>.</summary>
        public void StopClock(float k, Action refreshSky)
        {
            if (!Live) return;
            Live = false;
            ReflectionScale = 1f;
            if (sun != null) sun.transform.rotation = pinnedSun;
            if (skybox != null) RenderSettings.skybox = skybox;
            night = -1f;
            SetNight(k, refreshSky);
        }

        /// <summary>The light at <paramref name="hour"/> under the weather's gloom, sun share and cover as last given; cheap, every frame.</summary>
        public void StepClock(double hour)
        {
            if (!Live) return;
            var d = DayLight.At(hour);
            Day = d;
            float k = (float)d.Dark, g = gloom, glow = (float)d.Glow * (1f - g);
            night = k;
            Vector3 to = Engine(d.Direction);
            if (Vector3.Angle(to, shown) >= SunStepDegrees)
            {
                shown = to;
                if (sun != null) sun.transform.rotation = Quaternion.LookRotation(-to, Vector3.up);
                SunSteps++;
            }
            if (sun != null)
            {
                sun.intensity = sunIntensity * (d.Moon ? MoonShare(cover) : sunShare) * Mathf.Max((float)d.Level, LeastLight);
                sun.color = d.Moon ? MoonColour : Color.Lerp(Color.Lerp(LowSun, Color.white, g * 0.8f), Color.Lerp(sunColour, Color.white, g * 0.6f), (float)d.SunMix);
                sun.shadowStrength = sunShadow * (d.Moon ? 1f : Mathf.Lerp(1f, OvercastShadow, g));
            }

            // The day's skylight sinks with the sun and warms at the horizon; the night's fades in over it.
            float low = DayShare((float)d.SunY);
            RenderSettings.ambientSkyColor = Color.Lerp(Tinted(Overcast(ambientSky.linear, g) * low, LowZenith, glow), NightSkylight(1f), k).gamma;
            RenderSettings.ambientEquatorColor = Color.Lerp(Tinted(Overcast(ambientEquator.linear, g) * low, LowEquator, glow), NightSkylight(0.5f), k).gamma;
            RenderSettings.ambientGroundColor = Color.Lerp(Tinted(Overcast(ambientGround.linear, g) * low, LowEquator, glow), NightSkylight(0f), k).gamma;

            SkyDisplay = Mathf.Lerp(1f, Mathf.Max(NightSkyDisplay, 0.01f), k);
            float dayExposure = skyExposure * Mathf.Lerp(1f, OvercastSkyExposure, g), nightExposure = skyExposure * SkyExposureNight * SkyDisplay * k;
            Vector3 dayTint = Vector3.Lerp(skyTintGamma, overcastTintGamma, g);
            if (clockSky != null)
            {
                Vector3 sunAt = Engine(SkyClock.SunDirection(hour)), moonAt = Engine(SkyClock.SunDirection(hour + 12));
                clockSky.SetVector(DayDirId, sunAt);
                clockSky.SetVector(MoonDirId, moonAt);
                clockSky.SetVector(DayTintId, new Vector4(dayTint.x, dayTint.y, dayTint.z, dayExposure));
                clockSky.SetVector(NightTintId, new Vector4(skyTintGamma.x, skyTintGamma.y, skyTintGamma.z, nightExposure));
                clockSky.SetVector(DiscId, new Vector4(skySunSize * (1f - Mathf.Clamp01(g * 1.6f)), convergence, 0f, 0f));
                clockSky.SetVector(SunDiscId, Disc(Color.Lerp(sunColour, Color.white, g * 0.6f), sunIntensity * sunShare));
                clockSky.SetVector(MoonDiscId, Disc(MoonColour, sunIntensity * MoonShare(cover)) * (k * Smooth(moonAt.y, 0f, 0.08f)));
            }
            skyLevel = SkyMean(Engine(SkyClock.SunDirection(hour)), dayTint, dayExposure) + SkyMean(Vector3.up, skyTintGamma, nightExposure);
            ReflectionScale = renderedLevel > 1e-6f ? Mathf.Clamp(skyLevel / renderedLevel, 0f, 4f) : 1f;
            // MINIMAL's reflection is the default one, rendered from the same sky: its own share, and what the sky changed since.
            RenderSettings.reflectionIntensity = Mathf.Min(1f, reflection * Mathf.Lerp(Mathf.Lerp(1f, OvercastReflection, g), ReflectionNight, k) * ReflectionScale);

            Color fog = Color.Lerp(Color.Lerp(dayFog, OvercastFog, g), LowFog, glow * 0.75f).linear * low;
            RenderSettings.fogColor = Color.Lerp(fog.gamma, NightFog, k);
            NightExposure(k);
            liveZenith = Color.Lerp(Color.Lerp(DayZenith, OvercastZenith, g) * low, NightZenith, k);
            LookGlobals.SetSky(liveZenith, Color.Lerp(Color.Lerp(Color.Lerp(DayHorizon, OvercastHorizon, g), LowHorizon, glow * 0.7f) * low, NightHorizon, k),
                Color.Lerp(DayGround * low, NightGround, k));
        }

        /// <summary>The day's share of its noon skylight with the sun at height <paramref name="sunY"/>: 1 from about 15:30 back to 8:30.</summary>
        public static float DayShare(float sunY) => Mathf.Lerp(DuskSkylight, 1f, Smooth(sunY, -0.05f, 0.5f));

        /// <summary>Does the sky's reflection need a new render (<see cref="SkyRendered"/>)?</summary>
        public bool SkyStale
        {
            get
            {
                if (!Live) return false;
                if (renderedLevel < 0f) return true;
                if (Mathf.Abs(ReflectionScale - 1f) > StaleLevel && Mathf.Abs(skyLevel - renderedLevel) > 0.001f) return true;
                if (Mathf.Abs(gloom - renderedGloom) >= GloomStep) return true;
                return Vector3.Angle(shown, renderedDir) > (Day.Moon ? StaleSunDegrees * 3f : StaleSunDegrees);
            }
        }

        /// <summary>A render of the reflection that takes some frames begins: it will show the sky as it is now.</summary>
        public void SkyRenderBegins() => begun = (skyLevel, gloom, shown);
        (float Level, float Gloom, Vector3 Dir) begun;

        /// <summary>The render begun last is done and shows from now on: its brightness is faded from the sky it caught.</summary>
        public void SkyRenderEnds()
        {
            (renderedLevel, renderedGloom, renderedDir) = begun;
            ReflectionScale = renderedLevel > 1e-6f ? Mathf.Clamp(skyLevel / renderedLevel, 0f, 4f) : 1f;
        }

        /// <summary>The reflection was just rendered, at once, from the sky as it is now.</summary>
        public void SkyRendered()
        {
            SkyRenderBegins();
            SkyRenderEnds();
        }

        static Vector3 Engine(Double3 js) => KitMesh.Mirror(new Vector3((float)js.X, (float)js.Y, (float)js.Z));
        static float Smooth(float x, float a, float b) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }
        static Color Tinted(Color c, Color tint, float share) => c * Color.Lerp(Color.white, tint, share);

        /// <summary>The tint as Skybox/Procedural uses it: the material's colour in linear, through its own 1 / 2.2 power.</summary>
        static Vector3 TintGamma(Color c)
        {
            c = c.linear;
            return new Vector3(Mathf.Pow(c.r, 1f / 2.2f), Mathf.Pow(c.g, 1f / 2.2f), Mathf.Pow(c.b, 1f / 2.2f));
        }

        /// <summary>A disc's colour as Skybox/Procedural draws it: the light's, over its length kept within 0.25 .. 1.</summary>
        static Vector4 Disc(Color colour, float intensity)
        {
            var c = colour.linear * intensity;
            var v = new Vector3(c.r, c.g, c.b);
            return v / Mathf.Clamp(v.magnitude, 0.25f, 1f);
        }

        // Five directions stand for the sky a street mirrors: up, and four 20 degrees over the horizon.
        static readonly Vector3[] SkySamples =
        {
            Vector3.up, new Vector3(0.94f, 0.342f, 0f), new Vector3(-0.94f, 0.342f, 0f), new Vector3(0f, 0.342f, 0.94f), new Vector3(0f, 0.342f, -0.94f),
        };

        float SkyMean(Vector3 toSun, Vector3 tint, float exposure)
        {
            if (exposure <= 0f) return 0f;
            float sum = 0f;
            foreach (var eye in SkySamples)
            {
                var c = SkyScatter(eye, toSun, tint, thickness);
                sum += c.x * 0.2126f + c.y * 0.7152f + c.z * 0.0722f;
            }
            return sum / SkySamples.Length * exposure;
        }

        /// <summary>ClockSky.shader's scattering for an upward view <paramref name="eye"/> (linear, before the exposure).</summary>
        public static Vector3 SkyScatter(Vector3 eye, Vector3 toSun, Vector3 tint, float thickness)
        {
            float Scale(float c) { float x = 1f - c; return 0.25f * Mathf.Exp(-0.00287f + x * (0.459f + x * (3.83f + x * (-6.80f + x * 5.25f)))); }
            const float outer2 = 1.025f * 1.025f, height0 = 0.0001f, overDepth = 160f;
            float rayleigh = 0.0025f * Mathf.Pow(thickness, 2.5f), pi4 = 4f * Mathf.PI;
            float Inv(float centre, float t) { float w = Mathf.Lerp(centre - 0.15f, centre + 0.15f, 1f - t); return 1f / (w * w * w * w); }
            var inv = new Vector3(Inv(0.65f, tint.x), Inv(0.57f, tint.y), Inv(0.475f, tint.z));
            float y = Mathf.Max(eye.y, 0f), far = Mathf.Sqrt(outer2 + y * y - 1f) - y;
            var camera = new Vector3(0f, 1f + height0, 0f);
            float start = Mathf.Exp(-overDepth * height0) * Scale(Vector3.Dot(eye, camera) / (1f + height0)), len = far * 0.5f;
            Vector3 at = camera + eye * (len * 0.5f), sum = Vector3.zero;
            for (int i = 0; i < 2; i++)
            {
                float h = at.magnitude, depth = Mathf.Exp(overDepth * (1f - h));
                float scatter = Mathf.Clamp(start + depth * (Scale(Vector3.Dot(toSun, at) / h) - Scale(Vector3.Dot(eye, at) / h)), 0f, 50f);
                float w = depth * len * 40f;
                sum += new Vector3(Mathf.Exp(-scatter * (inv.x * rayleigh + 0.001f) * pi4), Mathf.Exp(-scatter * (inv.y * rayleigh + 0.001f) * pi4), Mathf.Exp(-scatter * (inv.z * rayleigh + 0.001f) * pi4)) * w;
                at += eye * len;
            }
            float cos = Vector3.Dot(toSun, eye);
            return Vector3.Scale(sum, inv) * (rayleigh * 20f * (0.75f + 0.75f * cos * cos));
        }
    }
}
