using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GameSystems.Traffic;
using OpenCity.City;
using OpenCity.Missions;
using OpenCity.Tiers;
using OpenCity.Player;
using OpenCity.Smoke;
using OpenCity.Traffic;
using OpenCity.Vehicles;
using UnityEngine;
using CarCatalog = OpenCity.Vehicles.CarCatalog;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace OpenCity.MissionCars
{
    /// <summary>
    /// Smoke route mission-drive (lane U5e): Corner Courier with its drive leg, by real Input System events only. The player of
    /// mission-city walks to the start ring and takes the job with J, walks to a car parked in the lane beside the ring, gets in
    /// with F, drives the lane route to the drop with W/A/S/D (car-drive's key driver), stops in the kerb lane there, and gets out
    /// with F. The runner's own rules pass the mission (within 9 m of the drop, inside the time limit). Fails (exit 11): stuck on foot or
    /// on the road, not in the car, a crash on the way, the mission not passed, the payout not $115, the map not turned to the
    /// car; exit 12: HUD elements that overlap or overflow. Options: --car=id.
    /// </summary>
    public static class MissionDriveRoute
    {
        public const string Name = "mission-drive";
        public const int FailCode = 11, HudFailCode = 12;
        // lanes of the city graph beside the start ring and beside the drop (docs/evidence/u5e/README.md)
        const string FirstLane = "lane:downtown.v2.0#2:b0", LastLane = "lane:downtown.v3.0#0:b0";
        const double Limit = 10.5, Corner = 5, CornerError = 0.36, Deadband = 0.065, Pass = 3.2, LookAhead = 4.2, LookPerMps = 0.21, BrakeOver = 0.9;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => SmokeRoutes.Register(Name, ctx => new Run(ctx).Steps());

        sealed class Run
        {
            readonly SmokeRouteContext ctx;
            readonly CultureInfo inv = CultureInfo.InvariantCulture;
            readonly HashSet<Key> held = new HashSet<Key>();
            Keyboard keyboard;
            Mouse mouse;
            PlayerMotor motor;
            FloatingOrigin origin;
            MissionHost host;
            CarEntry entry;
            PlayerCar car;

            public Run(SmokeRouteContext ctx) => this.ctx = ctx;

            void Keys(params Key[] keys)
            {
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

            IEnumerator Tap(Key key)
            {
                Keys(key);
                for (int i = 0; i < 3; i++) yield return null;
                Keys();
                yield return null;
                yield return null;
            }

            static IEnumerator Wait(float seconds) { float end = Time.time + seconds; while (Time.time < end) yield return null; }

            IEnumerator Shot(string name)
            {
                yield return new WaitForEndOfFrame();
                ctx.Shot(name);
                yield return null;
            }

            Vector2 Js(Vector3 engine)
            {
                origin.ToWorld(engine, out double x, out _, out double z);
                return new Vector2((float)-x, (float)z);
            }

            Vector3 Ground(double jsX, double jsZ)
            {
                Vector3 p = origin.ToEngine(-jsX, 0, jsZ);
                if (Physics.Raycast(p + Vector3.up * 30f, Vector3.down, out RaycastHit hit, 80f, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore)) p.y = hit.point.y;
                return p;
            }

            /// <summary>Walks (W, mouse steering) to a JS point until <paramref name="done"/> or within <paramref name="tolerance"/>.</summary>
            IEnumerator WalkTo(double x, double z, double tolerance, float timeout, Func<bool> done = null)
            {
                double last = double.MaxValue;
                for (float until = Time.time + timeout; Time.time < until && !(done?.Invoke() ?? false);)
                {
                    var me = host.PlayerJs();
                    double dx = x - me.X, dz = z - me.Z, dist = Math.Sqrt(dx * dx + dz * dz);
                    if (dist <= tolerance || (dist < 0.6 && dist > last + 0.002)) break;
                    last = dist;
                    float err = Mathf.DeltaAngle(motor.cameraYaw, Mathf.Atan2((float)-dx, (float)dz) * Mathf.Rad2Deg);
                    if (dist >= 0.6) InputSystem.QueueStateEvent(mouse, new MouseState { delta = new Vector2(err * Mathf.Deg2Rad / PlayerMotor.LookGain * 0.3f, 0f) });
                    Set(Key.W, Mathf.Abs(err) < 40f || dist < 0.6);
                    yield return null;
                }
                Keys();
                yield return null;
            }

            IEnumerator WalkRoute(WalkRoute route, Func<bool> done)
            {
                for (int i = 1; i < route.Points.Length && !done(); i++)
                    yield return WalkTo(route.Points[i][0], route.Points[i][1], i == route.Points.Length - 1 ? 0.3 : 1.5, 40f, done);
            }

            public IEnumerator Steps()
            {
                string carId = ctx.Option("car") ?? CarCatalog.Slice[0];
                TrafficGraph net;
                try { net = new TrafficGraph(TrafficRoute.LoadGraph()); }
                catch (Exception e) { ctx.Fail(9, "city-graph.json: " + e.Message); yield break; }
                var pr = new GameObject("MissionDrivePlayer").AddComponent<PlayerRoute>();
                yield return pr.Prepare("player-city", ctx.OutDir, "mission-drive");
                if (pr.Code != 0) { ctx.Fail(pr.Code, pr.Problem); yield break; }
                motor = UnityEngine.Object.FindAnyObjectByType<PlayerMotor>();
                origin = UnityEngine.Object.FindAnyObjectByType<FloatingOrigin>();
                if (motor == null || origin == null) { ctx.Fail(9, "no player or floating origin after player-city"); yield break; }
                keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
                mouse = Mouse.current ?? InputSystem.AddDevice<Mouse>();
                Keys();

                // ---- the lanes, the car beside the start ring ----
                TrafficEdge first = net.ById.Get(FirstLane), last = net.ById.Get(LastLane);
                var ids = first != null && last != null ? net.Route(FirstLane, LastLane) : null;
                if (ids == null) { ctx.Fail(9, $"no lane route {FirstLane} > {LastLane}"); yield break; }
                entry = motor.gameObject.AddComponent<CarEntry>();
                entry.origin = origin;
                entry.shiftFeet = false; // the player route shifts them
                var leg = new CarVehicleLeg(entry, origin);
                try { host = MissionHost.Create(motor, origin, null, leg); }
                catch (Exception e) { ctx.Fail(9, $"mission layer: {e.Message}"); yield break; }
                var mission = host.Content.Catalog.Find("corner-courier");
                var director = host.Director;
                var start = host.Content.Place(mission.Start);
                var drop = host.Content.Place(mission.Objectives[1].Anchor);
                double startS = Math.Min(first.Length - 8, TrafficGraph.ProjectArc(first, start.X, start.Z).S);
                var pose = TrafficGraph.SampleArc(first, startS);
                try { car = PlayerCar.Spawn(carId, Ground(pose.X, pose.Z) + Vector3.up * 0.1f, Quaternion.Euler(0f, (float)(-pose.Yaw * Mathf.Rad2Deg), 0f)); }
                catch (Exception e) { ctx.Fail(9, e.Message); yield break; }
                CarVehicleLeg.Park(car);
                CarEntry.Register(car);
                double endS = TrafficGraph.ProjectArc(last, drop.X, drop.Z).S;
                var points = new List<Vector2>();
                for (int i = 0; i < ids.Count; i++)
                {
                    var e = net.ById.Get(ids[i]);
                    double from = i == 0 ? startS + 8 : 0, to = i == ids.Count - 1 ? endS : e.Length;
                    for (double s = from; s < to; s += e.IsLane ? 8 : 2.5) { var p = TrafficGraph.SampleArc(e, s); points.Add(new Vector2((float)p.X, (float)p.Z)); }
                }
                var end = TrafficGraph.SampleArc(last, endS);
                points.Add(new Vector2((float)end.X, (float)end.Z));
                double metres = 0;
                for (int i = 1; i < points.Count; i++) metres += (points[i] - points[i - 1]).magnitude;
                yield return Wait(1f);

                // ---- on foot: the ring, J, the car ----
                var toStart = host.Content.Route("spawn", mission.Start);
                if (toStart == null) { ctx.Fail(FailCode, $"no on-foot route spawn > {mission.Start}"); yield break; }
                yield return WalkRoute(toStart, () => director.NearStart() != null);
                if (director.NearStart() == null) { ctx.Fail(FailCode, "the player did not reach the start ring"); yield break; }
                yield return Wait(0.5f);
                yield return Shot("mission-drive-01-prompt");
                yield return Tap(Key.J);
                if (director.Mission?.Id != mission.Id) { ctx.Fail(FailCode, "J at the start ring did not start Corner Courier"); yield break; }
                float started = Time.time;
                for (int i = 0; i < 120 && director.ObjectiveIndex < 1; i++) yield return null;
                if (director.ObjectiveIndex != 1) { ctx.Fail(FailCode, "the envelope was not picked up at the start ring"); yield break; }

                // the kerb-side door of the car: the nearer of the two entry points
                var data = CarEntryData.Car(carId);
                Vector2 me2 = Js(motor.transform.position);
                Vector2 door = new[] { CarEntry.Driver, CarEntry.Passenger }.Select(id => Js(car.Model.TransformPoint(CarFrame.Point(data.Seat(id).entry)))).OrderBy(p => (p - me2).sqrMagnitude).First();
                yield return WalkTo(door.x, door.y, 0.5, 25f, () => !string.IsNullOrEmpty(entry.Prompt));
                yield return Wait(0.3f);
                if (string.IsNullOrEmpty(entry.Prompt)) { ctx.Fail(FailCode, $"no '{CarEntry.EnterPrompt}' at the parked {carId}"); yield break; }
                yield return Shot("mission-drive-02-door");
                yield return HudCheck("at the car door");
                yield return Tap(Key.F);
                for (float until = Time.time + 20f; entry.State != CarEntry.Phase.Seated && Time.time < until;) yield return null;
                if (entry.State != CarEntry.Phase.Seated) { ctx.Fail(FailCode, $"F at the {carId} did not seat the player ({entry.State}, {entry.Message})"); yield break; }
                float seated = Time.time;
                yield return Wait(0.8f);
                yield return Shot("mission-drive-03-seated");

                // ---- the drive ----
                int impacts0 = car.Rig.Crashes.Impacts, segment = 0, shots = 0;
                double worstHeading = 0, maxSpeed = 0, worstOff = 0;
                Vector2 anchor = Js(car.Model.position);
                float progressAt = Time.time, passedAt = -1f;
                bool hudChecked = false;
                string[] names = { "mission-drive-04-underway", "mission-drive-05-halfway", "mission-drive-06-near-drop" };
                double[] marks = { 0.2, 0.5, 0.85 };
                while (segment < points.Count)
                {
                    yield return null;
                    if (passedAt < 0f && director.Mission == null) passedAt = Time.time;
                    if (director.Failed) { ctx.Fail(FailCode, "the mission failed on the road: " + host.Model.MissionText); Keys(); yield break; }
                    Vector2 pos = Js(car.Model.position);
                    float yaw = Mathf.Atan2(-car.Model.forward.x, car.Model.forward.z), speed = (float)car.Rig.SignedSpeed;
                    maxSpeed = Math.Max(maxSpeed, speed);
                    worstHeading = Math.Max(worstHeading, Math.Abs(Mathf.DeltaAngle((float)host.Model.Heading * Mathf.Rad2Deg, yaw * Mathf.Rad2Deg)));
                    if ((pos - anchor).magnitude > 1f) { anchor = pos; progressAt = Time.time; }
                    if (Time.time - progressAt > 10f) { ctx.Fail(FailCode, FormattableString.Invariant($"the {carId} is stuck at JS ({pos.x:0.0}, {pos.y:0.0}) before point {segment} of {points.Count}")); Keys(); yield break; }
                    Vector2 a = segment == 0 ? pos : points[segment - 1], d = points[segment] - a;
                    if (segment > 0) worstOff = Math.Max(worstOff, Math.Abs((pos.x - a.x) * d.y - (pos.y - a.y) * d.x) / Mathf.Max(0.01f, d.magnitude));
                    if ((pos - points[segment]).magnitude < Pass || (segment > 0 && Vector2.Dot(pos - a, d) >= d.sqrMagnitude)) { segment++; continue; }

                    Vector2 target = points[points.Count - 1], cursor = pos;
                    float remaining = (float)(LookAhead + Math.Max(0, speed) * LookPerMps);
                    double left = 0;
                    bool found = false;
                    float bend = 0f;
                    for (int k = segment; k < points.Count; k++)
                    {
                        float dist = (points[k] - cursor).magnitude;
                        if (!found && remaining <= dist) { target = cursor + (points[k] - cursor) * (remaining / Mathf.Max(0.01f, dist)); found = true; }
                        remaining -= dist;
                        left += dist;
                        // the bend within the next 18 m sets the speed before the steering sees it
                        if (left < 18 && k > 0 && k + 1 < points.Count) bend += Mathf.Abs(Vector2.SignedAngle(points[k] - points[k - 1], points[k + 1] - points[k])) * Mathf.Deg2Rad;
                        cursor = points[k];
                    }
                    float desired = Mathf.Atan2(target.x - pos.x, target.y - pos.y), error = Mathf.Atan2(Mathf.Sin(desired - yaw), Mathf.Cos(desired - yaw));
                    Set(Key.A, error > Deadband);
                    Set(Key.D, error < -Deadband);
                    double want = Math.Min(Math.Abs(error) > CornerError || bend > 0.5f ? Corner : Limit, Math.Max(1.5, left * 0.5));
                    Set(Key.W, speed < want);
                    Set(Key.S, speed > want + BrakeOver);
                    if (shots < marks.Length && left < metres * (1 - marks[shots])) yield return Shot(names[shots++]);
                    if (!hudChecked && shots == 1) { hudChecked = true; yield return HudCheck("driving"); }
                }
                Keys(Key.S, Key.Space);
                for (float until = Time.time + 6f; car.Rig.Body.linearVelocity.magnitude > 0.43f && Time.time < until;) yield return null;
                Keys();
                if (passedAt < 0f && director.Mission == null) passedAt = Time.time;
                yield return Shot("mission-drive-07-passed");
                int impacts = car.Rig.Crashes.Impacts - impacts0;
                yield return Wait(0.5f);
                yield return Tap(Key.F);
                for (float until = Time.time + 12f; entry.State != CarEntry.Phase.OnFoot && Time.time < until;) yield return null;
                bool outside = entry.State == CarEntry.Phase.OnFoot;
                yield return Wait(1f);
                yield return Shot("mission-drive-08-out");

                director.Completed.TryGetValue(mission.Id, out int runs);
                ctx.Note("mission", string.Format(inv,
                    "{{\"mission\":\"{0}\",\"car\":\"{1}\",\"passed\":{2},\"payout\":{3},\"wallet\":{4},\"secondsFromStart\":{5:0.0},\"secondsToSeated\":{6:0.0},\"limitSeconds\":{7},\"driveMetres\":{8:0},\"maxSpeedMps\":{9:0.0},\"worstOffLaneM\":{10:0.00},\"impacts\":{11},\"mapHeadingWorstDeg\":{12:0.0},\"enteredAt\":\"{13}\",\"exitedAt\":\"{14}\",\"originShifts\":{15}}}",
                    mission.Id, carId, runs == 1 ? "true" : "false", director.LastPayout, director.Wallet, passedAt < 0f ? -1f : passedAt - started, seated - started, mission.Objectives[1].Limit, metres, maxSpeed, worstOff,
                    impacts, worstHeading, entry.Log.EnterSeat, entry.Log.ExitSeat, origin.ShiftCount));
                if (runs != 1 || director.Wallet != 115) ctx.Fail(FailCode, $"Corner Courier ended with {runs} runs and wallet {director.Wallet} (want 1 and 115)");
                if (impacts > 0) ctx.Fail(FailCode, $"{impacts} crashes on the way to the drop");
                if (!outside) ctx.Fail(FailCode, $"F at the drop did not let the player out ({entry.State}, {entry.Message})");
                // the model is filled in Update, up to a frame before the car's pose this reads
                if (worstHeading > 6) ctx.Fail(HudFailCode, FormattableString.Invariant($"the minimap was turned {worstHeading:0.0} degrees off the car's heading"));
            }

            IEnumerator HudCheck(string where)
            {
                // The end of the frame, when the panel is laid out and drawn. A coroutine resumes after Update, which has just set the
                // next position text: while driving, the check then measured that text against the box of the text before it.
                yield return new WaitForEndOfFrame();
                var overlaps = MissionRoute.Overlaps(host.Panel.View);
                var overflows = host.Panel.View.TextOverflows();
                if (overlaps.Count > 0) ctx.Fail(HudFailCode, $"HUD elements overlap {where}: " + string.Join("; ", overlaps));
                if (overflows.Count > 0) ctx.Fail(HudFailCode, $"HUD text overflows its box {where}: " + string.Join("; ", overflows));
            }
        }
    }
}
