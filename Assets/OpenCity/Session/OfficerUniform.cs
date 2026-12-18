using System.Collections.Generic;
using GameSystems.Crowd;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Session
{
    /// <summary>
    /// 2026-12-18 (owner's playtest: the officers wore a dark long coat and looked like anyone else): an officer's uniform on a crowd
    /// body. The body is one of the casts in a shirt and trousers or a short jacket (<see cref="Casts"/>, never the trenchcoat, the dress
    /// or a hoodie), dressed in police blue (<see cref="Dress"/>), and gets a peaked cap, a duty belt with a holster, a high-contrast
    /// POLICE patch across the back and a plain shield badge on the chest (<see cref="Kit"/>): generic, no real agency's name or insignia.
    /// The pieces are a few primitives fitted to the body's own mesh once (where its head, back, chest and waist are), parented to the
    /// bones they move with, with no colliders and no shadows, sharing four materials and one small texture made here (CC0): cheap on
    /// every tier.
    /// </summary>
    public static class OfficerUniform
    {
        /// <summary>The crowd casts an officer is drawn from: 1 (T-shirt, trousers), 4 (T-shirt, trousers, short jacket).</summary>
        public static readonly int[] Casts = { 1, 4 };

        /// <summary>The uniform's colours (sRGB): shirt, jacket, trousers, shoes; the cap, its band and peak; the lettering.</summary>
        public const string Shirt = "#2b4a86", Jacket = "#1c2c55", Trousers = "#161d2e", Shoes = "#0d0d0e";
        static readonly Color CapBlue = new Color(0.07f, 0.1f, 0.2f), BandColor = new Color(0.03f, 0.03f, 0.035f), Letters = new Color(0.98f, 0.95f, 0.62f);

        /// <summary>The cast for officer <paramref name="n"/>.</summary>
        public static int CastFor(int n) => Casts[(int)((uint)(n * 2246822519u) % (uint)Casts.Length)];

        /// <summary>The look's garments in the uniform's colours.</summary>
        public static void Dress(GameSystems.Crowd.Look look)
        {
            if (look?.Outfit == null) return;
            look.Colors ??= new Dictionary<string, (string primary, string secondary)>();
            foreach (var g in look.Outfit)
            {
                string c = g switch
                {
                    "shirt" or "tshirt" => Shirt,
                    "jacket" => Jacket,
                    "jeans" => Trousers,
                    "shoes" or "boots" => Shoes,
                    _ => null,
                };
                if (c != null) look.Colors[g] = (c, null);
            }
        }

        static Material cloth, dark, patch, badge;
        static Texture2D lettering;

        /// <summary>The cap, the belt and holster, the back patch and the badge on <paramref name="body"/> (a humanoid crowd body standing
        /// in its rest pose). Returns how many pieces it put on (0: no humanoid, nothing to fit).</summary>
        public static int Kit(GameObject body, Animator anim)
        {
            if (body == null || anim == null || !anim.isHuman) return 0;
            Transform head = anim.GetBoneTransform(HumanBodyBones.Head), hips = anim.GetBoneTransform(HumanBodyBones.Hips),
                neck = anim.GetBoneTransform(HumanBodyBones.Neck),
                chest = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest) ?? anim.GetBoneTransform(HumanBodyBones.Spine);
            if (head == null || hips == null || chest == null) return 0;
            var skins = body.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (skins.Length == 0) return 0;
            Materials(skins);
            if (cloth == null) return 0;

            // the body in its own frame: x right, y up, z forward, from its root
            var root = body.transform;
            var points = new List<Vector3>(8192);
            var baked = new Mesh();
            var verts = new List<Vector3>();
            foreach (var s in skins)
            {
                if (s.sharedMesh == null || !s.enabled) continue;
                s.BakeMesh(baked, true);
                baked.GetVertices(verts);
                // baked with the renderer's scale: in its frame turned and moved, not scaled again
                var tf = s.transform;
                foreach (var v in verts) points.Add(root.InverseTransformPoint(tf.position + tf.rotation * v));
            }
            Object.Destroy(baked);
            if (points.Count < 100) return 0;
            Vector3 hipsAt = root.InverseTransformPoint(hips.position), neckAt = root.InverseTransformPoint((neck != null ? neck : head).position),
                headAt = root.InverseTransformPoint(head.position);
            float torso = Mathf.Max(0.2f, neckAt.y - hipsAt.y);
            int n = 0;

            // ---- the cap: on the crown of the head (hair included), as wide as the head ----
            float top = float.MinValue;
            foreach (var p in points) if (Mathf.Abs(p.x - headAt.x) < 0.16f && Mathf.Abs(p.z - headAt.z) < 0.18f && p.y > top) top = p.y;
            if (top > headAt.y)
            {
                Bounds skull = Band(points, top - 0.1f, top - 0.04f, headAt, 0.16f);
                if (skull.size.x > 0.05f)
                {
                    float wide = Mathf.Clamp(Mathf.Max(skull.size.x, skull.size.z) * 1.06f, 0.17f, 0.26f);
                    Vector3 c = new Vector3(skull.center.x, top - 0.035f, skull.center.z);
                    Piece("Officer cap", PrimitiveType.Cylinder, head, root, c, Quaternion.identity, new Vector3(wide, 0.042f, wide * 1.08f), cloth);
                    Piece("Cap band", PrimitiveType.Cylinder, head, root, c + Vector3.down * 0.032f, Quaternion.identity, new Vector3(wide * 1.015f, 0.016f, wide * 1.095f), dark);
                    Piece("Cap peak", PrimitiveType.Cylinder, head, root, c + new Vector3(0f, -0.045f, wide * 0.5f), Quaternion.Euler(14f, 0f, 0f),
                        new Vector3(wide * 0.82f, 0.005f, wide * 0.5f), dark);
                    Piece("Cap badge", PrimitiveType.Quad, head, root, c + new Vector3(0f, -0.005f, wide * 0.545f), Quaternion.LookRotation(Vector3.back),
                        new Vector3(0.035f, 0.04f, 1f), badge);
                    n += 4;
                }
            }

            // ---- the duty belt and holster: round the waist ----
            float waistY = hipsAt.y + torso * 0.1f;
            Bounds waist = Band(points, waistY - 0.03f, waistY + 0.03f, hipsAt, 0.2f);
            if (waist.size.x > 0.12f)
            {
                Vector3 c = new Vector3(waist.center.x, waistY, waist.center.z);
                Piece("Duty belt", PrimitiveType.Cylinder, hips, root, c, Quaternion.identity,
                    new Vector3(waist.size.x + 0.035f, 0.028f, waist.size.z + 0.035f), dark);
                Piece("Holster", PrimitiveType.Cube, hips, root, c + new Vector3(waist.size.x * 0.5f + 0.03f, -0.06f, -0.01f), Quaternion.identity,
                    new Vector3(0.045f, 0.15f, 0.09f), dark);
                Piece("Radio pouch", PrimitiveType.Cube, hips, root, c + new Vector3(-waist.size.x * 0.5f - 0.02f, -0.03f, 0.02f), Quaternion.identity,
                    new Vector3(0.04f, 0.09f, 0.06f), dark);
                n += 3;
            }

            // ---- POLICE across the back, the badge on the left of the chest ----
            float backY = hipsAt.y + torso * 0.72f;
            float back = float.MaxValue, front = float.MinValue;
            foreach (var p in points)
            {
                if (Mathf.Abs(p.y - backY) > 0.03f || Mathf.Abs(p.x - hipsAt.x) > 0.06f) continue;
                if (p.z < back) back = p.z;
            }
            if (back < hipsAt.z)
            {
                Piece("POLICE patch", PrimitiveType.Quad, chest, root, new Vector3(hipsAt.x, backY, back - 0.012f), Quaternion.identity,
                    new Vector3(0.3f, 0.075f, 1f), patch);
                n++;
            }
            float badgeY = hipsAt.y + torso * 0.68f, badgeX = hipsAt.x - 0.1f;
            foreach (var p in points)
            {
                if (Mathf.Abs(p.y - badgeY) > 0.025f || Mathf.Abs(p.x - badgeX) > 0.025f) continue;
                if (p.z > front) front = p.z;
            }
            if (front > hipsAt.z)
            {
                Piece("Badge", PrimitiveType.Quad, chest, root, new Vector3(badgeX, badgeY, front + 0.008f), Quaternion.LookRotation(Vector3.back),
                    new Vector3(0.06f, 0.07f, 1f), badge);
                n++;
            }
            return n;
        }

        /// <summary>The bounds of the points between heights <paramref name="y0"/> and <paramref name="y1"/> within
        /// <paramref name="reach"/> of <paramref name="about"/> across and along (the arms kept out).</summary>
        static Bounds Band(List<Vector3> points, float y0, float y1, Vector3 about, float reach)
        {
            bool any = false;
            var b = new Bounds();
            foreach (var p in points)
            {
                if (p.y < y0 || p.y > y1 || Mathf.Abs(p.x - about.x) > reach || Mathf.Abs(p.z - about.z) > reach) continue;
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                else b.Encapsulate(p);
            }
            return b;
        }

        /// <summary>A primitive at <paramref name="at"/> in the body's frame, then held by <paramref name="bone"/>.</summary>
        static Transform Piece(string name, PrimitiveType shape, Transform bone, Transform root, Vector3 at, Quaternion turn, Vector3 size, Material material)
        {
            var go = GameObject.CreatePrimitive(shape);
            go.name = name;
            Object.Destroy(go.GetComponent<Collider>());
            go.layer = 2;
            var tf = go.transform;
            tf.SetPositionAndRotation(root.TransformPoint(at), root.rotation * turn);
            tf.localScale = size;
            tf.SetParent(bone, true);
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = true;
            r.lightProbeUsage = LightProbeUsage.BlendProbes;
            return tf;
        }

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"), BaseMapId = Shader.PropertyToID("_BaseMap");

        /// <summary>The four materials, made once from a cloth material of the body (URP Lit, so its variant is in the build).</summary>
        static void Materials(SkinnedMeshRenderer[] skins)
        {
            if (cloth != null && dark != null && patch != null && badge != null) return;
            Material src = null;
            foreach (var s in skins)
            {
                foreach (var m in s.sharedMaterials)
                    if (m != null && m.HasProperty(BaseColorId) && m.HasProperty(BaseMapId) && m.name.ToLowerInvariant().Contains("cloth")) { src = m; break; }
                if (src != null) break;
            }
            if (src == null)
                foreach (var s in skins)
                    foreach (var m in s.sharedMaterials)
                        if (src == null && m != null && m.HasProperty(BaseColorId) && m.HasProperty(BaseMapId)) src = m;
            if (src == null) return;
            cloth = Make(src, "Officer cap", Texture2D.whiteTexture, CapBlue, 0.25f, Vector2.one, Vector2.zero);
            dark = Make(src, "Officer leather", Texture2D.whiteTexture, BandColor, 0.55f, Vector2.one, Vector2.zero);
            // one texture: POLICE in its top half, the shield in its bottom left quarter
            patch = Make(src, "Officer POLICE patch", Lettering(), Color.white, 0.3f, new Vector2(1f, 0.5f), new Vector2(0f, 0.5f));
            badge = Make(src, "Officer badge", Lettering(), Color.white, 0.6f, new Vector2(0.5f, 0.5f), Vector2.zero);
        }

        static Material Make(Material src, string name, Texture tex, Color color, float smooth, Vector2 scale, Vector2 offset)
        {
            var m = new Material(src) { name = name };
            m.SetTexture(BaseMapId, tex);
            m.mainTexture = tex;
            m.SetTextureScale(BaseMapId, scale);
            m.SetTextureOffset(BaseMapId, offset);
            m.SetColor(BaseColorId, color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            m.enableInstancing = true;
            return m;
        }

        // 5 x 7 letters, top row first
        static readonly string[] Glyphs =
        {
            "11110 10001 10001 11110 10000 10000 10000", // P
            "01110 10001 10001 10001 10001 10001 01110", // O
            "10000 10000 10000 10000 10000 10000 11111", // L
            "11111 00100 00100 00100 00100 00100 11111", // I
            "01111 10000 10000 10000 10000 10000 01111", // C
            "11111 10000 10000 11110 10000 10000 11111", // E
        };

        /// <summary>
        /// One 128 x 64 texture for every patch: the top half POLICE in pale yellow on navy (the back patch), the bottom left a silver
        /// shield with a navy centre on navy (the badges; <c>_BaseMap_ST</c> picks the half). Made here, CC0.
        /// </summary>
        public static Texture2D Lettering()
        {
            if (lettering != null) return lettering;
            const int W = 128, H = 64;
            var t = new Texture2D(W, H, TextureFormat.RGBA32, true) { name = "officer-patches", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            var px = new Color32[W * H];
            Color32 navy = new Color(0.06f, 0.09f, 0.2f), ink = Letters, silver = new Color(0.82f, 0.84f, 0.88f), rim = new Color(0.55f, 0.57f, 0.62f);
            for (int i = 0; i < px.Length; i++) px[i] = navy;
            // the lettering: 6 glyphs of 5 x 7 cells, 3 px a cell, 3 px apart, centred in the top half (y 32..63)
            const int cell = 3, gap = 3;
            int width = 6 * 5 * cell + 5 * gap, x0 = (W - width) / 2, y0 = 32 + (32 - 7 * cell) / 2;
            for (int g = 0; g < 6; g++)
            {
                var rows = Glyphs[g].Split(' ');
                for (int r = 0; r < 7; r++)
                    for (int c = 0; c < 5; c++)
                    {
                        if (rows[r][c] != '1') continue;
                        int gx = x0 + g * (5 * cell + gap) + c * cell, gy = y0 + (6 - r) * cell;
                        for (int dy = 0; dy < cell; dy++)
                            for (int dx = 0; dx < cell; dx++) px[(gy + dy) * W + gx + dx] = ink;
                    }
            }
            // the shield: bottom-left quarter (0..63 x 0..31 is the badge's half; the shield fills 64 x 32 centred left)
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 64; x++)
                {
                    float u = (x + 0.5f) / 64f * 2f - 1f, v = (y + 0.5f) / 32f; // u -1..1 across, v 0 (point) .. 1 (top)
                    float half = v > 0.45f ? 0.8f : 0.8f * Mathf.Sqrt(v / 0.45f); // straight sides, then curving to a point
                    float d = Mathf.Abs(u);
                    if (v > 0.95f || d > half) continue;
                    bool edge = d > half - 0.16f || v > 0.86f || v < 0.08f;
                    float star = Mathf.Abs(u) + Mathf.Abs(v - 0.55f) * 1.3f;
                    px[y * W + x] = edge ? rim : star < 0.28f ? (Color32)navy : silver;
                }
            t.SetPixels32(px);
            t.Apply(true, false); // kept readable: 32 KB, and the tests read it
            lettering = t;
            return t;
        }
    }
}
