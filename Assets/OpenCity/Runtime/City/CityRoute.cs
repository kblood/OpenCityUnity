using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenCity.CityData;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OpenCity.City
{
    /// <summary>
    /// Smoke routes over the imported city (SmokeHarness --smoke ROUTE). Each loads CityBoot, streams the tiles and sets up a view:
    ///   city-street   the camera at the player spawn, eye height, looking down the street
    ///   city-topdown  an orthographic top-down view of the district; afterwards a north-up capture at --ppm pixels per metre
    ///                 (+JS x right, +JS z down, like OpenCity's minimap) to SHOT-topdown.png with its rect in SHOT-topdown.json
    ///   city-rebase   a walker driven by real Input System keyboard events (W held) runs east along a downtown street across the
    ///                 768 m rebase line while a chase camera follows; world positions of the walker and of resting Rigidbodies
    ///                 are checked every frame for jumps over 1 mm (exit 8 on a jump or when no rebase happened); writes rebase.json
    /// Load times of every tile go to city.json (Build Settings scenes vs Addressables, plan 3).
    /// </summary>
    public sealed class CityRoute : MonoBehaviour
    {
        public const string BootScene = "CityBoot";
        public int Code;
        public string Problem;

        string route, outDir;
        float ppm = 4f;
        CityManifest manifest;
        CityStreamer streamer;
        FloatingOrigin origin;
        Camera cam;
        Walker walker;
        readonly List<Rigidbody> resting = new List<Rigidbody>();
        readonly List<double[]> restingStart = new List<double[]>();
        double worstWalkerJump, worstRestingDrift, worstShownLag, lastWalkerX, lastWalkerZ;
        int shifts, frames;
        double loadSeconds;
        readonly StringBuilder trace = new StringBuilder("frame,origin_x,engine_x,world_x,world_z,step_m,expected_m\n");

        public static bool Handles(string route) => route != null && route.StartsWith("city-", StringComparison.Ordinal);

        public IEnumerator Prepare(string routeName, string outDirectory, IList<string> argv)
        {
            route = routeName;
            outDir = outDirectory;
            for (int i = 0; i + 1 < argv.Count; i++)
                if (argv[i] == "--ppm" && float.TryParse(argv[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float p) && p > 0) ppm = p;
            foreach (string a in argv)
                if (a.StartsWith("--ppm=", StringComparison.Ordinal) && float.TryParse(a.Substring(6), NumberStyles.Float, CultureInfo.InvariantCulture, out float p2) && p2 > 0) ppm = p2;

            manifest = CityManifest.Load();
            if (manifest == null) { Fail(9, "no CityManifest in the build (run Ci.ImportCity before the build)"); yield break; }
            // These routes measure the importer's own tiles (the minimap overlay, rebase steps): no look dressing.
            CityDressing.Suppressed = true;
            var load = SceneManager.LoadSceneAsync(BootScene, LoadSceneMode.Single);
            if (load == null) { Fail(9, $"scene {BootScene} is not in the build"); yield break; }
            while (!load.isDone) yield return null;
            streamer = FindAnyObjectByType<CityStreamer>();
            origin = FindAnyObjectByType<FloatingOrigin>();
            cam = Camera.main;
            if (streamer == null || origin == null || cam == null) { Fail(9, "CityBoot lacks its CityStreamer, FloatingOrigin or main camera"); yield break; }
            streamer.streamInUpdate = false;
            var started = Time.realtimeSinceStartupAsDouble;
            yield return streamer.LoadAll();
            loadSeconds = Time.realtimeSinceStartupAsDouble - started;
            Physics.SyncTransforms();

            switch (route)
            {
                case "city-street": Street(); break;
                case "city-topdown": TopDown(cam, full: false); break;
                case "city-rebase": Rebase(); break;
                default: Fail(2, $"unknown city route {route} (city-street, city-topdown, city-rebase)"); break;
            }
        }

        void Fail(int code, string problem)
        {
            if (Code != 0) return;
            Code = code;
            Problem = problem;
        }

        Vector3 Engine(double jsX, double y, double jsZ) => origin.ToEngine(-jsX, y, jsZ);

        void Street()
        {
            cam.transform.position = Engine(manifest.spawnX, manifest.spawnY + 1.7, manifest.spawnZ);
            cam.transform.rotation = Quaternion.Euler(3f, CityPlacement.YawDegrees(manifest.spawnYaw), 0f);
        }

        Rect2 CoreRect()
        {
            var core = manifest.tiles.Where(t => !t.context).ToList();
            return new Rect2(core.Min(t => t.minX), core.Min(t => t.minZ), core.Max(t => t.maxX), core.Max(t => t.maxZ));
        }

        /// <summary>
        /// Orthographic, straight down, north (+JS z) at the bottom like the minimap: Euler(90, 180, 0) puts Unity -x (JS +x) to
        /// the right and Unity -z (JS -z) up. The sun goes overhead so shadows stay under the buildings, and fog is off.
        /// </summary>
        void TopDown(Camera c, bool full)
        {
            var r = CoreRect();
            c.orthographic = true;
            c.orthographicSize = (float)(r.Depth / 2);
            c.transform.position = Engine(r.CentreX, 600, r.CentreZ);
            c.transform.rotation = Quaternion.Euler(90f, 180f, 0f);
            c.nearClipPlane = 1f;
            c.farClipPlane = 1200f;
            if (!full) c.aspect = (float)(r.Width / r.Depth);
            RenderSettings.fog = false;
            var sun = RenderSettings.sun;
            if (sun != null) sun.transform.rotation = Quaternion.Euler(89.5f, 0f, 0f);
        }

        void Rebase()
        {
            // Downtown street u2 runs along JS x at z 252.679; start 28 m short of the rebase line (half a 768 m cell plus 64 m: |Unity x| > 448).
            var street = new { z = 252.679 - 3.0, x0 = 420.0 };
            // Placed before the Rigidbody exists: an interpolated body added at the origin writes its (origin) pose back over a
            // later transform change on any frame that renders before the next physics step.
            var go = new GameObject("Walker");
            go.transform.SetPositionAndRotation(Engine(street.x0, 0.05, street.z), Quaternion.Euler(0f, CityPlacement.YawDegrees(Math.PI / 2), 0f)); // JS yaw pi/2 faces +JS x
            var capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = 1.8f;
            capsule.radius = 0.35f;
            capsule.center = new Vector3(0f, 0.9f, 0f);
            // Frictionless, so physics moves the body by exactly its velocity and any step error is the origin's.
            capsule.sharedMaterial = new PhysicsMaterial("Walker") { dynamicFriction = 0f, staticFriction = 0f, frictionCombine = PhysicsMaterialCombine.Minimum, bounciness = 0f };
            var rb = go.AddComponent<Rigidbody>();
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.constraints = RigidbodyConstraints.FreezeRotation;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.position = go.transform.position;
            rb.rotation = go.transform.rotation;
            // The walker's body, visible to the chase camera (no collider of its own: the capsule above is the physics shape).
            var look = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            look.name = "Walker body";
            DestroyImmediate(look.GetComponent<Collider>());
            look.transform.SetParent(go.transform, false);
            look.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            look.transform.localScale = new Vector3(0.7f, 0.9f, 0.7f);
            look.GetComponent<Renderer>().sharedMaterial = Lit("Walker", new Color(0.12f, 0.35f, 0.75f));
            walker = go.AddComponent<Walker>();
            walker.speed = 24f;
            origin.focus = go.transform;
            streamer.focus = go.transform;
            streamer.streamInUpdate = true;

            // Resting bodies on the road near the line: they must not move in world space when the origin jumps.
            for (int k = 0; k < 3; k++)
            {
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.name = $"Resting {k}";
                box.transform.position = Engine(500 + k * 12, 0.6, street.z + 5.5);
                box.GetComponent<Renderer>().sharedMaterial = Lit("Resting", new Color(0.85f, 0.45f, 0.1f));
                var b = box.AddComponent<Rigidbody>();
                b.mass = 50f;
                resting.Add(b);
            }
            var chase = cam.gameObject.AddComponent<ChaseCamera>();
            chase.target = go.transform;
            origin.Shifted += _ => shifts++;
            lastWalkerX = double.NaN;
        }

        /// <summary>
        /// A URP Lit material made at runtime. Primitives come with the built-in default material, which URP players draw
        /// magenta; URP Lit is in every build because the imported city materials use it.
        /// </summary>
        static Material Lit(string name, Color colour)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) return null;
            var m = new Material(shader) { name = name };
            m.SetColor("_BaseColor", colour);
            return m;
        }

        /// <summary>Called by the harness when measuring starts: the walker gets its key.</summary>
        public void BeginMeasure()
        {
            if (walker == null) return;
            foreach (var b in resting) restingStart.Add(new[] { b.position.x + origin.OriginX, b.position.y, b.position.z + origin.OriginZ });
            walker.Press(true);
        }

        void LateUpdate()
        {
            if (walker == null || !walker.Pressed) return;
            // FloatingOrigin shifts in FixedUpdate, moving body poses and the origin together, so engine + origin read here is
            // continuous across a shift; any step that differs from what physics was asked to move is the origin's doing.
            var rb = walker.Body;
            double wx = rb.position.x + origin.OriginX, wz = rb.position.z + origin.OriginZ;
            // The rendered (interpolated) transform trails the physics pose by 0..one fixed step of travel; a rebase artefact
            // on an interpolated body lands outside that window.
            var shown = walker.transform.position;
            double lag = Math.Sqrt((rb.position.x - shown.x) * (rb.position.x - shown.x) + (rb.position.z - shown.z) * (rb.position.z - shown.z));
            double window = walker.speed * Time.fixedDeltaTime;
            worstShownLag = Math.Max(worstShownLag, Math.Max(0, lag - window));
            if (!double.IsNaN(lastWalkerX))
            {
                double step = Math.Sqrt((wx - lastWalkerX) * (wx - lastWalkerX) + (wz - lastWalkerZ) * (wz - lastWalkerZ));
                double expected = walker.StepThisFrame;
                worstWalkerJump = Math.Max(worstWalkerJump, Math.Abs(step - expected));
                trace.Append(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2:0.0000},{3:0.0000},{4:0.0000},{5:0.000000},{6:0.000000}\n", frames, origin.OriginX, rb.position.x, wx, wz, step, expected));
            }
            lastWalkerX = wx;
            lastWalkerZ = wz;
            walker.StepThisFrame = 0;
            for (int k = 0; k < restingStart.Count; k++)
            {
                var p = resting[k].position;
                double dx = p.x + origin.OriginX - restingStart[k][0], dz = p.z + origin.OriginZ - restingStart[k][2];
                worstRestingDrift = Math.Max(worstRestingDrift, Math.Sqrt(dx * dx + dz * dz));
            }
            frames++;
        }

        /// <summary>After the harness's own screenshot: route captures and records; may set <see cref="Code"/>.</summary>
        public IEnumerator Finish(string shot)
        {
            var times = streamer != null ? streamer.LoadTimes : new List<(string key, double ms)>();
            var sb = new StringBuilder("{\"schema\":\"opencity-unity-city-route/1\"");
            sb.Append($",\"route\":\"{route}\",\"exportSha256\":\"{manifest?.exportSha256}\",\"tiles\":{manifest?.tiles.Count ?? 0}");
            sb.Append(string.Format(CultureInfo.InvariantCulture, ",\"loadAllSeconds\":{0:0.000}", loadSeconds));
            sb.Append(",\"tileLoadMs\":{");
            sb.Append(string.Join(",", times.Select(t => string.Format(CultureInfo.InvariantCulture, "\"{0}\":{1:0.0}", t.key, t.ms))));
            sb.Append('}');
            if (times.Count > 0)
            {
                var ms = times.Select(t => t.ms).OrderBy(x => x).ToList();
                sb.Append(string.Format(CultureInfo.InvariantCulture, ",\"tileLoadMsP50\":{0:0.0},\"tileLoadMsMax\":{1:0.0}", ms[ms.Count / 2], ms[ms.Count - 1]));
            }

            if (route == "city-topdown")
            {
                yield return new WaitForEndOfFrame();
                string png = null;
                try { png = CaptureTopDown(shot); }
                catch (Exception e) { Fail(1, $"top-down capture failed: {e.Message}"); }
                var r = CoreRect();
                sb.Append(string.Format(CultureInfo.InvariantCulture, ",\"topdown\":{{\"png\":\"{0}\",\"rect\":[{1},{2},{3},{4}],\"ppm\":{5},\"axes\":{{\"right\":\"+x\",\"down\":\"+z\"}}}}",
                    png, r.MinX, r.MinZ, r.MaxX, r.MaxZ, ppm));
            }
            if (route == "city-rebase")
            {
                walker?.Press(false);
                double travelled = walker != null ? walker.Travelled : 0;
                sb.Append(string.Format(CultureInfo.InvariantCulture,
                    ",\"rebase\":{{\"shifts\":{0},\"originX\":{1},\"originZ\":{2},\"frames\":{3},\"travelledM\":{4:0.000},\"worstWalkerJumpMm\":{5:0.0000},\"worstRestingDriftMm\":{6:0.0000},\"worstShownLagOutsideStepMm\":{7:0.0000},\"inputKeyboard\":{8}}}",
                    shifts, origin.OriginX, origin.OriginZ, frames, travelled, worstWalkerJump * 1000, worstRestingDrift * 1000, worstShownLag * 1000, Keyboard.current != null ? "true" : "false"));
                File.WriteAllText(Path.Combine(outDir, "rebase-trace.csv"), trace.ToString());
                if (shifts < 1) Fail(8, $"the walker crossed no rebase line (travelled {travelled:0.0} m)");
                else if (worstWalkerJump > 0.001) Fail(8, $"walker position jumped {worstWalkerJump * 1000:0.000} mm in a frame");
                else if (worstRestingDrift > 0.001) Fail(8, $"a resting Rigidbody moved {worstRestingDrift * 1000:0.000} mm in world space");
                else if (worstShownLag > 0.001) Fail(8, $"the walker's interpolated transform left its lag window by {worstShownLag * 1000:0.000} mm");
            }
            sb.Append(",\"ok\":").Append(Code == 0 ? "true" : "false");
            sb.Append(",\"problem\":").Append(Problem == null ? "null" : "\"" + Problem.Replace("\"", "'") + "\"");
            sb.Append("}\n");
            File.WriteAllText(Path.Combine(outDir, "city.json"), sb.ToString());
        }

        string CaptureTopDown(string shot)
        {
            var r = CoreRect();
            int w = Mathf.RoundToInt((float)(r.Width * ppm)), h = Mathf.RoundToInt((float)(r.Depth * ppm));
            var go = new GameObject("TopDownCapture");
            var c = go.AddComponent<Camera>();
            c.CopyFrom(cam);
            TopDown(c, full: true);
            c.aspect = w / (float)h;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
            var previous = RenderTexture.active;
            try
            {
                var request = new RenderPipeline.StandardRequest { destination = rt };
                if (RenderPipeline.SupportsRenderRequest(c, request)) RenderPipeline.SubmitRenderRequest(c, request);
                else { c.targetTexture = rt; c.Render(); c.targetTexture = null; }
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply(false);
                string name = shot + "-topdown.png";
                File.WriteAllBytes(Path.Combine(outDir, name), tex.EncodeToPNG());
                Destroy(tex);
                return name;
            }
            finally
            {
                RenderTexture.active = previous;
                rt.Release();
                Destroy(rt);
                Destroy(go);
            }
        }
    }
}
