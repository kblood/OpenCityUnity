using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Look
{
    /// <summary>
    /// The far-field stub (tools/look/far-field.mjs, schema opencity-unity.far-field.v1): the browser's horizon past the imported
    /// tiles, from its own builders (src/game/city/far-field.js and GameSystems extensions/far-field). Browser frame (the reader
    /// mirrors x), JsonUtility-shaped: flat rows, one number per field in <see cref="Fields"/> order.
    /// </summary>
    [Serializable]
    public sealed class FarData
    {
        public const string Schema = "opencity-unity.far-field.v1";
        public const string ResourcePath = "OpenCityLook/Stub/far-field.stub";

        public string schema;
        public float seaLevel;
        public Ring ring;
        public Sea sea;
        public Bay bay;
        /// <summary>The imported tiles (x0, z0, x1, z1 each): the near city draws these, the far field nothing in them.</summary>
        public float[] nearTiles;
        /// <summary>Per tier, MINIMAL to HIGH (QualityTiers order): the browser's FAR_TIERS numbers the reader needs.</summary>
        public Tier[] tiers;
        public string[] layers;
        public Fields fields;
        public float[] masses, lights;

        /// <summary>The horizon ring (ringGrid): rings + 1 circles of segments vertices from the inner square out to 16 km.</summary>
        [Serializable] public sealed class Ring { public float inner, outer; public int rings, segments; public float[] xz, heights, colours; public int[] water; }
        /// <summary>The near sea (nearSeaOf): the bay's rectangle and the shelf's share of the shallow colour; colours as hex.</summary>
        [Serializable] public sealed class Sea { public float[] rect; public float band, shallowShare; public string deep, shallow; }
        /// <summary>The bay: a grid (lines xs, zs, every shore corner among them), a cell in or out, depth per grid point.</summary>
        [Serializable] public sealed class Bay { public float level; public float[] points, xs, zs, depth; public int[] inside; }
        [Serializable] public sealed class Tier { public string name; public float far, aerial, thin, city, region; public bool lights, sea; }
        [Serializable] public sealed class Fields { public string[] masses, lights; }

        public static FarData FromGzip(byte[] gz)
        {
            using var input = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress);
            using var text = new MemoryStream();
            input.CopyTo(text);
            var data = JsonUtility.FromJson<FarData>(Encoding.UTF8.GetString(text.ToArray()));
            if (data == null || data.schema != Schema) throw new InvalidDataException($"far field: schema {data?.schema ?? "(none)"}, expected {Schema}");
            return data;
        }

        /// <summary>The stub shipped in Resources (null when it is missing).</summary>
        public static FarData LoadDefault()
        {
            var asset = Resources.Load<TextAsset>(ResourcePath);
            return asset == null ? null : FromGzip(asset.bytes);
        }

        public Tier TierAt(int index) => tiers[Mathf.Clamp(index, 0, tiers.Length - 1)];

        /// <summary>True inside the polygon <paramref name="p"/> (x, z pairs; browser frame), even-odd.</summary>
        public static bool InPolygon(float[] p, float x, float z)
        {
            if (p == null || p.Length < 6) return false;
            bool inside = false;
            int count = p.Length / 2;
            for (int i = 0, j = count - 1; i < count; j = i++)
            {
                float xi = p[i * 2], zi = p[i * 2 + 1], xj = p[j * 2], zj = p[j * 2 + 1];
                if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi) inside = !inside;
            }
            return inside;
        }

        /// <summary>
        /// The bay's water as rectangles (x0, z0, x1, z1 in x, y, z, w; browser frame): the cells of the grid through the shore
        /// polygon's corners that lie inside it (the polygon is the city's 'bay' hole, axis-aligned). Empty without a bay.
        /// </summary>
        public static List<Vector4> WaterCells(FarData far)
        {
            var cells = new List<Vector4>();
            var p = far?.bay?.points;
            if (p == null || p.Length < 6) return cells;
            var xs = new SortedSet<float>();
            var zs = new SortedSet<float>();
            for (int i = 0; i + 1 < p.Length; i += 2) { xs.Add(p[i]); zs.Add(p[i + 1]); }
            var lx = new List<float>(xs);
            var lz = new List<float>(zs);
            for (int j = 0; j + 1 < lz.Count; j++)
                for (int i = 0; i + 1 < lx.Count; i++)
                    if (InPolygon(p, (lx[i] + lx[i + 1]) / 2, (lz[j] + lz[j + 1]) / 2)) cells.Add(new Vector4(lx[i], lz[j], lx[i + 1], lz[j + 1]));
            return cells;
        }

        public static int Field(string[] layout, string name)
        {
            int i = Array.IndexOf(layout, name);
            if (i < 0) throw new InvalidDataException($"far field: field '{name}' missing from [{string.Join(", ", layout)}]");
            return i;
        }
    }

    /// <summary>
    /// The browser's far field in Unity (GameSystems extensions/far-field runtime.js): past the imported tiles, the city and
    /// region masses (merged per 2 km cell, the facade shader's wall and roof layers and window grid, lit rooms at night), the
    /// land ring to 16 km with its colours, the sea and the bay (SG_Water: waves on MEDIUM and HIGH, an even tilt on LOW, a flat
    /// shaded plane on MINIMAL, where the land mesh carries the open sea), the night street and aviation lights (one mesh of
    /// pixel-sized quads) and the ground between the tiles and the ring. Per tier the browser's masses (tierMasses), camera far
    /// plane and haze length (fog density 1 / aerial; CityLook then follows the weather and the camera height with
    /// <see cref="HazeDensity"/>). A tier change rebuilds from the data held (tens of ms).
    /// </summary>
    public sealed class FarField
    {
        /// <summary>
        /// Calibration against the browser's horizon (_OC_FarTune): far window glow, light sprite gain, sea gain (the far
        /// towers' lit windows read dimmer in the browser's haze, its sea a shade darker; calibrated on the wide anchor; the
        /// island tower's night glow is faint in the browser's rain: x 0.2, follow-up 3).
        /// </summary>
        public static readonly Vector4 DefaultTune = new Vector4(0.2f, 1f, 0.85f, 0f);
        public static Vector4 Tune = DefaultTune;
        /// <summary>The masses' merge cell (m): one mesh per cell, culled by its bounds.</summary>
        public const float Cell = 2048f;
        /// <summary>The ring's inner edge colour (terrain.js shadeRing edgeColor, linear): the ground between the tiles and the ring.</summary>
        public static readonly Color EdgeColour = new Color(0.24f, 0.25f, 0.2f);
        /// <summary>The far sea's colours (runtime.js seaLook; the water kit's open sea).</summary>
        public static readonly Color DaySky = new Color(0.159f, 0.346f, 0.686f);

        static readonly int FarId = Shader.PropertyToID("_OC_Far"), FarTuneId = Shader.PropertyToID("_OC_FarTune"), SeaId = Shader.PropertyToID("_OC_Sea"),
            SeaRectId = Shader.PropertyToID("_OC_SeaRect"), SeaDeepId = Shader.PropertyToID("_OC_SeaDeep"), SeaShallowId = Shader.PropertyToID("_OC_SeaShallow"),
            SeaSkyId = Shader.PropertyToID("_OC_SeaSky"), SeaHorizonId = Shader.PropertyToID("_OC_SeaHorizon"), SeaSunId = Shader.PropertyToID("_OC_SeaSun"),
            SeaSunColourId = Shader.PropertyToID("_OC_SeaSunColour");

        public readonly FarData Data;
        readonly Material massMaterial, landMaterial, waterMaterial, lightMaterial;
        readonly Transform root;
        readonly List<GameObject> objects = new List<GameObject>();
        MeshRenderer lightRenderer;
        Camera camera;
        readonly Color deep, shallow;

        public int Tier { get; private set; } = -1;
        public int MassCount { get; private set; }
        public int LightCount { get; private set; }
        public int MeshCount { get; private set; }
        public int Vertices { get; private set; }
        public double BuildMs { get; private set; }
        /// <summary>The current tier's camera far plane (m) and haze length (m).</summary>
        public float Far { get; private set; }
        public float Aerial { get; private set; }
        /// <summary>The weather's share of the haze length (far-field.js: fog.far / clearFar, 1 when clear): the far lights' reach.</summary>
        public float Weather { get; set; } = 1f;

        /// <summary>The browser's view distance per tier (quality.js distance; MINIMAL .. HIGH): the weather's fog wall scales from it.</summary>
        public static readonly float[] ViewDistance = { 56f, 88f, 135f, 205f };
        /// <summary>The distance (m) where <see cref="HazeDensity"/> matches the browser's haze when the weather has no fog bank.</summary>
        public const float HazeReference = 800f;
        /// <summary>Scales <see cref="HazeDensity"/> (a smoke's calibration override; 1 in the game).</summary>
        public static float HazeGain = 1f;

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// The scene fog's exponential density that gives the browser's haze (far-field.js applyFarFog over the weather kit's
        /// fogRange, with fog.js farGround) at <see cref="HazeReference"/>: the clear haze length <paramref name="aerial"/>,
        /// shortened by the weather's fog (0..1; rain 0.08), blended towards the fog wall at the tier's
        /// <paramref name="viewDistance"/> as the fog thickens (the reference distance moves in with it), plus the street-level
        /// layer a low camera looks through (1.6 x the first 600 m at 45 m height scale). <paramref name="weather"/> gets the
        /// haze length's share (the far lights' reach). Pure; a few dozen flops a frame.
        /// </summary>
        public static float HazeDensity(float aerial, float fog, float cameraY, float viewDistance, out float weather)
        {
            fog = Mathf.Clamp01(fog);
            float clearFar = 0.75f * aerial;
            float nearScale = 1f - 0.97f * Mathf.Sqrt(fog), farScale = 1f - 0.84f * Mathf.Pow(fog, 0.7f);
            float wallNear = 0.46f * viewDistance * nearScale, wall = Mathf.Max(wallNear + 1f, viewDistance * farScale);
            float w = Smooth(0f, 0.35f, fog);
            float hazeFar = Mathf.Max(1f, clearFar * farScale + (wall - clearFar * farScale) * w);
            weather = Mathf.Clamp(hazeFar / clearFar, 0.02f, 1f);
            float length = aerial * weather;
            float d = Mathf.Lerp(HazeReference, 0.75f * wall, w);
            float ground = 1.6f * Mathf.Min(d, 600f) * Mathf.Exp(-Mathf.Max(cameraY, 0f) / 45f);
            float mist = 1f - Mathf.Exp(-(d + ground) / length);
            float share = w >= 0.995f ? Smooth(wallNear, wall, d) : 1f - (1f - Smooth(0.46f * wall, wall, d) * w) * (1f - mist * (1f - w));
            share = Mathf.Clamp(share, 1e-4f, 0.995f);
            return HazeGain * -Mathf.Log(1f - share) / d;
        }

        public FarField(FarData data, KitMaterials mats, Transform parent)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            massMaterial = mats.FarMass; landMaterial = mats.FarLand; waterMaterial = mats.Water; lightMaterial = mats.FarLights;
            root = new GameObject("far field").transform;
            root.SetParent(parent, false);
            deep = Hex(data.sea?.deep ?? "#0b3442").linear;
            shallow = Hex(data.sea?.shallow ?? "#3fb7a6").linear;
        }

        static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex.StartsWith("#") ? hex : "#" + hex, out var c);
            return c;
        }

        /// <summary>Builds the tier's meshes (MINIMAL 0 .. HIGH 3) and sets its far plane and haze; nothing when it is current.</summary>
        public void SetTier(int tier)
        {
            tier = Mathf.Clamp(tier, 0, Data.tiers.Length - 1);
            if (tier == Tier) return;
            var watch = Stopwatch.StartNew();
            Clear();
            Tier = tier;
            var settings = Data.TierAt(tier);
            Far = settings.far;
            Aerial = settings.aerial;
            BuildMasses(tier, settings);
            BuildLand(settings);
            BuildGround();
            BuildBay();
            BuildQuay();
            BuildLights(tier, settings);
            RenderSettings.fogDensity = 1f / Aerial;
            if (camera != null) camera.farClipPlane = Far;
            BuildMs = watch.Elapsed.TotalMilliseconds;
        }

        void Clear()
        {
            foreach (var go in objects)
            {
                if (go == null) continue;
                var filter = go.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null) Destroy(filter.sharedMesh);
                Destroy(go);
            }
            objects.Clear();
            lightRenderer = null;
            MassCount = LightCount = MeshCount = Vertices = 0;
        }

        static void Destroy(UnityEngine.Object o)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }

        public void Dispose()
        {
            Clear();
            if (root != null) Destroy(root.gameObject);
        }

        /// <summary>
        /// Per frame: the far plane on a new camera, the lights' globals (darkness, the aviation beat, the sprites' pixel scale)
        /// and the sea's light (the sky's zenith and the haze colour, linear; the sun towards it, Unity frame, its colour and
        /// strength 0 night .. 1 clear noon).
        /// </summary>
        public void Update(Camera cam, float night, float time, Color zenith, Color horizon, Vector3 toSun, Color sunColour, float sunStrength)
        {
            if (cam != null && cam != camera)
            {
                camera = cam;
                camera.farClipPlane = Far;
            }
            float pixels = cam != null ? cam.pixelHeight / (2f * Mathf.Tan(cam.fieldOfView * Mathf.Deg2Rad / 2f)) : 900f;
            Shader.SetGlobalVector(FarId, new Vector4(night, time % 3600f, pixels, Aerial * Weather * 1.6f));
            Shader.SetGlobalVector(FarTuneId, Tune);
            float model = Tier <= 0 ? 0f : Tier == 1 ? 1f : 2f;
            Shader.SetGlobalVector(SeaId, new Vector4(Data.sea?.shallowShare ?? 0f, model, Mathf.Clamp01(sunStrength), 0f));
            var rect = Data.sea?.rect;
            Shader.SetGlobalVector(SeaRectId, rect != null && rect.Length == 4 ? new Vector4(rect[0], rect[1], rect[2], rect[3]) : Vector4.zero);
            Shader.SetGlobalVector(SeaDeepId, deep);
            Shader.SetGlobalVector(SeaShallowId, shallow);
            Shader.SetGlobalVector(SeaSkyId, zenith);
            Shader.SetGlobalVector(SeaHorizonId, horizon);
            Shader.SetGlobalVector(SeaSunId, toSun.normalized);
            Shader.SetGlobalVector(SeaSunColourId, sunColour * Mathf.Max(0.04f, sunStrength));
            bool lit = night > 0.02f;
            if (lightRenderer != null && lightRenderer.enabled != lit) lightRenderer.enabled = lit;
        }

        // ---- masses ---------------------------------------------------------------------------------------------------------

        // Face kinds (SG_FarMass Face.z).
        const float Wall = 0f, Top = 1f, Clump = 2f, Slope = 3f;

        [StructLayout(LayoutKind.Sequential)]
        struct MassVertex
        {
            public Vector3 P;
            public ushort Nx, Ny, Nz, Nw;
            public ushort Cr, Cg, Cb, Ca;
            public ushort U0, U1, U2, U3;
            public ushort G0, G1, G2, G3;
            public ushort W0, W1, W2, W3;
            public ushort I0, I1, I2, I3;
        }

        static ushort H(float v) => Mathf.FloatToHalf(v);

        sealed class MassMesh
        {
            public readonly List<MassVertex> Vertices = new List<MassVertex>();
            public readonly List<int> Indices = new List<int>();
            public Vector3 Min = Vector3.positiveInfinity, Max = Vector3.negativeInfinity;

            // Per mass: colour, grid, window and info (set before its faces).
            public Color Colour;
            public Vector4 Grid, Win;
            public float Height, Seed;

            /// <summary>A polygon (3 or 4 corners, browser frame) facing <paramref name="outward"/>, with its face coordinates.</summary>
            public void Face(Vector3[] corners, Vector2[] uv, int count, Vector3 outward, float kind, float layer, bool windows)
            {
                int start = Vertices.Count;
                // Mirror into Unity and wind clockwise seen from outside (Unity's front face).
                var a = KitMesh.Mirror(corners[0]); var b = KitMesh.Mirror(corners[1]); var c = KitMesh.Mirror(corners[2]);
                var n = Vector3.Cross(b - a, c - a);
                var want = KitMesh.Mirror(outward);
                bool flip = Vector3.Dot(n, want) < 0f;
                n = (flip ? -n : n).normalized;
                var grid = windows ? Grid : new Vector4(Grid.x, Grid.y, Grid.z, 0f);
                for (int i = 0; i < count; i++)
                {
                    var p = KitMesh.Mirror(corners[i]);
                    Min = Vector3.Min(Min, p); Max = Vector3.Max(Max, p);
                    Vertices.Add(new MassVertex
                    {
                        P = p, Nx = H(n.x), Ny = H(n.y), Nz = H(n.z), Nw = 0,
                        Cr = H(Colour.r), Cg = H(Colour.g), Cb = H(Colour.b), Ca = H(1f),
                        U0 = H(uv[i].x), U1 = H(uv[i].y), U2 = H(kind), U3 = H(Height),
                        G0 = H(grid.x), G1 = H(grid.y), G2 = H(grid.z), G3 = H(grid.w),
                        W0 = H(Win.x), W1 = H(Win.y), W2 = H(Win.z), W3 = H(Win.w),
                        I0 = H(layer), I1 = H(Seed), I2 = 0, I3 = 0,
                    });
                }
                for (int i = 1; i + 1 < count; i++)
                {
                    Indices.Add(start);
                    if (flip) { Indices.Add(start + i + 1); Indices.Add(start + i); }
                    else { Indices.Add(start + i); Indices.Add(start + i + 1); }
                }
            }

            public Mesh ToMesh(string name)
            {
                int count = Vertices.Count;
                var mesh = new Mesh { name = name };
                mesh.SetVertexBufferParams(count,
                    new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                    new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float16, 4),
                    new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.Float16, 4),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float16, 4),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float16, 4),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float16, 4),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord3, VertexAttributeFormat.Float16, 4));
                const MeshUpdateFlags quiet = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontNotifyMeshUsers;
                mesh.SetVertexBufferData(Vertices, 0, 0, count, 0, quiet);
                bool wide = count > 65000;
                mesh.SetIndexBufferParams(Indices.Count, wide ? IndexFormat.UInt32 : IndexFormat.UInt16);
                if (wide) mesh.SetIndexBufferData(Indices, 0, 0, Indices.Count, quiet);
                else
                {
                    var shorts = new ushort[Indices.Count];
                    for (int i = 0; i < shorts.Length; i++) shorts[i] = (ushort)Indices[i];
                    mesh.SetIndexBufferData(shorts, 0, 0, shorts.Length, quiet);
                }
                var bounds = new Bounds((Min + Max) * 0.5f, Max - Min);
                mesh.subMeshCount = 1;
                mesh.SetSubMesh(0, new SubMeshDescriptor(0, Indices.Count) { bounds = bounds, vertexCount = count }, quiet);
                mesh.bounds = bounds;
                return mesh;
            }
        }

        static Vector3 Yaw(Vector3 v, float yaw)
        {
            // three.js's rotation about +y (setFromAxisAngle(up, yaw)).
            float c = Mathf.Cos(yaw), s = Mathf.Sin(yaw);
            return new Vector3(v.x * c + v.z * s, v.y, -v.x * s + v.z * c);
        }

        static Color LinearHex(float rgb)
        {
            int v = (int)rgb;
            return new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f).linear;
        }

        void BuildMasses(int tier, FarData.Tier settings)
        {
            var f = Data.fields.masses;
            int stride = f.Length;
            int fx = FarData.Field(f, "x"), fy = FarData.Field(f, "y0"), fz = FarData.Field(f, "z"), fw = FarData.Field(f, "width"), fh = FarData.Field(f, "height");
            int fd = FarData.Field(f, "depth"), fyaw = FarData.Field(f, "yaw"), fcol = FarData.Field(f, "colour"), fkind = FarData.Field(f, "kind");
            int ftiers = FarData.Field(f, "tiers"), fscheme = FarData.Field(f, "scheme"), flayer = FarData.Field(f, "layer"), froof = FarData.Field(f, "roof");
            int fbay = FarData.Field(f, "bay"), fstorey = FarData.Field(f, "storey"), fground = FarData.Field(f, "ground"), fwin = FarData.Field(f, "window");
            int fsill = FarData.Field(f, "sill"), fhead = FarData.Field(f, "head"), flit = FarData.Field(f, "lit"), fseed = FarData.Field(f, "seed");
            var cells = new Dictionary<long, MassMesh>();
            var m = Data.masses;
            var corners = new Vector3[4];
            var uv = new Vector2[4];
            int mask = 1 << tier;
            for (int o = 0; o + stride <= m.Length; o += stride)
            {
                if (((int)m[o + ftiers] & mask) == 0) continue;
                float x = m[o + fx], y0 = m[o + fy], z = m[o + fz], w = m[o + fw], h = m[o + fh], d = m[o + fd], yaw = m[o + fyaw];
                long key = ((long)Mathf.FloorToInt(x / Cell) << 32) ^ (uint)Mathf.FloorToInt(z / Cell);
                if (!cells.TryGetValue(key, out var mesh)) cells[key] = mesh = new MassMesh();
                MassCount++;
                int kind = (int)m[o + fkind];
                float scheme = m[o + fscheme], layer = m[o + flayer], roof = m[o + froof];
                mesh.Colour = LinearHex(m[o + fcol]);
                mesh.Height = h;
                mesh.Seed = m[o + fseed];
                mesh.Grid = new Vector4(m[o + fbay], m[o + fstorey], m[o + fground], scheme);
                mesh.Win = new Vector4(m[o + fwin], m[o + fsill], m[o + fhead], m[o + flit]);
                var centre = new Vector3(x, y0, z);
                Vector3 At(float lx, float ly, float lz) => centre + Yaw(new Vector3(lx, ly, lz), yaw);
                if (kind == 1)
                {
                    // A pitched roof: ridge along local x at the top, eaves at z = +-depth / 2 (runtime.js gableGeometry).
                    for (int side = -1; side <= 1; side += 2)
                    {
                        corners[0] = At(-w / 2, 0, side * d / 2); corners[1] = At(w / 2, 0, side * d / 2); corners[2] = At(w / 2, h, 0); corners[3] = At(-w / 2, h, 0);
                        float slope = Mathf.Sqrt(h * h + d * d / 4);
                        uv[0] = new Vector2(0, 0); uv[1] = new Vector2(w, 0); uv[2] = new Vector2(w, slope); uv[3] = new Vector2(0, slope);
                        mesh.Face(corners, uv, 4, Yaw(new Vector3(0, d / 2, side * h), yaw), Slope, roof, false);
                        corners[0] = At(side * w / 2, 0, -d / 2); corners[1] = At(side * w / 2, 0, d / 2); corners[2] = At(side * w / 2, h, 0);
                        uv[0] = new Vector2(0, 0); uv[1] = new Vector2(d, 0); uv[2] = new Vector2(d / 2, h);
                        mesh.Face(corners, uv, 3, Yaw(new Vector3(side, 0, 0), yaw), Wall, layer, false);
                    }
                    continue;
                }
                // A box, or a tree clump tapering into a canopy (full width a third of the way up, 0.82 at the foot, 0.42 at the top).
                bool clump = kind == 2;
                float[] levels = clump ? new[] { 0f, 1f / 3f, 1f } : new[] { 0f, 1f };
                float[] scales = clump ? new[] { 0.82f, 1f, 0.42f } : new[] { 1f, 1f };
                for (int fi = 0; fi < 4; fi++)
                {
                    // Sides +x, -x, +z, -z; "right" (n.z, 0, -n.x) as the kit's boxes run their face coordinates.
                    var n = fi == 0 ? Vector3.right : fi == 1 ? Vector3.left : fi == 2 ? Vector3.forward : Vector3.back;
                    var r = new Vector3(n.z, 0, -n.x);
                    float halfN = Mathf.Abs(n.x) * w / 2 + Mathf.Abs(n.z) * d / 2, halfR = Mathf.Abs(r.x) * w / 2 + Mathf.Abs(r.z) * d / 2;
                    for (int band = 0; band + 1 < levels.Length; band++)
                    {
                        float ya = levels[band] * h, yb = levels[band + 1] * h, sa = scales[band], sb = scales[band + 1];
                        corners[0] = At((n * halfN * sa - r * halfR * sa).x, ya, (n * halfN * sa - r * halfR * sa).z);
                        corners[1] = At((n * halfN * sa + r * halfR * sa).x, ya, (n * halfN * sa + r * halfR * sa).z);
                        corners[2] = At((n * halfN * sb + r * halfR * sb).x, yb, (n * halfN * sb + r * halfR * sb).z);
                        corners[3] = At((n * halfN * sb - r * halfR * sb).x, yb, (n * halfN * sb - r * halfR * sb).z);
                        float L = halfR * 2;
                        uv[0] = new Vector2(0, ya); uv[1] = new Vector2(L, ya); uv[2] = new Vector2(L, yb); uv[3] = new Vector2(0, yb);
                        mesh.Face(corners, uv, 4, Yaw(n, yaw), clump ? Clump : Wall, clump ? -1f : layer, !clump);
                    }
                }
                float top = scales[scales.Length - 1];
                corners[0] = At(-w / 2 * top, h, -d / 2 * top); corners[1] = At(w / 2 * top, h, -d / 2 * top);
                corners[2] = At(w / 2 * top, h, d / 2 * top); corners[3] = At(-w / 2 * top, h, d / 2 * top);
                uv[0] = uv[1] = uv[2] = uv[3] = Vector2.zero;
                mesh.Face(corners, uv, 4, Vector3.up, clump ? Clump : Top, clump ? -1f : roof >= 0 ? roof : layer, false);
            }
            foreach (var pair in cells)
            {
                if (pair.Value.Vertices.Count == 0) continue;
                Add($"far masses {pair.Key >> 32},{(int)pair.Key}", pair.Value.ToMesh("far masses"), massMaterial);
            }
        }

        // ---- land, sea, bay and the ground inside the ring ------------------------------------------------------------------

        void BuildLand(FarData.Tier settings)
        {
            var ring = Data.ring;
            if (ring == null || ring.xz == null || ring.xz.Length == 0) return;
            int n = ring.heights.Length;
            float sea = Data.seaLevel;
            var bay = BayRect();
            var positions = new Vector3[n];
            var colours = new Color[n];
            var info = new Vector4[n];
            for (int i = 0; i < n; i++)
            {
                float x = ring.xz[i * 2], z = ring.xz[i * 2 + 1], y = ring.heights[i];
                var c = new Color(ring.colours[i * 3], ring.colours[i * 3 + 1], ring.colours[i * 3 + 2]);
                bool wet = ring.water[i] != 0;
                // The ring's inner rings reach into the imported tiles on the city's far side (inner 689, tiles to 720): under
                // a tile the land sinks below its ground, so the tile's streets win and nothing fights at y 0.
                if (!wet && InNear(x, z)) y = Mathf.Min(y, -0.3f);
                if (!settings.sea && wet)
                {
                    // MINIMAL: the sea painted into the land at sea level, except under the bay, where it stays on the floor
                    // (painted at the bay's level it would fight with the bay's surface in stripes).
                    bool under = x >= bay.x && x <= bay.z && z >= bay.y && z <= bay.w;
                    if (!under || y > sea) y = sea;
                    info[i] = new Vector4(1f, 0f, 0f, 0f);
                }
                positions[i] = KitMesh.Mirror(new Vector3(x, y, z));
                colours[i] = c;
            }
            int segs = ring.segments, rings = ring.rings;
            var land = new List<int>(rings * segs * 6);
            var seaTris = new List<int>();
            for (int r = 0; r < rings; r++)
                for (int s = 0; s < segs; s++)
                {
                    int a = r * segs + s, b = r * segs + (s + 1) % segs, c = a + segs, d = b + segs;
                    // ringGrid's (a b c) and (b d c), turned round for Unity (the mirror flips the winding).
                    land.Add(a); land.Add(c); land.Add(b);
                    land.Add(b); land.Add(c); land.Add(d);
                    if (!settings.sea) continue;
                    AddSeaTriangle(seaTris, ring, bay, a, c, b);
                    AddSeaTriangle(seaTris, ring, bay, b, c, d);
                }
            var mesh = new Mesh { name = "far land", indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(positions);
            mesh.SetColors(colours);
            mesh.SetUVs(0, info);
            mesh.SetTriangles(land, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            Add("far land", mesh, landMaterial);
            if (seaTris.Count == 0) return;
            // The sea: the ring's wet triangles flattened to sea level (runtime.js buildTerrain), less those under the bay mesh.
            var flat = new Vector3[n];
            var open = new Vector4[n];
            var up = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                flat[i] = new Vector3(positions[i].x, sea, positions[i].z);
                open[i] = new Vector4(-1f, 0f, 0f, 0f);
                up[i] = Vector3.up;
            }
            var seaMesh = new Mesh { name = "far sea", indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            seaMesh.SetVertices(flat);
            seaMesh.SetNormals(up);
            seaMesh.SetUVs(0, open);
            seaMesh.SetTriangles(seaTris, 0);
            seaMesh.RecalculateBounds();
            Add("far sea", seaMesh, waterMaterial);
        }

        static void AddSeaTriangle(List<int> tris, FarData.Ring ring, Vector4 bay, int a, int b, int c)
        {
            if (ring.water[a] == 0 && ring.water[b] == 0 && ring.water[c] == 0) return;
            float cx = (ring.xz[a * 2] + ring.xz[b * 2] + ring.xz[c * 2]) / 3f, cz = (ring.xz[a * 2 + 1] + ring.xz[b * 2 + 1] + ring.xz[c * 2 + 1]) / 3f;
            if (cx > bay.x && cx < bay.z && cz > bay.y && cz < bay.w) return;
            tris.Add(a); tris.Add(b); tris.Add(c);
        }

        /// <summary>The bay's bounds (browser frame x0, z0, x1, z1); an empty rectangle without a bay.</summary>
        Vector4 BayRect()
        {
            var bay = Data.bay;
            if (bay == null || bay.xs == null || bay.xs.Length < 2) return new Vector4(1, 1, -1, -1);
            return new Vector4(bay.xs[0], bay.zs[0], bay.xs[bay.xs.Length - 1], bay.zs[bay.zs.Length - 1]);
        }

        void BuildBay()
        {
            var bay = Data.bay;
            if (bay == null || bay.xs == null || bay.xs.Length < 2 || bay.zs.Length < 2) return;
            int nx = bay.xs.Length, nz = bay.zs.Length;
            var positions = new List<Vector3>();
            var info = new List<Vector4>();
            var normals = new List<Vector3>();
            var tris = new List<int>();
            var index = new Dictionary<int, int>();
            int Vertex(int i, int j)
            {
                int key = j * nx + i;
                if (index.TryGetValue(key, out int v)) return v;
                v = positions.Count;
                positions.Add(KitMesh.Mirror(new Vector3(bay.xs[i], bay.level, bay.zs[j])));
                info.Add(new Vector4(bay.depth[key], 0f, 0f, 0f));
                normals.Add(Vector3.up);
                index[key] = v;
                return v;
            }
            for (int j = 0; j + 1 < nz; j++)
                for (int i = 0; i + 1 < nx; i++)
                {
                    if (bay.inside[j * (nx - 1) + i] == 0) continue;
                    int a = Vertex(i, j), b = Vertex(i + 1, j), c = Vertex(i + 1, j + 1), d = Vertex(i, j + 1);
                    // (a b c d) runs counter-clockwise seen from above in the browser frame; mirrored, clockwise: Unity's up face.
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(a); tris.Add(c); tris.Add(d);
                }
            if (tris.Count == 0) return;
            var mesh = new Mesh { name = "far bay", indexFormat = positions.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(positions);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, info);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            Add("far bay", mesh, waterMaterial);
        }

        /// <summary>The quay wall's colour (linear): the bay's sand bed (water/layout.js '#b9a57f'), a little darker.</summary>
        public static readonly Color QuayColour = new Color(0.44f, 0.34f, 0.19f);

        /// <summary>
        /// The quay: where an imported tile meets the bay, a wall from the street down past the water (the browser's ground
        /// plane stops at the city's water holes, StreetKit cuts the tiles' ground the same way), facing the water.
        /// </summary>
        void BuildQuay()
        {
            var p = Data.bay?.points;
            if (p == null || p.Length < 6) return;
            float bottom = Data.bay.level - 1.5f;
            var positions = new List<Vector3>();
            var colours = new List<Color>();
            var normals = new List<Vector3>();
            var info = new List<Vector4>();
            var tris = new List<int>();
            int count = p.Length / 2;
            for (int i = 0; i < count; i++)
            {
                int j = (i + 1) % count;
                float ax = p[i * 2], az = p[i * 2 + 1], bx = p[j * 2], bz = p[j * 2 + 1];
                float len = Mathf.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                if (len < 0.01f) continue;
                float dx = (bx - ax) / len, dz = (bz - az) / len;
                // n: the side of the edge the water is on.
                float nx = dz, nz = -dx;
                if (!InBay((ax + bx) / 2 + nx, (az + bz) / 2 + nz)) { nx = -nx; nz = -nz; }
                var normal = KitMesh.Mirror(new Vector3(nx, 0f, nz));
                int steps = Mathf.CeilToInt(len / 8f);
                for (int k = 0; k < steps; k++)
                {
                    float t0 = len * k / steps, t1 = len * (k + 1) / steps, tm = (t0 + t1) / 2;
                    if (!InNear(ax + dx * tm - nx, az + dz * tm - nz)) continue; // only where a tile's street meets the water
                    int a = positions.Count;
                    positions.Add(KitMesh.Mirror(new Vector3(ax + dx * t0, -0.02f, az + dz * t0)));
                    positions.Add(KitMesh.Mirror(new Vector3(ax + dx * t1, -0.02f, az + dz * t1)));
                    positions.Add(KitMesh.Mirror(new Vector3(ax + dx * t1, bottom, az + dz * t1)));
                    positions.Add(KitMesh.Mirror(new Vector3(ax + dx * t0, bottom, az + dz * t0)));
                    for (int v = 0; v < 4; v++) { colours.Add(QuayColour); normals.Add(normal); info.Add(Vector4.zero); }
                    // Wound so the face looks at the water (Unity: the normal of (b - a) x (c - a) faces the viewer).
                    bool flip = Vector3.Dot(Vector3.Cross(positions[a + 1] - positions[a], positions[a + 2] - positions[a]), normal) < 0f;
                    if (flip) { tris.Add(a); tris.Add(a + 2); tris.Add(a + 1); tris.Add(a); tris.Add(a + 3); tris.Add(a + 2); }
                    else { tris.Add(a); tris.Add(a + 1); tris.Add(a + 2); tris.Add(a); tris.Add(a + 2); tris.Add(a + 3); }
                }
            }
            if (tris.Count == 0) return;
            var mesh = new Mesh { name = "far quay" };
            mesh.SetVertices(positions);
            mesh.SetColors(colours);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, info);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            Add("far quay", mesh, landMaterial);
        }

        /// <summary>
        /// The ground between the imported tiles and the ring's inner square: the square less the tiles and the bay, at the
        /// ring's edge colour (the ring eases into it), on lines through every tile edge and shore corner.
        /// </summary>
        void BuildGround()
        {
            var ring = Data.ring;
            if (ring == null) return;
            float e = ring.inner;
            var xs = new SortedSet<float> { -e, e };
            var zs = new SortedSet<float> { -e, e };
            var near = Data.nearTiles ?? Array.Empty<float>();
            for (int i = 0; i + 3 < near.Length; i += 4)
            {
                xs.Add(Mathf.Clamp(near[i], -e, e)); xs.Add(Mathf.Clamp(near[i + 2], -e, e));
                zs.Add(Mathf.Clamp(near[i + 1], -e, e)); zs.Add(Mathf.Clamp(near[i + 3], -e, e));
            }
            var pts = Data.bay?.points ?? Array.Empty<float>();
            for (int i = 0; i + 1 < pts.Length; i += 2) { xs.Add(Mathf.Clamp(pts[i], -e, e)); zs.Add(Mathf.Clamp(pts[i + 1], -e, e)); }
            var lx = new List<float>(xs);
            var lz = new List<float>(zs);
            var positions = new List<Vector3>();
            var colours = new List<Color>();
            var tris = new List<int>();
            for (int j = 0; j + 1 < lz.Count; j++)
                for (int i = 0; i + 1 < lx.Count; i++)
                {
                    float x0 = lx[i], x1 = lx[i + 1], z0 = lz[j], z1 = lz[j + 1];
                    if (x1 - x0 < 0.01f || z1 - z0 < 0.01f) continue;
                    float cx = (x0 + x1) / 2, cz = (z0 + z1) / 2;
                    if (InNear(cx, cz) || InBay(cx, cz)) continue;
                    int a = positions.Count;
                    positions.Add(KitMesh.Mirror(new Vector3(x0, 0f, z0))); positions.Add(KitMesh.Mirror(new Vector3(x1, 0f, z0)));
                    positions.Add(KitMesh.Mirror(new Vector3(x1, 0f, z1))); positions.Add(KitMesh.Mirror(new Vector3(x0, 0f, z1)));
                    for (int k = 0; k < 4; k++) colours.Add(EdgeColour);
                    tris.Add(a); tris.Add(a + 1); tris.Add(a + 2);
                    tris.Add(a); tris.Add(a + 2); tris.Add(a + 3);
                }
            if (tris.Count == 0) return;
            var mesh = new Mesh { name = "far ground" };
            mesh.SetVertices(positions);
            mesh.SetColors(colours);
            var up = new List<Vector3>(positions.Count);
            for (int i = 0; i < positions.Count; i++) up.Add(Vector3.up);
            mesh.SetNormals(up);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            Add("far ground", mesh, landMaterial);
        }

        /// <summary>True inside an imported tile (browser frame).</summary>
        public bool InNear(float x, float z)
        {
            var near = Data.nearTiles;
            if (near == null) return false;
            for (int i = 0; i + 3 < near.Length; i += 4)
                if (x >= near[i] && x < near[i + 2] && z >= near[i + 1] && z < near[i + 3]) return true;
            return false;
        }

        /// <summary>True inside the bay's shore polygon (browser frame).</summary>
        public bool InBay(float x, float z) => FarData.InPolygon(Data.bay?.points, x, z);

        // ---- night lights ----------------------------------------------------------------------------------------------------

        void BuildLights(int tier, FarData.Tier settings)
        {
            if (!settings.lights || lightMaterial == null) return;
            var points = new List<Vector4>();
            var lf = Data.fields.lights;
            int lx = FarData.Field(lf, "x"), ly = FarData.Field(lf, "y"), lz = FarData.Field(lf, "z"), lt = FarData.Field(lf, "tone");
            var l = Data.lights;
            for (int o = 0; o + lf.Length <= l.Length; o += lf.Length) points.Add(new Vector4(l[o + lx], l[o + ly], l[o + lz], l[o + lt]));
            // The aviation lights on the tall masses this tier keeps (forms.js beaconsOf: 0.6 m over the top).
            var f = Data.fields.masses;
            int stride = f.Length, fx = FarData.Field(f, "x"), fy = FarData.Field(f, "y0"), fz = FarData.Field(f, "z"), fh = FarData.Field(f, "height");
            int ftiers = FarData.Field(f, "tiers"), fflags = FarData.Field(f, "flags");
            var m = Data.masses;
            for (int o = 0; o + stride <= m.Length; o += stride)
                if (((int)m[o + fflags] & 1) != 0 && ((int)m[o + ftiers] & (1 << tier)) != 0)
                    points.Add(new Vector4(m[o + fx], m[o + fy] + m[o + fh] + 0.6f, m[o + fz], 3f));
            if (points.Count == 0) return;
            int count = points.Count * 4;
            var positions = new Vector3[count];
            var corner = new Vector4[count];
            var centre = new Vector4[count];
            var tris = new int[points.Count * 6];
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                var u = KitMesh.Mirror(new Vector3(p.x, p.y, p.z));
                for (int k = 0; k < 4; k++)
                {
                    positions[i * 4 + k] = u;
                    corner[i * 4 + k] = new Vector4(k == 1 || k == 2 ? 1f : -1f, k >= 2 ? 1f : -1f, p.w, 0f);
                    centre[i * 4 + k] = new Vector4(u.x, u.y, u.z, 0f);
                }
                // The corners spread in view space (x right, y up, looking down -z): (-1,-1) (1,-1) (1,1) (-1,1) wound clockwise
                // seen from the camera.
                int a = i * 4;
                tris[i * 6] = a; tris[i * 6 + 1] = a + 3; tris[i * 6 + 2] = a + 2;
                tris[i * 6 + 3] = a; tris[i * 6 + 4] = a + 2; tris[i * 6 + 5] = a + 1;
            }
            var mesh = new Mesh { name = "far lights", indexFormat = count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = positions;
            mesh.SetUVs(0, corner);
            mesh.SetUVs(1, centre);
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            // The quads grow in the vertex stage: pad the bounds so the field is never culled at its edge.
            var b = mesh.bounds;
            b.Expand(200f);
            mesh.bounds = b;
            lightRenderer = Add("far lights", mesh, lightMaterial);
            lightRenderer.enabled = false;
            LightCount = points.Count;
        }

        MeshRenderer Add(string name, Mesh mesh, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = material == massMaterial ? ReflectionProbeUsage.BlendProbes : ReflectionProbeUsage.Off;
            r.allowOcclusionWhenDynamic = false;
            objects.Add(go);
            MeshCount++;
            Vertices += mesh.vertexCount;
            return r;
        }
    }
}
