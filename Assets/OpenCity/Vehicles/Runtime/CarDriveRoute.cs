using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenCity.City;
using OpenCity.CityData;
using OpenCity.Look;
using OpenCity.Smoke;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// Smoke route car-drive (lane U5): a slice car on U1's imported city with U2's look, driven only by real Input System
    /// keyboard state events, as scripts/driving-smoke.mjs drives the browser build:
    ///  1. the lap: Resources/CarLaps/downtown.json (tools/vehicles/car-lap.mjs, from the browser's own lane graph), driven by
    ///     the browser smoke's pure-pursuit key driver (followRoute: W under the speed target, S over it by 0.9, A/D outside a
    ///     0.065 rad heading error, 8 m/s, 5 m/s through corners), timed in physics ticks (1/120 s) like the browser's steps;
    ///  2. the wall run: from a spot on the lap straight into the building ahead at 30 mph (13.41 m/s), with the same driver,
    ///     then a stop (S + Space). A fixed camera shows the car's front before the run and after it (the car is put back at the
    ///     run's start for that shot, so both frames match); the dent's largest vertex displacement (DentBinding) is logged.
    /// Checks (exit 10): the lap is completed within the browser smoke's time per metre; the wall is hit; the dent moves a vertex
    /// at least 3 cm; no chassis corner goes more than 2 cm past the wall's face (the face found by a ray before the run) and
    /// no PhysX contact is deeper than 2 cm. Physics time (solver + PhysX step + crash bookkeeping, per tick and per rendered frame)
    /// is logged against the 2 ms budget. The numbers go to results.json under "route" and to car-drive.json.
    /// Repeats (lane U5 polish 2, the PhysX step spikes): --laps N drives the lap and the wall run N times, each with a fresh
    /// car from the lap's start, screenshots on the last only; "repeat" in the JSON pools every PhysX step of all N (wall time,
    /// the main thread's and the process's CPU time, the contact reports after the step) with the host's priority and job
    /// object CPU cap, and lists each lap's worst step.
    /// Options after "--": --car ID (mote_hatch, vireo_coupe, halden_suv), --lap NAME, --night 0..1 (lamps on from 0.5),
    /// --hour H, --no-wall, --laps N, --prop-replay (the wall run takes the browser reference's street-prop hit first, from the
    /// lap's wall.props, through PlayerCar.PropImpact: the Unity city's props have no physics yet), --interactive (no script:
    /// the player drives with keyboard or gamepad until Esc; F puts the car back on its wheels where it is, 1/2/3 switch to
    /// Mote/Vireo/Halden, L toggles the lamps).
    /// </summary>
    public static class CarDriveRoute
    {
        public const string Name = "car-drive";
        public const int FailCode = 10;
        public const float GapLimitM = 0.02f, DentMinM = 0.03f, PhysicsBudgetMs = 2f, DentFrameLimitMs = 4f;
        const float Hz = 120f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => SmokeRoutes.Register(Name, ctx => new Drive(ctx).Run());

        sealed class LapData
        {
            public double StartX, StartZ, StartYaw, Metres;
            public List<Vector2> Points = new List<Vector2>(); // JS frame [x, z]
            public double Limit = 8, Corner = 5, CornerError = 0.36, Deadband = 0.065, Pass = 3.2, LookAhead = 4.2, LookPerMps = 0.21, BrakeOver = 0.9;
            public bool HasWall;
            public double WallFromX, WallFromZ, WallX, WallZ, WallMps = 13.4112, WallDistance;
            public string Commit, Name;
            /// <summary>wall.props: per car id, the street prop the browser's car clips on the wall run (--prop-replay).</summary>
            public readonly Dictionary<string, PropHit> Props = new Dictionary<string, PropHit>();

            public static LapData Parse(string name, string json)
            {
                var r = Jn.Obj(MiniJson.Parse(json), "lap");
                var lap = new LapData { Name = name, Commit = Jn.OptStr(Jn.Obj(r, "source"), "commit"), Metres = Jn.Num(r, "metres") };
                var start = Jn.Obj(r, "start");
                var p = Jn.Nums(Jn.Get(start, "position"));
                lap.StartX = p[0]; lap.StartZ = p[2]; lap.StartYaw = Jn.Num(start, "yaw");
                foreach (object o in Jn.Arr(r, "points")) { var q = Jn.Nums(o); lap.Points.Add(new Vector2((float)q[0], (float)q[1])); }
                if (Jn.Opt(r, "driver") is Dictionary<string, object> d)
                {
                    lap.Limit = Jn.Num(d, "limitMps", lap.Limit); lap.Corner = Jn.Num(d, "cornerMps", lap.Corner);
                    lap.CornerError = Jn.Num(d, "cornerError", lap.CornerError); lap.Deadband = Jn.Num(d, "steerDeadband", lap.Deadband);
                    lap.Pass = Jn.Num(d, "passRadius", lap.Pass); lap.LookAhead = Jn.Num(d, "lookAhead", lap.LookAhead);
                    lap.LookPerMps = Jn.Num(d, "lookPerMps", lap.LookPerMps); lap.BrakeOver = Jn.Num(d, "brakeOver", lap.BrakeOver);
                }
                if (Jn.Opt(r, "wall") is Dictionary<string, object> w)
                {
                    var f = Jn.Nums(Jn.Get(w, "from"));
                    var at = Jn.Nums(Jn.Get(w, "wall"));
                    lap.HasWall = true;
                    lap.WallFromX = f[0]; lap.WallFromZ = f[2]; lap.WallX = at[0]; lap.WallZ = at[1];
                    lap.WallMps = Jn.Num(w, "targetMps", lap.WallMps);
                    lap.WallDistance = Jn.Num(w, "distance", 0);
                    if (Jn.Opt(w, "props") is Dictionary<string, object> props)
                        foreach (var kv in props)
                        {
                            if (!(kv.Value is Dictionary<string, object> h)) continue;
                            lap.Props[kv.Key] = new PropHit
                            {
                                LocalPoint = Jn.Nums(Jn.Get(h, "localPoint")), LocalNormal = Jn.Nums(Jn.Get(h, "localNormal")),
                                DeltaV = Jn.Num(h, "deltaV"), Damage = Jn.Num(h, "damage", 0), Source = Jn.OptStr(h, "source"),
                            };
                        }
                }
                return lap;
            }
        }

        /// <summary>
        /// The browser's street-prop hit on the wall run (vehicles propImpact, from browser-lap.mjs's run.wall.crash.log): the
        /// prop crash's crumple report (JS model frame point and normal, delta-v) and its health damage.
        /// </summary>
        sealed class PropHit
        {
            public double[] LocalPoint, LocalNormal;
            public double DeltaV, Damage;
            public string Source;
        }

        /// <summary>What one followRoute run did.</summary>
        sealed class FollowResult
        {
            public bool Done, Hit, TimedOut;
            public long Ticks;
            public float MaxSpeed, ImpactApproachMps;
            public int Segment;
            public readonly List<Vector2> Reached = new List<Vector2>();
        }

        sealed class Drive
        {
            readonly SmokeRouteContext ctx;
            readonly CultureInfo inv = CultureInfo.InvariantCulture;
            FloatingOrigin origin;
            CityStreamer streamer;
            CityLook look;
            Camera cam;
            CarChaseCamera chase;
            PlayerCar car;
            Keyboard keyboard;
            readonly HashSet<Key> held = new HashSet<Key>();
            string carId;
            LapData lap;
            float night;
            double loadSeconds;
            int originShifts;
            // wall face (Unity engine space at the time of the run) and the deepest a chassis corner went past it
            bool haveFace;
            PropHit propReplayed;
            Vector3 facePoint, faceNormal;
            float facePenetration = -1f;
            // --laps: screenshots on the last lap only; every lap's PhysX steps pooled
            bool shots = true;
            readonly List<float> allSimulate = new List<float>();
            readonly List<(int lap, PlayerCar.TickTag tag)> allTags = new List<(int, PlayerCar.TickTag)>();
            readonly List<string> perLap = new List<string>();

            public Drive(SmokeRouteContext ctx) => this.ctx = ctx;

            void Fail(string problem) => ctx.Fail(FailCode, problem);

            float Float(string name, float fallback) =>
                float.TryParse(ctx.Option(name), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

            Vector3 Engine(double jsX, double y, double jsZ) => origin.ToEngine(-jsX, y, jsZ);

            Vector2 JsXZ(Vector3 engine)
            {
                origin.ToWorld(engine, out double x, out _, out double z);
                return new Vector2((float)-x, (float)z);
            }

            static float JsYaw(Transform t) => Mathf.Atan2(-t.forward.x, t.forward.z);

            static Quaternion UnityYaw(double jsYaw) => Quaternion.Euler(0f, (float)(-jsYaw * Mathf.Rad2Deg), 0f);

            /// <summary>The ground under a JS-frame point (Unity engine space), from the city's colliders.</summary>
            Vector3 Ground(double jsX, double jsZ)
            {
                Vector3 p = Engine(jsX, 0, jsZ);
                if (Physics.Raycast(p + Vector3.up * 30f, Vector3.down, out RaycastHit hit, 80f, Physics.DefaultRaycastLayers & ~(1 << PlayerCar.Layer), QueryTriggerInteraction.Ignore))
                    p.y = hit.point.y;
                return p;
            }

            public IEnumerator Run()
            {
                carId = ctx.Option("car") ?? CarCatalog.Slice[0];
                string lapName = ctx.Option("lap") ?? "downtown";
                var lapText = Resources.Load<TextAsset>("CarLaps/" + lapName);
                if (lapText == null) { ctx.Fail(2, $"no Resources/CarLaps/{lapName}.json"); yield break; }
                lap = LapData.Parse(lapName, lapText.text);
                bool interactive = ctx.Flag("interactive");
                night = Float("night", 0f);

                // the city as the look's city route loads it
                if (CityManifest.Load() == null) { ctx.Fail(9, "no CityManifest in the build (a --no-city build has no city)"); yield break; }
                var load = SceneManager.LoadSceneAsync(CityRoute.BootScene, LoadSceneMode.Single);
                if (load == null) { ctx.Fail(9, $"scene {CityRoute.BootScene} is not in the build"); yield break; }
                while (!load.isDone) yield return null;
                streamer = UnityEngine.Object.FindAnyObjectByType<CityStreamer>();
                origin = UnityEngine.Object.FindAnyObjectByType<FloatingOrigin>();
                look = UnityEngine.Object.FindAnyObjectByType<CityLook>();
                cam = Camera.main;
                if (streamer == null || origin == null || cam == null) { ctx.Fail(9, "CityBoot lacks its CityStreamer, FloatingOrigin or main camera"); yield break; }
                if (look != null && CityDressing.Enabled)
                {
                    look.Night = night;
                    look.ClockHour = Float("hour", night >= 0.5f ? 0f : 12f);
                    if (!look.Init()) { ctx.Fail(1, "look init failed: " + look.Problem); yield break; }
                }
                streamer.streamInUpdate = false;
                double started = Time.realtimeSinceStartupAsDouble;
                var loading = streamer.LoadAll();
                while (loading.MoveNext()) yield return loading.Current;
                loadSeconds = Time.realtimeSinceStartupAsDouble - started;
                if (look != null && look.Ready) { look.DressPending(); look.Apply(); }
                Physics.SyncTransforms();

                if (!interactive)
                {
                    // Other jobs' windows can take the focus on a shared GPU machine; keep the devices live without it (PlayerRoute).
                    Application.runInBackground = true;
                    InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                    keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
                    Keys();
                }

                try { car = PlayerCar.Spawn(carId, Ground(lap.StartX, lap.StartZ) + Vector3.up * 0.1f, UnityYaw(lap.StartYaw)); }
                catch (Exception e) { ctx.Fail(9, e.Message); yield break; }
                car.Lights = night >= 0.5f;
                cam.nearClipPlane = 0.05f;
                chase = cam.gameObject.AddComponent<CarChaseCamera>();
                chase.car = car;
                origin.focus = car.transform;
                streamer.focus = car.transform;
                origin.Shifted += OnShift;

                yield return Ticks(180); // settle on the springs (1.5 s)
                yield return Shot("car-idle");
                if (interactive)
                {
                    yield return Interactive();
                    yield break;
                }

                int laps = Math.Max(1, (int)Float("laps", 1f));
                _ = CpuClock.CyclesPerMs; // the cycle counter's rate, measured now rather than in a measured tick
                FollowResult lapResult = null, wall = null;
                float lapContact = 0f, wallContact = 0f, beforeDisp = 0f;
                double lapSeconds = 0, lapDistance = 0, dent = 0;
                for (int repeat = 0; repeat < laps; repeat++)
                {
                    shots = repeat == laps - 1;
                    haveFace = false;
                    facePenetration = -1f;
                    if (repeat > 0) yield return Respawn();
                    // ---- the lap ----
                    car.Measure = true;
                    car.Rig.ResetPenetration();
                    lapResult = new FollowResult();
                    yield return Follow(lap.Points, lap.Limit, false, lapResult, lap.Metres, shotsAt: new[] { 0.2f, 0.5f, 0.8f });
                    lapContact = car.Rig.WorstPenetrationM;
                    lapSeconds = lapResult.Ticks / (double)Hz;
                    lapDistance = car.Rig.DistanceM;
                    if (!lapResult.Done) Fail($"the {carId} did not finish the lap (segment {lapResult.Segment} of {lap.Points.Count}, {(lapResult.TimedOut ? "timed out" : "stopped")})");
                    yield return Stop();
                    yield return Shot("car-lap-end");

                    // ---- the wall run ----
                    wall = new FollowResult();
                    beforeDisp = 0f;
                    if (lap.HasWall && !ctx.Flag("no-wall"))
                    {
                        Vector3 from = Ground(lap.WallFromX, lap.WallFromZ) + Vector3.up * 0.1f;
                        double yaw = Math.Atan2(lap.WallX - lap.WallFromX, lap.WallZ - lap.WallFromZ);
                        car.Place(from, UnityYaw(yaw));
                        car.Rig.ContactLog.Clear(); // the wall's points only (the crash log below starts at the wall too)
                        chase.Snap();
                        yield return Ticks(120);
                        beforeDisp = (float)car.Dents.MaxDisplacementM;
                        yield return FixedShot("car-dent-before");
                        // --prop-replay: the street prop the browser's car clips about 2.5 s before the wall (the Unity city's props
                        // have no physics yet), through the same propImpact path, before the run: its dent and zone damage come first,
                        // as in the browser
                        propReplayed = null;
                        if (ctx.Flag("prop-replay") && lap.Props.TryGetValue(carId, out PropHit prop))
                        {
                            car.PropImpact(new GameSystems.Vehicles.Vec3(prop.LocalPoint[0], prop.LocalPoint[1], prop.LocalPoint[2]),
                                new GameSystems.Vehicles.Vec3(prop.LocalNormal[0], prop.LocalNormal[1], prop.LocalNormal[2]), prop.DeltaV, prop.Damage);
                            propReplayed = prop;
                        }
                        // the wall's face on the run's line, from a ray at bumper height
                        Vector3 at = Engine(lap.WallX, 0, lap.WallZ);
                        Vector3 dir = at - from; dir.y = 0f; dir.Normalize();
                        haveFace = Physics.Raycast(from + Vector3.up * 0.5f, dir, out RaycastHit face, 150f, Physics.DefaultRaycastLayers & ~(1 << PlayerCar.Layer), QueryTriggerInteraction.Ignore);
                        if (haveFace) { facePoint = face.point; faceNormal = face.normal; facePenetration = 0f; }
                        car.Rig.ResetPenetration();
                        // aim past the wall so the route never counts as "passed" before the car meets it
                        Vector2 a = new Vector2((float)lap.WallX, (float)lap.WallZ), f2 = new Vector2((float)lap.WallFromX, (float)lap.WallFromZ);
                        Vector2 beyond = a + (a - f2).normalized * 12f;
                        yield return Follow(new List<Vector2> { beyond }, lap.WallMps, true, wall, lap.WallDistance + 12);
                        if (!wall.Hit) Fail($"the {carId} did not hit the wall ({(wall.TimedOut ? "timed out" : "reached the end")})");
                        Keys();
                        yield return Ticks(30);
                        yield return Shot("car-wall-hit");
                        yield return Stop();
                        yield return Ticks(60);
                        // the crush runs on a worker and uploads over frames (DentBinding.Pump): measure until it has landed
                        yield return DentsSettled();
                        car.Measure = false;
                        car.Place(from, UnityYaw(yaw));
                        chase.Snap();
                        yield return Ticks(60);
                        yield return DentsSettled();
                        yield return FixedShot("car-dent-after");
                        chase.enabled = true;
                        chase.Snap();
                    }
                    car.Measure = false;
                    wallContact = car.Rig.WorstPenetrationM;
                    yield return Ticks(30);

                    dent = car.Dents.MaxDisplacementM;
                    if (lap.HasWall && !ctx.Flag("no-wall"))
                    {
                        if (dent < DentMinM) Fail(FormattableString.Invariant($"the wall hit dented the {carId} by {dent * 100:0.0} cm (at least {DentMinM * 100:0} cm)"));
                        if (facePenetration > GapLimitM) Fail(FormattableString.Invariant($"a chassis corner went {facePenetration * 100:0.0} cm past the wall's face (at most {GapLimitM * 100:0} cm)"));
                    }
                    if (Mathf.Max(lapContact, wallContact) > GapLimitM) Fail(FormattableString.Invariant($"a PhysX contact went {Mathf.Max(lapContact, wallContact) * 100:0.0} cm deep (at most {GapLimitM * 100:0} cm)"));
                    Pool(repeat, lapResult, wall, lapSeconds, dent);
                }

                string json = Json(lapResult, lapSeconds, lapDistance, lapContact, wall, wallContact, beforeDisp);
                ctx.Json = json;
                try { File.WriteAllText(Path.Combine(ctx.OutDir, "car-drive.json"), json + "\n"); } catch (Exception e) { Debug.LogWarning($"car-drive: {e.Message}"); }
                ctx.Note("car", carId);
                ctx.Note("lapSeconds", lapSeconds.ToString("F2", inv));
                ctx.Note("dentCm", (dent * 100).ToString("F1", inv));
            }

            /// <summary>A fresh car at the lap's start (the next of --laps), settled on its springs.</summary>
            IEnumerator Respawn()
            {
                bool lights = car.Lights;
                car.enabled = false;
                UnityEngine.Object.Destroy(car.gameObject);
                car = PlayerCar.Spawn(carId, Ground(lap.StartX, lap.StartZ) + Vector3.up * 0.1f, UnityYaw(lap.StartYaw));
                car.Lights = lights;
                chase.car = car;
                origin.focus = car.transform;
                streamer.focus = car.transform;
                chase.Snap();
                yield return Ticks(180);
            }

            /// <summary>One lap's PhysX steps into the pool, and its line of the per-lap table.</summary>
            void Pool(int repeat, FollowResult lapResult, FollowResult wall, double lapSeconds, double dent)
            {
                allSimulate.AddRange(car.SimulateMs);
                foreach (var t in car.TickTags) allTags.Add((repeat, t));
                var worst = car.TickTags.Count == 0 ? default : car.TickTags.OrderByDescending(t => t.SimulateMs).First();
                perLap.Add(string.Format(inv, "{{\"lap\":{0},\"done\":{1},\"seconds\":{2:0.00},\"wallHit\":{3},\"crumples\":{4},\"dentCm\":{5:0.0},\"ticks\":{6},\"simulateMaxMs\":{7:0.000},\"over2Ms\":{8},\"over1Ms\":{9},\"worstTick\":{10},\"worstThreadMs\":{11:0.000},\"worstProcessMs\":{12:0.000},\"worstTouching\":{13}}}",
                    repeat, lapResult.Done ? "true" : "false", lapSeconds, wall.Hit ? "true" : "false", car.CrashLog.Count(c => c.Crumple), dent * 100,
                    car.SimulateMs.Count, car.SimulateMs.Count == 0 ? 0f : car.SimulateMs.Max(), car.SimulateMs.Count(x => x > 2f), car.SimulateMs.Count(x => x > 1f),
                    worst.Tick, worst.ThreadMs, worst.ProcessMs, worst.Touching));
            }

            /// <summary>The pooled PhysX steps of every lap (--laps) and what the host does to the process.</summary>
            string Repeat()
            {
                var job = CpuClock.Job();
                var worst = allTags.OrderByDescending(t => t.tag.SimulateMs).Take(12).Select(t => string.Format(inv,
                    "{{\"lap\":{0},\"tick\":{1},\"ms\":{2:0.000},\"threadMs\":{3:0.000},\"processMs\":{4:0.000},\"contactMs\":{5:0.000},\"contactPairs\":{6},\"touching\":{7},\"gc\":{8},\"dentWorking\":{9},\"sincePlace\":{10},\"speedMps\":{11:0.00}}}",
                    t.lap, t.tag.Tick, t.tag.SimulateMs, t.tag.ThreadMs, t.tag.ProcessMs, t.tag.ContactMs, t.tag.ContactPairs, t.tag.Touching, t.tag.Gc,
                    t.tag.DentWorking ? "true" : "false", t.tag.SincePlace, t.tag.SpeedMps));
                var thread = allTags.Select(t => t.tag.ThreadMs).ToList();
                var process = allTags.Select(t => t.tag.ProcessMs).ToList();
                var contact = allTags.Where(t => t.tag.ContactPairs > 0).Select(t => t.tag.ContactMs).ToList();
                return string.Format(inv, "{{\"laps\":{0},\"ticks\":{1},\"simulateMs\":{2},\"threadMs\":{3},\"processMs\":{4},\"contactMs\":{5},\"over2Ms\":{6},\"over1Ms\":{7},\"limitMs\":2,\"worst\":[{8}],\"perLap\":[{9}],\"host\":{{\"cpuClock\":{10},\"cyclesPerMs\":{11:0},\"priorityClass\":\"0x{12:x}\",\"inJob\":{13},\"jobCpuRateFlags\":{14},\"jobCpuRate\":{15},\"processors\":{16}}}}}",
                    perLap.Count, allSimulate.Count, Stats(allSimulate), Stats(thread), Stats(process), Stats(contact), allSimulate.Count(x => x > 2f), allSimulate.Count(x => x > 1f),
                    string.Join(",", worst), string.Join(",", perLap), CpuClock.Available ? "true" : "false", CpuClock.CyclesPerMs, CpuClock.PriorityClass(),
                    job.inJob ? "true" : "false", job.flags, job.rate, SystemInfo.processorCount);
            }

            void OnShift(Vector3 delta)
            {
                originShifts++;
                car?.Shift(delta);
                facePoint += delta;
                chase?.Snap();
            }

            /// <summary>Frames until the dent queue is empty and every staged range is on the GPU, at most 10 s.</summary>
            IEnumerator DentsSettled()
            {
                float guard = Time.realtimeSinceStartup + 10f;
                while (car.Dents != null && car.Dents.Busy && Time.realtimeSinceStartup < guard) yield return null;
                if (car.Dents != null && car.Dents.Busy) Fail("the dent queue did not settle within 10 s");
            }

            IEnumerator Ticks(long n)
            {
                long end = car.Rig.Ticks + n;
                float guard = Time.realtimeSinceStartup + 30f;
                while (car.Rig.Ticks < end && Time.realtimeSinceStartup < guard) yield return null;
            }

            void Keys(params Key[] keys)
            {
                if (keyboard == null) return;
                held.Clear();
                foreach (var k in keys) held.Add(k);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(held.ToArray()));
            }

            void Set(Key key, bool down)
            {
                if (held.Contains(key) == down) return;
                if (down) held.Add(key); else held.Remove(key);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(held.ToArray()));
            }

            /// <summary>S and Space until the car has stopped (the browser smoke's stop after the wall), at most 4 s.</summary>
            IEnumerator Stop()
            {
                Keys(Key.S, Key.Space);
                long end = car.Rig.Ticks + 480;
                while (car.Rig.Ticks < end && car.Rig.Body.linearVelocity.magnitude >= 0.43f) yield return null;
                Keys();
                yield return Ticks(12);
            }

            /// <summary>
            /// scripts/driving-smoke.mjs followRoute: pure pursuit on the waypoints with real keys, deciding every second tick
            /// (the browser decides once an animation frame, 60 Hz). Times out at max(85 s, 0.506 s per metre) of game time.
            /// </summary>
            IEnumerator Follow(List<Vector2> waypoints, double limit, bool stopOnImpact, FollowResult result, double metres, float[] shotsAt = null)
            {
                var points = new List<Vector2> { JsXZ(car.Model.position) };
                points.AddRange(waypoints);
                int segment = 0, impacts = car.Rig.Crashes.Impacts, nextShot = 0;
                long startTicks = car.Rig.Ticks, lastDecision = -2;
                double deadlineTicks = Math.Max(85.0, metres * 0.506) * Hz;
                float lastSpeed = 0f;
                double travelled = 0;
                Vector2 lastPos = points[0];
                try
                {
                    while (true)
                    {
                        yield return null;
                        long ticks = car.Rig.Ticks - startTicks;
                        if (haveFace && stopOnImpact) TrackFace();
                        if (ticks > deadlineTicks) { result.TimedOut = true; result.Ticks = ticks; result.Segment = segment; yield break; }
                        if (ticks - lastDecision < 2) continue;
                        lastDecision = ticks;
                        Vector2 pos = JsXZ(car.Model.position);
                        travelled += (pos - lastPos).magnitude;
                        lastPos = pos;
                        float yaw = JsYaw(car.Model);
                        float speed = (float)car.Rig.SignedSpeed;
                        result.MaxSpeed = Mathf.Max(result.MaxSpeed, speed);
                        if (stopOnImpact && car.Rig.Crashes.Impacts > impacts)
                        {
                            result.Hit = true; result.Ticks = ticks; result.ImpactApproachMps = lastSpeed; result.Segment = segment;
                            yield break;
                        }
                        lastSpeed = speed;
                        if (shotsAt != null && nextShot < shotsAt.Length && travelled >= shotsAt[nextShot] * metres)
                        {
                            nextShot++;
                            yield return Shot($"car-lap-{nextShot}");
                        }

                        Vector2 from = points[segment], to = points[segment + 1];
                        Vector2 d = to - from;
                        float length = d.magnitude;
                        float progress = Vector2.Dot(pos - from, d) / length;
                        bool passed = (pos - to).magnitude < lap.Pass || progress >= length;
                        if (passed)
                        {
                            result.Reached.Add(pos);
                            segment++;
                            if (segment == points.Count - 1) { result.Done = true; result.Ticks = ticks; result.Segment = segment; yield break; }
                        }
                        double ahead = (passed ? 0 : Math.Max(0, progress)) + lap.LookAhead + Math.Max(0, speed) * lap.LookPerMps;
                        Vector2 target = points[points.Count - 1];
                        for (int k = segment; k < points.Count - 1; k++)
                        {
                            Vector2 s = points[k], e = points[k + 1];
                            float dist = (e - s).magnitude;
                            if (ahead <= dist || k == points.Count - 2) { target = s + (e - s) * Mathf.Min(1f, (float)(ahead / dist)); break; }
                            ahead -= dist;
                        }
                        float desired = Mathf.Atan2(target.x - pos.x, target.y - pos.y);
                        float error = Mathf.Atan2(Mathf.Sin(desired - yaw), Mathf.Cos(desired - yaw));
                        Set(Key.A, error > lap.Deadband);
                        Set(Key.D, error < -lap.Deadband);
                        double speedTarget = stopOnImpact ? limit : Math.Min(limit, Math.Abs(error) > lap.CornerError ? lap.Corner : lap.Limit);
                        Set(Key.W, speed < speedTarget);
                        Set(Key.S, speed > speedTarget + lap.BrakeOver);
                        result.Segment = segment;
                    }
                }
                finally { Keys(); }
            }

            /// <summary>The deepest any chassis box corner is past the wall's face plane (m; negative = in front of it).</summary>
            void TrackFace()
            {
                foreach (var box in car.Rig.Colliders)
                {
                    Vector3 h = box.size * 0.5f;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 local = box.center + new Vector3((i & 1) == 0 ? -h.x : h.x, (i & 2) == 0 ? -h.y : h.y, (i & 4) == 0 ? -h.z : h.z);
                        Vector3 world = box.transform.TransformPoint(local);
                        float depth = -Vector3.Dot(world - facePoint, faceNormal);
                        if (depth > facePenetration) facePenetration = depth;
                    }
                }
            }

            IEnumerator Shot(string name)
            {
                if (!shots) yield break;
                yield return new WaitForEndOfFrame();
                ctx.Shot(name);
                // the capture and PNG encode run here, at the end of this frame: the next frame's dt carries them
                car?.MarkFrame("shot:" + name);
            }

            /// <summary>The car's front three-quarter from a camera fixed to the car (the same framing before and after the hit).</summary>
            IEnumerator FixedShot(string name)
            {
                if (!shots) yield break;
                chase.enabled = false;
                Vector3 dims = car.Data.DimensionsM;
                Transform t = car.Model;
                Vector3 eye = t.TransformPoint(new Vector3(dims.x * 1.35f, 1.35f, dims.z * 0.5f + 3.1f));
                Vector3 at = t.TransformPoint(new Vector3(0f, 0.55f, dims.z * 0.38f));
                float fov = cam.fieldOfView;
                cam.fieldOfView = 50f;
                cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye, Vector3.up));
                yield return Shot(name);
                cam.fieldOfView = fov;
                chase.enabled = true;
            }

            IEnumerator Interactive()
            {
                car.AcceptInput = true;
                Debug.Log("car-drive: interactive. Drive with W/A/S/D or a gamepad; F puts the car back on its wheels, 1/2/3 switch cars, L lamps, Esc ends.");
                while (true)
                {
                    yield return null;
                    var kb = Keyboard.current;
                    if (kb != null && kb.escapeKey.wasPressedThisFrame) break;
                    string next = null;
                    if (kb != null)
                    {
                        if (kb.digit1Key.wasPressedThisFrame) next = CarCatalog.Slice[0];
                        if (kb.digit2Key.wasPressedThisFrame) next = CarCatalog.Slice[1];
                        if (kb.digit3Key.wasPressedThisFrame) next = CarCatalog.Slice[2];
                    }
                    Vector3 here = car.Model.position;
                    Quaternion upright = Quaternion.Euler(0f, car.Model.eulerAngles.y, 0f);
                    if (next != null && next != carId)
                    {
                        bool lights = car.Lights;
                        car.enabled = false;
                        UnityEngine.Object.Destroy(car.gameObject);
                        carId = next;
                        car = PlayerCar.Spawn(carId, here + Vector3.up * 0.3f, upright);
                        car.Lights = lights;
                        chase.car = car;
                        origin.focus = car.transform;
                        streamer.focus = car.transform;
                        chase.Snap();
                    }
                    else if (car.Intent.Enter)
                    {
                        car.Place(here + Vector3.up * 0.4f, upright);
                        chase.Snap();
                    }
                }
            }

            static float Percentile(List<float> v, float p)
            {
                if (v.Count == 0) return 0f;
                var s = v.OrderBy(x => x).ToList();
                return s[Mathf.Clamp(Mathf.CeilToInt(p * s.Count) - 1, 0, s.Count - 1)];
            }

            // FrameTimingManager's view of measured frame i (U5 polish 2, the untagged long frames): the largest render-thread, GPU,
            // present-wait and whole-frame CPU time of the frames that started in its interval, or null when none came in
            string TimingJson(int i)
            {
                var t = car.TimingOf(i);
                if (t == null) return "null";
                var v = t.Value;
                return string.Format(inv, "{{\"renderThreadMs\":{0:0.00},\"gpuMs\":{1:0.00},\"presentWaitMs\":{2:0.00},\"cpuFrameMs\":{3:0.00},\"frames\":{4}}}",
                    v.render, v.gpu, v.presentWait, v.cpu, v.frames);
            }

            string Stats(List<float> v) => v.Count == 0 ? "null" : string.Format(inv, "{{\"n\":{0},\"mean\":{1:0.0000},\"p50\":{2:0.0000},\"p95\":{3:0.0000},\"p99\":{4:0.0000},\"max\":{5:0.0000}}}",
                v.Count, v.Average(), Percentile(v, 0.5f), Percentile(v, 0.95f), Percentile(v, 0.99f), v.Max());

            static string VehicleDamageZone(GameSystems.Vehicles.DamageZone zone) => GameSystems.Vehicles.VehicleDamage.ZoneName(zone);

            static string V2(Vector2 v) => string.Format(CultureInfo.InvariantCulture, "[{0:0.###},{1:0.###}]", v.x, v.y);

            string Json(FollowResult lapResult, double lapSeconds, double lapDistance, float lapContact, FollowResult wall, float wallContact, float beforeDisp)
            {
                // a 60 Hz frame holds two ticks: the sum of each pair of consecutive ticks is the physics cost of such a frame
                var pairs = new List<float>();
                for (int i = 0; i + 1 < car.TickMs.Count; i += 2) pairs.Add(car.TickMs[i] + car.TickMs[i + 1]);
                float frameP95 = Percentile(car.FrameMs, 0.95f), pairP95 = Percentile(pairs, 0.95f);
                var dent = car.LastDent;
                var sb = new StringBuilder();
                sb.Append('{');
                sb.AppendFormat(inv, "\"car\":\"{0}\",\"name\":\"{1}\",\"tier\":\"{2}\",\"dynamicsTier\":\"{3}\",\"crumpleTier\":\"{2}\",\"carData\":\"{4}\"",
                    carId, car.Data.Name, QualityTiers.Current, car.Rig.Chassis.Tier, car.Data.Commit);
                sb.AppendFormat(inv, ",\"timestep\":{{\"hz\":{0},\"mode\":\"{1}\",\"maxCatchUpS\":{2}}}", Hz, "SimulationMode.Script, one PhysX step per solver tick", PlayerCar.MaxCatchUpSeconds);
                sb.AppendFormat(inv, ",\"city\":{{\"loadSeconds\":{0:0.00},\"look\":{1},\"night\":{2:0.00},\"lights\":{3},\"originShifts\":{4}}}",
                    loadSeconds, look != null && look.Ready ? "true" : "false", night, car.Lights ? "true" : "false", originShifts);
                sb.AppendFormat(inv, ",\"lap\":{{\"name\":\"{0}\",\"source\":\"{1}\",\"metres\":{2:0.0},\"points\":{3},\"done\":{4},\"ticks\":{5},\"seconds\":{6:0.000},\"maxSpeedMps\":{7:0.00},\"odometerM\":{8:0.0},\"contactDepthM\":{9:0.0000},\"reached\":[{10}]}}",
                    lap.Name, lap.Commit, lap.Metres, lap.Points.Count, lapResult.Done ? "true" : "false", lapResult.Ticks, lapSeconds, lapResult.MaxSpeed, lapDistance, lapContact,
                    string.Join(",", lapResult.Reached.Select(V2)));
                sb.AppendFormat(inv, ",\"wall\":{{\"hit\":{0},\"targetMps\":{1:0.000},\"approachMps\":{2:0.000},\"impactNormalMps\":{3:0.000},\"deltaV\":{4:0.000},\"maxSpeedMps\":{5:0.00},\"facePenetrationM\":{6:0.0000},\"faceFound\":{7},\"contactDepthM\":{8:0.0000},\"health\":{9:0.000}}}",
                    wall.Hit ? "true" : "false", lap.WallMps, wall.ImpactApproachMps, car.LastImpactSpeed, car.LastImpactDeltaV, wall.MaxSpeed, facePenetration, haveFace ? "true" : "false", wallContact, car.Rig.Damage.Health);
                sb.AppendFormat(inv, ",\"dent\":{{\"maxDisplacementM\":{0:0.0000},\"beforeM\":{1:0.0000},\"hits\":{2},\"depthM\":{3},\"radiusM\":{4},\"vertices\":{5},\"meshes\":{6},\"ms\":{7:0.00},\"deformableVertices\":{8},\"parts\":{9},\"minM\":{10},\"shots\":[\"car-dent-before.png\",\"car-dent-after.png\"]",
                    car.Dents.MaxDisplacementM, beforeDisp, car.DentHits, dent.HasValue ? dent.Value.Depth.ToString("0.0000", inv) : "null", dent.HasValue ? dent.Value.Radius.ToString("0.0000", inv) : "null",
                    dent.HasValue ? dent.Value.Vertices : 0, dent.HasValue ? dent.Value.Meshes : 0, car.DentMs, car.Dents.DeformableVertices, car.Dents.Parts, DentMinM);
                // async write-back: the crush's worker time, and the main thread's share per measured frame (upload + bookkeeping)
                var dentFrames = car.FrameDentMs.Where(x => x > 0.05f).ToList();
                sb.AppendFormat(inv, ",\"async\":{{\"mode\":\"worker crush + SetVertexBufferData ranges\",\"budgetMs\":{0},\"workerMs\":{1:0.00},\"twinParts\":{2},\"worstFrameMs\":{3:0.000},\"mainThreadFrameMs\":{4},\"limitMs\":{5}}}}}",
                    PlayerCar.DentBudgetMs, car.Dents.LastWorkerMs, car.Dents.TwinParts, car.DentWorstFrameMs, Stats(dentFrames), DentFrameLimitMs);
                // physics.frameDtMs leaves out the frames that took a screenshot or teleported the car: the synchronous capture,
                // PNG encode and file write (and the GC they trigger) land in the next frame's dt, 160-190 ms on the 5090 (U5
                // polish attribution); frameDtRawMs keeps every frame
                var clean = new List<float>();
                for (int i = 0; i < car.FrameDtMs.Count; i++)
                {
                    string tag = i < car.FrameTags.Count ? car.FrameTags[i] : null;
                    if (tag == null || !(tag.Contains("shot:") || tag.Contains("place"))) clean.Add(car.FrameDtMs[i]);
                }
                sb.AppendFormat(inv, ",\"physics\":{{\"budgetMs\":{0},\"tickMs\":{1},\"simulateMs\":{2},\"frameMs\":{3},\"ticksPerFrame\":{4:0.00},\"per60HzFrameMs\":{5},\"frameP95Ms\":{6:0.0000},\"per60HzFrameP95Ms\":{7:0.0000},\"withinBudget\":{8},\"suspensionRays\":{9},\"frameP99Ms\":{10:0.0000},\"frameMaxMs\":{11:0.0000},\"frameDtMs\":{12},\"frameDtRawMs\":{13}}}",
                    PhysicsBudgetMs, Stats(car.TickMs), Stats(car.SimulateMs), Stats(car.FrameMs), car.FrameTicks.Count == 0 ? 0 : car.FrameTicks.Average(), Stats(pairs),
                    frameP95, pairP95, pairP95 <= PhysicsBudgetMs ? "true" : "false", car.Rig.Physics.Rays,
                    Percentile(car.FrameMs, 0.99f), car.FrameMs.Count == 0 ? 0f : car.FrameMs.Max(), Stats(clean), Stats(car.FrameDtMs));
                // attribution (U5 polish): the longest frames with what they carried (a screenshot, a teleport, a GC), the frame
                // statistics without the screenshot and teleport frames (harness work, not the game's), and the slowest PhysX steps
                // with what was going on (a GC during the step, a dent crush on its worker, ticks since a teleport, the contact offset)
                var worstFrames = Enumerable.Range(0, car.FrameDtMs.Count).OrderByDescending(i => car.FrameDtMs[i]).Take(6)
                    .Select(i => string.Format(inv, "{{\"frame\":{0},\"ms\":{1:0.00},\"tag\":{2}}}", i, car.FrameDtMs[i],
                        i < car.FrameTags.Count && car.FrameTags[i] != null ? "\"" + car.FrameTags[i] + "\"" : "null"));
                // the longest frames the statistics keep (no screenshot, no teleport), to name what is left
                var worstClean = Enumerable.Range(0, car.FrameDtMs.Count)
                    .Where(i => { string g = i < car.FrameTags.Count ? car.FrameTags[i] : null; return g == null || !(g.Contains("shot:") || g.Contains("place")); })
                    .OrderByDescending(i => car.FrameDtMs[i]).Take(4)
                    .Select(i => string.Format(inv, "{{\"frame\":{0},\"ms\":{1:0.00},\"tag\":{2},\"processCpuMs\":{3:0.00},\"mainCpuMs\":{4:0.00},\"timing\":{5}}}", i, car.FrameDtMs[i],
                        i < car.FrameTags.Count && car.FrameTags[i] != null ? "\"" + car.FrameTags[i] + "\"" : "null",
                        i < car.FrameCpuMs.Count ? car.FrameCpuMs[i] : 0f, i < car.FrameMainMs.Count ? car.FrameMainMs[i] : 0f, TimingJson(i)));
                var worstTicks = car.TickTags.OrderByDescending(t => t.SimulateMs).Take(6)
                    .Select(t => string.Format(inv, "{{\"tick\":{0},\"ms\":{1:0.000},\"gc\":{2},\"dentWorking\":{3},\"sincePlace\":{4},\"contactOffsetM\":{5:0.000},\"offsetChanged\":{6},\"touching\":{7},\"speedMps\":{8:0.00}}}",
                        t.Tick, t.SimulateMs, t.Gc, t.DentWorking ? "true" : "false", t.SincePlace, t.ContactOffsetM, t.OffsetChanged ? "true" : "false", t.Touching, t.SpeedMps));
                var quietTicks = car.TickTags.Where(t => t.Gc == 0).Select(t => t.SimulateMs).ToList();
                sb.AppendFormat(inv, ",\"attribution\":{{\"frameDtCleanMs\":{0},\"framesExcluded\":{1},\"worstFrames\":[{2}],\"worstSimulate\":[{3}],\"simulateGcTicks\":{4},\"simulateNoGcMs\":{5},\"dentWorkingTicks\":{6},\"worstCleanFrames\":[{7}]}}",
                    Stats(clean), car.FrameDtMs.Count - clean.Count, string.Join(",", worstFrames), string.Join(",", worstTicks),
                    car.TickTags.Count(t => t.Gc > 0), Stats(quietTicks), car.TickTags.Count(t => t.DentWorking), string.Join(",", worstClean));
                // the crash bookkeeping, event by event (onsets, crumple steps, damage), as browser-lap.mjs records the browser's
                var crash = car.CrashLog.Select(c => string.Format(inv,
                    "{{\"tick\":{0},\"crash\":{1},\"onset\":{2},\"crumple\":{3},\"deltaV\":{4:0.000},\"speed\":{5:0.000},\"damage\":{6:0.0000},\"health\":{7:0.0000},\"zone\":\"{8}\",\"localPoint\":[{9:0.000},{10:0.000},{11:0.000}],\"localNormal\":[{12:0.000},{13:0.000},{14:0.000}]}}",
                    c.Tick, c.Crash, c.Onset ? "true" : "false", c.Crumple ? "true" : "false", c.DeltaV, c.Speed, c.Damage, c.Health, VehicleDamageZone(c.Zone),
                    c.LocalPoint.X, c.LocalPoint.Y, c.LocalPoint.Z, c.LocalNormal.X, c.LocalNormal.Y, c.LocalNormal.Z));
                // the PhysX points behind the first crash's reports (its first 4 ticks): which box, where, how far apart, which made the
                // manifold (Kept) and which box stood for the crash (Chosen)
                long logStart = car.Rig.ContactLog.Count > 0 ? car.Rig.ContactLog[0].Tick : long.MaxValue;
                long firstCrash = car.CrashLog.Where(c => c.Tick >= logStart).Select(c => c.Tick).DefaultIfEmpty(-1).First();
                var points = car.Rig.ContactLog.Where(p => firstCrash >= 0 && p.Tick >= firstCrash && p.Tick < firstCrash + 4).Select(p => string.Format(inv,
                    "{{\"tick\":{0},\"box\":{1},\"point\":[{2:0.000},{3:0.000},{4:0.000}],\"separation\":{5:0.0000},\"kept\":{6},\"chosen\":{7},\"triangle\":{8},\"faceY\":[{9:0.000},{10:0.000}],\"faceX\":[{11:0.000},{12:0.000}]}}",
                    p.Tick, p.Box, p.Point.X, p.Point.Y, p.Point.Z, p.Separation, p.Kept ? "true" : "false", p.Chosen ? "true" : "false",
                    p.Triangle, Math.Min(p.FaceMin.Y, p.FaceMax.Y), Math.Max(p.FaceMin.Y, p.FaceMax.Y),
                    Math.Min(p.FaceMin.X, p.FaceMax.X), Math.Max(p.FaceMin.X, p.FaceMax.X)));
                sb.AppendFormat(inv, ",\"crash\":{{\"crumples\":{0},\"zones\":[{1}],\"broken\":{{\"cracked\":{2},\"lamps\":{3},\"names\":[{4}]}},\"log\":[{5}],\"contacts\":[{6}]}}",
                    car.CrashLog.Count(c => c.Crumple), string.Join(",", car.Rig.Damage.Zones.Select(z => z.ToString("0.0000", inv))),
                    car.Dents.CrackedPanes, car.Dents.BrokenLamps, string.Join(",", car.Dents.BrokenNames.Select(n => "\"" + n + "\"")), string.Join(",", crash),
                    string.Join(",", points));
                // --prop-replay: the browser's street-prop hit, replayed before the wall run (null without it)
                sb.Append(",\"propReplay\":");
                if (propReplayed == null) sb.Append("null");
                else sb.AppendFormat(inv, "{{\"localPoint\":[{0:0.0000},{1:0.0000},{2:0.0000}],\"localNormal\":[{3:0.0000},{4:0.0000},{5:0.0000}],\"deltaV\":{6:0.0000},\"damage\":{7:0.0000},\"source\":\"{8}\"}}",
                    propReplayed.LocalPoint[0], propReplayed.LocalPoint[1], propReplayed.LocalPoint[2], propReplayed.LocalNormal[0], propReplayed.LocalNormal[1],
                    propReplayed.LocalNormal[2], propReplayed.DeltaV, propReplayed.Damage, propReplayed.Source ?? "");
                sb.AppendFormat(inv, ",\"body\":{{\"layer\":{0},\"layerName\":\"{1}\",\"paint\":\"{2}\",\"paintMaterials\":{3},\"darkLamps\":{4}}}",
                    car.gameObject.layer, LayerMask.LayerToName(car.gameObject.layer), car.Paint, car.Visual.PaintCount, car.Visual.DarkLampCount);
                // the browser's damage rig (visuals.js stats.parts): node -> open, cracked or detached
                var modes = car.Parts?.Modes() ?? new Dictionary<string, string>();
                sb.AppendFormat(inv, ",\"damageParts\":{{\"rigParts\":{0},\"open\":{1},\"cracked\":{2},\"detached\":{3},\"modes\":{{{4}}}}}",
                    car.Parts?.Count ?? 0, car.Parts?.Opened ?? 0, car.Parts?.Cracked ?? 0, car.Parts?.Detached ?? 0,
                    string.Join(",", modes.OrderBy(m => m.Key).Select(m => $"\"{m.Key}\":\"{m.Value}\"")));
                sb.AppendFormat(inv, ",\"audio\":{{\"gain\":{0:0.000},\"pitch\":{1:0.000},\"clip\":\"CarAudio/engine-loop\"}}", car.EngineGain, car.EnginePitch);
                sb.AppendFormat(inv, ",\"lamps\":{{\"beamsOn\":{0},\"lit\":{1},\"poolsOn\":{2}}}", look?.Lights?.BeamsOn ?? 0, car.Lights ? "true" : "false", look?.Lights?.PoolsOn ?? 0);
                sb.AppendFormat(inv, ",\"input\":{{\"via\":\"InputSystem.QueueStateEvent\",\"keyboard\":{0}}}", keyboard != null ? "true" : "false");
                sb.AppendFormat(inv, ",\"limits\":{{\"gapM\":{0},\"dentM\":{1},\"physicsMs\":{2}}}", GapLimitM, DentMinM, PhysicsBudgetMs);
                sb.Append(",\"repeat\":").Append(Repeat());
                sb.Append('}');
                return sb.ToString();
            }
        }
    }
}
