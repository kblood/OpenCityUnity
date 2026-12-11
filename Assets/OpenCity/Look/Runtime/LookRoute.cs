using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenCity.City;
using OpenCity.Smoke;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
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
    ///   --hour H          clock hour for the shops' business hours (default 0 when --night is 0.5 or more, else 12)
    ///   --weather KIND    (with --city) the cloud layer's weather (GameSystems weather kinds; default rain when --wet is over
    ///                     0.5, else clear, as the browser's shots)
    ///   --tune X,Y,Z,W    calibration override (LookGlobals.Tune: lit room night level, its grey share, lit panel glow, street
    ///                     pool gain); --lamp-gain F, --night-ev F, --night-sky F, --night-sky-display F, --night-fog R,G,B (sRGB
    ///                     0-255) the same for CityLight; --haze-gain F (FarField.HazeGain); --glass-glow F (LookGlobals.Tune2.x);
    ///                     --tune2 X,Y,Z,W (LookGlobals.Tune2: glass glow, near street pool share, light pool gain, water
    ///                     panel glow); --tune3 X,Y,Z,W (LookGlobals.Tune3: fuel canopy glow, site glass day sky reflection,
    ///                     fuel canopy pool gain, street pool ground level); --tune4 X,Y,Z,W (LookGlobals.Tune4: site glass
    ///                     day glow); --day-ambient R,G,B,R,G,B,R,G,B (the day skylight's sky, equator and ground, linear
    ///                     before the 1 / pi, LookEnvironment.EnvironmentSkylight and HemisphereSkylight: the tier's own);
    ///                     --rain-gain F (CityLook.RainGain); --unlit-pool-share F (LookGlobals.UnlitNearPoolShare); --unlit-pool-level F (LookGlobals.UnlitPoolLevel); --deck A,B,H (CloudLayer.MinimalDeck, DeckBand, DeckHorizon);
    ///                     --far-tune X,Y,Z (FarField.Tune: far window glow, far light gain, sea gain); --pool-tint R,G,B
    ///                     (display-encoded 0..1, LookGlobals.StreetPoolColour); --cloud-glow F (CloudLayer.NightGlowShare); --cloud-gain F (CloudLayer.NightGain)
    ///   --city            dress U1's imported city instead (CityBoot, every tile loaded, <see cref="CityLook"/>): the
    ///                     buildings stand on U1's site markers; fails (8) when a marker has no building or an archetype none
    ///   --anchors none    (with --city) no anchor shots
    ///   --no-ring         (with --city) leave the context ring as imported (the flat mesh), as before the ring had a street layer
    ///   --dress-budget MS (with --city) CityLook.dressBudgetMs (default 6; a large value dresses a whole tile in one frame)
    ///   --wide            (with --city) after the anchors, one wide shot of the core next to the context ring (SHOT tier-wide):
    ///                     the camera at --wide-from X,Y,Z looking at --wide-at X,Y,Z (browser frame)
    ///   --walk            (with --city) instead of loading every tile: the camera walks from --walk-from X,Z to --walk-to X,Z
    ///                     (browser frame, eye height) at --walk-speed M/S (default 20) while the city streams and dresses
    ///                     around it, after the first tiles have settled; notes the frame-time stats (walk.*) and writes
    ///                     walk-frames.csv (each frame's time, its dressing time and tile loads, the player loop's phase
    ///                     times and its two slowest systems (<see cref="FramePhases"/>), the garbage collections, the managed
    ///                     heap and the tiles in flight; the time in ObjectDispatcherPostLateUpdate, the GPU Resident Drawer's
    ///                     update, FinishFrameRendering, UpdatePreloading and between two player loops; the machine's and this
    ///                     process's CPU load), walk-ftm.csv (FrameTimingManager: main thread, present wait, render thread,
    ///                     GPU) and walk-cpu.csv (<see cref="WalkProbe"/>)
    ///   --profile-dir DIR (with --walk, development player) a Profiler capture of the walk in chunks (--profile-chunk N
    ///                     frames, default 300), only the chunks with a frame of --profile-keep MS (default 12) and the first
    ///   --markers LIST    (with --walk) each frame's time in these profiler markers, all threads (comma separated, * any
    ///                     run of characters; "default" for WalkProbe.DefaultMarkers): walk-markers.csv and the markers the
    ///                     player has (walk-markers-available.txt). A development player has them all.
    ///   --upload-slice MS, --upload-buffer MB, --upload-persistent 0|1   (with --walk) the async upload pipeline for this
    ///                     run (QualitySettings.asyncUploadTimeSlice, asyncUploadBufferSize, asyncUploadPersistentBuffer)
    ///   --load-priority P (with --walk) Application.backgroundLoadingPriority: low, belownormal, normal or high
    ///   --grd on|off      the GPU Resident Drawer for this run (the tier asset's mode otherwise)
    ///   --job-workers N   the job system's worker threads for this run (Unity's default: logical cores - 1)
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
            Calibrate(ctx);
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
            city.ClockHour = Float(ctx, "hour", city.Night >= 0.5f ? 0f : 12f);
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
            ctx.Note("hour", city.ClockHour.ToString("F2", CultureInfo.InvariantCulture));
            ctx.Note("wet", city.Wetness.ToString("F2", CultureInfo.InvariantCulture));
            ctx.Note("lamps", (city.Lights?.LampCount ?? 0).ToString(CultureInfo.InvariantCulture));
            ctx.Note("lightGroups", (city.Groups?.Count ?? 0).ToString(CultureInfo.InvariantCulture));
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
                LookDoor.Viewer = KitMesh.Mirror(new Vector3(anchor.position[0], anchor.position[1], anchor.position[2]));
                LookDoor.StepAll(0f, true);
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
            look.ClockHour = Float(ctx, "hour", look.Night >= 0.5f ? 0f : 12f);
            look.weather = ctx.Option("weather") ?? "";
            look.dressContext = !ctx.Flag("no-ring");
            look.dressBudgetMs = Float(ctx, "dress-budget", look.dressBudgetMs);
            if (!look.Init()) { ctx.Fail(1, "look init failed: " + look.Problem); yield break; }
            if (ctx.Flag("walk"))
            {
                var walk = Walk(ctx, streamer, origin, look, cam);
                while (walk.MoveNext()) yield return walk.Current;
                yield break;
            }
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
            ctx.Note("tilesBaked", look.TilesBaked.ToString(CultureInfo.InvariantCulture));
            ctx.Note("sitesPlaced", look.SitesPlaced.ToString(CultureInfo.InvariantCulture));
            ctx.Note("sitesMissing", look.SitesMissing.Count.ToString(CultureInfo.InvariantCulture));
            ctx.Note("placementWorstMm", look.PlacementWorstMm.ToString("F3", CultureInfo.InvariantCulture));
            ctx.Note("placementWorstDeg", look.PlacementWorstDeg.ToString("F4", CultureInfo.InvariantCulture));
            ctx.Note("renderers", report.Renderers.ToString(CultureInfo.InvariantCulture));
            ctx.Note("vertices", report.Vertices.ToString(CultureInfo.InvariantCulture));
            ctx.Note("decals", report.Decals.ToString(CultureInfo.InvariantCulture));
            ctx.Note("decalsOn", look.DecalsOn ? "true" : "false");
            ctx.Note("night", look.Night.ToString("F2", CultureInfo.InvariantCulture));
            ctx.Note("hour", look.ClockHour.ToString("F2", CultureInfo.InvariantCulture));
            ctx.Note("wet", look.Wetness.ToString("F2", CultureInfo.InvariantCulture));
            ctx.Note("weather", look.Clouds?.Weather.Kind ?? "");
            ctx.Note("cloudCover", (look.Clouds?.Cover ?? 0f).ToString("F2", CultureInfo.InvariantCulture));
            ctx.Note("rainIntensity", (look.Clouds != null ? (float)look.Clouds.Weather.RainIntensity : 0f).ToString("F2", CultureInfo.InvariantCulture));
            ctx.Note("rainStreaks", (look.Rain?.Drawn ?? 0).ToString(CultureInfo.InvariantCulture));
            ctx.Note("grdActive", GpuResidentDrawerActive());
            ctx.Note("nightExposureWeight", (look.Lights?.NightExposureWeight ?? 0f).ToString("F2", CultureInfo.InvariantCulture));
            if (look.Far != null)
            {
                ctx.Note("farTier", look.Far.Tier.ToString(CultureInfo.InvariantCulture));
                ctx.Note("farMasses", look.Far.MassCount.ToString(CultureInfo.InvariantCulture));
                ctx.Note("farLights", look.Far.LightCount.ToString(CultureInfo.InvariantCulture));
                ctx.Note("farMeshes", look.Far.MeshCount.ToString(CultureInfo.InvariantCulture));
                ctx.Note("farVertices", look.Far.Vertices.ToString(CultureInfo.InvariantCulture));
                ctx.Note("farBuildMs", look.Far.BuildMs.ToString("F0", CultureInfo.InvariantCulture));
                ctx.Note("farPlane", look.Far.Far.ToString("F0", CultureInfo.InvariantCulture));
                ctx.Note("fogDensity", RenderSettings.fogDensity.ToString("G4", CultureInfo.InvariantCulture));
                ctx.Note("hazeWeather", look.Far.Weather.ToString("F3", CultureInfo.InvariantCulture));
            }
            ctx.Note("lamps", (look.Lights?.LampCount ?? 0).ToString(CultureInfo.InvariantCulture));
            ctx.Note("lightGroups", (look.Groups?.Count ?? 0).ToString(CultureInfo.InvariantCulture));
            ctx.Note("contextTilesDressed", streamer.States.Values.Count(s => s.Root != null && s.Root.context && s.Root.TryGetComponent(out LookTile t) && t.dressed).ToString(CultureInfo.InvariantCulture));
            ctx.Note("worstDressStepMs", look.WorstStepMs.ToString("F1", CultureInfo.InvariantCulture));
            ctx.Note("worstDressStep", look.WorstStep ?? "");
            ctx.Note("slowDressSteps", SlowSteps(look));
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
            var names = string.IsNullOrEmpty(list) ? DefaultAnchors : list == "none" ? Array.Empty<string>() : list.Split(',');
            string tier = QualityTiers.Current.ToLowerInvariant();
            // World (origin 0) to engine: the floating origin may rebase as the camera jumps between anchors.
            Vector3 Shift() => new Vector3((float)-origin.OriginX, 0f, (float)-origin.OriginZ);
            foreach (var name in names)
            {
                var anchor = stub.anchors.FirstOrDefault(a => a.name == name);
                if (anchor == null) { ctx.Fail(2, $"no anchor named {name}"); yield break; }
                Chase(cam, anchor, solids, Shift());
                // The browser's player stands at the anchor: its doors open round them (LookDoor), already open in its shots.
                LookDoor.Viewer = KitMesh.Mirror(new Vector3(anchor.position[0], anchor.position[1], anchor.position[2])) + Shift();
                LookDoor.StepAll(0f, true);
                for (int i = 0; i < settle; i++) yield return null;
                // A rebase during the settle moved the camera with the city; place it again in the current frame.
                Chase(cam, anchor, solids, Shift());
                LookDoor.Viewer = KitMesh.Mirror(new Vector3(anchor.position[0], anchor.position[1], anchor.position[2])) + Shift();
                LookDoor.StepAll(0f, true);
                yield return null;
                yield return new WaitForEndOfFrame();
                var shot = ctx.Shot($"{tier}-{name}");
                if (shot.Problem != null) { ctx.Fail(1, $"shot {name}: {shot.Problem}"); yield break; }
                if (shot.NonBlackFraction < 0.05) { ctx.Fail(3, $"shot {name} is black"); yield break; }
            }
            if (ctx.Flag("wide"))
            {
                // The core next to the context ring: from above the ring's corner tile, over the core's two ring-side edges.
                var from = Vec(ctx, "wide-from", new Vector3(-190f, 70f, -190f));
                var to = Vec(ctx, "wide-at", new Vector3(140f, 0f, 140f));
                float far = cam.farClipPlane, fov = cam.fieldOfView;
                void Wide()
                {
                    var eyeU = KitMesh.Mirror(from);
                    cam.transform.SetPositionAndRotation(eyeU + Shift(), Quaternion.LookRotation(KitMesh.Mirror(to) - eyeU, Vector3.up));
                    cam.farClipPlane = Mathf.Max(far, 2500f);
                    cam.fieldOfView = Fov;
                }
                Wide();
                for (int i = 0; i < settle; i++) yield return null;
                Wide();
                yield return null;
                yield return new WaitForEndOfFrame();
                var shot = ctx.Shot($"{tier}-wide");
                if (shot.Problem != null) { ctx.Fail(1, $"shot wide: {shot.Problem}"); yield break; }
                if (shot.NonBlackFraction < 0.05) { ctx.Fail(3, "shot wide is black"); yield break; }
                cam.farClipPlane = far;
                cam.fieldOfView = fov;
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

        /// <summary>
        /// The streaming walk (--walk): the camera at eye height moves along a line at a steady speed while CityStreamer loads
        /// and unloads tiles round it and <see cref="CityLook"/> dresses them a few milliseconds a frame. Each frame's time
        /// (the next frame's unscaled delta) is paired with the dressing done in it and the tile loads that landed.
        /// </summary>
        /// <summary>The slowest dressing steps by kind, "label ms; ..." (the six worst).</summary>
        static string SlowSteps(CityLook look) =>
            string.Join("; ", look.SlowestSteps(6).Select(kv => $"{kv.Key} {kv.Value.ToString("F1", CultureInfo.InvariantCulture)}"));

        static IEnumerator Walk(SmokeRouteContext ctx, CityStreamer streamer, FloatingOrigin origin, CityLook look, Camera cam)
        {
            var from3 = Vec(ctx, "walk-from", new Vector3(-230f, 0f, 0f), true);
            var to3 = Vec(ctx, "walk-to", new Vector3(600f, 0f, 0f), true);
            Vector2 from = new Vector2(from3.x, from3.z), to = new Vector2(to3.x, to3.z);
            float speed = Mathf.Max(0.5f, Float(ctx, "walk-speed", 20f));
            float length = (to - from).magnitude;
            var dir = length > 0f ? (to - from) / length : Vector2.right;
            const float Eye = 1.7f;
            Vector3 Shift() => new Vector3((float)-origin.OriginX, 0f, (float)-origin.OriginZ);
            void Place(float s)
            {
                var p = from + dir * s;
                var eye = KitMesh.Mirror(new Vector3(p.x, Eye, p.y));
                var ahead = KitMesh.Mirror(new Vector3(p.x + dir.x * 20f, Eye - 0.6f, p.y + dir.y * 20f));
                cam.transform.SetPositionAndRotation(eye + Shift(), Quaternion.LookRotation(ahead - eye, Vector3.up));
            }
            cam.fieldOfView = Fov;
            cam.nearClipPlane = 0.11f;
            string priority = ctx.Option("load-priority");
            if (!string.IsNullOrEmpty(priority))
            {
                if (Enum.TryParse(priority, true, out ThreadPriority prio)) Application.backgroundLoadingPriority = prio;
                else ctx.Note("walk.loadPriorityProblem", $"unknown priority {priority}");
            }
            ctx.Note("walk.loadPriority", Application.backgroundLoadingPriority.ToString());
            if (ctx.Option("upload-slice") != null) QualitySettings.asyncUploadTimeSlice = Mathf.Clamp((int)Float(ctx, "upload-slice", 2f), 1, 33);
            if (ctx.Option("upload-buffer") != null) QualitySettings.asyncUploadBufferSize = Mathf.Clamp((int)Float(ctx, "upload-buffer", 16f), 2, 2047);
            if (ctx.Option("upload-persistent") != null) QualitySettings.asyncUploadPersistentBuffer = Float(ctx, "upload-persistent", 1f) > 0.5f;
            ctx.Note("walk.asyncUpload", string.Format(CultureInfo.InvariantCulture, "slice {0} ms, buffer {1} MB, persistent {2}",
                QualitySettings.asyncUploadTimeSlice, QualitySettings.asyncUploadBufferSize, QualitySettings.asyncUploadPersistentBuffer));
            ctx.Note("grdActive", GpuResidentDrawerActive());
            streamer.streamInUpdate = true;
            Place(0f);

            // The first burst (every tile in reach of the start) loads and dresses before the walk starts.
            double started = Time.realtimeSinceStartupAsDouble;
            int quiet = 0;
            while (quiet < 30 && Time.realtimeSinceStartupAsDouble - started < 120)
            {
                yield return null;
                Place(0f);
                bool busy = look.TilesPending > 0 || streamer.States.Values.Any(s => !s.Loaded);
                quiet = busy ? 0 : quiet + 1;
            }
            double settleSeconds = Time.realtimeSinceStartupAsDouble - started;
            look.ResetStepStats();
            int loadsAtStart = streamer.LoadTimes.Count, dressedAtStart = look.TilesDressed, bakedAtStart = look.TilesBaked, shiftsAtStart = origin.ShiftCount,
                skyAtStart = look.SkyRefreshes;
            double dressAtStart = look.DressMs;

            var frameMs = new List<double>();
            var csv = new StringBuilder("frame,x,z,frame_ms,dress_ms,tile_loads," + string.Join(",", FramePhases.Names.Select(n => n + "_ms")) + ",gc0,heap_mb,in_flight,worst_system,worst_system_ms,second_system,second_system_ms," +
                "dispatcher_ms,grd_ms,finish_ms,preload_ms,frame_end_ms,start_ticks,cpu_sys,cpu_proc\n");
            var slow = new List<string>();
            FramePhases.Install();
            ctx.Note("walk.postLateOrder", FramePhases.PostLateOrder);
            var probe = new WalkProbe();
            string profileDir = ctx.Option("profile-dir");
            if (!string.IsNullOrEmpty(profileDir))
            {
                probe.StartProfile(Path.GetFullPath(profileDir), (int)Float(ctx, "profile-chunk", 300f), Float(ctx, "profile-keep", 12f));
                if (probe.ProfileProblem != null) ctx.Note("walk.profileProblem", probe.ProfileProblem);
            }
            string markerSpec = ctx.Option("markers");
            if (!string.IsNullOrEmpty(markerSpec))
            {
                probe.StartMarkers(markerSpec == "default" ? WalkProbe.DefaultMarkers : markerSpec);
                ctx.Note("walk.markers", string.Join("; ", probe.MarkerNames));
            }
            int over33FromDress = 0, over33WithDress = 0, over33WithLoad = 0, dressFrames = 0;
            double dressFrameMax = 0;
            float travelled = 0f;
            yield return null;
            double lastDress = look.LastFrameDressMs;
            int lastLoads = streamer.LoadTimes.Count;
            var at = from;
            while (travelled < length)
            {
                travelled = Mathf.Min(length, travelled + speed * Mathf.Min(Time.unscaledDeltaTime, 0.1f));
                Place(travelled);
                at = from + dir * travelled;
                yield return null;
                // This frame's delta is the last frame's time; tile loads seen now landed in the last frame.
                double ms = Time.unscaledDeltaTime * 1000.0;
                int loads = streamer.LoadTimes.Count - lastLoads;
                frameMs.Add(ms);
                if (lastDress > 0) dressFrames++;
                dressFrameMax = Math.Max(dressFrameMax, lastDress);
                if (ms > 33.3)
                {
                    if (lastDress > 0) over33WithDress++;
                    if (lastDress > 0 && ms - lastDress <= 33.3) over33FromDress++;
                    if (loads > 0) over33WithLoad++;
                }
                csv.Append(string.Format(CultureInfo.InvariantCulture, "{0},{1:0.0},{2:0.0},{3:0.00},{4:0.00},{5}", frameMs.Count, at.x, at.y, ms, lastDress, loads));
                var phases = FramePhases.Last;
                foreach (double t in phases) csv.Append(',').Append(t.ToString("0.00", CultureInfo.InvariantCulture));
                int inFlight = streamer.States.Values.Count(st => st.Op != null && !st.Loaded);
                probe.Frame(ms);
                csv.Append(string.Format(CultureInfo.InvariantCulture, ",{0},{1:0.0},{2},{3},{4:0.00},{5},{6:0.00}", FramePhases.LastGc, FramePhases.HeapMb, inFlight,
                    FramePhases.LastWorst, FramePhases.LastWorstMs, FramePhases.LastSecond, FramePhases.LastSecondMs));
                csv.Append(string.Format(CultureInfo.InvariantCulture, ",{0:0.00},{1:0.00},{2:0.00},{3:0.00},{4:0.00},{5},{6:0.0},{7:0.0}\n",
                    FramePhases.SystemMs("PostLateUpdate.ObjectDispatcherPostLateUpdate"), FramePhases.SystemMs("PostLateUpdate.GPUResidentDrawer"),
                    FramePhases.SystemMs("PostLateUpdate.FinishFrameRendering"), FramePhases.SystemMs("EarlyUpdate.UpdatePreloading"),
                    FramePhases.SystemMs(FramePhases.FrameEnd), FramePhases.LastStartTicks, probe.SystemPct, probe.ProcessPct));
                if (ms > 33.3 && slow.Count < 12)
                {
                    int worst = 0;
                    for (int q = 1; q < phases.Length; q++) if (phases[q] > phases[worst]) worst = q;
                    slow.Add(string.Format(CultureInfo.InvariantCulture, "x {0:0.0}: {1:0.0} ms, {2} {3:0.0} ms ({4} {5:0.0} ms), gc {6}", at.x, ms, FramePhases.Names[worst],
                        phases[worst], FramePhases.LastWorst, FramePhases.LastWorstMs, FramePhases.LastGc));
                }
                lastDress = look.LastFrameDressMs;
                lastLoads = streamer.LoadTimes.Count;
            }
            FramePhases.Uninstall();
            probe.StopProfile();
            probe.StopMarkers();
            if (probe.ProfileKept.Count > 0) ctx.Note("walk.profileChunks", string.Join("; ", probe.ProfileKept));
            probe.CpuSummary(out double sysMean, out double sysMax, out double procMean, out double procMax);
            ctx.Note("walk.cpuSystemMeanPct", sysMean.ToString("F1", CultureInfo.InvariantCulture));
            ctx.Note("walk.cpuSystemMaxPct", sysMax.ToString("F1", CultureInfo.InvariantCulture));
            ctx.Note("walk.cpuProcessMeanPct", procMean.ToString("F1", CultureInfo.InvariantCulture));
            ctx.Note("walk.cpuProcessMaxPct", procMax.ToString("F1", CultureInfo.InvariantCulture));
            ctx.Note("walk.ftmFrames", probe.FtmFrames.ToString(CultureInfo.InvariantCulture));
            try { probe.Write(ctx.OutDir); }
            catch (Exception e) { ctx.Note("walk.probeProblem", e.Message); }
            // Let the last tiles finish (not measured), so the shot and the static measurement see a dressed city.
            started = Time.realtimeSinceStartupAsDouble;
            while (look.TilesPending > 0 && Time.realtimeSinceStartupAsDouble - started < 30) yield return null;

            var stats = FrameStats.Summarize(frameMs);
            string F(double v) => v.ToString("F2", CultureInfo.InvariantCulture);
            string I(int v) => v.ToString(CultureInfo.InvariantCulture);
            ctx.Note("mode", "city-walk");
            ctx.Note("hour", look.ClockHour.ToString("F2", CultureInfo.InvariantCulture));
            ctx.Note("walk.from", $"{F(from.x)},{F(from.y)}");
            ctx.Note("walk.to", $"{F(to.x)},{F(to.y)}");
            ctx.Note("walk.speed", F(speed));
            ctx.Note("walk.settleSeconds", F(settleSeconds));
            ctx.Note("walk.dressBudgetMs", F(look.dressBudgetMs));
            ctx.Note("walk.frames", I(stats.Count));
            ctx.Note("walk.frameMsP50", F(stats.P50));
            ctx.Note("walk.frameMsP95", F(stats.P95));
            ctx.Note("walk.frameMsP99", F(stats.P99));
            ctx.Note("walk.frameMsMax", F(stats.Max));
            ctx.Note("walk.over33", I(stats.Over33Ms));
            ctx.Note("walk.over50", I(stats.Over50Ms));
            ctx.Note("walk.over33WithDress", I(over33WithDress));
            ctx.Note("walk.over33FromDress", I(over33FromDress));
            ctx.Note("walk.over33WithTileLoad", I(over33WithLoad));
            ctx.Note("walk.dressFrames", I(dressFrames));
            ctx.Note("walk.dressMsMaxFrame", F(dressFrameMax));
            ctx.Note("walk.worstDressStepMs", F(look.WorstStepMs));
            ctx.Note("walk.worstDressStep", look.WorstStep ?? "");
            ctx.Note("walk.slowDressSteps", SlowSteps(look));
            ctx.Note("walk.tilesLoaded", I(streamer.LoadTimes.Count - loadsAtStart));
            ctx.Note("walk.tilesDressed", I(look.TilesDressed - dressedAtStart));
            ctx.Note("walk.tilesBaked", I(look.TilesBaked - bakedAtStart));
            ctx.Note("walk.dressMsTotal", F(look.DressMs - dressAtStart));
            ctx.Note("walk.originShifts", I(origin.ShiftCount - shiftsAtStart));
            ctx.Note("walk.skyRefreshes", I(look.SkyRefreshes - skyAtStart));
            ctx.Note("walk.slowFrames", string.Join("; ", slow));
            try { File.WriteAllText(Path.Combine(ctx.OutDir, "walk-frames.csv"), csv.ToString()); }
            catch (Exception e) { ctx.Note("walk.csvProblem", e.Message); }
            if (stats.Count == 0) ctx.Fail(8, "the walk recorded no frames");
            else if (look.TilesDressed - dressedAtStart == 0) ctx.Fail(8, "no tile was dressed during the walk (nothing streamed in?)");
        }

        /// <summary>The calibration overrides (--tune, --tune2, --tune3, --tune4, --day-ambient, --far-tune, --pool-tint, --cloud-glow, --cloud-gain, --lamp-gain, --night-ev, --night-sky, --night-sky-display, --haze-gain, --glass-glow, --rain-gain, --unlit-pool-share, --unlit-pool-level, --deck, --night-fog), noted when given.</summary>
        static void Calibrate(SmokeRouteContext ctx)
        {
            var tune = Floats(ctx, "tune", 4);
            if (tune != null)
            {
                LookGlobals.SetTune(new Vector4(tune[0], tune[1], tune[2], tune[3]));
                ctx.Note("tune", ctx.Option("tune"));
            }
            var far = Floats(ctx, "far-tune", 3);
            if (far != null)
            {
                FarField.Tune = new Vector4(far[0], far[1], far[2], 0f);
                ctx.Note("farTune", ctx.Option("far-tune"));
            }
            var pool = Floats(ctx, "pool-tint", 3);
            if (pool != null)
            {
                LookGlobals.StreetPoolColour = new Color(pool[0], pool[1], pool[2]);
                ctx.Note("poolTint", ctx.Option("pool-tint"));
            }
            if (ctx.Option("cloud-glow") != null) { CloudLayer.NightGlowShare = Float(ctx, "cloud-glow", 0.6f); ctx.Note("cloudGlow", ctx.Option("cloud-glow")); }
            if (ctx.Option("cloud-gain") != null) { CloudLayer.NightGain = Float(ctx, "cloud-gain", 1f); ctx.Note("cloudGain", ctx.Option("cloud-gain")); }
            if (ctx.Option("lamp-gain") != null) { CityLight.LampGain = Float(ctx, "lamp-gain", 1f); ctx.Note("lampGain", ctx.Option("lamp-gain")); }
            if (ctx.Option("night-ev") != null) { CityLight.NightExposureEv = Float(ctx, "night-ev", CityLight.NightExposureEv); ctx.Note("nightEv", ctx.Option("night-ev")); }
            if (ctx.Option("night-sky") != null) { CityLight.NightSkyGain = Float(ctx, "night-sky", 1f); ctx.Note("nightSky", ctx.Option("night-sky")); }
            if (ctx.Option("night-sky-display") != null)
            {
                CityLight.NightSkyDisplay = Float(ctx, "night-sky-display", CityLight.NightSkyDisplay);
                ctx.Note("nightSkyDisplay", ctx.Option("night-sky-display"));
            }
            var tune2 = Floats(ctx, "tune2", 4);
            if (tune2 != null) { LookGlobals.Tune2 = new Vector4(tune2[0], tune2[1], tune2[2], tune2[3]); LookGlobals.SetTune(LookGlobals.Tune); ctx.Note("tune2", ctx.Option("tune2")); }
            var tune3 = Floats(ctx, "tune3", 4);
            if (tune3 != null) { LookGlobals.Tune3 = new Vector4(tune3[0], tune3[1], tune3[2], tune3[3]); LookGlobals.SetTune(LookGlobals.Tune); ctx.Note("tune3", ctx.Option("tune3")); }
            var tune4 = Floats(ctx, "tune4", 4);
            if (tune4 != null) { LookGlobals.Tune4 = new Vector4(tune4[0], tune4[1], tune4[2], tune4[3]); LookGlobals.SetTune(LookGlobals.Tune); ctx.Note("tune4", ctx.Option("tune4")); }
            var ambient = Floats(ctx, "day-ambient", 9);
            if (ambient != null)
            {
                var c = new[] { new Color(ambient[0], ambient[1], ambient[2]), new Color(ambient[3], ambient[4], ambient[5]), new Color(ambient[6], ambient[7], ambient[8]) };
                LookEnvironment.EnvironmentSkylight = c;
                LookEnvironment.HemisphereSkylight = c;
                ctx.Note("dayAmbient", ctx.Option("day-ambient"));
            }
            if (ctx.Option("glass-glow") != null)
            {
                var t2 = LookGlobals.Tune2;
                t2.x = Float(ctx, "glass-glow", t2.x);
                LookGlobals.Tune2 = t2;
                LookGlobals.SetTune(LookGlobals.Tune);
                ctx.Note("glassGlow", ctx.Option("glass-glow"));
            }
            if (ctx.Option("rain-gain") != null) { CityLook.RainGain = Float(ctx, "rain-gain", CityLook.RainGain); ctx.Note("rainGain", ctx.Option("rain-gain")); }
            if (ctx.Option("unlit-pool-level") != null)
            {
                LookGlobals.UnlitPoolLevel = Float(ctx, "unlit-pool-level", LookGlobals.UnlitPoolLevel);
                ctx.Note("unlitPoolLevel", ctx.Option("unlit-pool-level"));
            }
            if (ctx.Option("unlit-pool-share") != null)
            {
                LookGlobals.UnlitNearPoolShare = Float(ctx, "unlit-pool-share", LookGlobals.UnlitNearPoolShare);
                ctx.Note("unlitPoolShare", ctx.Option("unlit-pool-share"));
            }
            var deck = Floats(ctx, "deck", 3);
            if (deck != null)
            {
                CloudLayer.MinimalDeck = deck[0]; CloudLayer.DeckBand = deck[1]; CloudLayer.DeckHorizon = deck[2];
                ctx.Note("deck", ctx.Option("deck"));
            }
            if (ctx.Option("haze-gain") != null) { FarField.HazeGain = Float(ctx, "haze-gain", 1f); ctx.Note("hazeGain", ctx.Option("haze-gain")); }
            // The GPU Resident Drawer for this run (on: the tier asset's instanced drawing; off: the SRP Batcher alone). Set on the
            // tier's asset before the city loads; the asset recreates the pipeline, and the drawer with it.
            string grd = ctx.Option("grd");
            if ((grd == "on" || grd == "off") && QualitySettings.renderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.gpuResidentDrawerMode = grd == "on" ? GPUResidentDrawerMode.InstancedDrawing : GPUResidentDrawerMode.Disabled;
                // A player does not rebuild the drawer when the asset changes (the editor checks every frame): rebuild it now from
                // the asset's settings (off: disposed with its object dispatcher; on: made).
                typeof(GPUResidentDrawerMode).Assembly.GetType("UnityEngine.Rendering.GPUResidentDrawer")?.GetMethod("Reinitialize",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                    null, System.Type.EmptyTypes, null)?.Invoke(null, null);
                ctx.Note("grd", grd);
            }
            // The job system's worker threads for this run (Unity starts one per logical core but one). A capped job tree
            // (gpu-run's CPU governor: a hard rate cap at half the cores) stalls every thread once a burst of parallel jobs
            // spends its share of the interval; fewer workers keep the bursts inside it.
            if (ctx.Option("job-workers") != null)
            {
                int workers = Mathf.Clamp(Mathf.RoundToInt(Float(ctx, "job-workers", Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount)), 0,
                    Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerMaximumCount);
                Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount = workers;
                ctx.Note("jobWorkers", workers.ToString(CultureInfo.InvariantCulture));
            }
            ctx.Note("jobWorkersActive", Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount.ToString(CultureInfo.InvariantCulture));
            var fog = Floats(ctx, "night-fog", 3);
            if (fog != null)
            {
                CityLight.NightFog = new Color(fog[0] / 255f, fog[1] / 255f, fog[2] / 255f);
                ctx.Note("nightFog", ctx.Option("night-fog"));
            }
        }

        /// <summary>Whether the GPU Resident Drawer draws this frame ("on", "off"; "unknown" when URP's internal check is not there).</summary>
        static string GpuResidentDrawerActive()
        {
            var method = typeof(GPUResidentDrawerMode).Assembly.GetType("UnityEngine.Rendering.GPUResidentDrawer")?.GetMethod("IsEnabled",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, null, System.Type.EmptyTypes, null);
            return method == null ? "unknown" : (bool)method.Invoke(null, null) ? "on" : "off";
        }

        /// <summary>A comma list of exactly <paramref name="count"/> floats, or null.</summary>
        static float[] Floats(SmokeRouteContext ctx, string name, int count)
        {
            string text = ctx.Option(name);
            if (string.IsNullOrEmpty(text)) return null;
            var parts = text.Split(',');
            if (parts.Length != count) return null;
            var v = new float[count];
            for (int i = 0; i < count; i++)
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return null;
            return v;
        }

        static float Float(SmokeRouteContext ctx, string name, float fallback)
        {
            string text = ctx.Option(name);
            return text != null && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
        }

        /// <summary>An "X,Y,Z" option (or "X,Z" when <paramref name="flat"/>: y 0).</summary>
        static Vector3 Vec(SmokeRouteContext ctx, string name, Vector3 fallback, bool flat = false)
        {
            string text = ctx.Option(name);
            if (string.IsNullOrEmpty(text)) return fallback;
            var parts = text.Split(',');
            var v = new float[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return fallback;
            if (flat && v.Length == 2) return new Vector3(v[0], 0f, v[1]);
            return v.Length == 3 ? new Vector3(v[0], v[1], v[2]) : fallback;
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
