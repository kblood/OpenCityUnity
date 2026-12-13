using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GameSystems.Traffic;
using OpenCity.City;
using OpenCity.Look;
using OpenCity.Smoke;
using OpenCity.Tiers;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OpenCity.Traffic
{
    /// <summary>
    /// Smoke route traffic-look: every traffic car and every lamp close up, in the dressed city, on the running tier. No car drives; one
    /// stands on the signalled junction nearest the spawn and turns before the camera, which looks with the sun. --parts picks the work:
    ///   cars   each model at both levels of detail from the front, rear, left, right and above and two raised quarters
    ///          (TIER-MODEL-LOD-VIEW.png), the car filling the frame, so a lost panel shows. Looked at by a person: the automatic check of
    ///          the panels is CarCoverage (dotnet and EditMode tests).
    ///   lamps  the colours on the screen: each model's tail lamps with the brakes off and on, and a sunlit and a shaded signal face with
    ///          red, amber, green and the left arrow lit, from 4 m and from 25 m. The pixels are read back and held to
    ///          <see cref="LampRules"/>; exit 7 when a lamp has the wrong hue, is washed out or does not stand out from the unlit ones.
    ///   cost   --cost-dir FOLDER holds another set of car files (a build before): a parked fleet of the tier's car budget, and one of four
    ///          times that, is drawn with the shipped and the other meshes in turn (--cost-pairs blocks, A B B A), and the GPU, main and
    ///          render thread times of the two sets are compared within one run.
    /// --night F --hour H as the look route. --cars-dir FOLDER shows the files in FOLDER instead of the shipped ones (a before shot; its
    /// lamps are not held to the rules). All numbers go to traffic-look.json.
    /// </summary>
    public static class CarLookRoute
    {
        const float Fov = 35f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => SmokeRoutes.Register("traffic-look", Run);

        /// <summary>What a lamp must look like on the screen: a hue window in degrees (it may wrap through 0), a least saturation and a least
        /// value (the brightest of r, g, b), both 0 to 1.</summary>
        public struct LampRule
        {
            public string Lamp;
            public float HueFrom, HueTo, Saturation, Value;

            public string Check(Color32 seen)
            {
                Color.RGBToHSV(seen, out float h, out float s, out float v);
                h *= 360f;
                bool hue = HueFrom <= HueTo ? h >= HueFrom && h <= HueTo : h >= HueFrom || h <= HueTo;
                if (hue && s >= Saturation && v >= Value) return null;
                return FormattableString.Invariant($"{Lamp} lamp shows #{seen.r:x2}{seen.g:x2}{seen.b:x2} (hue {h:0}, saturation {s:0.00}, value {v:0.00}); expected hue {HueFrom:0}-{HueTo:0}, saturation {Saturation:0.00}, value {Value:0.00}");
            }
        }

        public static readonly LampRule[] LampRules =
        {
            new LampRule { Lamp = "red", HueFrom = 345, HueTo = 15, Saturation = 0.65f, Value = 0.75f },
            new LampRule { Lamp = "amber", HueFrom = 28, HueTo = 50, Saturation = 0.65f, Value = 0.75f },
            new LampRule { Lamp = "green", HueFrom = 110, HueTo = 165, Saturation = 0.5f, Value = 0.65f },
            new LampRule { Lamp = "left", HueFrom = 60, HueTo = 90, Saturation = 0.5f, Value = 0.65f },
            new LampRule { Lamp = "brake", HueFrom = 345, HueTo = 18, Saturation = 0.65f, Value = 0.8f },
            new LampRule { Lamp = "tail", HueFrom = 345, HueTo = 15, Saturation = 0.65f, Value = 0.4f },
        };
        static LampRule Rule(string lamp) => LampRules.First(r => r.Lamp == lamp);

        /// <summary>The six car files as meshes, shipped (Resources) or from a folder.</summary>
        sealed class CarSet
        {
            public readonly CarMeshData[,] Data = new CarMeshData[CarCatalog.Models.Length, 2];
            public readonly Mesh[,] Mesh = new Mesh[CarCatalog.Models.Length, 2];

            public static CarSet Load(string folder)
            {
                var set = new CarSet();
                for (int m = 0; m < CarCatalog.Models.Length; m++)
                    for (int lod = 0; lod < 2; lod++)
                    {
                        string name = TrafficMeshes.FileName(m, lod);
                        byte[] bytes = string.IsNullOrEmpty(folder) ? Resources.Load<TextAsset>(TrafficMeshes.CarFolder + name).bytes : File.ReadAllBytes(Path.Combine(folder, name + ".bytes"));
                        set.Data[m, lod] = CarMeshData.Parse(bytes);
                        set.Mesh[m, lod] = TrafficMeshes.Build(set.Data[m, lod], name);
                    }
                return set;
            }
        }

        static string F(double v) => double.IsNaN(v) ? "null" : v.ToString("0.####", CultureInfo.InvariantCulture);
        static string Hex(Color32 c) => $"#{c.r:x2}{c.g:x2}{c.b:x2}";
        static float Num(SmokeRouteContext ctx, string name, float fallback) => float.TryParse(ctx.Option(name), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

        static Quality CurrentQuality()
        {
            switch (QualityTiers.Current.ToUpperInvariant())
            {
                case "HIGH": return Quality.High;
                case "MEDIUM": return Quality.Medium;
                case "LOW": return Quality.Low;
                default: return Quality.Minimal;
            }
        }

        static GameObject NewCar(Transform parent)
        {
            var go = new GameObject("Car");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>();
            var r = go.AddComponent<MeshRenderer>(); // as TrafficRunner draws them
            r.sharedMaterial = TrafficMeshes.CarMaterial;
            r.shadowCastingMode = ShadowCastingMode.On;
            r.receiveShadows = true;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return go;
        }

        static IEnumerator Run(SmokeRouteContext ctx)
        {
            LaneGraph graph;
            try { graph = TrafficRoute.LoadGraph(); }
            catch (Exception e) { ctx.Fail(9, "city-graph.json: " + e.Message); yield break; }
            var load = SceneManager.LoadSceneAsync(CityRoute.BootScene, LoadSceneMode.Single);
            if (load == null) { ctx.Fail(9, $"scene {CityRoute.BootScene} is not in the build"); yield break; }
            while (!load.isDone) yield return null;
            var streamer = UnityEngine.Object.FindAnyObjectByType<CityStreamer>();
            var origin = UnityEngine.Object.FindAnyObjectByType<FloatingOrigin>();
            var look = UnityEngine.Object.FindAnyObjectByType<CityLook>();
            var cam = Camera.main;
            if (streamer == null || origin == null || cam == null || look == null) { ctx.Fail(9, "CityBoot lacks its CityStreamer, FloatingOrigin, CityLook or main camera"); yield break; }
            look.Night = Num(ctx, "night", 0);
            look.ClockHour = Num(ctx, "hour", look.Night >= 0.5f ? 0 : 12);
            if (!look.Init()) { ctx.Fail(1, "look init failed: " + look.Problem); yield break; }
            streamer.streamInUpdate = false;
            var loading = streamer.LoadAll();
            while (loading.MoveNext()) yield return loading.Current;
            look.DressPending();
            look.Apply();

            var manifest = CityManifest.Load();
            var junction = CityLaneGraph.NearestSignal(graph, manifest.spawnX, manifest.spawnZ);
            if (junction == null) { ctx.Fail(8, "the lane graph has no signalled junction"); yield break; }
            ctx.Note("look.junction", junction.Id);
            string partList = ctx.Option("parts");
            var parts = (string.IsNullOrEmpty(partList) ? "cars,lamps" : partList).Split(',');
            string carsDir = ctx.Option("cars-dir"), tier = QualityTiers.Current.ToLowerInvariant();
            bool night = look.Night >= 0.5f;
            CarSet cars;
            try { cars = CarSet.Load(carsDir); }
            catch (Exception e) { ctx.Fail(9, "car meshes: " + e.Message); yield break; }

            cam.fieldOfView = Fov;
            Vector3 centre = origin.ToEngine(-junction.X, 0, junction.Z);
            cam.transform.SetPositionAndRotation(centre + Vector3.up * 3f, Quaternion.identity);
            yield return null;
            centre = origin.ToEngine(-junction.X, 0, junction.Z);
            var root = new GameObject("Traffic look").transform;
            var signals = new SignalHeads();
            signals.Build(graph, null, root);

            // the camera looks the way the sunlight travels, turned by 30 degrees so the car keeps some modelling
            var sun = RenderSettings.sun;
            Vector3 light = sun != null ? sun.transform.forward : new Vector3(0.4f, -0.8f, 0.4f);
            light.y = 0f;
            Vector3 ahead = Quaternion.Euler(0f, 30f, 0f) * (light.sqrMagnitude > 1e-4f ? light.normalized : Vector3.forward);
            var report = new StringBuilder("{\"tier\":\"" + QualityTiers.Current + "\",\"night\":" + F(look.Night) + ",\"hour\":" + F(look.ClockHour) + ",\"cars\":\"" + (string.IsNullOrEmpty(carsDir) ? "shipped" : "folder") + "\"");
            var problems = new List<string>();
            var lampRows = new List<string>();

            IEnumerator Settle(int frames) { for (int i = 0; i < frames; i++) yield return null; }
            bool Shot(string name)
            {
                var shot = ctx.Shot($"{tier}{(night ? "-night" : "")}-{name}");
                if (shot.Problem != null) ctx.Fail(1, $"shot {name}: {shot.Problem}");
                return shot.Problem == null;
            }
            // the median colour on the screen at world points; null when fewer than 3 are in view
            Color32? Read(Texture2D frame, IEnumerable<Vector3> points)
            {
                var r = new List<byte>(); var g = new List<byte>(); var b = new List<byte>();
                foreach (var p in points)
                {
                    Vector3 v = cam.WorldToViewportPoint(p);
                    if (v.z <= 0f || v.x < 0f || v.x >= 1f || v.y < 0f || v.y >= 1f) continue;
                    Color32 c = frame.GetPixel((int)(v.x * frame.width), (int)(v.y * frame.height));
                    r.Add(c.r); g.Add(c.g); b.Add(c.b);
                }
                if (r.Count < 3) return null;
                r.Sort(); g.Sort(); b.Sort();
                return new Color32(r[r.Count / 2], g[g.Count / 2], b[b.Count / 2], 255);
            }
            void Judge(string lamp, string where, Color32? lit, Color32? unlit)
            {
                string row = "{\"lamp\":\"" + lamp + "\",\"where\":\"" + where + "\",\"lit\":\"" + (lit.HasValue ? Hex(lit.Value) : "-") + "\",\"unlit\":\"" + (unlit.HasValue ? Hex(unlit.Value) : "-") + "\"";
                string wrong = lit.HasValue ? Rule(lamp).Check(lit.Value) : lamp + " lamp is not in view";
                if (wrong == null && unlit.HasValue)
                {
                    // clearly lit: the brightest channel at least twice the unlit lamp's
                    int on = Mathf.Max(lit.Value.r, lit.Value.g, lit.Value.b), off = Mathf.Max(unlit.Value.r, unlit.Value.g, unlit.Value.b);
                    if (on < 2 * off) wrong = $"{lamp} lamp is {Hex(lit.Value)} lit and {Hex(unlit.Value)} unlit: it does not stand out";
                }
                lampRows.Add(row + ",\"ok\":" + (wrong == null ? "true" : "false") + "}");
                if (wrong != null) problems.Add($"{where}: {wrong}");
            }

            var carGo = NewCar(root);
            var carRenderer = carGo.GetComponent<MeshRenderer>();
            const int paint = 4; // the palest paint: holes, seams and dark faces show best
            void Stand(int model, int lod, string view)
            {
                var mesh = cars.Mesh[model, lod];
                carGo.GetComponent<MeshFilter>().sharedMesh = mesh;
                Vector3 side = Vector3.Cross(ahead, Vector3.up), half = mesh.bounds.extents, middle = mesh.bounds.center;
                Vector3 forward; float across, deep, eye = 1.15f;
                switch (view)
                {
                    case "front": forward = -ahead; across = half.x; deep = half.z; break;
                    case "rear": case "brake": forward = ahead; across = half.x; deep = half.z; break;
                    case "left": forward = side; across = half.z; deep = half.x; break;
                    case "right": forward = -side; across = half.z; deep = half.x; break;
                    case "above": forward = side; across = half.z; deep = half.y; break;
                    case "front-quarter": forward = Quaternion.Euler(0f, 35f, 0f) * -ahead; across = half.x * 0.82f + half.z * 0.57f; deep = half.z; eye = 2.1f; break;
                    default: forward = Quaternion.Euler(0f, 35f, 0f) * ahead; across = half.x * 0.82f + half.z * 0.57f; deep = half.z; eye = 2.1f; break;
                }
                var turn = Quaternion.LookRotation(forward, Vector3.up);
                carGo.transform.SetPositionAndRotation(centre - turn * new Vector3(middle.x, 0f, middle.z), turn);
                float tan = Mathf.Tan(Fov * 0.5f * Mathf.Deg2Rad), tall = view == "above" ? half.x : half.y;
                float distance = deep + Mathf.Max(across * 1.12f / (tan * cam.aspect), tall * 1.3f / tan);
                Vector3 target = centre + Vector3.up * middle.y;
                if (view == "above") cam.transform.SetPositionAndRotation(target + Vector3.up * distance, Quaternion.LookRotation(Vector3.down, ahead));
                else
                {
                    Vector3 from = target - ahead * distance + Vector3.up * (eye - middle.y);
                    cam.transform.SetPositionAndRotation(from, Quaternion.LookRotation(target - from, Vector3.up));
                }
            }
            // points on the tail lamps that face the rear, in world space as the car stands
            List<Vector3> TailPoints(int model, int lod)
            {
                var d = cars.Data[model, lod];
                var points = new List<Vector3>();
                for (int t = 0; t + 2 < d.Index.Length; t += 3)
                {
                    if (d.Part[d.Index[t]] != 4) continue;
                    Vector3 P(int k) => new Vector3(-d.Position[d.Index[t + k] * 3], d.Position[d.Index[t + k] * 3 + 1], d.Position[d.Index[t + k] * 3 + 2]);
                    Vector3 a = P(0), b = P(1), c = P(2), face = Vector3.Cross(c - a, b - a);
                    if (face.magnitude * 0.5f < 2e-4f || face.normalized.z > -0.6f) continue; // under 2 cm2, or not facing the rear
                    points.Add(carGo.transform.TransformPoint((a + b + c) / 3f));
                    points.Add(carGo.transform.TransformPoint(a * 0.5f + (b + c) * 0.25f));
                }
                return points;
            }

            bool inspect = parts.Contains("cars"), lamps = parts.Contains("lamps");
            string[] views = inspect ? new[] { "front", "rear", "left", "right", "above", "front-quarter", "rear-quarter" } : lamps ? new[] { "rear" } : new string[0];
            for (int model = 0; model < CarCatalog.Models.Length; model++)
                for (int lod = 0; lod < 2; lod++)
                    foreach (string view in views)
                    {
                        string name = CarCatalog.Models[model] + (lod == 0 ? "-near-" : "-far-");
                        carRenderer.SetShaderUserValue(CarCatalog.Pack(paint, 8, false));
                        Stand(model, lod, view);
                        yield return Settle(30);
                        yield return new WaitForEndOfFrame();
                        if (!Shot(name + view)) yield break;
                        if (view != "rear" || !lamps) continue;
                        var at = TailPoints(model, lod);
                        Color32? off = null, on = null;
                        var frame = SmokeHarness.CaptureFrame(out _);
                        if (frame != null) { off = Read(frame, at); UnityEngine.Object.Destroy(frame); }
                        carRenderer.SetShaderUserValue(CarCatalog.Pack(paint, 8, true));
                        yield return Settle(30);
                        yield return new WaitForEndOfFrame();
                        if (!Shot(name + "brake")) yield break;
                        frame = SmokeHarness.CaptureFrame(out _);
                        if (frame != null) { on = Read(frame, at); UnityEngine.Object.Destroy(frame); }
                        if (night) Judge("tail", name + "rear", off, null);
                        Judge("brake", name + "rear", on, night ? null : off);
                    }
            carGo.SetActive(false);

            if (lamps)
            {
                cam.fieldOfView = Fov;
                var faces = signals.FacesOf(junction.Id);
                string[] names = { "sunlit", "shaded" };
                for (int f = 0; f < 2; f++)
                {
                    // the faces turned most to the sun, and most away from it
                    int sign = f == 0 ? 1 : -1;
                    var face = faces.OrderBy(x => sign * Vector3.Dot(x.renderer.transform.forward, light.normalized)).ThenBy(x => x.renderer.transform.position.y).First();
                    var t = face.renderer.transform;
                    string axis = face.head.Axis, other = axis == "x" ? "z" : "x";
                    int approach = SignalHeadLayout.Approach(face.head);
                    var states = new (SignalLamp lamp, string name, SignalState phase)[]
                    {
                        (SignalLamp.Red, "red", new SignalState { Green = other, Interval = "green" }),
                        (SignalLamp.Amber, "amber", new SignalState { Green = axis, Interval = "clear" }),
                        (SignalLamp.Green, "green", new SignalState { Green = axis, Interval = "green" }),
                        (SignalLamp.Left, "left", new SignalState { Green = axis + ":" + approach.ToString(CultureInfo.InvariantCulture), Interval = "green" }),
                    };
                    foreach (float metres in new[] { 4f, 25f })
                    {
                        Vector3 toRoad = Vector3.ProjectOnPlane(centre - t.position, Vector3.up);
                        toRoad = Vector3.ProjectOnPlane(toRoad, t.forward).normalized;
                        Vector3 aim = t.TransformPoint(new Vector3(0f, -0.15f, 0f)), eye = aim + t.forward * metres + (metres > 10f ? toRoad * 4f : Vector3.zero);
                        eye.y = centre.y + (metres > 10f ? 1.6f : Mathf.Max(1.6f, aim.y - centre.y - 0.6f));
                        cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(aim - eye, Vector3.up));
                        var lit = new Color32?[4]; var unlit = new Color32?[4];
                        for (int s = 0; s < states.Length; s++)
                        {
                            signals.Apply(junction.Id, states[s].phase);
                            yield return Settle(30);
                            yield return new WaitForEndOfFrame();
                            if (!Shot($"signal-{names[f]}-{metres:0}m-{states[s].name}")) yield break;
                            var frame = SmokeHarness.CaptureFrame(out _);
                            if (frame == null) continue;
                            for (int k = 0; k < 4; k++)
                            {
                                // a 5 x 5 grid over the middle half of the lamp; the arrow's shaft is 0.12 x 0.04 m
                                Vector3 c = TrafficMeshes.LampCentre(states[k].lamp);
                                float w = k == 3 ? 0.04f : 0.05f, h = k == 3 ? 0.012f : 0.05f;
                                var grid = new List<Vector3>();
                                for (int y = -2; y <= 2; y++) for (int x = -2; x <= 2; x++) grid.Add(t.TransformPoint(c + new Vector3(x * 0.5f * w, y * 0.5f * h, 0f)));
                                var seen = Read(frame, grid);
                                if (k == s) lit[k] = seen; else unlit[k] = seen;
                            }
                            UnityEngine.Object.Destroy(frame);
                        }
                        // the arrow's shaft is 1.5 pixels high on MINIMAL from 25 m: shown, but not held to the rule there
                        for (int s = 0; s < states.Length; s++) if (metres < 10f || states[s].lamp != SignalLamp.Left) Judge(states[s].name, $"signal-{names[f]}-{metres:0}m", lit[s], unlit[s]);
                    }
                }
                report.Append(",\"lamps\":[" + string.Join(",", lampRows) + "]");
                ctx.Note("look.lampsRead", lampRows.Count.ToString(CultureInfo.InvariantCulture));
                ctx.Note("look.lampsWrong", problems.Count.ToString(CultureInfo.InvariantCulture));
            }

            if (parts.Contains("cost"))
            {
                CarSet before;
                try { before = CarSet.Load(ctx.Option("cost-dir") ?? throw new ArgumentException("--parts cost needs --cost-dir")); }
                catch (Exception e) { ctx.Fail(9, "cost meshes: " + e.Message); yield break; }
                report.Append(",\"cost\":[");
                int budget = TrafficQualityConfig.For(CurrentQuality()).Cars;
                for (int k = 0; k < 2; k++)
                {
                    if (k > 0) report.Append(',');
                    yield return Cost(ctx, cam, root, origin, junction, new[] { cars, before }, budget * (k == 0 ? 1 : 4), report);
                }
                report.Append("]");
            }
            report.Append(",\"problems\":[" + string.Join(",", problems.Select(p => "\"" + p.Replace("\"", "'") + "\"")) + "]}");
            File.WriteAllText(Path.Combine(ctx.OutDir, "traffic-look.json"), report.ToString());
            ctx.Json = report.ToString();
            if (problems.Count > 0 && string.IsNullOrEmpty(carsDir)) ctx.Fail(7, string.Join("; ", problems));
        }

        static double Median(List<double> values)
        {
            if (values.Count == 0) return double.NaN;
            var v = values.OrderBy(x => x).ToList();
            return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
        }

        /// <summary>
        /// A parked fleet down the street, drawn with two mesh sets in turn. Distances run evenly from 8 m to the tier's draw distance and the
        /// near mesh is used inside TrafficRunner.NearMeshMetres, as in play. Each pair of blocks gives one difference per measure; the report
        /// has the medians of the blocks and the median difference with its quartiles.
        /// </summary>
        static IEnumerator Cost(SmokeRouteContext ctx, Camera cam, Transform root, FloatingOrigin origin, LaneIntersection junction, CarSet[] sets, int count, StringBuilder report)
        {
            const int Skip = 40, Frames = 120;
            int pairs = Math.Max(2, (int)Num(ctx, "cost-pairs", 16));
            double draw = TrafficQualityConfig.For(CurrentQuality()).Draw;
            cam.fieldOfView = 59f;
            Vector3 At(double x, double y, double z) => origin.ToEngine(-(junction.X + x), y, junction.Z + z);
            cam.transform.SetPositionAndRotation(At(0, 3.4, 24), Quaternion.LookRotation(At(0, 2.4, 0) - At(0, 3.4, 24), Vector3.up));
            yield return null;
            cam.transform.SetPositionAndRotation(At(0, 3.4, 24), Quaternion.LookRotation(At(0, 2.4, 0) - At(0, 3.4, 24), Vector3.up));
            var fleet = new List<(MeshFilter filter, int model, int lod)>();
            var holder = new GameObject("Fleet").transform;
            holder.SetParent(root, false);
            double[] lanes = { -1.8, 1.8, -5.2, 5.2 };
            long[] triangles = new long[2];
            for (int i = 0; i < count; i++)
            {
                double away = 8 + (draw - 12) * i / Math.Max(1, count - 1), x = lanes[i % 4];
                var go = NewCar(holder);
                go.transform.SetPositionAndRotation(At(x, 0, 24 - away), Quaternion.Euler(0f, i % 2 == 0 ? 0f : 180f, 0f));
                go.GetComponent<MeshRenderer>().SetShaderUserValue(CarCatalog.Pack(i % CarCatalog.Paints, i % 16, i % 3 == 0));
                int model = i % CarCatalog.Models.Length, lod = away > TrafficRunner.NearMeshMetres ? 1 : 0;
                fleet.Add((go.GetComponent<MeshFilter>(), model, lod));
                for (int s = 0; s < 2; s++) triangles[s] += sets[s].Data[model, lod].Triangles;
            }
            string[] names = { "gpuMs", "mainMs", "renderMs", "frameMs", "draws", "setPass", "batches", "triangles" };
            var blocks = new List<double>[2, names.Length];
            for (int s = 0; s < 2; s++) for (int n = 0; n < names.Length; n++) blocks[s, n] = new List<double>();
            var counters = new[] { "Draw Calls Count", "SetPass Calls Count", "Batches Count", "Triangles Count" }.Select(n => ProfilerRecorder.StartNew(ProfilerCategory.Render, n)).ToArray();
            var timing = new FrameTiming[1];
            for (int block = 0; block < pairs * 2; block++)
            {
                int s = block % 4 == 0 || block % 4 == 3 ? 0 : 1; // A B B A
                foreach (var (filter, model, lod) in fleet) filter.sharedMesh = sets[s].Mesh[model, lod];
                for (int i = 0; i < Skip; i++) { FrameTimingManager.CaptureFrameTimings(); yield return null; }
                var samples = names.Select(_ => new List<double>()).ToArray();
                for (int i = 0; i < Frames; i++)
                {
                    FrameTimingManager.CaptureFrameTimings();
                    yield return null;
                    if (FrameTimingManager.GetLatestTimings(1, timing) > 0)
                    {
                        samples[0].Add(timing[0].gpuFrameTime);
                        samples[1].Add(timing[0].cpuMainThreadFrameTime);
                        samples[2].Add(timing[0].cpuRenderThreadFrameTime);
                    }
                    samples[3].Add(Time.unscaledDeltaTime * 1000.0);
                    for (int k = 0; k < 4; k++) if (counters[k].Valid) samples[4 + k].Add(counters[k].LastValue);
                }
                for (int n = 0; n < names.Length; n++) blocks[s, n].Add(Median(samples[n]));
            }
            foreach (var c in counters) c.Dispose();
            yield return new WaitForEndOfFrame();
            ctx.Shot($"{QualityTiers.Current.ToLowerInvariant()}-fleet-{count}");
            int near = fleet.Count(c => c.lod == 0);
            report.Append("{\"cars\":" + count + ",\"near\":" + near + ",\"pairs\":" + pairs + ",\"meshTriangles\":{\"shipped\":" + triangles[0] + ",\"other\":" + triangles[1] + "}");
            for (int n = 0; n < names.Length; n++)
            {
                var diffs = Enumerable.Range(0, pairs).Select(p => blocks[0, n][p] - blocks[1, n][p]).OrderBy(d => d).ToList();
                report.Append($",\"{names[n]}\":{{\"shipped\":{F(Median(blocks[0, n]))},\"other\":{F(Median(blocks[1, n]))},\"difference\":{F(Median(diffs))},\"quartiles\":[{F(diffs[diffs.Count / 4])},{F(diffs[diffs.Count * 3 / 4])}]}}");
            }
            report.Append("}");
            ctx.Note($"look.cost{count}.gpuMs", $"{F(Median(blocks[0, 0]))} shipped, {F(Median(blocks[1, 0]))} other");
            UnityEngine.Object.Destroy(holder.gameObject);
            yield return null;
        }
    }
}
