using GameSystems.Smashables;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Vehicles
{
    public sealed partial class StreetSmash
    {
        // ---- a broken hydrant's water and a bin's litter: particles, a few per tier (SmashTier.Jets, JetParticles, SpillBits) ----

        sealed class Jet
        {
            public ParticleSystem System;
            public Prop Owner;
            public float Until, Started, Strength = 1f;
        }

        Jet[] jets = new Jet[0];
        ParticleSystem spill;
        Material waterMaterial, litterMaterial;
        Texture2D puffTexture;

        /// <summary>Jets spraying now.</summary>
        public int JetsLive
        {
            get { int n = 0; foreach (var j in jets) if (j != null && j.Owner != null) n++; return n; }
        }

        /// <summary>The water of the jet <paramref name="p"/> sprays (null when it has none): tests read its particles.</summary>
        public ParticleSystem JetOf(Prop p) => p != null && p.Jet >= 0 && p.Jet < jets.Length ? jets[p.Jet]?.System : null;

        public ParticleSystem Litter => spill;

        void ResizeJets()
        {
            for (int i = tier.Jets; i < jets.Length; i++)
            {
                if (jets[i] == null) continue;
                StopJet(i);
                if (jets[i].System != null) Destroy(jets[i].System.gameObject);
            }
            System.Array.Resize(ref jets, tier.Jets);
            foreach (var j in jets)
                if (j != null && j.System != null) { var main = j.System.main; main.maxParticles = tier.JetParticles; SetRate(j.System); }
            if (spill != null) { var main = spill.main; main.maxParticles = tier.SpillBits * 4; }
        }

        void StartJet(Prop p)
        {
            if (jets.Length == 0) return;
            int slot = -1;
            for (int i = 0; i < jets.Length; i++) if (jets[i] == null || jets[i].Owner == null) { slot = i; break; }
            if (slot < 0)
            {
                // all spraying: the oldest stops for the new one
                slot = 0;
                for (int i = 1; i < jets.Length; i++) if (jets[i].Started < jets[slot].Started) slot = i;
                StopJet(slot);
            }
            var jet = jets[slot] ??= new Jet { System = MakeJet(slot) };
            if (jet.System == null) jet.System = MakeJet(slot);
            jet.Owner = p;
            jet.Started = Time.time;
            jet.Until = Time.time + (float)SmashRules.JetSeconds(p.Id);
            p.Jet = slot;
            jet.Strength = 1f;
            var full = jet.System.main;
            full.startSpeed = new ParticleSystem.MinMaxCurve(7.5f, 9.5f);
            var t = jet.System.transform;
            t.SetPositionAndRotation(p.World + Vector3.up * 0.08f, Quaternion.identity);
            jet.System.gameObject.SetActive(true);
            jet.System.Clear(true);
            jet.System.Play(true);
            JetsStarted++;
        }

        void StopJet(int slot)
        {
            var jet = slot >= 0 && slot < jets.Length ? jets[slot] : null;
            if (jet == null) return;
            if (jet.Owner != null && jet.Owner.Jet == slot) jet.Owner.Jet = -1;
            jet.Owner = null;
            if (jet.System != null) jet.System.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        void UpdateJets(float now)
        {
            for (int i = 0; i < jets.Length; i++)
            {
                var jet = jets[i];
                if (jet == null || jet.Owner == null) continue;
                if (now >= jet.Until || jet.Owner.State != PropState.Broken) { StopJet(i); continue; }
                // the stub stays where the tile is (an origin shift moved it with the session)
                var at = WorldOf(jet.Owner) + Vector3.up * 0.08f;
                if ((jet.System.transform.position - at).sqrMagnitude > 0.01f) jet.System.transform.position = at;
                // the spray weakens over its last seconds
                float left = jet.Until - now;
                var main = jet.System.main;
                // (the multiplier of a two-constant curve moves only its top, so scale both ends)
                float k = Mathf.Lerp(0.4f, 1f, Mathf.Clamp01(left / 6f));
                if (Mathf.Abs(k - jet.Strength) > 0.02f)
                {
                    jet.Strength = k;
                    main.startSpeed = new ParticleSystem.MinMaxCurve(7.5f * k, 9.5f * k);
                }
            }
        }

        ParticleSystem MakeJet(int slot)
        {
            var go = new GameObject("hydrant water " + slot) { layer = PropLayer };
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            // local: the spray moves with the session over an origin shift
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = tier.JetParticles;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.0f, 1.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(7.5f, 9.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.22f, 0.38f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.86f, 0.92f, 0.97f, 0.55f);
            main.gravityModifier = 1f;
            SetRate(ps);
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 7f;
            shape.radius = 0.06f;
            shape.rotation = new Vector3(-90f, 0f, 0f); // up
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.5f, 1.3f), new Keyframe(1f, 2.2f)));
            var colour = ps.colorOverLifetime;
            colour.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.7f, 0.6f), new GradientAlphaKey(0f, 1f) });
            colour.color = fade;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = WaterMaterial();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return ps;
        }

        void SetRate(ParticleSystem ps)
        {
            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = tier.JetParticles / 1.2f; // about the cap alive at once
        }

        /// <summary>The bin's litter: a burst of paper, card and bottles thrown the way the car went.</summary>
        void Spill(Prop p, Vector3 dir, float speed)
        {
            if (tier.SpillBits <= 0) return;
            if (spill == null) spill = MakeLitter();
            var rng = new System.Random((int)SmashRules.Hash(p.Id) ^ Smashed);
            var local = spill.transform.InverseTransformPoint(p.World + Vector3.up * 0.7f);
            float carry = Mathf.Min(speed * 0.45f, 7f);
            for (int i = 0; i < tier.SpillBits; i++)
            {
                float r() => (float)rng.NextDouble();
                var v = dir * carry * (0.4f + 0.8f * r()) + new Vector3(r() * 2f - 1f, 0f, r() * 2f - 1f) * 1.8f + Vector3.up * (1.2f + 2.2f * r());
                int kind = rng.Next(3);
                var colour = kind == 0 ? new Color(0.85f, 0.84f, 0.8f) : kind == 1 ? new Color(0.45f, 0.33f, 0.2f) : new Color(0.12f, 0.35f, 0.18f);
                var e = new ParticleSystem.EmitParams
                {
                    applyShapeToPosition = false,
                    position = local + new Vector3(r() - 0.5f, r() * 0.3f, r() - 0.5f) * 0.4f,
                    velocity = spill.transform.InverseTransformDirection(v),
                    startLifetime = 3.5f + 2.5f * r(),
                    startSize = kind == 2 ? 0.09f : 0.12f + 0.1f * r(),
                    startColor = colour,
                    rotation = r() * 360f,
                };
                spill.Emit(e, 1);
            }
            SpillBursts++;
        }

        ParticleSystem MakeLitter()
        {
            var go = new GameObject("bin litter") { layer = PropLayer };
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = tier.SpillBits * 4;
            main.gravityModifier = 1f;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;
            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-4f, 4f);
            var colour = ps.colorOverLifetime;
            colour.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.85f), new GradientAlphaKey(0f, 1f) });
            colour.color = fade;
            // the bits land on what they fall on (the street's colliders), cheaply
            var collision = ps.collision;
            collision.enabled = true;
            collision.type = ParticleSystemCollisionType.World;
            collision.mode = ParticleSystemCollisionMode.Collision3D;
            collision.quality = ParticleSystemCollisionQuality.Medium;
            collision.collidesWith = 1; // Default: the ground and the buildings
            collision.dampen = 0.75f;
            collision.bounce = 0.15f;
            collision.lifetimeLoss = 0f;
            collision.maxCollisionShapes = 8;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = LitterMaterial();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        Material WaterMaterial()
        {
            if (waterMaterial != null) return waterMaterial;
            puffTexture ??= Puff(48);
            waterMaterial = Transparent("Hydrant water", puffTexture, Color.white, -10);
            return waterMaterial;
        }

        Material LitterMaterial()
        {
            if (litterMaterial != null) return litterMaterial;
            litterMaterial = Transparent("Bin litter", Texture2D.whiteTexture, Color.white, -9);
            return litterMaterial;
        }

        /// <summary>A URP Unlit alpha-blended material from the mission marker material (its shader variant is in the build), as the car fires make theirs.</summary>
        static Material Transparent(string name, Texture tex, Color tint, int queue)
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
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_SrcBlendAlpha")) { m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One); m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha); }
            m.SetColor("_BaseColor", tint);
            if (tex != null) { m.SetTexture("_BaseMap", tex); m.mainTexture = tex; }
            m.renderQueue = (int)RenderQueue.Transparent + queue;
            return m;
        }

        /// <summary>A soft spray puff (made here, CC0).</summary>
        static Texture2D Puff(int n)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "hydrant-puff" };
            var px = new Color32[n * n];
            var rng = new System.Random(23);
            var blobs = new Vector3[6];
            for (int i = 0; i < blobs.Length; i++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f, rr = 0.1f + 0.3f * (float)rng.NextDouble();
                blobs[i] = new Vector3(Mathf.Cos(a) * rr, Mathf.Sin(a) * rr, 0.25f + 0.25f * (float)rng.NextDouble());
            }
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2 - 1, dy = (y + 0.5f) / n * 2 - 1;
                    float body = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    float lump = 0f;
                    foreach (var b in blobs) lump = Mathf.Max(lump, Mathf.SmoothStep(0f, 1f, 1f - new Vector2(dx - b.x, dy - b.y).magnitude / b.z));
                    float a = Mathf.Clamp01(Mathf.Pow(body, 1.2f) * (0.45f + 0.7f * lump));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * a * (3f - 2f * a) * 255));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        void DestroyJetAssets()
        {
            if (waterMaterial != null) Destroy(waterMaterial);
            if (litterMaterial != null) Destroy(litterMaterial);
            if (puffTexture != null) Destroy(puffTexture);
        }
    }
}
