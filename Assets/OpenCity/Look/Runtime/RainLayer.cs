using GameSystems.Weather;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Look
{
    /// <summary>
    /// The browser's rain streaks (GameSystems extensions/weather/three-precip.js, drawn by SG_Rain): a fixed set of thin
    /// camera-facing quads that the vertex shader drops through a 38 x 26 x 38 m box round the camera, wrapping each streak
    /// back to the top, leaning with the wind and the camera's own motion. Nothing moves on the CPU: one draw a frame, a few
    /// globals set once a frame. The streak count is the weather kit's budget for the tier (WeatherBudget.ForTier: none on
    /// MINIMAL, 520 on LOW, 1100 on MEDIUM, 2000 on HIGH), scaled by the rain's intensity as the browser does.
    /// </summary>
    public sealed class RainLayer
    {
        /// <summary>The box the streaks fall through, centred <see cref="Lift"/> above the camera (three-precip.js VOLUME).</summary>
        public static readonly Vector3 Volume = new Vector3(38f, 26f, 38f);
        public const float Lift = 6.5f, Fall = 11f, Streak = 1.1f, Width = 0.03f;
        /// <summary>The browser's rain colour (#c4d4e2), linear.</summary>
        public static readonly Color Colour = new Color(0.552f, 0.658f, 0.761f);
        /// <summary>The streaks' brightness against the browser's frames (0.6: its downtown street at night); a smoke may override it (--rain-gain).</summary>
        public static float Gain = 0.6f;

        static readonly int RainId = Shader.PropertyToID("_OC_Rain"), CentreId = Shader.PropertyToID("_OC_RainCentre"),
            DirId = Shader.PropertyToID("_OC_RainDir"), VelId = Shader.PropertyToID("_OC_RainVel"), ColourId = Shader.PropertyToID("_OC_RainColour");

        readonly Transform root;
        readonly MeshFilter filter;
        readonly MeshRenderer renderer;
        int capacity = -1;
        Vector3 lastCam;
        bool haveLast;

        /// <summary>The streaks drawn in the last frame (0 when the renderer is off).</summary>
        public int Drawn { get; private set; }

        public RainLayer(Material material, Transform parent)
        {
            var go = new GameObject("rain");
            go.transform.SetParent(parent, false);
            filter = go.AddComponent<MeshFilter>();
            renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            renderer.allowOcclusionWhenDynamic = false;
            renderer.enabled = false;
            root = go.transform;
        }

        /// <summary>The streaks the browser draws for a tier's budget and a rain intensity: budget x min(1, rain / 0.9)^0.85.</summary>
        public static int Count(int budget, float rain) =>
            rain <= 0.001f || budget <= 0 ? 0 : Mathf.Min(budget, Mathf.RoundToInt(budget * Mathf.Pow(Mathf.Min(1f, rain / 0.9f), 0.85f)));

        /// <summary>Once a frame, after the weather stepped: the count, the fall and the light the streaks take.</summary>
        public void Update(Camera camera, int tier, float night, WeatherSystem weather, float time, float deltaTime)
        {
            int budget = WeatherBudget.ForTier(WeatherBudget.Tiers[Mathf.Clamp(tier, 0, WeatherBudget.Tiers.Length - 1)]).Rain;
            float rain = weather != null ? (float)weather.RainIntensity : 0f;
            int count = Count(budget, rain);
            Drawn = camera != null ? count : 0;
            bool on = Drawn > 0;
            if (renderer.enabled != on) renderer.enabled = on;
            if (!on) { haveLast = false; return; }
            if (budget != capacity) { capacity = budget; filter.sharedMesh = Build(capacity); }

            var cam = camera.transform.position;
            // The camera's motion leans the streaks (the browser takes 0.55 of it); a floating-origin shift or a cut is not motion.
            var camVel = Vector3.zero;
            if (haveLast && deltaTime > 1e-4f)
            {
                camVel = (cam - lastCam) / deltaTime;
                if (camVel.magnitude > 60f) camVel = Vector3.zero;
            }
            lastCam = cam;
            haveLast = true;
            root.SetPositionAndRotation(cam, Quaternion.identity);

            // The browser's wind is in its own frame: x is mirrored in Unity's.
            var vel = new Vector3((float)-weather.WindX * 0.5f, -Fall, (float)weather.WindZ * 0.5f);
            var dir = vel - camVel * 0.55f;
            dir.y = Mathf.Min(dir.y, -Fall * 0.6f);
            dir.Normalize();
            float light = Mathf.Clamp(0.22f + 0.78f * (1f - night), 0.04f, 1f);
            float alpha = (0.5f + 0.4f * rain) * (0.55f + 0.45f * light);
            float pixel = 2f * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, camera.pixelHeight);
            Shader.SetGlobalVector(RainId, new Vector4((float)count / capacity, time % 3600f, alpha, pixel));
            Shader.SetGlobalVector(CentreId, cam + new Vector3(0f, Lift, 0f));
            Shader.SetGlobalVector(DirId, new Vector4(dir.x, dir.y, dir.z, Streak * (0.8f + 0.4f * rain)));
            Shader.SetGlobalVector(VelId, new Vector4(vel.x, vel.y, vel.z, Width));
            // Linear colour as a vector (SetGlobalColor would linearise it again).
            var colour = Colour * ((0.25f + 0.75f * light) * Gain);
            Shader.SetGlobalVector(ColourId, new Vector4(colour.r, colour.g, colour.b, 1f));
        }

        /// <summary>
        /// The streak quads: uv0 the corner (x across -0.5..0.5, y along 0 head .. 1 tail, z the streak's index share, which
        /// SG_Rain compares with the drawn share), uv1 four seeds 0..1 (the place in the box and the streak's own size and speed).
        /// The mesh stays round the camera's transform, so its bounds are the box.
        /// </summary>
        public static Mesh Build(int capacity)
        {
            var rng = new System.Random(1704);
            var verts = new Vector3[capacity * 4];
            var corner = new Vector4[capacity * 4];
            var seed = new Vector4[capacity * 4];
            var tris = new int[capacity * 6];
            for (int i = 0; i < capacity; i++)
            {
                var s = new Vector4((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble());
                float share = (float)i / capacity;
                for (int c = 0; c < 4; c++)
                {
                    int v = i * 4 + c;
                    corner[v] = new Vector4((c & 1) == 0 ? -0.5f : 0.5f, c < 2 ? 0f : 1f, share, 0f);
                    seed[v] = s;
                }
                int t = i * 6, b = i * 4;
                tris[t] = b; tris[t + 1] = b + 2; tris[t + 2] = b + 1;
                tris[t + 3] = b + 1; tris[t + 4] = b + 2; tris[t + 5] = b + 3;
            }
            var mesh = new Mesh { name = "rain streaks" };
            mesh.indexFormat = capacity * 4 > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.vertices = verts;
            mesh.SetUVs(0, corner);
            mesh.SetUVs(1, seed);
            mesh.triangles = tris;
            mesh.bounds = new Bounds(new Vector3(0f, Lift, 0f), Volume + Vector3.one * (2f * Streak * 1.5f));
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
