using System;
using System.Collections.Generic;
using GameSystems.PlayerState;
using OpenCity.Hud;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Session
{
    /// <summary>
    /// Cash on the ground (lane mugging, BACKLOG 53): what a mugged pedestrian drops and the wallet a dead one leaves lie where they fell,
    /// glow lightly, and go to the player's wallet when he walks over them on foot; gone after <see cref="CashDrops.Lifetime"/> s. The
    /// logic is <see cref="CashDrops"/> (GameSystems playerstate 0.3.0, capped per tier: the oldest go first); this draws each as a
    /// small green wad over a faint green glow on the ground, from a pool, unlit (no light, no shadow), turning slowly.
    /// </summary>
    public sealed class CashPickups : MonoBehaviour
    {
        /// <summary>The wad (m): a folded bill, and the paper band round it.</summary>
        static readonly Vector3 WadSize = new Vector3(0.16f, 0.025f, 0.075f), BandSize = new Vector3(0.03f, 0.028f, 0.078f);
        /// <summary>The glow's width on the ground (m), and how much it shows.</summary>
        public const float GlowWidth = 0.6f, GlowAlpha = 0.2f;
        /// <summary>Turning (degrees a second) and bobbing (m).</summary>
        public const float Spin = 70f, Bob = 0.03f;

        public readonly CashDrops Drops = new CashDrops();
        public Wallet Wallet;
        /// <summary>The player's feet (engine frame).</summary>
        public Func<Vector3> Feet;
        /// <summary>The player can pick cash up now: on foot, in play.</summary>
        public Func<bool> CanCollect;
        /// <summary>An engine point in the JS frame (x, z), for the map's blips; none, no blips.</summary>
        public Func<Vector3, Vector2> Js;
        /// <summary>Cash picked up: how much, from what.</summary>
        public event Action<int, string> Collected;

        /// <summary>Wads drawn now, and made so far (the pool).</summary>
        public int Shown { get; private set; }
        public int Made => made;
        public int LastCollected { get; private set; }

        sealed class Wad { public Transform Root, Spin, Glow; public int Id; }
        readonly List<Wad> pool = new List<Wad>();
        readonly Dictionary<int, Wad> live = new Dictionary<int, Wad>();
        readonly List<CashDrops.Drop> collected = new List<CashDrops.Drop>();
        readonly List<int> gone = new List<int>();
        readonly HashSet<int> seen = new HashSet<int>();
        int made;
        static Material wadMat, bandMat, glowMat;
        static Mesh disc;

        public static CashPickups Create(Transform parent, string tier)
        {
            var go = new GameObject("Cash pickups");
            if (parent != null) go.transform.SetParent(parent, false);
            var c = go.AddComponent<CashPickups>();
            c.SetTier(tier);
            return c;
        }

        /// <summary>At most this many lie about on <paramref name="tier"/> (the oldest go first).</summary>
        public void SetTier(string tier) => Drops.Cap = CashDrops.CapFor(tier);

        /// <summary>Drops <paramref name="amount"/> at engine point <paramref name="at"/> (its feet on the ground); its id, 0 for none.</summary>
        public int Drop(int amount, Vector3 at, string source) => Drops.Add(amount, at.x, at.y, at.z, Time.timeAsDouble, source);

        /// <summary>The floating origin moved every position by <paramref name="delta"/>.</summary>
        public void Shift(Vector3 delta) => Drops.Shift(delta.x, delta.y, delta.z);

        void Update()
        {
            double now = Time.timeAsDouble;
            Vector3 feet = Feet != null ? Feet() : Vector3.zero;
            collected.Clear();
            int cash = Drops.Step(now, feet.x, feet.y, feet.z, Feet != null && (CanCollect == null || CanCollect()), collected);
            if (cash > 0)
            {
                Wallet?.Credit(cash);
                LastCollected = cash;
                foreach (var d in collected)
                {
                    Collected?.Invoke(d.Amount, d.Source);
                    Debug.Log(FormattableString.Invariant($"[cash] picked up ${d.Amount} ({d.Source})"));
                }
            }
            Draw((float)now);
        }

        void Draw(float now)
        {
            seen.Clear();
            var drops = Drops.Drops;
            for (int i = 0; i < drops.Count; i++)
            {
                var d = drops[i];
                seen.Add(d.Id);
                if (!live.TryGetValue(d.Id, out var w)) live[d.Id] = w = Take(d.Id);
                float age = now - (float)d.Born;
                // falling from the victim's hand for the first moment, then resting with a slow turn and bob
                float fall = Mathf.Clamp01(age / 0.35f);
                float y = (float)d.Y + Mathf.Lerp(0.9f, 0.04f, fall * fall) + Bob * 0.5f * (1f + Mathf.Sin(now * 2.4f + d.Id));
                w.Root.position = new Vector3((float)d.X, (float)d.Y, (float)d.Z);
                w.Spin.localPosition = new Vector3(0f, y - (float)d.Y, 0f);
                w.Spin.localRotation = Quaternion.Euler(0f, (now * Spin + d.Id * 47f) % 360f, 0f);
                // the last 3 s it blinks: about to go
                float left = (float)CashDrops.Left(d, now);
                bool on = left > 3f || Mathf.Repeat(now * 4f, 1f) < 0.6f;
                if (w.Spin.gameObject.activeSelf != on) w.Spin.gameObject.SetActive(on);
                w.Glow.localScale = new Vector3(GlowWidth, 1f, GlowWidth) * (0.9f + 0.1f * Mathf.Sin(now * 3f + d.Id));
            }
            if (live.Count > seen.Count)
            {
                gone.Clear();
                foreach (var kv in live) if (!seen.Contains(kv.Key)) gone.Add(kv.Key);
                foreach (int id in gone) { var w = live[id]; live.Remove(id); w.Root.gameObject.SetActive(false); pool.Add(w); }
            }
            Shown = live.Count;
        }

        /// <summary>A small green dot on the map for each wad lying about (lane car-dealer, BACKLOG 53 follow-up): it goes when
        /// the cash is picked up or runs out. A place (<see cref="MapBlip.Local"/>), so the minimap shows only the ones close by.</summary>
        public void Fill(HudModel m)
        {
            if (Js == null || m == null) return;
            var drops = Drops.Drops;
            for (int i = 0; i < drops.Count; i++)
            {
                var d = drops[i];
                Vector2 p = Js(new Vector3((float)d.X, (float)d.Y, (float)d.Z));
                m.Blips.Add(new MapBlip { X = p.x, Z = p.y, Kind = BlipKind.Cash, Local = true });
            }
        }

        Wad Take(int id)
        {
            Wad w;
            if (pool.Count > 0) { w = pool[pool.Count - 1]; pool.RemoveAt(pool.Count - 1); }
            else w = Make();
            w.Id = id;
            w.Root.gameObject.SetActive(true);
            w.Spin.gameObject.SetActive(true);
            return w;
        }

        Wad Make()
        {
            made++;
            Materials();
            var root = new GameObject("Cash").transform;
            root.SetParent(transform, false);
            root.gameObject.layer = 2;
            var spin = new GameObject("Wad").transform;
            spin.SetParent(root, false);
            Box(spin, "Bills", WadSize, wadMat);
            Box(spin, "Band", BandSize, bandMat);
            var glow = new GameObject("Glow");
            glow.layer = 2;
            glow.transform.SetParent(root, false);
            glow.transform.localPosition = new Vector3(0f, 0.02f, 0f);
            glow.AddComponent<MeshFilter>().sharedMesh = disc;
            var gr = glow.AddComponent<MeshRenderer>();
            gr.sharedMaterial = glowMat;
            gr.shadowCastingMode = ShadowCastingMode.Off;
            gr.receiveShadows = false;
            return new Wad { Root = root, Spin = spin, Glow = glow.transform };
        }

        static void Box(Transform parent, string name, Vector3 size, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.layer = 2;
            go.transform.SetParent(parent, false);
            go.transform.localScale = size;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        /// <summary>Unlit, from the mission marker's material so its shader variant is surely in the build (as the witness's phone).</summary>
        static void Materials()
        {
            if (wadMat != null) return;
            wadMat = Unlit("Cash wad", new Color(0.42f, 0.78f, 0.38f, 1f), true);
            bandMat = Unlit("Cash band", new Color(0.93f, 0.9f, 0.78f, 1f), true);
            glowMat = Unlit("Cash glow", new Color(0.45f, 1f, 0.45f, GlowAlpha * 2.5f), false);
            glowMat.SetTexture("_BaseMap", Glow(32));
            glowMat.mainTexture = glowMat.GetTexture("_BaseMap");
            disc = Disc();
        }

        static Material Unlit(string name, Color color, bool solid)
        {
            var src = Resources.Load<Material>("OpenCityMissions/Materials/MarkerCorona");
            var m = src != null ? new Material(src) : new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            m.name = name;
            m.SetTexture("_BaseMap", Texture2D.whiteTexture);
            m.mainTexture = Texture2D.whiteTexture;
            m.SetColor("_BaseColor", color);
            m.color = color;
            if (solid)
            {
                m.SetFloat("_ZWrite", 1f);
                m.SetFloat("_Cull", 2f);
            }
            return m;
        }

        /// <summary>A flat square 1 m across facing up, its texture a soft round glow fading to clear at the edge.</summary>
        static Mesh Disc()
        {
            var mesh = new Mesh
            {
                name = "Cash glow",
                vertices = new[] { new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f) },
                uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) },
                normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up },
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>White, its alpha falling from the middle to nothing at the rim.</summary>
        static Texture2D Glow(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Cash glow", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            float h = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float r = Mathf.Sqrt((x - h) * (x - h) + (y - h) * (y - h)) / h;
                    float a = Mathf.Clamp01(1f - r);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(255f * a * a));
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
