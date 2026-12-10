using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenCity.City;
using OpenCity.Smoke;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OpenCity.Look
{
    /// <summary>
    /// The look smoke route, <c>--smoke look</c>: builds the stub street scene (or uses the LookCity in the loaded scene),
    /// checks every archetype was built, takes a chase-cam shot at each anchor (the browser's on-foot chase camera: boom
    /// 4.65 m, pitch 0.17, shoulder 0.82 m, field of view 59 degrees, pulled in front of walls like the browser's sweep),
    /// then parks the camera at the static anchor for the frame-time measurement. Options after "--":
    ///   --anchors a,b,c   anchors to shoot (default: the six in <see cref="DefaultAnchors"/>)
    ///   --static NAME     where the camera stays for the measurement (default downtown-street)
    ///   --settle N        frames before each shot, for the temporal upscaler's history (default 45)
    ///   --night F --wet F --puddles F   light and wet state, 0..1
    ///   --city            dress U1's imported city instead (CityBoot, every tile loaded, <see cref="CityLook"/>): the
    ///                     buildings stand on U1's site markers; fails (8) when a marker has no building or an archetype none
    /// </summary>
    public static class LookRoute
    {
        public static readonly string[] DefaultAnchors = { "downtown-street", "plaza-centre", "fixture-yard", "garage-ledger", "bus-stop-2", "police-station" };

        // The browser's on-foot chase camera (src/game/camera.js, src/game/player.js, settings fov).
        public const float Boom = 4.65f, Pitch = 0.17f, Shoulder = 0.82f, PivotHeight = 1.28f, Lift = 0.38f, Ahead = 0.65f, Lean = 0.47f, Fov = 59f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void RegisterRoute() => SmokeRoutes.Register("look", Run);

        static IEnumerator Run(SmokeRouteContext ctx)
        {
            if (ctx.Option("city") != null)
            {
                var steps = RunCity(ctx);
                while (steps.MoveNext()) yield return steps.Current;
                yield break;
            }
            var city = UnityEngine.Object.FindAnyObjectByType<LookCity>();
            if (city == null) city = new GameObject("LookCity").AddComponent<LookCity>();
            city.BuildOnStart = false;
            city.Night = Float(ctx, "night", 0f);
            city.Wetness = Float(ctx, "wet", 0f);
            city.Puddles = Float(ctx, "puddles", city.Wetness > 0f ? 0.6f : 0f);
            if (!city.Build()) { ctx.Fail(1, "look build failed: " + city.Problem); yield break; }
            // The scene's LookCity may have built at the tier the player started with (Unity keeps the last quality level);
            // the harness has switched tiers since, so push the current tier before the notes read it.
            city.Apply();

            var report = city.Report;
            ctx.Note("stub", $"{city.Stub.source?.repo}@{city.Stub.source?.commit}");
            ctx.Note("buildMs", city.BuildMs.ToString("F0", CultureInfo.InvariantCulture));
            ctx.Note("sites", city.Stub.sites.Length.ToString(CultureInfo.InvariantCulture));
            ctx.Note("renderers", report.Renderers.ToString(CultureInfo.InvariantCulture));
            ctx.Note("vertices", report.Vertices.ToString(CultureInfo.InvariantCulture));
            ctx.Note("decals", report.Decals.ToString(CultureInfo.InvariantCulture));
            ctx.Note("decalsOn", city.DecalsOn ? "true" : "false");
            ctx.Note("night", city.Night.ToString("F2", CultureInfo.InvariantCulture));
            ctx.Note("wet", city.Wetness.ToString("F2", CultureInfo.InvariantCulture));
            ctx.Note("lamps", (city.Lights?.LampCount ?? 0).ToString(CultureInfo.InvariantCulture));
            foreach (var kind in report.VerticesByKind) ctx.Note("vertices." + kind.Key, kind.Value.ToString(CultureInfo.InvariantCulture));
            var missing = city.Stub.archetypes.Where(a => !report.SitesByArchetype.TryGetValue(a, out int n) || n == 0).ToArray();
            foreach (var a in city.Stub.archetypes)
                ctx.Note("archetype." + a, (report.SitesByArchetype.TryGetValue(a, out int n) ? n : 0).ToString(CultureInfo.InvariantCulture));
            if (missing.Length > 0) { ctx.Fail(8, "archetypes with no built site: " + string.Join(", ", missing)); yield break; }

            var cam = Camera.main;
            if (cam == null) { ctx.Fail(1, "no main camera"); yield break; }
            var solids = Solids(city.Stub);
            int settle = (int)Float(ctx, "settle", 45f);
            string list = ctx.Option("anchors");
            var names = string.IsNullOrEmpty(list) ? DefaultAnchors : list.Split(',');
            string tier = QualityTiers.Current.ToLowerInvariant();
            foreach (var name in names)
            {
                var anchor = city.Stub.anchors.FirstOrDefault(a => a.name == name);
                if (anchor == null) { ctx.Fail(2, $"no anchor named {name}"); yield break; }
                Chase(cam, anchor, solids);
                for (int i = 0; i < settle; i++) yield return null;
                yield return new WaitForEndOfFrame();
                var shot = ctx.Shot($"{tier}-{name}");
                if (shot.Problem != null) { ctx.Fail(1, $"shot {name}: {shot.Problem}"); yield break; }
                if (shot.NonBlackFraction < 0.05) { ctx.Fail(3, $"shot {name} is black"); yield break; }
            }
            string still = ctx.Option("static") ?? "downtown-street";
            var at = city.Stub.anchors.FirstOrDefault(a => a.name == still);
            if (at == null) { ctx.Fail(2, $"no anchor named {still}"); yield break; }
            Chase(cam, at, solids);
            ctx.Note("staticAnchor", still);
        }

        /// <summary>The look on U1's city: CityBoot, all tiles loaded and dressed, the same anchors and chase camera.</summary>
        static IEnumerator RunCity(SmokeRouteContext ctx)
        {
            var load = SceneManager.LoadSceneAsync(CityRoute.BootScene, LoadSceneMode.Single);
            if (load == null) { ctx.Fail(9, $"scene {CityRoute.BootScene} is not in the build"); yield break; }
            while (!load.isDone) yield return null;
            var streamer = UnityEngine.Object.FindAnyObjectByType<CityStreamer>();
            var origin = UnityEngine.Object.FindAnyObjectByType<FloatingOrigin>();
            var look = UnityEngine.Object.FindAnyObjectByType<CityLook>();
            var cam = Camera.main;
            if (streamer == null || origin == null || cam == null) { ctx.Fail(9, "CityBoot lacks its CityStreamer, FloatingOrigin or main camera"); yield break; }
            if (look == null) { ctx.Fail(9, "CityBoot has no CityLook (re-import the city: Ci.ImportCity)"); yield break; }
            look.Night = Float(ctx, "night", 0f);
            look.Wetness = Float(ctx, "wet", 0f);
            look.Puddles = Float(ctx, "puddles", look.Wetness > 0f ? 0.6f : 0f);
            if (!look.Init()) { ctx.Fail(1, "look init failed: " + look.Problem); yield break; }
            streamer.streamInUpdate = false;
            double started = Time.realtimeSinceStartupAsDouble;
            var loading = streamer.LoadAll();
            while (loading.MoveNext()) yield return loading.Current;
            double loadSeconds = Time.realtimeSinceStartupAsDouble - started;
            look.DressPending();
            look.Apply();

            var report = look.Report;
            var stub = look.Stub;
            ctx.Note("mode", "city");
            ctx.Note("stub", $"{stub.source?.repo}@{stub.source?.commit}");
            ctx.Note("loadSeconds", loadSeconds.ToString("F2", CultureInfo.InvariantCulture));
            ctx.Note("dressMs", look.DressMs.ToString("F0", CultureInfo.InvariantCulture));
            ctx.Note("tiles", streamer.States.Count.ToString(CultureInfo.InvariantCulture));
            ctx.Note("tilesDressed", look.TilesDressed.ToString(CultureInfo.InvariantCulture));
            ctx.Note("sitesPlaced", look.SitesPlaced.ToString(CultureInfo.InvariantCulture));
            ctx.Note("sitesMissing", look.SitesMissing.Count.ToString(CultureInfo.InvariantCulture));
            ctx.Note("placementWorstMm", look.PlacementWorstMm.ToString("F3", CultureInfo.InvariantCulture));
            ctx.Note("placementWorstDeg", look.PlacementWorstDeg.ToString("F4", CultureInfo.InvariantCulture));
            ctx.Note("renderers", report.Renderers.ToString(CultureInfo.InvariantCulture));
            ctx.Note("vertices", report.Vertices.ToString(CultureInfo.InvariantCulture));
            ctx.Note("decals", report.Decals.ToString(CultureInfo.InvariantCulture));
            ctx.Note("decalsOn", look.DecalsOn ? "true" : "false");
            ctx.Note("night", look.Night.ToString("F2", CultureInfo.InvariantCulture));
            ctx.Note("wet", look.Wetness.ToString("F2", CultureInfo.InvariantCulture));
            ctx.Note("lamps", (look.Lights?.LampCount ?? 0).ToString(CultureInfo.InvariantCulture));
            foreach (var kind in report.VerticesByKind) ctx.Note("vertices." + kind.Key, kind.Value.ToString(CultureInfo.InvariantCulture));
            foreach (var a in stub.archetypes)
                ctx.Note("archetype." + a, (report.SitesByArchetype.TryGetValue(a, out int n) ? n : 0).ToString(CultureInfo.InvariantCulture));
            if (look.SitesMissing.Count > 0) { ctx.Fail(8, "site markers with no building in the look stub: " + string.Join(", ", look.SitesMissing.Take(8))); yield break; }
            var missing = stub.archetypes.Where(a => !report.SitesByArchetype.TryGetValue(a, out int n) || n == 0).ToArray();
            if (missing.Length > 0) { ctx.Fail(8, "archetypes with no placed site: " + string.Join(", ", missing)); yield break; }
            if (look.PlacementWorstMm > 1f) { ctx.Fail(8, $"a marker is {look.PlacementWorstMm:F1} mm off the stub's lot for its site"); yield break; }
            if (!LookGlobals.Loaded) { ctx.Fail(8, "the look's global textures are not loaded"); yield break; }

            var solids = Solids(stub);
            int settle = (int)Float(ctx, "settle", 45f);
            string list = ctx.Option("anchors");
            var names = string.IsNullOrEmpty(list) ? DefaultAnchors : list.Split(',');
            string tier = QualityTiers.Current.ToLowerInvariant();
            // World (origin 0) to engine: the floating origin may rebase as the camera jumps between anchors.
            Vector3 Shift() => new Vector3((float)-origin.OriginX, 0f, (float)-origin.OriginZ);
            foreach (var name in names)
            {
                var anchor = stub.anchors.FirstOrDefault(a => a.name == name);
                if (anchor == null) { ctx.Fail(2, $"no anchor named {name}"); yield break; }
                Chase(cam, anchor, solids, Shift());
                for (int i = 0; i < settle; i++) yield return null;
                // A rebase during the settle moved the camera with the city; place it again in the current frame.
                Chase(cam, anchor, solids, Shift());
                yield return null;
                yield return new WaitForEndOfFrame();
                var shot = ctx.Shot($"{tier}-{name}");
                if (shot.Problem != null) { ctx.Fail(1, $"shot {name}: {shot.Problem}"); yield break; }
                if (shot.NonBlackFraction < 0.05) { ctx.Fail(3, $"shot {name} is black"); yield break; }
            }
            string still = ctx.Option("static") ?? "downtown-street";
            var at = stub.anchors.FirstOrDefault(a => a.name == still);
            if (at == null) { ctx.Fail(2, $"no anchor named {still}"); yield break; }
            Chase(cam, at, solids, Shift());
            ctx.Note("staticAnchor", still);
            ctx.Note("originShifts", origin.ShiftCount.ToString(CultureInfo.InvariantCulture));
            ctx.Note("texturesLoaded", LookGlobals.Loaded ? "true" : "false");
            ctx.Note("texturesReloaded", look.TexturesReloaded.ToString(CultureInfo.InvariantCulture));
        }

        static float Float(SmokeRouteContext ctx, string name, float fallback)
        {
            string text = ctx.Option(name);
            return text != null && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
        }

        /// <summary>A collision box in the browser frame (what the browser's camera sweep tests).</summary>
        public struct Solid { public Vector3 Centre, Half; public float Yaw, Pitch; }

        public static List<Solid> Solids(LookStub stub)
        {
            var list = new List<Solid>();
            void Add(float[] data, string[] layout)
            {
                var rows = new Rows(data, layout);
                int x = rows.Field("x"), w = rows.Field("width"), yaw = rows.Field("yaw"), pitch = rows.Field("pitch"), flags = rows.Field("flags");
                for (int i = 0; i < rows.Count; i++)
                {
                    if (((int)rows[i, flags] & 3) == 0) continue;
                    list.Add(new Solid
                    {
                        Centre = new Vector3(rows[i, x], rows[i, x + 1], rows[i, x + 2]),
                        Half = new Vector3(rows[i, w], rows[i, w + 1], rows[i, w + 2]) * 0.5f,
                        Yaw = rows[i, yaw], Pitch = rows[i, pitch],
                    });
                }
            }
            foreach (var site in stub.sites) Add(site.boxes, stub.fields.boxes);
            Add(stub.structures, stub.fields.structures);
            return list;
        }

        /// <summary>Distance along the ray (browser frame) to the first solid, or <paramref name="max"/>; 0 when the origin is inside one.</summary>
        public static float Sweep(Vector3 origin, Vector3 dir, float max, List<Solid> solids)
        {
            float nearest = max;
            foreach (var s in solids)
            {
                // Into the box frame: R^-1 = Rx(-pitch) * Ry(-yaw).
                Vector3 o = KitMesh.Rotate(KitMesh.Rotate(origin - s.Centre, -s.Yaw, 0f), 0f, -s.Pitch);
                Vector3 d = KitMesh.Rotate(KitMesh.Rotate(dir, -s.Yaw, 0f), 0f, -s.Pitch);
                float tmin = 0f, tmax = nearest;
                bool hit = true;
                for (int a = 0; a < 3 && hit; a++)
                {
                    if (Mathf.Abs(d[a]) < 1e-6f) { if (Mathf.Abs(o[a]) > s.Half[a]) hit = false; continue; }
                    float t1 = (-s.Half[a] - o[a]) / d[a], t2 = (s.Half[a] - o[a]) / d[a];
                    if (t1 > t2) (t1, t2) = (t2, t1);
                    tmin = Mathf.Max(tmin, t1);
                    tmax = Mathf.Min(tmax, t2);
                    if (tmin > tmax) hit = false;
                }
                if (hit) nearest = Mathf.Min(nearest, tmin);
            }
            return nearest;
        }

        /// <summary>Places the camera like the browser's on-foot chase camera for a player standing at the anchor, facing its yaw.</summary>
        public static void Chase(Camera cam, LookStub.Anchor anchor, List<Solid> solids) => Chase(cam, anchor, solids, Vector3.zero);

        /// <param name="shift">Added to the Unity world position (minus the floating origin, for an imported city).</param>
        public static void Chase(Camera cam, LookStub.Anchor anchor, List<Solid> solids, Vector3 shift)
        {
            var p = new Vector3(anchor.position[0], anchor.position[1], anchor.position[2]);
            float x = Mathf.Sin(anchor.yaw), z = Mathf.Cos(anchor.yaw);
            float back = Mathf.Cos(Pitch) * Boom;
            var pivot = p + Vector3.up * PivotHeight;
            var offset = new Vector3(-x * back - z * Shoulder, Mathf.Sin(Pitch) * Boom + Lift, -z * back + x * Shoulder);
            float length = offset.magnitude;
            var dir = offset / length;
            float reach = Sweep(pivot, dir, length, solids);
            float distance = reach >= length ? length : Mathf.Max(0.12f, reach - 0.025f);
            var eye = pivot + dir * distance;
            var target = new Vector3(pivot.x - z * Lean + x * Ahead, pivot.y + 0.08f, pivot.z + x * Lean + z * Ahead);
            var eyeU = KitMesh.Mirror(eye);
            cam.transform.SetPositionAndRotation(eyeU + shift, Quaternion.LookRotation(KitMesh.Mirror(target) - eyeU, Vector3.up));
            cam.fieldOfView = Fov;
            cam.nearClipPlane = 0.11f;
        }
    }
}
