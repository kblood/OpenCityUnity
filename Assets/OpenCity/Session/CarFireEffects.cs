using System.Collections.Generic;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane car-damage (BACKLOG 41): the smoke, fire and explosions of damaged cars, cheap on every tier. Four pooled particle systems
    /// fed by Emit (white smoke, black smoke, flames, the blast's fireball and sparks), a few pooled point lights for the fires and the
    /// blast flash, and no textures but three small ones made here (CC0). The budget by tier (<see cref="Budget"/>): puffs a second, flame
    /// puffs per emit, blast puffs, lights; MINIMAL has the fewest particles and no lights at all (so no flicker); LOW has steady fire
    /// light; MEDIUM and HIGH flicker. URP Unlit takes no vertex colour, so each colour is a material of its own and a puff swells and
    /// shrinks instead of fading.
    /// </summary>
    public sealed class CarFireEffects : MonoBehaviour
    {
        static CarFireEffects active;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { active = null; LightsOff = false; }

        public static CarFireEffects Get()
        {
            if (active != null) return active;
            active = new GameObject("Car fire effects").AddComponent<CarFireEffects>();
            active.Build();
            return active;
        }

        /// <summary>What a tier may spend: smoke puffs a second per car, flame puffs per emit (every <see cref="FlameEvery"/> s),
        /// fireball puffs and sparks per blast, fire lights at once, lights that flicker.</summary>
        public readonly struct Budget
        {
            public readonly float SmokePerSecond, FlameEvery;
            public readonly int FlamePuffs, BlastPuffs, Sparks, FireLights;
            public readonly bool Flicker, BlastLight;
            public Budget(float smoke, float flameEvery, int flames, int blast, int sparks, int lights, bool flicker, bool blastLight)
            {
                SmokePerSecond = smoke; FlameEvery = flameEvery; FlamePuffs = flames; BlastPuffs = blast; Sparks = sparks; FireLights = lights; Flicker = flicker; BlastLight = blastLight;
            }
        }

        public static Budget For(string tier)
        {
            switch (tier)
            {
                // lane car-damage-polish: HIGH spends what MEDIUM did on smoke and lights (the near fire's overdraw and lights cost it 15 fps)
                case "HIGH": return new Budget(7f, 0.07f, 3, 36, 40, 2, true, true);
                case "MEDIUM": return new Budget(6f, 0.08f, 2, 26, 28, 1, true, true);
                case "LOW": return new Budget(5f, 0.11f, 2, 16, 16, 1, false, true);
                default: return new Budget(3f, 0.16f, 1, 9, 8, 0, false, false); // MINIMAL
            }
        }

        public Budget Spend => For(QualityTiers.Current);

        ParticleSystem white, black, flames, blast, water;
        Material additive;
        readonly List<Light> fireLights = new List<Light>();
        Light blastLight;
        float blastLightBorn = -10f;
        public int Puffs { get; private set; }
        public int FlamePuffs { get; private set; }
        public int Blasts { get; private set; }
        /// <summary>Fire lights lit this frame (tests: none on MINIMAL).</summary>
        public int LitFires { get; private set; }
        public bool BlastLit => blastLight != null && blastLight.enabled;
        int lightsUsed;

        void Build()
        {
            var puff = Puff(48);
            var whiteMat = Material("Car smoke white", BlendMode.OneMinusSrcAlpha, puff, new Color(0.78f, 0.78f, 0.76f, 0.55f), -12);
            var blackMat = Material("Car smoke black", BlendMode.OneMinusSrcAlpha, puff, new Color(0.07f, 0.065f, 0.06f, 0.78f), -11);
            additive = Material("Car fire", BlendMode.One, Flame(48), new Color(1f, 0.55f, 0.18f, 1f), 10);
            var blastMat = Material("Car blast", BlendMode.One, Flame(48), new Color(1f, 0.72f, 0.36f, 1f), 11);
            white = System("White smoke", whiteMat, 256, -0.04f, Swell(0.5f, 1f, 0.3f));
            black = System("Black smoke", blackMat, 384, -0.06f, Swell(0.45f, 1f, 0.25f));
            // flames start small at their root under the bonnet, swell as they clear it and die off above (they do not float)
            flames = System("Flames", additive, 256, -0.12f, Swell(0.35f, 1f, 0.15f));
            blast = System("Blast", blastMat, 256, 0.6f, Swell(0.6f, 1f, 0.05f));
            // the fire truck's jet falls as thrown, drawn along its way; it costs nothing until a truck throws water
            water = System("Water", Material("Fire hose water", BlendMode.OneMinusSrcAlpha, puff, new Color(0.86f, 0.92f, 0.96f, 0.6f), -10), 128, 1f, Swell(0.35f, 0.8f, 1f));
            var jet = water.GetComponent<ParticleSystemRenderer>();
            jet.renderMode = ParticleSystemRenderMode.Stretch;
            jet.velocityScale = 0.07f;
            jet.lengthScale = 1f;
            for (int i = 0; i < 3; i++) fireLights.Add(MakeLight("Fire light " + i, new Color(1f, 0.55f, 0.22f), FireLightRange));
            blastLight = MakeLight("Blast light", new Color(1f, 0.7f, 0.4f), 26f);
        }

        /// <summary>A fire light's reach (m) and brightness: the car and the ground round it, not the walls across the pavement.</summary>
        public const float FireLightRange = 5.5f, FireLightIntensity = 2.4f;

        /// <summary>Tests and the smoke's A/B shot: no fire lights at all while set.</summary>
        public static bool LightsOff;

        /// <summary>A point light that never casts a shadow; Forward+ culls it by its small range. (The dithered blotches seen on walls by
        /// a fire on HIGH were not the light: they stay with the light off and go with STP off; they are dark smoke lumps the temporal
        /// upscaler breaks up, hence the soft puff fringes.)</summary>
        Light MakeLight(string name, Color c, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = c;
            l.range = range;
            l.shadows = LightShadows.None;
            l.enabled = false;
            return l;
        }

        /// <summary>The fire lights that cast a shadow (always 0: the tests hold it).</summary>
        public int ShadowedLights
        {
            get
            {
                int n = 0;
                foreach (var l in fireLights) if (l != null && l.shadows != LightShadows.None) n++;
                if (blastLight != null && blastLight.shadows != LightShadows.None) n++;
                return n;
            }
        }

        ParticleSystem System(string name, Material mat, int max, float gravity, AnimationCurve size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true; // alive for Emit; emission is off
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = max;
            main.gravityModifier = gravity;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, size);
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        static AnimationCurve Swell(float start, float peak, float end) =>
            new AnimationCurve(new Keyframe(0f, start), new Keyframe(0.45f, peak), new Keyframe(1f, end));

        void Emit(ParticleSystem ps, Vector3 at, Vector3 velocity, float size, float life, System.Random rng)
        {
            var p = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            p.position = at;
            p.velocity = velocity;
            p.startLifetime = life * (0.8f + 0.4f * (float)rng.NextDouble());
            p.startSize = size * (0.8f + 0.4f * (float)rng.NextDouble());
            p.rotation = (float)rng.NextDouble() * 360f;
            ps.Emit(p, 1);
        }

        static Vector3 Jitter(System.Random rng, float r) =>
            new Vector3((float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble() * 2f - 1f) * r;

        /// <summary>One smoke puff from a bonnet: white (a damaged engine) or black (failing, burning, a smouldering wreck).</summary>
        public void Smoke(Vector3 at, bool dark, float scale, System.Random rng)
        {
            Emit(dark ? black : white, at + Jitter(rng, 0.2f), new Vector3(0f, dark ? 1.5f : 1.0f, 0f) + Jitter(rng, 0.35f),
                (dark ? 2.4f : 1.5f) * scale, dark ? 4.2f : 2.8f, rng);
            Puffs++;
        }

        /// <summary>Water puffs thrown (BACKLOG 106).</summary>
        public int WaterPuffs { get; private set; }

        /// <summary>One puff of a fire hose's jet, thrown from <paramref name="from"/> so that it lands at <paramref name="to"/>.</summary>
        public void Water(Vector3 from, Vector3 to, System.Random rng)
        {
            Vector3 way = to - from;
            float time = Mathf.Clamp(way.magnitude / 17f, 0.45f, 1.7f);
            var p = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            p.position = from;
            p.velocity = way / time - 0.5f * time * Physics.gravity + Jitter(rng, 0.35f);
            p.startLifetime = time;
            p.startSize = 0.42f * (0.8f + 0.4f * (float)rng.NextDouble());
            water.Emit(p, 1);
            WaterPuffs++;
        }

        /// <summary>The last flame puff's root (tests: it sits on the car).</summary>
        public Vector3 LastFlameAt { get; private set; }

        /// <summary>Flames rooted at <paramref name="at"/> (an engine bay under the bonnet, a tank, a wreck's cabin) across
        /// <paramref name="width"/> m, the tier's puffs at once: small at the root, swelling as they rise (about 0.7 m), gone above.</summary>
        public void Flames(Vector3 at, Vector3 right, float width, float scale, System.Random rng, bool sides = false)
        {
            int n = Spend.FlamePuffs;
            for (int i = 0; i < n; i++)
            {
                // sides: a fuel fire under the car shows along both sills (the floor hides its middle), not through the cabin
                float across = sides ? (rng.NextDouble() < 0.5 ? 1f : -1f) * (0.36f + 0.14f * (float)rng.NextDouble()) : (float)rng.NextDouble() - 0.5f;
                Vector3 p = at + right * (across * width) + new Vector3(0f, (float)rng.NextDouble() * 0.08f, 0f);
                Vector3 v = new Vector3(0f, 1.1f, 0f) + Vector3.Scale(Jitter(rng, 0.22f), new Vector3(1f, 0.4f, 1f));
                Emit(flames, p, v, 0.85f * scale, 0.6f, rng);
                LastFlameAt = p;
            }
            FlamePuffs += n;
        }

        /// <summary>The blast: a fireball of the tier's puffs flung out and up, sparks, a black cloud, and a flash of light (not on MINIMAL).</summary>
        public void Blast(Vector3 at, System.Random rng)
        {
            var b = Spend;
            for (int i = 0; i < b.BlastPuffs; i++)
            {
                Vector3 dir = Jitter(rng, 1f);
                dir.y = Mathf.Abs(dir.y) * 1.4f + 0.2f;
                Emit(blast, at + dir * 0.6f, dir.normalized * (3f + 5f * (float)rng.NextDouble()), 2.2f, 0.9f, rng);
            }
            for (int i = 0; i < b.Sparks; i++)
            {
                Vector3 dir = Jitter(rng, 1f);
                dir.y = Mathf.Abs(dir.y) + 0.3f;
                Emit(flames, at, dir.normalized * (8f + 8f * (float)rng.NextDouble()), 0.18f, 0.8f, rng);
            }
            for (int i = 0; i < Mathf.Max(2, b.BlastPuffs / 4); i++)
                Emit(black, at + Vector3.up * 1.2f + Jitter(rng, 1.2f), new Vector3(0f, 2.4f, 0f) + Jitter(rng, 1f), 4.5f, 5.5f, rng);
            if (b.BlastLight)
            {
                blastLight.transform.position = at + Vector3.up * 1.5f;
                blastLight.enabled = true;
                blastLightBorn = Time.time;
            }
            Blasts++;
        }

        /// <summary>A fire's light at <paramref name="at"/> this frame (as many as the tier lights; none on MINIMAL), flickering on MEDIUM and HIGH.</summary>
        public void FireLight(Vector3 at, float seed)
        {
            var b = Spend;
            if (LightsOff || lightsUsed >= Mathf.Min(b.FireLights, fireLights.Count)) return;
            var l = fireLights[lightsUsed++];
            l.transform.position = at;
            // a cheap flicker: one noise lookup and a sine, no shadow
            float flicker = b.Flicker ? 0.75f + 0.25f * Mathf.PerlinNoise(Time.time * 9f, seed) + 0.15f * Mathf.Sin(Time.time * 23f + seed) : 1f;
            l.intensity = FireLightIntensity * flicker;
            if (l.shadows != LightShadows.None) l.shadows = LightShadows.None;
            l.enabled = true;
        }

        void LateUpdate()
        {
            for (int i = lightsUsed; i < fireLights.Count; i++) if (fireLights[i].enabled) fireLights[i].enabled = false;
            LitFires = lightsUsed;
            lightsUsed = 0;
            if (blastLight.enabled)
            {
                float age = Time.time - blastLightBorn;
                if (age > 0.6f) blastLight.enabled = false;
                else blastLight.intensity = 14f * (1f - age / 0.6f);
            }
        }

        // ---- materials and textures, made here (CC0) ----

        /// <summary>A URP Unlit transparent material (from the mission marker material, so its shader variant is in the build), as ShotEffects makes its own.</summary>
        static Material Material(string name, BlendMode dst, Texture2D tex, Color tint, int queue)
        {
            var src = Resources.Load<Material>("OpenCityMissions/Materials/MarkerCorona");
            Material m;
            if (src != null) m = new Material(src);
            else
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                m.SetFloat("_Surface", 1f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
            }
            m.name = name;
            m.SetFloat("_Cull", 0f);
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)dst);
            m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)dst);
            if (m.HasProperty("_SrcBlendAlpha")) { m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One); m.SetFloat("_DstBlendAlpha", (float)dst); }
            m.SetColor("_BaseColor", tint);
            if (tex != null) { m.SetTexture("_BaseMap", tex); m.mainTexture = tex; }
            m.renderQueue = (int)RenderQueue.Transparent + queue;
            return m;
        }

        /// <summary>A smoke puff: a soft disc broken up by overlapping blobs.</summary>
        static Texture2D Puff(int n)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "car-puff" };
            var px = new Color32[n * n];
            var rng = new System.Random(17);
            var blobs = new Vector3[8];
            for (int i = 0; i < blobs.Length; i++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f, r = 0.12f + 0.32f * (float)rng.NextDouble();
                blobs[i] = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0.28f + 0.26f * (float)rng.NextDouble());
            }
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2 - 1, dy = (y + 0.5f) / n * 2 - 1;
                    float body = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    float lump = 0f;
                    foreach (var b in blobs) lump = Mathf.Max(lump, Mathf.SmoothStep(0f, 1f, 1f - new Vector2(dx - b.x, dy - b.y).magnitude / b.z));
                    // soft fringes: STP (HIGH) breaks a hard-edged dark lump drifting over a bright wall into dithered blotches
                    float a = Mathf.Clamp01(Mathf.Pow(body, 1.3f) * (0.5f + 0.65f * lump));
                    a = a * a * (3f - 2f * a);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        /// <summary>A flame tongue: a bright core falling off to a ragged rim, taller than wide.</summary>
        static Texture2D Flame(int n)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "car-flame" };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2 - 1, dy = (y + 0.5f) / n * 2 - 1;
                    float r = Mathf.Sqrt(dx * dx * 1.6f + (dy + 0.15f) * (dy + 0.15f) * 0.8f);
                    float a = Mathf.Pow(Mathf.Clamp01(1f - r), 1.6f);
                    float core = Mathf.Clamp01(1f - r * 2.2f);
                    byte g = (byte)(150 + 105 * core), b = (byte)(60 + 160 * core * core);
                    px[y * n + x] = new Color32(255, g, b, (byte)(a * 255));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        void OnDestroy()
        {
            if (active == this) active = null;
        }
    }
}
