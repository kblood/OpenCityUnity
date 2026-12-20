using GameSystems.Weather;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Look
{
    /// <summary>
    /// The browser sky's one cloud layer (GameSystems extensions/sky/three-dome.js, drawn by SG_Clouds): a dome round the
    /// camera whose density follows the weather's cloud cover (com.gamesystems.weather: clear 0.06 .. rain 0.92) and whose
    /// colours follow the sky (lit by the sun by day, by the city's haze at night). Cheap: one draw of a 768-triangle dome
    /// with a 3-4 octave value noise. The browser's tiers: 4 octaves on HIGH, 3 on MEDIUM and LOW, none on MINIMAL. MINIMAL
    /// draws no noise: after dark its dome is only the browser's haze, a band at the horizon that fades out a few degrees up,
    /// so the sky overhead is the skybox's dark night blue as the browser's MINIMAL frame shows it; by day it draws nothing.
    /// </summary>
    public sealed class CloudLayer
    {
        /// <summary>Noise octaves per tier (MINIMAL, LOW, MEDIUM, HIGH): the browser's SKY_CLOUDS.</summary>
        public static readonly int[] Octaves = { 0, 3, 3, 4 };
        /// <summary>
        /// The dome's radius cap. The dome stands just inside the far plane (the browser pins its dome to the far plane), past
        /// the far field's masses, so the horizon's towers stand in front of the clouds. URP fogs the dome and SG_Clouds takes
        /// the fog back out, which only works while some of the cloud is left: the dome also stays where the haze keeps at
        /// least 1 / 16 of it (<see cref="FogReach"/>), so a rainy night's thick haze does not turn the sky into the fog's colour.
        /// What stands past that is under more than 15 / 16 haze anyway.
        /// </summary>
        public const float MaxRadius = 20000f;
        /// <summary>The optical depth the dome stays inside (ln 16: the haze leaves 1 / 16 of the cloud at the dome).</summary>
        public const float FogReach = 2.7726f;
        /// <summary>The dome's radius as a share of the camera's far plane.</summary>
        public const float FarShare = 0.98f;
        /// <summary>The browser's default wind for the dome (uv units a second; skyWind).</summary>
        public static readonly Vector2 Wind = new Vector2(0.0035f, 0.0012f);
        /// <summary>
        /// The night haze's glow the clouds' base takes (far-field fog.js hazeColor: a dull warm grey, mixed in by 0.6 x dark),
        /// and the grey the night sky turns under cloud and rain (weather three-environment.js tintSky GREY_NIGHT).
        /// </summary>
        public static readonly Color NightGlow = new Color(0.072f, 0.05f, 0.03f), NightGrey = new Color(0.012f, 0.016f, 0.026f);
        /// <summary>
        /// How much of <see cref="NightGlow"/> the night clouds take (0.6 in the browser; 0.45 since follow-up 4, with the
        /// night fog's own warmth, CityLight.NightFog); a smoke may override it (--cloud-glow).
        /// </summary>
        public static float NightGlowShare = 0.45f;
        /// <summary>
        /// The night clouds' brightness against the browser's frames (lit and shade scaled at night; a smoke's --cloud-gain).
        /// 1.4 since follow-up 3: the sky between the clouds now shows brighter (CityLight.NightSkyDisplay), and at 1.8 the rainy
        /// night's clouds read 56,47,50 over the wide anchor against the browser's 36,33,38. 1.2 since follow-up 4, with the
        /// darker night fog (54,45,40 at 1.4 before it).
        /// </summary>
        public static float NightGain = 1.2f;
        /// <summary>How opaque MINIMAL's night haze band is at the horizon (times the night share; 0 draws none).</summary>
        public static float MinimalDeck = 1f;
        /// <summary>
        /// MINIMAL's night haze band against the browser's frames (a smoke's --deck A,B,H): it fades out from the horizon to
        /// <see cref="DeckBand"/> radians up, in the haze's glow times <see cref="DeckHorizon"/>. Follow-up 4: 0.12 rad (7
        /// degrees) at 0.9 with the warmer night fog, where the browser's low sky turns from its night blue to a warm grey
        /// (0.05 left a blue strip under the band, 0.16 lifts the sky above it).
        /// </summary>
        public static float DeckBand = 0.12f, DeckHorizon = 0.9f;

        static readonly int CloudsId = Shader.PropertyToID("_OC_Clouds"), LitId = Shader.PropertyToID("_OC_CloudLit"),
            ShadeId = Shader.PropertyToID("_OC_CloudShade"), HorizonId = Shader.PropertyToID("_OC_CloudHorizon"),
            SunId = Shader.PropertyToID("_OC_CloudSun"), SunColourId = Shader.PropertyToID("_OC_CloudSunColour"), WindId = Shader.PropertyToID("_OC_CloudWind");

        public WeatherSystem Weather { get; private set; }
        /// <summary>The weather runs on its own (a play session's seeded schedule, <see cref="Live"/>): <see cref="SetWeather"/> leaves it be.</summary>
        public bool IsLive { get; private set; }
        public float Cover => (float)Weather.CloudCover;
        readonly Transform dome;
        readonly MeshRenderer renderer;
        string kind;

        public CloudLayer(Material material, Transform parent, string kind, double hour)
        {
            this.kind = Known(kind);
            // A fixed seed: the browser's real world (1704), so a frozen frame is the same every run.
            Weather = new WeatherSystem(new WeatherOptions { Seed = 1704, Kind = this.kind, Hour = hour });
            var go = new GameObject("clouds");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = DomeMesh();
            renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.allowOcclusionWhenDynamic = false;
            dome = go.transform;
        }

        static string Known(string kind) => string.IsNullOrEmpty(kind) || System.Array.IndexOf(WeatherPresets.Kinds, kind) < 0 ? "clear" : kind;

        /// <summary>
        /// Lane weather: the layer follows <paramref name="weather"/> from now on (a play session's, on GameSystems PlayWeather's
        /// seeded schedule), which the host steps; <see cref="SetWeather"/> no longer sets the kind.
        /// </summary>
        public void Live(WeatherSystem weather)
        {
            Weather = weather ?? throw new System.ArgumentNullException(nameof(weather));
            kind = weather.Kind;
            IsLive = true;
        }

        /// <summary>Sets the weather kind at once (as the browser's ?weather= does); unknown kinds read as clear. Not while <see cref="IsLive"/>.</summary>
        public void SetWeather(string next)
        {
            if (IsLive) return;
            next = Known(next);
            if (next == kind) return;
            kind = next;
            Weather.SetWeather(kind, 0);
            Weather.Step(0.001);
        }

        /// <summary>
        /// The dome round <paramref name="camera"/> and the layer's globals for this frame. <paramref name="night"/> 0..1,
        /// <paramref name="hour"/> the sun's hour, <paramref name="time"/> the drift clock (s); sky and horizon linear.
        /// </summary>
        public void Update(Camera camera, int tier, float night, float hour, float time, Color sky, Color horizon)
        {
            int octaves = Octaves[Mathf.Clamp(tier, 0, Octaves.Length - 1)];
            bool deck = octaves == 0 && night * MinimalDeck > 0.01f;
            bool on = (octaves > 0 || deck) && camera != null;
            if (renderer.enabled != on) renderer.enabled = on;
            if (!on) { Shader.SetGlobalVector(CloudsId, Vector4.zero); return; }
            dome.SetPositionAndRotation(camera.transform.position, Quaternion.identity);
            dome.localScale = Vector3.one * DomeRadius(camera.farClipPlane, RenderSettings.fog && RenderSettings.fogMode == FogMode.Exponential
                ? RenderSettings.fogDensity : 0f);

            // three-dome.js update(): the sun as time-weather.js places it; clouds near white by day, the haze's glow at night.
            Vector3 toSun = LookEnvironment.BrowserSunDirection(hour);
            float cover = Cover, day = 1f - night;
            float sunVisible = Smooth(toSun.y, -0.03f, 0.06f) * (float)Weather.Sunlight;
            var sunColour = Color.Lerp(new Color(1f, 0.62f, 0.38f), LookEnvironment.SunColour, Smooth(toSun.y, 0f, 0.55f));
            // At night the browser's sky is its clear colour dulled to grey by the cloud and rain (tintSky), and its haze is
            // the city's glow (hazeColor): the clouds' base reads a lit brown-grey, not the clear night's blue.
            float rain = (float)Weather.RainIntensity;
            sky = Color.Lerp(sky, NightGrey, Mathf.Min(0.92f, cover * 0.55f + rain * 0.25f) * night);
            var haze = Color.Lerp(horizon, NightGlow, NightGlowShare * night);
            var lit = Color.Lerp(Color.Lerp(new Color(0.92f, 0.92f, 0.94f) * (0.12f + 0.88f * day), haze, 0.25f - 0.1f * night), sky, 0.35f * night);
            lit *= Color.Lerp(sunColour, Color.white, 0.6f);
            var shade = Color.Lerp(haze, sky, 0.3f + 0.4f * night) * (0.62f + 0.18f * cover);
            float gain = Mathf.Lerp(1f, NightGain, night);
            lit *= gain;
            shade *= gain;
            // MINIMAL's deck (octaves 0) takes its opacity from x: the night share, not the cover.
            Shader.SetGlobalVector(CloudsId, new Vector4(deck ? Mathf.Clamp01(night * MinimalDeck) : cover, time % 100000f, sunVisible, octaves));
            // Linear colours go in as vectors: SetGlobalColor takes a colour for gamma and would linearise it a second time.
            if (deck)
            {
                // MINIMAL's band is the browser's haze with no cloud noise; shade.a carries the band's height (rad).
                shade = new Color(0f, 0f, 0f, Mathf.Max(DeckBand, 1e-3f));
                horizon = haze * DeckHorizon;
            }
            Shader.SetGlobalVector(LitId, lit);
            Shader.SetGlobalVector(ShadeId, shade);
            Shader.SetGlobalVector(HorizonId, horizon);
            Shader.SetGlobalVector(SunId, KitMesh.Mirror(toSun));
            Shader.SetGlobalVector(SunColourId, sunColour);
            Shader.SetGlobalVector(WindId, Wind);
        }

        /// <summary>
        /// The dome's radius for a camera's far plane and the exponential fog's density (0: no fog): just inside the far plane,
        /// at most <see cref="MaxRadius"/>, and inside <see cref="FogReach"/> / density so the fog it takes back out is invertible.
        /// </summary>
        public static float DomeRadius(float farClip, float fogDensity)
        {
            float r = Mathf.Min(farClip * FarShare, MaxRadius);
            if (fogDensity > 0f) r = Mathf.Min(r, FogReach / fogDensity);
            return Mathf.Max(r, 50f);
        }

        static float Smooth(float x, float a, float b)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>A unit dome: 32 segments round, 12 rings from just under the horizon (-0.06 rad) to the zenith, facing in.</summary>
        static Mesh DomeMesh()
        {
            const int Seg = 32, Rings = 12;
            var v = new Vector3[(Seg + 1) * (Rings + 1)];
            var tris = new int[Seg * Rings * 6];
            for (int r = 0; r <= Rings; r++)
            {
                float t = r / (float)Rings;
                float e = Mathf.Lerp(-0.06f, Mathf.PI / 2f, t * t * 0.4f + t * 0.6f); // denser near the horizon
                for (int s = 0; s <= Seg; s++)
                {
                    float a = s / (float)Seg * Mathf.PI * 2f;
                    v[r * (Seg + 1) + s] = new Vector3(Mathf.Cos(e) * Mathf.Cos(a), Mathf.Sin(e), Mathf.Cos(e) * Mathf.Sin(a));
                }
            }
            int k = 0;
            for (int r = 0; r < Rings; r++)
                for (int s = 0; s < Seg; s++)
                {
                    int i0 = r * (Seg + 1) + s, i1 = i0 + 1, i2 = i0 + Seg + 1, i3 = i2 + 1;
                    // Wound to face the centre (Unity: clockwise seen from the camera inside).
                    tris[k++] = i0; tris[k++] = i1; tris[k++] = i2;
                    tris[k++] = i1; tris[k++] = i3; tris[k++] = i2;
                }
            var mesh = new Mesh { name = "cloud dome", vertices = v, triangles = tris };
            // Bounds big enough that the dome is never culled (it sits on the camera).
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
            return mesh;
        }
    }
}
