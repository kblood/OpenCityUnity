using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameSystems.Traffic;
using OpenCity.City;
using OpenCity.CityData;
using OpenCity.Look;
using OpenCity.Smoke;
using OpenCity.Tiers;
using OpenCity.Traffic;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace OpenCity.TwoWheel.Ride
{
    /// <summary>
    /// Smoke route bike-ride: the U7a player and the parked bikes in U1's city with U2's look, as a player would do it, driven only by
    /// real Input System device events (keyboard, mouse, gamepad stick):
    ///  1. on foot by the parked bikes; walk up to the chosen one, F: round it and on;
    ///  2. off the sidewalk and round the downtown lap (CarLaps/downtown, the car route's) with the stick leaning the bike through the
    ///     corners, chase-camera shots on the way and in a corner, and one side view of the rider;
    ///  3. stop with a foot down, F off, F on again;
    ///  4. into the lap's wall: the rider is thrown, gets up, walks back, picks the bike up and rides off.
    /// Checks (exit 10): hands within 2 cm of the grips and feet within 2 cm of the pedals or pegs in every riding frame; the lap is
    /// finished; no crash before the wall and a crash at it; no contact deeper than 2 cm and no box more than 2 cm past the wall's face; no
    /// NaN, no pop of the rider over 5 cm; the rider ends up riding again. Numbers: results.json "route" and OUT/bike-ride.json.
    /// With --with-car ID instead of 2 to 4: a car stands at the kerb beside the bike. Into the car and out, onto the bike, a few
    /// metres, off, back into the car and away. Each F press takes only the vehicle it is nearest to, and the physics steps, the
    /// bike's ticks and the standing car's are the same number all along.
    /// Options after "--": --bike tallow_city|basalt_roadster, --night 0..1, --hour H, --short (a third of the lap), --no-crash, --wall-mps V (the speed into the wall), --traffic (U6's
    /// traffic, the bike a registered obstacle), --interactive (no script: walk, F on and off, ride, until Esc; with traffic).
    /// </summary>
    public static class BikeRideRoute
    {
        public const string Name = "bike-ride";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => SmokeRoutes.Register(Name, ctx => new Ride(ctx).Run());

        sealed class Ride
        {
            readonly SmokeRouteContext ctx;
            readonly BikeRouteRig rig;
            FloatingOrigin origin;
            CityStreamer streamer;
            CityLook look;
            TrafficRunner traffic;
            string id, prefix;
            float night;
            int originShifts;
            double lapSeconds, lapMetres;
            float lapMaxSpeed, cornerLean;
            bool lapDone;
            string wallLine = "";
            readonly List<string> trace = new List<string>();
            float wallSpeed, pastFace = float.NegativeInfinity, throwDistance, recoverSeconds, restUp = float.NaN;
            readonly List<float> lapDt = new List<float>();

            public Ride(SmokeRouteContext ctx)
            {
                this.ctx = ctx;
                rig = new BikeRouteRig(ctx);
            }

            Vector3 Engine(double jsX, double y, double jsZ) => origin.ToEngine(-jsX, y, jsZ);

            Vector2 JsXZ(Vector3 engine)
            {
                origin.ToWorld(engine, out double x, out _, out double z);
                return new Vector2((float)-x, (float)z);
            }

            static float JsYaw(Transform t) => Mathf.Atan2(-t.forward.x, t.forward.z);
            static Quaternion UnityYaw(double jsYaw) => Quaternion.Euler(0f, (float)(-jsYaw * Mathf.Rad2Deg), 0f);

            Vector3 Ground(double jsX, double jsZ)
            {
                Vector3 p = Engine(jsX, 0, jsZ);
                if (Physics.Raycast(p + Vector3.up * 30f, Vector3.down, out RaycastHit hit, 80f, PlayerBike.GroundMask, QueryTriggerInteraction.Ignore)) p.y = hit.point.y;
                return p;
            }

            public IEnumerator Run()
            {
                id = ctx.Option("bike") ?? BikeCatalog.Bicycle;
                if (!BikeCatalog.Ids.Contains(id)) { ctx.Fail(2, $"no bike {id} ({string.Join(", ", BikeCatalog.Ids)})"); yield break; }
                prefix = id == BikeCatalog.Bicycle ? "tallow" : "basalt";
                night = rig.Float("night", 0f);
                bool interactive = ctx.Flag("interactive");

                // the city as the look's city route loads it
                var manifest = CityManifest.Load();
                if (manifest == null) { ctx.Fail(9, "no CityManifest in the build (a --no-city build has no city)"); yield break; }
                var load = SceneManager.LoadSceneAsync(CityRoute.BootScene, LoadSceneMode.Single);
                if (load == null) { ctx.Fail(9, $"scene {CityRoute.BootScene} is not in the build"); yield break; }
                while (!load.isDone) yield return null;
                streamer = UnityEngine.Object.FindAnyObjectByType<CityStreamer>();
                origin = UnityEngine.Object.FindAnyObjectByType<FloatingOrigin>();
                look = UnityEngine.Object.FindAnyObjectByType<CityLook>();
                rig.Cam = Camera.main;
                if (streamer == null || origin == null || rig.Cam == null) { ctx.Fail(9, "CityBoot lacks its CityStreamer, FloatingOrigin or main camera"); yield break; }
                if (look != null && CityDressing.Enabled)
                {
                    look.Night = night;
                    look.ClockHour = rig.Float("hour", night >= 0.5f ? 0f : 12f);
                    if (!look.Init()) { ctx.Fail(1, "look init failed: " + look.Problem); yield break; }
                }
                streamer.streamInUpdate = false;
                var loading = streamer.LoadAll();
                while (loading.MoveNext()) yield return loading.Current;
                if (look != null && look.Ready) { look.DressPending(); look.Apply(); }
                Physics.SyncTransforms();
                rig.LiveInput();
                if (interactive) rig.Unplug();

                // the player on the sidewalk, the bikes parked along the kerb
                var spot = BikeCity.Spots.First(s => s.Bike == id);
                Vector3 start = Ground(spot.X - 1.9, spot.Z + 5.0);
                if (!rig.SpawnPlayer(start + Vector3.up * 0.02f, UnityYaw(Math.PI).eulerAngles.y)) yield break;
                origin.focus = rig.Motor.transform;
                streamer.focus = rig.Motor.transform;
                origin.Shifted += delta => { originShifts++; rig.Feet.Shift(delta); };
                rig.Cam.nearClipPlane = 0.05f;
                var follow = rig.Cam.gameObject.AddComponent<OpenCity.Player.PlayerCamera>();
                follow.target = rig.Motor;
                var bikes = BikeCity.Park(origin);
                if (bikes.Count < BikeCity.Spots.Length) rig.Fail($"{bikes.Count} of {BikeCity.Spots.Length} bikes found room where they park");
                rig.Entry = BikeCity.AddEntry(rig.Motor, rig.Cam);
                rig.Probe = rig.Motor.gameObject.AddComponent<BikeProbe>();
                rig.Probe.entry = rig.Entry;
                foreach (var b in bikes) b.Lights = night >= 0.5f;
                if (ctx.Flag("traffic") || interactive) StartTraffic();
                yield return rig.Seconds(1.2f);

                if (interactive) { yield return Interactive(); yield break; }

                yield return rig.Shot($"{prefix}-parked");
                if (bikes.Count == 0) yield break;
                var mine = bikes.Where(b => b.Data.Id == id).OrderBy(b => (b.transform.position - rig.Motor.transform.position).sqrMagnitude).FirstOrDefault();
                if (mine == null) { rig.Fail($"the {id} is not parked"); yield break; }
                rig.Bike = mine;
                yield return rig.SideShot($"{prefix}-parked-side", new Vector3(3.4f, 1.4f, 1.6f), new Vector3(0f, 0.5f, -0.6f));

                if (ctx.Option("with-car") != null) { yield return CarBeside(mine); Write(); yield break; }

                // 1. walk up, F
                yield return rig.WalkTo(() => mine.transform.position, 1.5f, 8f);
                yield return rig.GetOn($"{prefix}-mounting");
                if (ctx.Problem != null) { Write(); yield break; }
                if (rig.Bike != mine) rig.Fail($"F took the {rig.Bike.Data.Id}, not the nearest bike");
                var bike = rig.Bike;
                yield return rig.Shot($"{prefix}-seated");

                // 2. the lap
                yield return Lap();
                if (ctx.Problem != null) { Write(); yield break; }

                // 3. off and on again
                yield return rig.Stop();
                yield return rig.Shot($"{prefix}-foot-down");
                yield return rig.Tap(Key.F);
                yield return rig.Until(() => rig.Entry.State == BikeEntry.Phase.OnFoot, 6f, "get off");
                yield return rig.Seconds(1f);
                yield return rig.Shot($"{prefix}-got-off");
                if (!bike.Parked) rig.Fail("the bike did not park");
                rig.Probe.Forget();
                yield return rig.GetOn();
                if (ctx.Problem != null) { Write(); yield break; }

                // 4. the wall
                if (!ctx.Flag("no-crash")) yield return Wall();
                rig.Pad(0f);
                Write();
            }

            static List<Vector2> LapPoints(string json, out Vector2 wallFrom, out Vector2 wallAt, out double metres)
            {
                var r = Jn.Obj(MiniJson.Parse(json), "lap");
                var points = new List<Vector2>();
                foreach (object o in Jn.Arr(r, "points")) { var q = Jn.Nums(o); points.Add(new Vector2((float)q[0], (float)q[1])); }
                var w = Jn.Obj(Jn.Get(r, "wall"), "wall");
                var f = Jn.Nums(Jn.Get(w, "from"));
                var at = Jn.Nums(Jn.Get(w, "wall"));
                wallFrom = new Vector2((float)f[0], (float)f[2]);
                wallAt = new Vector2((float)at[0], (float)at[1]);
                metres = Jn.Num(r, "metres");
                return points;
            }

            IEnumerator Lap()
            {
                var text = Resources.Load<TextAsset>("CarLaps/downtown");
                if (text == null) { ctx.Fail(2, "no Resources/CarLaps/downtown.json"); yield break; }
                var points = LapPoints(text.text, out _, out _, out double metres);
                bool brief = ctx.Flag("short");
                if (brief) points = points.Take(2).ToList();
                var bike = rig.Bike;
                // the lap's first point is on the lane beside the sidewalk the bike stands on: ride down the kerb onto it, at once, for
                // the other bike is parked 4.4 m ahead
                points.Insert(0, new Vector2(points[0].x, (float)(JsXZ(bike.transform.position).y + 5f)));
                points.Insert(0, JsXZ(bike.transform.position));
                float limit = bike.Data.IsBicycle ? 6.8f : 11f, corner = bike.Data.IsBicycle ? 3.6f : 5f;
                float total = 0f;
                for (int i = 1; i < points.Count; i++) total += (points[i] - points[i - 1]).magnitude;
                var shots = new Queue<(float at, string name)>(new[] { (0.16f, $"{prefix}-ride-1"), (0.5f, $"{prefix}-ride-2"), (0.8f, $"{prefix}-ride-3") });
                bool side = false, cornerShot = false;
                double startMetres = bike.DistanceM;
                float startTime = Time.time, deadline = Time.time + 60f + total / (bike.Data.IsBicycle ? 4f : 6f);
                int segment = 0;
                while (true)
                {
                    yield return null;
                    lapDt.Add(Time.unscaledDeltaTime * 1000f);
                    Vector2 pos = JsXZ(bike.transform.position);
                    float speed = rig.Speed, travelled = (float)(bike.DistanceM - startMetres);
                    lapMaxSpeed = Mathf.Max(lapMaxSpeed, speed);
                    if (bike.Crashed) { rig.Fail(FormattableString.Invariant($"the {id} crashed on the lap ({bike.CrashCause}, {bike.CrashSpeedMps:0.0} m/s at js {pos.x:0.0}, {pos.y:0.0})")); break; }
                    if (Time.time > deadline) { rig.Fail(FormattableString.Invariant($"the {id} did not finish the lap (segment {segment + 1} of {points.Count - 1}, js {pos.x:0.0}, {pos.y:0.0}; last touched {bike.LastContactWith})")); break; }
                    Vector2 a = points[segment], b = points[segment + 1], d = b - a;
                    float length = d.magnitude, progress = Vector2.Dot(pos - a, d) / length;
                    // turn in before the corner: the arc the corner speed and half the spec's lean allow
                    float pass = segment + 2 < points.Count ? 4.5f : 1.5f;
                    if (progress >= length - pass || (pos - b).magnitude < pass)
                    {
                        segment++;
                        if (segment >= points.Count - 1) { lapDone = true; break; }
                        continue;
                    }
                    float look = 3.5f + Mathf.Max(0f, speed) * 0.5f;
                    float ahead = Mathf.Max(0f, progress) + look;
                    Vector2 target = points[points.Count - 1];
                    for (int k = segment; k < points.Count - 1; k++)
                    {
                        Vector2 s = points[k], e = points[k + 1];
                        float dist = (e - s).magnitude;
                        if (ahead <= dist || k == points.Count - 2) { target = s + (e - s) * Mathf.Min(1f, ahead / dist); break; }
                        ahead -= dist;
                    }
                    float desired = Mathf.Atan2(target.x - pos.x, target.y - pos.y);
                    float error = Mathf.DeltaAngle(JsYaw(bike.transform) * Mathf.Rad2Deg, desired * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                    float stick = rig.StickFor(error, (target - pos).magnitude, speed);
                    // brake for the corner ahead at 3 m/s^2
                    float toCorner = segment + 2 < points.Count ? length - progress : float.PositiveInfinity;
                    float allowed = Mathf.Min(limit, Mathf.Sqrt(corner * corner + 2f * 3f * Mathf.Max(0f, toCorner - 5f)));
                    if (Mathf.Abs(error) > 0.3f) allowed = Mathf.Min(allowed, corner);
                    rig.Pad(stick, speed < allowed ? 1f : 0f, speed > allowed + 0.8f ? 0.5f : 0f);
                    float lean = Mathf.Abs((float)bike.Output.LeanRad);
                    cornerLean = Mathf.Max(cornerLean, lean);
                    if (!cornerShot && segment >= 1 && lean > (bike.Data.IsBicycle ? 0.22f : 0.3f)) { cornerShot = true; yield return rig.Shot($"{prefix}-corner"); }
                    if (shots.Count > 0 && travelled > shots.Peek().at * total) yield return rig.Shot(shots.Dequeue().name);
                    if (!side && travelled > 0.3f * total)
                    {
                        side = true;
                        yield return rig.SideShot($"{prefix}-rider-side", new Vector3(2.6f, 1.15f, 0.5f), new Vector3(0f, 0.8f, 0f));
                        yield return rig.SideShot($"{prefix}-rider-front", new Vector3(-1.5f, 1.3f, 2.9f), new Vector3(0f, 0.85f, 0f));
                    }
                }
                rig.Pad(0f);
                lapSeconds = Time.time - startTime;
                lapMetres = bike.DistanceM - startMetres;
            }

            /// <summary>The car at the kerb with its driver's door towards the bike, all four wheels on the road.</summary>
            PlayerCar ParkCar(string carId, PlayerBike beside)
            {
                Vector2 at = JsXZ(beside.transform.position);
                float road = Ground(at.x + 5.5, at.y).y;
                double x = at.x + 5.5;
                while (x > at.x + 2.5 && Mathf.Abs(Ground(x - 1.15, at.y - 2).y - road) < 0.08f && Mathf.Abs(Ground(x - 1.15, at.y + 2).y - road) < 0.08f) x -= 0.1;
                var car = PlayerCar.Spawn(carId, Ground(x, at.y + 0.4) + Vector3.up * 0.1f, UnityYaw(0));
                car.AcceptInput = false;
                car.Parked = true;
                car.Running = false;
                car.Lights = false;
                CarEntry.Register(car);
                return car;
            }

            IEnumerator CarBeside(PlayerBike bike)
            {
                PlayerCar car;
                try { car = ParkCar(ctx.Option("with-car"), bike); }
                catch (Exception e) { ctx.Fail(9, e.Message); yield break; }
                var cars = rig.Motor.gameObject.AddComponent<CarEntry>();
                cars.shiftFeet = false; // this route shifts them
                cars.PhaseChanged += p => Debug.Log(FormattableString.Invariant($"[car-bike] {Time.time:0.00} car {p}, bike {rig.Entry.State}"));
                yield return rig.Seconds(1.2f);
                long steps = VehicleClock.Steps, stood = car.Rig.Ticks;
                int both = 0;
                void Watch()
                {
                    if (cars.State != CarEntry.Phase.OnFoot && rig.Entry.State != BikeEntry.Phase.OnFoot) both++;
                }
                Application.onBeforeRender += Watch;
                Vector3 Door()
                {
                    Vector3 p = car.Model.TransformPoint(CarFrame.Point(CarEntryData.Car(car.Data.Id).Seat(CarEntry.Driver).entry));
                    return new Vector3(p.x, rig.Motor.transform.position.y, p.z);
                }
                IEnumerator IntoTheCar(string shot)
                {
                    yield return rig.WalkTo(Door, 0.35f, 20f);
                    yield return rig.Seconds(0.3f);
                    if (cars.Prompt == null)
                    {
                        // the bike, a step behind him, is still the nearer one: closer to the door, as a player does for the prompt
                        yield return rig.WalkTo(Door, 0.12f, 8f);
                        yield return rig.Seconds(0.3f);
                    }
                    if (cars.Prompt == null) rig.Fail(FormattableString.Invariant($"no prompt at the car's door ({Vector3.Distance(Door(), rig.Motor.transform.position):0.00} m)"));
                    yield return rig.Shot(shot + "-prompt");
                    yield return rig.Tap(Key.F);
                    yield return rig.Until(() => cars.State == CarEntry.Phase.Seated, 14f, "get into the car");
                    if (rig.Entry.State != BikeEntry.Phase.OnFoot) rig.Fail("F at the car's door reached the bike");
                    yield return rig.Seconds(1f);
                    yield return rig.Shot(shot);
                }

                // into the car and out: the bike stands a step away
                yield return rig.SideShot($"{prefix}-car-beside", new Vector3(-0.6f, 2.1f, -5.2f), new Vector3(-1.2f, 0.5f, 0f));
                yield return IntoTheCar($"{prefix}-in-car");
                if (ctx.Problem != null) yield break;
                yield return rig.Tap(Key.F);
                yield return rig.Until(() => cars.State == CarEntry.Phase.OnFoot, 8f, "get out of the car");
                yield return rig.Seconds(1f);
                if (cars.State != CarEntry.Phase.OnFoot || rig.Entry.State != BikeEntry.Phase.OnFoot) rig.Fail($"F to get out of the car got into something (car {cars.State}, bike {rig.Entry.State})");
                yield return rig.Shot($"{prefix}-out-of-car");

                // onto the bike, a few metres, off
                yield return rig.WalkTo(() => bike.transform.position, 0.8f, 8f);
                yield return rig.GetOn($"{prefix}-mounting-by-car");
                if (ctx.Problem != null) yield break;
                if (cars.State != CarEntry.Phase.OnFoot) rig.Fail("F at the bike reached the car");
                yield return rig.Shot($"{prefix}-on-bike-by-car");
                long rideSteps = VehicleClock.Steps, ridden = bike.Ticks, parked = car.Rig.Ticks;
                Vector3 carAt = car.Model.position;
                rig.Pad(0f, 1f);
                yield return rig.Until(() => bike.Crashed || rig.Speed > 2.2f, 4f, "pull away");
                yield return rig.Shot($"{prefix}-riding-by-car");
                yield return rig.Stop();
                rideSteps = VehicleClock.Steps - rideSteps;
                ridden = bike.Ticks - ridden;
                parked = car.Rig.Ticks - parked;
                float moved = (car.Model.position - carAt).magnitude;
                if (rideSteps != ridden || rideSteps != parked) rig.Fail($"{rideSteps} physics steps in the ride, {ridden} ticks of the bike, {parked} of the standing car");
                if (moved > 0.05f) rig.Fail(FormattableString.Invariant($"the standing car moved {moved * 100f:0.0} cm during the ride"));
                if (bike.Crashed) { rig.Fail($"crashed ({bike.CrashCause})"); yield break; }
                yield return rig.Tap(Key.F);
                yield return rig.Until(() => rig.Entry.State == BikeEntry.Phase.OnFoot, 6f, "get off");
                yield return rig.Seconds(1f);
                if (cars.State != CarEntry.Phase.OnFoot || rig.Entry.State != BikeEntry.Phase.OnFoot) rig.Fail($"F to get off the bike got into something (car {cars.State}, bike {rig.Entry.State})");
                yield return rig.Shot($"{prefix}-off-by-car");

                // and into the car again, off down the road
                yield return IntoTheCar($"{prefix}-in-car-again");
                if (ctx.Problem != null) yield break;
                carAt = car.Model.position;
                rig.Keys(Key.W);
                yield return rig.Seconds(1.6f);
                yield return rig.Shot($"{prefix}-drives-off");
                rig.Keys(Key.Space);
                yield return rig.Until(() => CarEntry.Stopped(car), 6f, "stop the car");
                rig.Keys();
                float drove = (car.Model.position - carAt).magnitude;
                if (drove < 1f) rig.Fail(FormattableString.Invariant($"the car drove {drove:0.0} m after the ride"));
                steps = VehicleClock.Steps - steps;
                stood = car.Rig.Ticks - stood;
                if (steps != stood) rig.Fail($"{steps} physics steps in all, {stood} ticks of the car");
                if (both > 0) rig.Fail($"{both} frames with the player in both");
                Application.onBeforeRender -= Watch;
                rig.Steps.Add(FormattableString.Invariant($"car beside: {steps} physics steps, {stood} ticks of the {car.Data.Id}; the ride {rideSteps}, {ridden} of the bike, {parked} of the standing car, which moved {moved * 1000f:0.0} mm; drove {drove:0.0} m after it; camera at most {cars.Log.CameraMaxStepDeg:0.0} deg a frame"));
            }

            IEnumerator Wall()
            {
                var bike = rig.Bike;
                LapPoints(Resources.Load<TextAsset>("CarLaps/downtown").text, out Vector2 from, out Vector2 at, out _);
                Vector2 way = (at - from).normalized;
                Vector3 start = Ground(from.x, from.y);
                float jsYaw = Mathf.Atan2(way.x, way.y);
                // the harness puts the bike at the run's start (as car-drive does); everything after is ridden
                rig.Motor.transform.position = start;
                bike.Place(start, UnityYaw(jsYaw), 0);
                rig.Entry.RideCamera.Snap();
                rig.Probe.Forget();
                yield return rig.Seconds(1f);
                Vector3 eye = start + Vector3.up * 0.7f, dir = UnityYaw(jsYaw) * Vector3.forward;
                // the building's face: the first thing on the line from 4 m before the lap's own wall point on (a post or a tree nearer
                // than that is only noted)
                var hits = Physics.RaycastAll(eye, dir, 150f, PlayerBike.GroundMask, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance).ToArray();
                float wallMetres = (at - from).magnitude;
                wallLine = string.Join(", ", hits.Take(6).Select(h => FormattableString.Invariant($"{h.collider.name} {h.distance:0.0} m")));
                if (!hits.Any(h => h.distance > wallMetres - 4f)) { rig.Fail($"no wall ahead of the wall run ({wallLine})"); yield break; }
                RaycastHit hit = hits.First(h => h.distance > wallMetres - 4f);
                Vector3 facePoint = hit.point, faceNormal = hit.normal;
                float nextTrace = 0f;
                void OnShift(Vector3 delta) => facePoint += delta;
                origin.Shifted += OnShift;
                Vector2 beyond = at + way * 20f;
                float limit = rig.Float("wall-mps", bike.Data.IsBicycle ? 7f : 13.4f), last = 0f, end = Time.time + 30f;
                while (Time.time < end && !bike.Crashed)
                {
                    yield return null;
                    Vector2 pos = JsXZ(bike.transform.position);
                    float desired = Mathf.Atan2(beyond.x - pos.x, beyond.y - pos.y);
                    float error = Mathf.DeltaAngle(JsYaw(bike.transform) * Mathf.Rad2Deg, desired * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                    if (!bike.Crashed) last = Mathf.Max(0.5f * last, rig.Speed);
                    rig.Pad(rig.StickFor(error, 9f, rig.Speed), rig.Speed < limit ? 1f : 0f);
                    pastFace = Mathf.Max(pastFace, BikeRouteRig.PastFace(bike, facePoint, faceNormal));
                    if (Time.time >= nextTrace && trace.Count < 400)
                    {
                        nextTrace = Time.time + 0.1f;
                        trace.Add(string.Format(BikeRouteRig.Inv, "[{0:0.0},{1:0.00},{2:0.00},{3:0.000},{4:0.00},{5:0.00},{6},{7:0.00}]", 30f - (end - Time.time), pos.x, pos.y,
                            bike.transform.position.y - start.y, rig.Speed, (float)bike.Output.LeanRad, BikeRouteRig.Quote(bike.Output.State.ToString()), Vector3.Dot(bike.transform.position - facePoint, faceNormal)));
                    }
                }
                rig.Pad(0f);
                if (!bike.Crashed) { rig.Fail("no crash at the wall"); yield break; }
                wallSpeed = bike.CrashSpeedMps;
                float crashedAt = Time.time;
                Vector3 thrownFrom = rig.Motor.transform.position;
                yield return rig.Seconds(0.12f);
                yield return rig.Shot($"{prefix}-crash-1");
                for (int i = 2; i <= 4; i++) { yield return rig.Seconds(i == 4 ? 1.3f : 0.3f); yield return rig.Shot($"{prefix}-crash-{i}"); }
                yield return rig.SideShot($"{prefix}-rider-lying", new Vector3(1.9f, 0.75f, 1.3f), new Vector3(0f, 0.15f, 0f), 45f, true);
                yield return rig.Until(() => rig.Entry.State == BikeEntry.Phase.OnFoot, 12f, "get up after the crash");
                recoverSeconds = Time.time - crashedAt;
                throwDistance = Vector3.Distance(thrownFrom, rig.Motor.transform.position);
                for (int i = 0; i < 20; i++) { pastFace = Mathf.Max(pastFace, BikeRouteRig.PastFace(bike, facePoint, faceNormal)); yield return null; }
                yield return rig.Shot($"{prefix}-got-up");
                yield return rig.SideShot($"{prefix}-bike-lying", new Vector3(0f, 2.4f, -3.2f), new Vector3(0f, 0.2f, 0f));
                origin.Shifted -= OnShift;
                if (Vector3.Dot(rig.Motor.transform.position - facePoint, faceNormal) < -0.05f && Mathf.Abs(rig.Motor.transform.position.y - facePoint.y) < 3f)
                    rig.Fail("the rider ended up behind the wall");
                if (!rig.Motor.enabled || !rig.Motor.Grounded) rig.Fail("the player does not stand after the crash");
                if (!bike.Fallen) rig.Fail("the crashed bike is not lying on its own");
                restUp = bike.Model.up.y;
                if (restUp > BikeRouteRig.LyingUpLimit) rig.Fail(FormattableString.Invariant($"the crashed bike still stands (up.y {restUp:0.00})"));
                if (ctx.Problem != null) yield break;

                // back on
                rig.Probe.Forget();
                yield return rig.WalkTo(() => bike.transform.position, 1.6f, 14f);
                yield return rig.GetOn();
                if (ctx.Problem != null) yield break;
                // away from the wall: walk it back with S, then ride off along the face
                rig.Keys(Key.S);
                yield return rig.Seconds(2.2f);
                rig.Keys();
                rig.Pad(-0.8f, 0.6f);
                yield return rig.Seconds(2.0f);
                yield return rig.Shot($"{prefix}-riding-again");
                if (bike.Crashed) rig.Fail("crashed again riding off");
                rig.Pad(0f);
                yield return rig.Stop();
            }

            void StartTraffic()
            {
                LaneGraph graph;
                try { graph = TrafficRoute.LoadGraph(); }
                catch (Exception e) { ctx.Fail(9, "city-graph.json: " + e.Message); return; }
                traffic = new GameObject("TrafficRunner").AddComponent<TrafficRunner>();
                traffic.origin = origin;
                traffic.observer = rig.Motor.transform;
                traffic.View = rig.Cam;
                var quality = QualityTiers.Current == "HIGH" ? Quality.High : QualityTiers.Current == "MEDIUM" ? Quality.Medium
                    : QualityTiers.Current == "LOW" ? Quality.Low : Quality.Minimal;
                if (!traffic.Begin(graph, (long)rig.Float("seed", 7), quality)) { ctx.Fail(1, "traffic did not start"); return; }
                traffic.FastForward(rig.Float("warm", 40));
                rig.Entry.RiddenChanged += bike =>
                {
                    traffic.PlayerBody = bike != null ? bike.Body : null;
                    if (bike != null) traffic.PlayerLengthM = bike.Data.DimensionsM.z;
                };
            }

            IEnumerator Interactive()
            {
                Debug.Log("bike-ride: interactive. Walk with W/A/S/D and the mouse, F gets on and off a bike; W/S/A/D or a gamepad rides, Space rear brake, Shift sprints (bicycle), Q/E gears (motorcycle), L lamps, C looks back, R upright; Esc ends.");
                while (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame) yield return null;
            }

            void Write()
            {
                rig.CheckRider();
                var bike = rig.Bike;
                if (bike != null && bike.WorstContactM > BikeRouteRig.ContactLimitM)
                    rig.Fail(FormattableString.Invariant($"a contact went {bike.WorstContactM * 100:0.0} cm deep ({bike.WorstContactWith})"));
                if (pastFace > BikeRouteRig.ContactLimitM) rig.Fail(FormattableString.Invariant($"the bike went {pastFace * 100:0.0} cm past the wall's face"));
                var inv = BikeRouteRig.Inv;
                var sb = new StringBuilder("{");
                sb.AppendFormat(inv, "\"bike\":{0},\"night\":{1},\"originShifts\":{2}", bike != null ? rig.BikeJson() : "null", night, originShifts);
                sb.AppendFormat(inv, ",\"lap\":{{\"done\":{0},\"seconds\":{1:0.0},\"metres\":{2:0.0},\"maxSpeedMps\":{3:0.00},\"maxLeanRad\":{4:0.000},\"frameDtMs\":{5}}}",
                    lapDone ? "true" : "false", lapSeconds, lapMetres, lapMaxSpeed, cornerLean, BikeRouteRig.Stats(lapDt));
                sb.AppendFormat(inv, ",\"wall\":{{\"mps\":{0:0.00},\"pastFaceM\":{1},\"thrownM\":{2:0.00},\"recoverSeconds\":{3:0.00},\"bikeUpY\":{6},\"line\":{4},\"trace\":[{5}]}}", wallSpeed, BikeRouteRig.F(pastFace), throwDistance, recoverSeconds,
                    BikeRouteRig.Quote(wallLine), string.Join(",", trace), BikeRouteRig.F(restUp));
                sb.Append(",\"rider\":").Append(rig.Probe.Json()).Append(",\"phases\":").Append(rig.RiderJson());
                if (traffic != null) sb.AppendFormat(inv, ",\"traffic\":{{\"cars\":{0},\"drawn\":{1}}}", traffic.Traffic.Count, traffic.Drawn);
                sb.Append(",\"steps\":[").Append(string.Join(",", rig.Steps.Select(BikeRouteRig.Quote))).Append("]}");
                ctx.Json = sb.ToString();
                try { File.WriteAllText(Path.Combine(ctx.OutDir, "bike-ride.json"), ctx.Json + "\n"); } catch (Exception e) { Debug.LogWarning("bike-ride: " + e.Message); }
                ctx.Note("bike", id);
                ctx.Note("handCm", (rig.Probe.HandM * 100f).ToString("0.00", inv));
                ctx.Note("footCm", (rig.Probe.FootM * 100f).ToString("0.00", inv));
            }
        }
    }
}
