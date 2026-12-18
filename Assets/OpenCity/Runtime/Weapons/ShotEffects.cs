using GameSystems.Weapons;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Weapons
{
    /// <summary>
    /// Lane shooting (BACKLOG 6): what a shot looks like. A muzzle flash (three crossed additive cards, random size and roll, for
    /// the weapon's flash time, with a warm point light on MEDIUM and HIGH), a tracer per round (a short-lived additive line from
    /// the muzzle to where it ended; a shotgun draws a few of its pellets), sparks where a round hits something hard, and a
    /// scorch mark on world surfaces (not on bodies that move), recycled oldest first (HIGH 24, MEDIUM 12, LOW 5, MINIMAL none:
    /// the browser's combat/quality.js decals). One scene root, so the floating origin carries it.
    /// </summary>
    public sealed class ShotEffects : MonoBehaviour
    {
        public const int Tracers = 12;
        /// <summary>The browser's scorch radius (m).</summary>
        public const float ScorchRadius = 0.065f;

        static ShotEffects active;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => active = null;

        /// <summary>The shared effects root, made on first use.</summary>
        public static ShotEffects Get()
        {
            if (active != null) return active;
            active = new GameObject("Shot effects").AddComponent<ShotEffects>();
            active.Build();
            return active;
        }

        sealed class Line { public LineRenderer R; public float Born, Life; public Color C; }
        readonly Line[] lines = new Line[Tracers];
        int nextLine;
        Transform flash;
        MeshRenderer flashRenderer;
        Light flashLight;
        float flashUntil, flashBorn, flashLife;
        ParticleSystem sparks, smoke;
        Transform[] decals = new Transform[0];
        int nextDecal, decalsLive;
        Material additive, scorch;
        MaterialPropertyBlock block;
        public int DecalsLive => decalsLive;
        public int TracersDrawn { get; private set; }
        public int SparkBursts { get; private set; }
        public int Flashes { get; private set; }
        public int SmokePuffs { get; private set; }
        public bool FlashShown => flash != null && flash.gameObject.activeSelf;

        void Build()
        {
            block = new MaterialPropertyBlock();
            additive = Material("Shot additive", BlendMode.One, Glow(64, 2.2f));
            scorch = Material("Shot scorch", BlendMode.OneMinusSrcAlpha, Scorch(64));
            for (int i = 0; i < Tracers; i++)
            {
                var go = new GameObject("Tracer " + i);
                go.transform.SetParent(transform, false);
                var r = go.AddComponent<LineRenderer>();
                r.sharedMaterial = additive;
                r.positionCount = 2;
                r.useWorldSpace = true;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.numCapVertices = 0;
                r.alignment = LineAlignment.View;
                r.enabled = false;
                lines[i] = new Line { R = r };
            }

            var f = new GameObject("Muzzle flash");
            f.transform.SetParent(transform, false);
            f.AddComponent<MeshFilter>().sharedMesh = FlashMesh();
            flashRenderer = f.AddComponent<MeshRenderer>();
            flashRenderer.sharedMaterial = additive;
            flashRenderer.shadowCastingMode = ShadowCastingMode.Off;
            flashRenderer.receiveShadows = false;
            flash = f.transform;
            var l = new GameObject("Muzzle light");
            l.transform.SetParent(flash, false);
            flashLight = l.AddComponent<Light>();
            flashLight.type = LightType.Point;
            flashLight.color = new Color(1f, 0.72f, 0.42f);
            flashLight.range = 7f;
            flashLight.shadows = LightShadows.None;
            f.SetActive(false);

            var s = new GameObject("Sparks");
            s.transform.SetParent(transform, false);
            sparks = s.AddComponent<ParticleSystem>();
            sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = sparks.main;
            main.playOnAwake = false;
            main.loop = true; // alive for Emit; emission is off
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 256;
            main.gravityModifier = 1.2f;
            main.startLifetime = 0.25f;
            main.startSize = 0.025f;
            var emission = sparks.emission;
            emission.enabled = false;
            var shape = sparks.shape;
            shape.enabled = false;
            var pr = s.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = additive;
            pr.renderMode = ParticleSystemRenderMode.Stretch;
            pr.velocityScale = 0.035f;
            pr.lengthScale = 1f;
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;
            sparks.Play();

            // engine smoke off a car shot up (lane police-combat): soft grey puffs that rise, swell and shrink away
            var k = new GameObject("Smoke");
            k.transform.SetParent(transform, false);
            smoke = k.AddComponent<ParticleSystem>();
            smoke.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var sm = smoke.main;
            sm.playOnAwake = false;
            sm.loop = true;
            sm.simulationSpace = ParticleSystemSimulationSpace.World;
            sm.maxParticles = 256;
            sm.gravityModifier = -0.05f;
            var se = smoke.emission;
            se.enabled = false;
            var ss = smoke.shape;
            ss.enabled = false;
            // URP Unlit takes no vertex colour: a puff swells, then shrinks away instead of fading
            var size = smoke.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.45f), new Keyframe(0.6f, 1f), new Keyframe(1f, 0.2f)));
            var kr = k.GetComponent<ParticleSystemRenderer>();
            // 2026-12-18: thicker and darker (the shot-up police car's smoke was hard to see): a cloudy puff, near black
            var smokeMat = Material("Shot smoke", BlendMode.OneMinusSrcAlpha, Puff(48));
            smokeMat.SetColor("_BaseColor", new Color(0.1f, 0.1f, 0.105f, 0.93f));
            kr.sharedMaterial = smokeMat;
            kr.renderMode = ParticleSystemRenderMode.Billboard;
            kr.shadowCastingMode = ShadowCastingMode.Off;
            kr.receiveShadows = false;
            smoke.Play();
        }

        /// <summary>
        /// A puff of engine smoke at <paramref name="at"/> (a car's bonnet): <paramref name="heavy"/> is a dead engine's thick smoke (bigger,
        /// longer, faster rising puffs), else the thin smoke of a damaged one. The caller paces them (fewer on the lower tiers).
        /// </summary>
        /// <summary>Engine smoke puffs: start size (m) and life (s), thin (damaged) and heavy (dead engine).</summary>
        public const float SmokeSize = 1.6f, SmokeSizeHeavy = 3f, SmokeLife = 2.6f, SmokeLifeHeavy = 4.2f;

        public void Smoke(Vector3 at, bool heavy, System.Random rng)
        {
            if (smoke == null) return;
            var p = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            p.position = at + Random3(rng) * 0.25f;
            p.velocity = new Vector3(0f, heavy ? 1.6f : 1.0f, 0f) + Random3(rng) * 0.35f;
            p.startLifetime = (heavy ? SmokeLifeHeavy : SmokeLife) * (0.8f + 0.4f * (float)rng.NextDouble());
            p.startSize = (heavy ? SmokeSizeHeavy : SmokeSize) * (0.85f + 0.3f * (float)rng.NextDouble());
            p.rotation = (float)rng.NextDouble() * 360f;
            smoke.Emit(p, 1);
            SmokePuffs++;
        }

        int DecalCap()
        {
            string tier = QualityTiers.Current;
            return tier == "HIGH" ? 24 : tier == "MEDIUM" ? 12 : tier == "LOW" ? 5 : 0;
        }

        /// <summary>The flash at <paramref name="muzzle"/> along <paramref name="barrel"/> for the weapon's flash time.</summary>
        public void Flash(Vector3 muzzle, Vector3 barrel, FirearmStats stats, System.Random rng)
        {
            float energy = stats != null ? (float)stats.FlashEnergy : 2.5f;
            float life = Mathf.Max(stats != null ? (float)stats.FlashDuration : 0.04f, 0.034f); // at least two frames at 60
            float size = 0.12f + 0.035f * energy * (0.75f + 0.5f * (float)rng.NextDouble());
            flash.gameObject.SetActive(true);
            flash.SetPositionAndRotation(muzzle + barrel * (size * 0.4f), Quaternion.LookRotation(barrel) * Quaternion.Euler(0f, 0f, (float)rng.NextDouble() * 360f));
            flash.localScale = new Vector3(size * 0.6f, size * 0.6f, size);
            bool light = QualityTiers.LevelIndex(QualityTiers.Current) >= 2;
            flashLight.enabled = light;
            flashLight.intensity = 1.6f * energy;
            flashBorn = Time.time;
            flashLife = life;
            flashUntil = Time.time + life;
            Flashes++;
        }

        /// <summary>A tracer from <paramref name="from"/> to <paramref name="to"/>.</summary>
        public void Tracer(Vector3 from, Vector3 to, float width = 0.018f)
        {
            if ((to - from).sqrMagnitude < 0.25f) return;
            var l = lines[nextLine];
            nextLine = (nextLine + 1) % lines.Length;
            // the visible streak starts a little off the muzzle, so it does not sit on the flash
            Vector3 dir = (to - from).normalized;
            l.R.SetPosition(0, from + dir * 0.6f);
            l.R.SetPosition(1, to);
            l.R.startWidth = width;
            l.R.endWidth = width * 0.5f;
            l.C = new Color(1f, 0.82f, 0.55f, 0.9f);
            l.Born = Time.time;
            l.Life = 0.06f;
            l.R.enabled = true;
            TracersDrawn++;
        }

        /// <summary>
        /// A round hit something hard at <paramref name="point"/>: sparks off the surface, and on a world surface (<paramref name="mark"/>)
        /// a scorch mark.
        /// </summary>
        public void Impact(Vector3 point, Vector3 normal, Vector3 dir, bool mark, System.Random rng)
        {
            int tierIndex = QualityTiers.LevelIndex(QualityTiers.Current);
            int count = 2 + 2 * Mathf.Max(0, tierIndex);
            Vector3 bounce = Vector3.Reflect(dir, normal);
            var p = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            for (int i = 0; i < count; i++)
            {
                Vector3 v = (bounce * 0.6f + normal * 0.5f + Random3(rng) * 0.55f).normalized * (2.2f + 2.6f * (float)rng.NextDouble());
                p.position = point + normal * 0.01f;
                p.velocity = v;
                p.startLifetime = 0.12f + 0.22f * (float)rng.NextDouble();
                p.startSize = 0.018f + 0.014f * (float)rng.NextDouble();
                p.startColor = new Color(1f, 0.75f, 0.4f, 1f);
                sparks.Emit(p, 1);
            }
            SparkBursts++;
            if (!mark) return;
            int cap = DecalCap();
            if (cap <= 0) return;
            if (decals.Length != cap) Resize(cap);
            var d = decals[nextDecal];
            nextDecal = (nextDecal + 1) % decals.Length;
            if (!d.gameObject.activeSelf) { d.gameObject.SetActive(true); decalsLive++; }
            float r = ScorchRadius * (0.8f + 0.5f * (float)rng.NextDouble());
            d.SetPositionAndRotation(point + normal * 0.004f, Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, (float)rng.NextDouble() * 360f));
            d.localScale = new Vector3(r * 2f, r * 2f, 1f);
        }

        /// <summary>
        /// A round in a person at <paramref name="point"/> (lane npc-damage): a little dull dust off the clothes, no sparks and no
        /// mark (no gore: blood is at most the small dark stain under a body, <see cref="Stain"/>).
        /// </summary>
        public void Flesh(Vector3 point, Vector3 normal, Vector3 dir, System.Random rng)
        {
            int tierIndex = QualityTiers.LevelIndex(QualityTiers.Current);
            int count = 2 + Mathf.Max(0, tierIndex);
            var p = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            for (int i = 0; i < count; i++)
            {
                Vector3 v = (normal * 0.7f - dir * 0.2f + Random3(rng) * 0.5f).normalized * (0.6f + 0.8f * (float)rng.NextDouble());
                p.position = point + normal * 0.02f;
                p.velocity = v;
                p.startLifetime = 0.18f + 0.2f * (float)rng.NextDouble();
                p.startSize = 0.03f + 0.02f * (float)rng.NextDouble();
                p.startColor = new Color(0.16f, 0.15f, 0.14f, 1f); // additive: a faint grey
                sparks.Emit(p, 1);
            }
            FleshHits++;
        }

        public int FleshHits { get; private set; }
        public int Stains => stainsLive;

        Transform[] stains = new Transform[0];
        int nextStain, stainsLive;

        /// <summary>A small dark stain on the ground under a body (at most <paramref name="cap"/> at once; none at 0).</summary>
        public void Stain(Vector3 point, Vector3 normal, int cap, System.Random rng)
        {
            if (cap <= 0) return;
            if (stains.Length != cap)
            {
                foreach (var d in stains) if (d != null) Destroy(d.gameObject);
                stains = new Transform[cap];
                stainsLive = 0;
                nextStain = 0;
                var quad = Quad();
                for (int i = 0; i < cap; i++)
                {
                    var go = new GameObject("Stain " + i);
                    go.transform.SetParent(transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = quad;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = scorch;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    block.Clear();
                    block.SetColor("_BaseColor", new Color(0.16f, 0.05f, 0.045f, 0.8f));
                    mr.SetPropertyBlock(block);
                    go.SetActive(false);
                    stains[i] = go.transform;
                }
            }
            var s = stains[nextStain];
            nextStain = (nextStain + 1) % stains.Length;
            if (!s.gameObject.activeSelf) { s.gameObject.SetActive(true); stainsLive++; }
            float r = 0.32f + 0.12f * (float)rng.NextDouble();
            s.SetPositionAndRotation(point + normal * 0.006f, Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, (float)rng.NextDouble() * 360f));
            s.localScale = new Vector3(r * 2f, r * 2f, 1f);
        }

        void Resize(int cap)
        {
            foreach (var d in decals) if (d != null) Destroy(d.gameObject);
            decals = new Transform[cap];
            decalsLive = 0;
            nextDecal = 0;
            var quad = Quad();
            for (int i = 0; i < cap; i++)
            {
                var go = new GameObject("Scorch " + i);
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = quad;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = scorch;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                go.SetActive(false);
                decals[i] = go.transform;
            }
        }

        static Vector3 Random3(System.Random rng) => new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1);

        void LateUpdate()
        {
            float now = Time.time;
            foreach (var l in lines)
            {
                if (!l.R.enabled) continue;
                float age = now - l.Born;
                if (age > l.Life) { l.R.enabled = false; continue; }
                var c = l.C;
                c.a *= 1f - age / l.Life;
                block.SetColor("_BaseColor", c);
                l.R.SetPropertyBlock(block);
            }
            if (flash.gameObject.activeSelf)
            {
                if (now > flashUntil) flash.gameObject.SetActive(false);
                else
                {
                    float k = 1f - (now - flashBorn) / Mathf.Max(1e-3f, flashLife);
                    block.SetColor("_BaseColor", new Color(1f, 0.78f, 0.45f, 1f) * (0.6f + 0.6f * k));
                    flashRenderer.SetPropertyBlock(block);
                }
            }
        }

        // ---- materials and meshes, made here ----

        /// <summary>A URP Unlit transparent material (from the mission marker material, so its shader variant is in the build).</summary>
        static Material Material(string name, BlendMode dst, Texture2D tex)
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
            m.SetColor("_BaseColor", dst == BlendMode.One ? new Color(1f, 0.8f, 0.5f, 1f) : new Color(0.07f, 0.065f, 0.06f, 0.85f));
            if (tex != null) { m.SetTexture("_BaseMap", tex); m.mainTexture = tex; }
            m.renderQueue = (int)RenderQueue.Transparent + (dst == BlendMode.One ? 10 : -10);
            return m;
        }

        /// <summary>A soft round glow: white, alpha falling off from the centre.</summary>
        static Texture2D Glow(int n, float power)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "shot-glow" };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2 - 1, dy = (y + 0.5f) / n * 2 - 1;
                    float a = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy)), power);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        /// <summary>A smoke puff (CC0, made here): a soft disc broken up by a few overlapping blobs, so a plume of them reads as cloud.</summary>
        static Texture2D Puff(int n)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "shot-puff" };
            var px = new Color32[n * n];
            var rng = new System.Random(3);
            var blobs = new Vector3[7];
            for (int i = 0; i < blobs.Length; i++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f, r = 0.15f + 0.3f * (float)rng.NextDouble();
                blobs[i] = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0.3f + 0.25f * (float)rng.NextDouble());
            }
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2 - 1, dy = (y + 0.5f) / n * 2 - 1;
                    float body = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    float lump = 0f;
                    foreach (var b in blobs) lump = Mathf.Max(lump, Mathf.Clamp01(1f - new Vector2(dx - b.x, dy - b.y).magnitude / b.z));
                    float a = Mathf.Clamp01(Mathf.Pow(body, 0.9f) * (0.55f + 0.6f * lump));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        /// <summary>A scorch: a dark hole with a ragged soot ring.</summary>
        static Texture2D Scorch(int n)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "shot-scorch" };
            var px = new Color32[n * n];
            var rng = new System.Random(11);
            var edge = new float[16];
            for (int i = 0; i < edge.Length; i++) edge[i] = 0.75f + 0.25f * (float)rng.NextDouble();
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2 - 1, dy = (y + 0.5f) / n * 2 - 1;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float ang = (Mathf.Atan2(dy, dx) / (2 * Mathf.PI) + 0.5f) * edge.Length;
                    int i0 = (int)ang % edge.Length;
                    float rim = Mathf.Lerp(edge[i0], edge[(i0 + 1) % edge.Length], ang - Mathf.Floor(ang));
                    float hole = r < 0.22f ? 1f : 0f;
                    float soot = Mathf.Clamp01(1f - r / rim) * 0.85f;
                    float a = Mathf.Max(hole, soot * soot);
                    byte g = (byte)(hole > 0 ? 8 : 40);
                    px[y * n + x] = new Color32(g, g, g, (byte)(a * 255));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        static Mesh Quad()
        {
            var m = new Mesh { name = "shot-quad" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
            m.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>Three crossed cards: one facing along the barrel (the star seen from behind) and two along it (the plume).</summary>
        static Mesh FlashMesh()
        {
            var v = new System.Collections.Generic.List<Vector3>();
            var uv = new System.Collections.Generic.List<Vector2>();
            var tri = new System.Collections.Generic.List<int>();
            void Card(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int i = v.Count;
                v.Add(a); v.Add(b); v.Add(c); v.Add(d);
                uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(1, 0)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(0, 1));
                tri.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            }
            Card(new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0));
            Card(new Vector3(-0.35f, 0, -0.5f), new Vector3(0.35f, 0, -0.5f), new Vector3(0.35f, 0, 0.5f), new Vector3(-0.35f, 0, 0.5f));
            Card(new Vector3(0, -0.35f, -0.5f), new Vector3(0, 0.35f, -0.5f), new Vector3(0, 0.35f, 0.5f), new Vector3(0, -0.35f, 0.5f));
            var m = new Mesh { name = "muzzle-flash" };
            m.SetVertices(v);
            m.SetUVs(0, uv);
            m.SetTriangles(tri, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        void OnDestroy()
        {
            if (active == this) active = null;
            if (additive != null) Destroy(additive);
            if (scorch != null) Destroy(scorch);
        }
    }
}
