using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GameSystems.PlayerState;
using GameSystems.Police;
using GameSystems.Wanted;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Session;
using OpenCity.Tiers;
using OpenCity.Traffic;
using OpenCity.Wanted;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using TrafficGraph = GameSystems.Traffic.TrafficGraph;

namespace OpenCity.Tests
{
    /// <summary>
    /// The police (BACKLOG 19-21, <see cref="PoliceHost"/>) on the city's real lane graph (the pinned export's graph.json) with no civilian
    /// traffic, the production player standing on a flat ground sheet at the spawn and the wanted level of the session
    /// (<see cref="CrimeReporter"/>, an officer's report for the star): a star sends a car that comes to the player with the siren on, an
    /// officer gets out and arrests him (bail $150, back at the police station), patrols drive silent, and once the stars cool off with
    /// the player gone the units are back on patrol. Game time (60 frames a second captured), not the wall clock.
    /// </summary>
    public class PoliceTests
    {
        const double SpawnX = 295.598, SpawnZ = 277.679;
        GameObject ground, player, cameraObject, wanted, traffic;
        PlayerMotor motor;
        CrimeReporter crime;
        TrafficRunner runner;
        PoliceHost police;
        Wallet wallet;
        float groundY;

        [UnitySetUp]
        public IEnumerator Scene()
        {
            string path = Path.Combine(Application.dataPath, "OpenCity/Imported/CityExport~/graph.json");
            if (!File.Exists(path)) Assert.Ignore("no city export (node tools/fetch-opencity.mjs)");
            Time.captureFramerate = 60;
            var graph = CityLaneGraph.Parse(File.ReadAllText(path));
            traffic = new GameObject("TrafficHost");
            runner = traffic.AddComponent<TrafficRunner>();
            runner.Density = 0;
            runner.Record = false;
            runner.GameClock = true; // the traffic on the captured game time, like the wanted level
            Assert.IsTrue(runner.Begin(graph, 7, GameSystems.Traffic.Quality.High), "the traffic starts");
            var lane = runner.Traffic.NearestLane(SpawnX, SpawnZ);
            var on = TrafficGraph.SampleArc(lane, TrafficGraph.ProjectArc(lane, SpawnX, SpawnZ).S);
            groundY = on.HasY ? (float)on.Y : 0f;

            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2400f, 2f, 2400f);
            box.center = new Vector3((float)-SpawnX, groundY - 1f, (float)SpawnZ);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3((float)-SpawnX, groundY + 0.02f, (float)SpawnZ), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            motor.readDevices = false;
            cameraObject.AddComponent<PlayerCamera>().target = motor;
            runner.observer = player.transform;

            wanted = new GameObject("Wanted");
            crime = wanted.AddComponent<CrimeReporter>();
            crime.Reseed(7001);
            crime.Player = player.transform;
            wallet = new Wallet();
            police = wanted.AddComponent<PoliceHost>();
            police.Runner = runner;
            police.Crime = crime;
            police.Motor = motor;
            police.Wallet = wallet;
            police.Tier = "HIGH";
            police.Begin();
            yield return Seconds(1f);
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            Object.Destroy(wanted);
            Object.Destroy(player);
            Object.Destroy(traffic);
            Object.Destroy(cameraObject);
            Object.Destroy(ground);
            if (buildings != null) Object.Destroy(buildings);
            yield return null;
            yield return null;
        }

        static void Line(FormattableString s) => TestContext.WriteLine(s.ToString(CultureInfo.InvariantCulture));

        static IEnumerator Seconds(float s)
        {
            for (int i = Mathf.CeilToInt(s * 60f); i > 0; i--) yield return null;
        }

        static IEnumerator Until(Func<bool> done, float seconds, Func<string> what)
        {
            for (int i = Mathf.CeilToInt(seconds * 60f); i > 0 && !done(); i--) yield return null;
            Assert.IsTrue(done(), what());
        }

        /// <summary>An officer's report of a carjack where the player stands: a star once it goes through (0.1 s).</summary>
        IEnumerator Wanted()
        {
            crime.Level.Crime(Crimes.Carjack, CrimeReporter.Js(motor.transform.position), new[] { new Witness("test-officer", 0.1, official: true) }, Time.time);
            yield return Until(() => crime.Stars >= 1, 2f, () => "a star: " + Where);
        }

        double Gap(PoliceUnit u)
        {
            var c = police.Force.Car(u);
            var me = CrimeReporter.Js(motor.transform.position);
            return c == null ? double.PositiveInfinity : Math.Sqrt((c.Pose.X - me.X) * (c.Pose.X - me.X) + (c.Pose.Z - me.Z) * (c.Pose.Z - me.Z));
        }

        string Where => FormattableString.Invariant($"stars {crime.Stars} {crime.State}, units [{string.Join(", ", police.Force.Units.Select(u => $"{u} {Gap(u):0} m"))}], officers {police.Officers.Count}, siren {police.SirenPlaying}, busts {police.Busts}, cash {wallet.Cash}, sim {runner.SimTime:0.0} s, time {Time.time:0.0} s");

        [UnityTest]
        public IEnumerator OneStarDispatchesACarThatReachesThePlayer()
        {
            yield return Wanted();
            yield return Until(() => police.Force.Responding > 0, 5f, () => "a unit dispatched: " + Where);
            float from = Time.time;
            yield return Until(() => police.Force.Units.Any(u => u.Responding && u.Arrived), 60f, () => "a unit arrived: " + Where);
            var unit = police.Force.Units.First(u => u.Responding && u.Arrived);
            var car = police.Force.Car(unit);
            Line($"{unit.Id} arrived {Time.time - from:0.0} s after the dispatch, {Gap(unit):0.0} m from the player; {Where}");
            Assert.Less(Gap(unit), PoliceRules.ArriveSeen, "it came to the player");
            Assert.AreEqual(PoliceForce.UnitRole, car.Role, "a responding unit (lights)");
            Assert.IsNotNull(car.Pursuit, "pursuit: runs signals");
            Assert.AreEqual(1, police.Force.Responding, "one star, one unit");
            yield return Until(() => police.Officers.Count > 0, 20f, () => "an officer out: " + Where);
        }

        [UnityTest]
        public IEnumerator TheSirenSoundsOnlyWhileTheUnitsRespond()
        {
            yield return Seconds(6f);
            Assert.IsFalse(police.SirenPlaying, "no siren with nobody wanted: " + Where);
            Assert.IsTrue(police.Force.Units.All(u => !u.Responding && !u.Siren), "patrols only: " + Where);
            yield return Wanted();
            yield return Until(() => police.SirenPlaying, 45f, () => "the siren of the unit coming: " + Where);
            var from = police.Siren.transform.position;
            Line($"siren at {Time.time:0.0} s, pitch {police.Siren.pitch:0.00}, {Where}");
            Assert.Less(Vector3.Distance(from, motor.transform.position), (float)PoliceRules.SirenRange + 2f, "heard within the siren range");
            crime.Level.Clear();
            yield return Until(() => !police.SirenPlaying, 0.5f, () => "silent once the stars are gone: " + Where);
            yield return Seconds(2f);
            Assert.IsFalse(police.SirenPlaying, Where);
            Assert.AreEqual(0, police.Force.Responding, Where);
        }

        [UnityTest]
        public IEnumerator BustedTakesTheBailAndRespawnsAtThePoliceStation()
        {
            Assert.AreEqual(350, wallet.Cash);
            int busted = -1;
            police.Busted += bail => busted = bail;
            yield return Wanted();
            yield return Until(() => police.Busts > 0, 90f, () => "busted: " + Where);
            Line($"busted at {Time.time:0.0} s: {Where}");
            Assert.AreEqual(150, busted, "the bail");
            Assert.AreEqual(200, wallet.Cash, "$150 off the cash");
            Assert.AreEqual("BUSTED · Bail $150", police.Banner);
            bool faded = false;
            for (int i = 0; i < 4 * 60 && police.Busting; i++) { faded |= police.Fade > 0.99f; yield return null; }
            Assert.IsFalse(police.Busting, "respawned: " + Where);
            Assert.IsTrue(faded, "a fade to black on the way to the station");
            Assert.AreEqual(0f, police.Fade, "the fade back");
            var at = CrimeReporter.Js(motor.transform.position);
            var st = PoliceHost.Station;
            double off = Math.Sqrt((at.X - st.X) * (at.X - st.X) + (at.Z - st.Z) * (at.Z - st.Z));
            Line($"respawned {off:0.00} m from the station; {Where}");
            Assert.Less(off, 1.5, "at the police station");
            Assert.AreEqual(0, crime.Stars, "the stars gone");
            Assert.AreEqual(0, police.Force.Responding, "every unit back on patrol");
            Assert.AreEqual(0, police.Officers.Count, "the officers gone");
            Assert.IsNotEmpty(police.Banner, "the screen still up a moment after the respawn");
            yield return Seconds(PoliceHost.BannerAfter + 0.2f);
            Assert.IsEmpty(police.Banner);
        }

        // AUnitAtAStaleSightingGoesOnToThePlayerAndBustsHim is gone with the stale-sighting rule (lane police-perception): a unit at
        // a sighting the player has left no longer drives on to him unseen (PolicePerceptionTests.AReportSendsTheUnitsToThePlaceNotToTheUnseenPlayer).

        /// <summary>
        /// A unit sent from about 300 m out by road with the player standing in the street: it closes in on the roads (any lane, either
        /// way) and pulls up within 25 m of him, light bar flashing, before its officer gets out.
        /// </summary>
        [UnityTest]
        public IEnumerator AUnitFrom300MetresPullsUpWithin25MetresOfThePlayer()
        {
            var me = CrimeReporter.Js(motor.transform.position);
            var paths = police.Force.Paths;
            var net = runner.Traffic.Network;
            var from = net.Lanes.Where(l => !net.IsClosed(l.Id))
                .Select(l => (lane: l, at: TrafficGraph.SampleArc(l, l.Length * 0.5)))
                .Select(x => (x.lane, x.at, d: Math.Sqrt((x.at.X - me.X) * (x.at.X - me.X) + (x.at.Z - me.Z) * (x.at.Z - me.Z))))
                .Where(x => x.d > 270 && x.d < 330).OrderBy(x => Math.Abs(x.d - 300))
                .First(x => paths.Find(x.at.X, x.at.Z, x.at.Yaw, me.X, me.Z) != null);
            // the star without a dispatch of the host's own: the unit from 300 m is the one answering it
            police.enabled = false;
            yield return Wanted();
            var unit = police.Force.SendFrom(from.lane.Id, from.lane.Length * 0.5);
            Assert.IsNotNull(unit, "the unit spawned");
            police.enabled = true;
            Line($"sent {unit.Id} from {Gap(unit):0} m ({from.lane.Id})");
            double atDeploy = double.NaN;
            bool closed = false, flashing = false;
            police.Force.Deploy += (u, _, __, ___) => { if (u == unit && double.IsNaN(atDeploy)) atDeploy = Gap(u); };
            for (int i = 0; i < 90 * 60 && double.IsNaN(atDeploy); i++)
            {
                closed |= unit.Closing;
                flashing |= unit.Lights && police.Force.Car(unit)?.Role == PoliceForce.UnitRole;
                yield return null;
            }
            var car = police.Force.Car(unit);
            Line($"{unit} officer out {atDeploy:0.0} m from the player, path {unit.Path?.Length:0} m ({unit.Path?.WrongWay:0} m wrong way); {Where}");
            Assert.IsFalse(double.IsNaN(atDeploy), "the officer got out: " + Where);
            Assert.IsTrue(closed, "it closed in on the roads");
            Assert.IsTrue(flashing, "lights on all the way");
            Assert.Less(atDeploy, 25.0, "pulled up within 25 m");
            Assert.Greater(atDeploy, 5.0, "not on top of him");
            Assert.Less(Math.Abs(car.Speed), 0.5, "standing when the officer got out");
        }

        /// <summary>
        /// An officer put out on a road with the city's buildings (the export's solid boxes round the player) between him and the
        /// player: he goes round them by the streets, never into one, and reaches the player.
        /// </summary>
        [UnityTest]
        public IEnumerator AnOfficerOnFootNeverWalksThroughABuilding()
        {
            var me = motor.transform.position;
            var meJs = CrimeReporter.Js(me);
            int solid = Buildings(meJs.X, meJs.Z, 180);
            Line($"{solid} building boxes round the player");
            yield return null;
            var paths = police.Force.Paths;
            Vector3 start = Vector3.zero;
            bool found = false;
            for (int r = 45; r <= 90 && !found; r += 5)
                for (int a = 0; a < 36 && !found; a++)
                {
                    double ang = a * Math.PI / 18;
                    var near = paths.NearestRoad(meJs.X + Math.Sin(ang) * r, meJs.Z + Math.Cos(ang) * r);
                    if (near == null) continue;
                    var p = TrafficGraph.SampleArc(near.Value.lane, near.Value.s);
                    var at = CrimeReporter.Engine(new WantedPoint(p.X, groundY, p.Z));
                    at.y = groundY;
                    if (!OfficerNav.Free(at) || (at - me).magnitude < 40f) continue;
                    if (!Physics.Linecast(at + Vector3.up * 1.2f, me + Vector3.up * 1.2f, OfficerNav.Mask, QueryTriggerInteraction.Ignore)) continue;
                    if (paths.Find(p.X, p.Z, double.NaN, meJs.X, meJs.Z, null, null, 400) == null) continue;
                    start = at;
                    found = true;
                }
            Assert.IsTrue(found, "a road spot 45-90 m out with a building in the straight line to the player");
            var o = police.PutOut(null, start, 0f);
            Line($"officer at {(start - me).magnitude:0.0} m, behind a building");
            Vector3 last = o.At;
            float walked = 0f;
            int frames = 0;
            for (; frames < 60 * 60 && police.Officers.Contains(o); frames++)
            {
                yield return null;
                Vector3 now = o.At;
                Assert.IsFalse(Physics.CheckCapsule(now + Vector3.up * (OfficerNav.Knee + 0.27f), now + Vector3.up * (OfficerNav.Head - 0.27f), 0.27f, OfficerNav.Mask, QueryTriggerInteraction.Ignore),
                    FormattableString.Invariant($"inside a building at {now} after {walked:0.0} m"));
                Assert.IsFalse(Physics.Linecast(last + Vector3.up * 1.1f, now + Vector3.up * 1.1f, OfficerNav.Mask, QueryTriggerInteraction.Ignore),
                    FormattableString.Invariant($"stepped through a wall from {last} to {now}"));
                walked += Vector3.Distance(last, now);
                last = now;
                Vector3 to = me - now;
                to.y = 0f;
                if (to.magnitude < PoliceHost.StopShort + 0.5f) break;
            }
            Vector3 gap = me - o.At;
            gap.y = 0f;
            Line($"officer walked {walked:0.0} m in {frames / 60f:0.0} s, {gap.magnitude:0.0} m from the player now; turned {o.Nav.Turned}, stalled {o.Nav.Stalled} of {o.Nav.Steps} steps");
            Assert.Less(gap.magnitude, PoliceHost.StopShort + 0.6f, "he reached the player");
            Assert.Greater(walked, (start - me).magnitude + 2f, "by a way round, not the straight line");
        }

        /// <summary>
        /// An officer out of his car on the kerb side with a queue of cars stopped at a light between him and the player on the other
        /// side: he walks round the end of the queue (the traffic cars have no colliders, he keeps out of their boxes) and reaches him.
        /// </summary>
        [UnityTest]
        public IEnumerator AnOfficerGoesRoundAQueueOfCarsToThePlayer()
        {
            var lane = runner.Traffic.NearestLane(SpawnX, SpawnZ);
            double s0 = Math.Min(Math.Max(TrafficGraph.ProjectArc(lane, SpawnX, SpawnZ).S, 12), lane.Length - 30);
            var queue = new List<GameSystems.Traffic.TrafficCar>();
            for (int i = 0; i < 4; i++)
            {
                var c = runner.Traffic.Spawn(lane.Id, s0 + i * 5.3, new GameSystems.Traffic.SpawnOptions { Id = "queue-" + i });
                Assert.IsNotNull(c, "a queued car");
                runner.Traffic.Halt(c.Id, 1e6);
                queue.Add(c);
            }
            yield return Seconds(0.5f);
            var mid = TrafficGraph.SampleArc(lane, s0 + 8);
            double rx = Math.Cos(mid.Yaw), rz = -Math.Sin(mid.Yaw);
            Vector3 Spot(double side, double ahead) => CrimeReporter.Engine(new WantedPoint(mid.X + rx * side + Math.Sin(mid.Yaw) * ahead, groundY, mid.Z + rz * side + Math.Cos(mid.Yaw) * ahead));
            var me = Spot(-4.2, 2);
            me.y = groundY + 0.02f;
            motor.Teleport(me, 0f);
            yield return Seconds(0.2f);
            me = motor.transform.position;
            var o = police.PutOut(null, Spot(2.4, 0), 0f);
            Line($"queue {lane.Id} at {s0:0} m, officer {(o.At - me).magnitude:0.0} m from the player across it");
            float walked = 0f;
            Vector3 last = o.At;
            int frames = 0;
            for (; frames < 25 * 60 && police.Officers.Contains(o); frames++)
            {
                yield return null;
                var js = CrimeReporter.Js(o.At);
                foreach (var c in queue)
                {
                    double dx = js.X - c.Pose.X, dz = js.Z - c.Pose.Z, fx = Math.Sin(c.Pose.Yaw), fz = Math.Cos(c.Pose.Yaw);
                    double along = dx * fx + dz * fz, across = dx * fz - dz * fx;
                    double half = (double.IsNaN(c.Length) ? 4.6 : c.Length) / 2;
                    Assert.IsFalse(Math.Abs(along) < half && Math.Abs(across) < 0.95 + 0.1, FormattableString.Invariant($"walked into {c.Id} ({along:0.0}, {across:0.0}) after {walked:0.0} m"));
                }
                walked += Vector3.Distance(last, o.At);
                last = o.At;
                Vector3 to = me - o.At;
                to.y = 0f;
                if (to.magnitude < PoliceHost.StopShort + 0.5f) break;
            }
            Vector3 gap = me - o.At;
            gap.y = 0f;
            Line($"officer walked {walked:0.0} m in {frames / 60f:0.0} s, {gap.magnitude:0.0} m off; grid {o.Nav.GridFound}/{o.Nav.GridPlans}, turned {o.Nav.Turned}, stalled {o.Nav.Stalled} of {o.Nav.Steps}");
            Assert.Less(gap.magnitude, PoliceHost.StopShort + 0.6f, "he reached the player");
        }

        /// <summary>The busted spot: outside the police station of the city export (no building there), the station behind it, facing the street.</summary>
        [UnityTest]
        public IEnumerator TheStationRespawnIsOutsideTheStationFacingTheStreet()
        {
            var st = PoliceHost.Station;
            Line($"station {st}");
            Assert.IsNotEmpty(st.Block, "a station block of the export, not the bare anchor");
            int solid = Buildings(st.X, st.Z, 90);
            yield return null;
            var at = CrimeReporter.Engine(new WantedPoint(st.X, st.Y, st.Z));
            at.y = groundY;
            Assert.IsTrue(OfficerNav.Free(at), FormattableString.Invariant($"the spot is clear of the {solid} building boxes round it"));
            Vector3 ahead = Quaternion.Euler(0f, OpenCity.CityData.CityPlacement.YawDegrees(st.Yaw), 0f) * Vector3.forward;
            Assert.IsFalse(Physics.Raycast(at + Vector3.up * 1.2f, ahead, 8f, OfficerNav.Mask, QueryTriggerInteraction.Ignore), "nothing right in front: he faces out");
            Assert.IsTrue(Physics.Raycast(at + Vector3.up * 1.2f, -ahead, out var hit, 12f, OfficerNav.Mask, QueryTriggerInteraction.Ignore), "the station right behind him");
            Line($"the station {hit.distance:0.0} m behind");
            var road = police.Force.Paths.NearestRoad(st.X, st.Z);
            Assert.IsNotNull(road);
            var rp = TrafficGraph.SampleArc(road.Value.lane, road.Value.s);
            double toRoad = Math.Sqrt((rp.X - st.X) * (rp.X - st.X) + (rp.Z - st.Z) * (rp.Z - st.Z));
            double facing = ((rp.X - st.X) * Math.Sin(st.Yaw) + (rp.Z - st.Z) * Math.Cos(st.Yaw)) / Math.Max(1e-6, toRoad);
            Line($"nearest lane {toRoad:0.0} m off, facing it {facing:0.00}");
            Assert.Less(toRoad, 25.0, "a street in front");
            Assert.Greater(facing, 0.5, "facing the street");
        }

        GameObject buildings;

        /// <summary>The export's solid boxes within <paramref name="radius"/> m of a JS point as box colliders (the city's building colliders); how many.</summary>
        int Buildings(double x, double z, double radius)
        {
            string root = Path.Combine(Application.dataPath, "OpenCity/Imported/CityExport~");
            var export = OpenCity.CityData.CityExport.Open(root, verify: false);
            if (buildings == null) buildings = new GameObject("Buildings");
            int n = 0;
            foreach (string file in Directory.GetFiles(Path.Combine(root, "tiles"), "*.json"))
            {
                var tile = export.LoadTile(Path.GetFileNameWithoutExtension(file));
                var b = tile.Bounds;
                if (x < b.MinX - radius || x > b.MaxX + radius || z < b.MinZ - radius || z > b.MaxZ + radius) continue;
                foreach (var box in tile.Boxes)
                {
                    if (!box.IsSolid) continue;
                    double dx = box.X - x, dz = box.Z - z;
                    if (dx * dx + dz * dz > radius * radius) continue;
                    OpenCity.CityData.CityPlacement.BoxEuler(box.Yaw, box.Pitch, out float pitch, out float yaw);
                    var go = new GameObject("building");
                    go.transform.SetParent(buildings.transform, false);
                    go.transform.SetPositionAndRotation(new Vector3((float)-box.X, (float)box.Y, (float)box.Z), Quaternion.Euler(pitch, yaw, 0f));
                    go.AddComponent<BoxCollider>().size = new Vector3((float)box.Width, (float)box.Height, (float)box.Depth);
                    n++;
                }
            }
            return n;
        }

        [UnityTest]
        public IEnumerator StarsExpireAndThePoliceGoBackOnPatrol()
        {
            int released = 0;
            police.Force.Released += _ => released++;
            yield return Wanted();
            yield return Until(() => police.Force.Responding > 0, 5f, () => "a unit dispatched: " + Where);
            yield return Seconds(2f);
            // away beyond the escape radius (56 m x 2.2) and out of the units' sight: 12 s unseen, then the heat cools
            float far = (float)(56 * CrimeReporter.RealCityRangeScale) + 25f;
            motor.Teleport(motor.transform.position + new Vector3(0f, 0f, far), 0f);
            // and out of their sight: the test's flat sheet has no buildings to hide behind, so a patrol passing within 97 m would see him
            crime.UnitSees = (u, p) => false;
            yield return Until(() => crime.State == WantedState.Cooling, 20f, () => "cooling: " + Where);
            Assert.IsFalse(police.SirenPlaying, "no siren while the level cools: " + Where);
            yield return Until(() => crime.Stars == 0, 6f, () => "the stars gone: " + Where);
            yield return Seconds(0.5f);
            Line($"cleared at {Time.time:0.0} s: released {released}; {Where}");
            Assert.Greater(released, 0, "the unit stood down");
            Assert.AreEqual(0, police.Force.Responding, Where);
            foreach (var u in police.Force.Units)
            {
                var car = police.Force.Car(u);
                Assert.AreEqual(PoliceForce.PatrolRole, car.Role, "on patrol: " + u);
                Assert.IsNull(car.Pursuit);
                Assert.IsNull(car.Response);
            }
            Assert.IsFalse(police.SirenPlaying);
        }

        // ---- lane police-combat ------------------------------------------------------------------------------------------------------

        /// <summary>An officer <paramref name="metres"/> m in front of the player, facing him (no car: no unit).</summary>
        PoliceHost.Officer OfficerAhead(float metres)
        {
            var me = motor.transform.position;
            var at = me + motor.transform.forward * metres;
            at.y = groundY;
            return police.PutOut(null, at, motor.transform.eulerAngles.y + 180f);
        }

        IEnumerator Stars(int stars)
        {
            crime.Level.Witnessed(Crimes.Menacing, CrimeReporter.Js(motor.transform.position), Time.time, atLeastStars: stars, officer: "test-officer");
            yield return Until(() => crime.Stars >= stars, 1f, () => $"{stars} stars: " + Where);
        }

        /// <summary>
        /// The officers' navmesh (built round the player from the city's building boxes) gives a way from a road 45-90 m out, with a
        /// building in the straight line, to the player; no leg of it crosses a building collider, at the knees or at the chest.
        /// </summary>
        [UnityTest]
        public IEnumerator AnOfficersNavMeshPathGoesRoundTheBuildingsNeverThroughOne()
        {
            var me = motor.transform.position;
            var meJs = CrimeReporter.Js(me);
            int solid = Buildings(meJs.X, meJs.Z, 120);
            yield return null;
            police.NavMesh.BuildNow(me);
            Assert.IsTrue(police.NavMesh.Ready, "the navmesh built");
            var corners = new List<Vector3>();
            int tried = 0, crossed = 0, found = 0, offMesh = 0, shut = 0;
            for (int r = 40; r <= 64; r += 6)
                for (int a = 0; a < 24; a++)
                {
                    double ang = a * Math.PI / 12;
                    var at = me + new Vector3((float)Math.Sin(ang) * r, 0f, (float)Math.Cos(ang) * r);
                    at.y = groundY;
                    if (!OfficerNav.Free(at)) continue;
                    if (!Physics.Linecast(at + Vector3.up * 1.2f, me + Vector3.up * 1.2f, OfficerNav.Mask, QueryTriggerInteraction.Ignore)) continue;
                    tried++;
                    if (!police.NavMesh.On(at, 2.5f)) { offMesh++; continue; }
                    // a yard walled in on every side (the export's solid walls and fences) has no way out: no path, or a partial one
                    if (!police.NavMesh.Path(at, me, corners, out bool partial) || partial) { shut++; continue; }
                    found++;
                    Vector3 from = at;
                    float length = 0f;
                    foreach (var c in corners)
                    {
                        foreach (float h in new[] { 0.6f, 1.2f })
                            if (Physics.Linecast(from + Vector3.up * h, c + Vector3.up * h, OfficerNav.Mask, QueryTriggerInteraction.Ignore))
                            {
                                crossed++;
                                Line($"leg {from} -> {c} crosses a building at {h} m");
                                break;
                            }
                        length += Vector3.Distance(from, c);
                        from = c;
                    }
                    Assert.GreaterOrEqual(length, (at - me).magnitude - 0.5f, "the way reaches the player");
                }
            Line($"{solid} solid boxes; {tried} starts behind one, {offMesh} off the navmesh, {shut} shut in, {found} ways found, {crossed} legs crossing a building; navmesh {police.NavMesh.Volume} m at {police.NavMesh.Voxel} m voxels");
            Assert.Greater(tried, 5, "starts behind buildings");
            Assert.GreaterOrEqual(found, 5, "ways round them");
            Assert.AreEqual(0, crossed, "no leg through a building");
        }

        /// <summary>One star: the officer walks up and shouts, and never fires at an unarmed player (he cuffs him instead).</summary>
        [UnityTest]
        public IEnumerator AtOneStarAnOfficerDoesNotFireAtAnUnarmedPlayer()
        {
            var vitals = new Vitals();
            police.Vitals = vitals;
            police.Armed = () => false;
            yield return Wanted();
            var o = OfficerAhead(14f);
            bool shouted = false;
            for (int i = 0; i < 8 * 60; i++)
            {
                shouted |= police.Bark == PoliceBarks.Stop;
                Assert.IsFalse(o.Intent.Fire || o.Intent.Drawn, "no gun at one star: " + Where);
                yield return null;
            }
            Line($"shots {police.PoliceShots}, cuffings {police.Cuffings}, busts {police.Busts}, health {vitals.Health:0}; {Where}");
            Assert.AreEqual(0, police.PoliceShots);
            Assert.AreEqual(100, vitals.Health, 1e-9);
            Assert.IsTrue(shouted, "\"Police! Stop!\"");
            Assert.Greater(police.Cuffings, 0, "he took hold of the player instead");
        }

        /// <summary>Two stars and the player armed and aiming: the officer draws and aims first, then fires, and the rounds hurt.</summary>
        [UnityTest]
        public IEnumerator AtTwoStarsAnOfficerAimsThenFiresAtAnArmedPlayerWhoAims()
        {
            var vitals = new Vitals();
            police.Vitals = vitals;
            police.Armed = () => true;
            police.Aim = () => new Ray(motor.transform.position + Vector3.up * 1.4f, motor.transform.forward);
            yield return Stars(2);
            double whole = vitals.Health + vitals.Armour;
            var o = OfficerAhead(7f);
            float aimedAt = -1f, firedAt = -1f, from = Time.time;
            for (int i = 0; i < 8 * 60 && police.PlayerHits == 0; i++)
            {
                yield return null;
                if (aimedAt < 0f && o.Intent.Aim) aimedAt = Time.time;
                if (firedAt < 0f && police.PoliceShots > 0) firedAt = Time.time;
            }
            Line($"aimed {aimedAt - from:0.00} s, fired {firedAt - from:0.00} s, shots {police.PoliceShots}, hits {police.PlayerHits}, health {vitals.Health:0} armour {vitals.Armour:0}, bark \"{police.Bark}\"; {Where}");
            Assert.Greater(aimedAt, 0f, "he aimed");
            Assert.Greater(firedAt, aimedAt, "he aimed before the first shot");
            Assert.GreaterOrEqual(firedAt - aimedAt, (float)OfficerRules.Telegraph - 0.1f, "the aim held before the shot");
            Assert.Greater(police.PlayerHits, 0, "a round hit");
            Assert.Less(vitals.Health + vitals.Armour, whole, "the player hurt");
            Assert.AreEqual(0, police.Cuffings, "no cuffs on an armed player");
        }

        /// <summary>
        /// Two stars, the player armed and aiming, and a car-sized block (on the vehicle layer: he sees over it, his rounds would
        /// not pass) across the line between them: the officer does not stand behind it shouting but goes round and fires.
        /// </summary>
        [UnityTest]
        public IEnumerator AnOfficerBoxedInBehindACarGoesRoundAndFires()
        {
            var vitals = new Vitals();
            police.Vitals = vitals;
            police.Armed = () => true;
            police.Aim = () => new Ray(motor.transform.position + Vector3.up * 1.4f, motor.transform.forward);
            yield return Stars(2);
            var me = motor.transform.position;
            var o = OfficerAhead(10f);
            Vector3 toMe = me - o.At;
            toMe.y = 0f;
            var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name = "test-blocking-car";
            block.layer = PhysicsLayers.Vehicle;
            block.transform.SetPositionAndRotation(o.At + toMe.normalized * 1.6f + Vector3.up * 0.8f, Quaternion.LookRotation(toMe.normalized));
            block.transform.localScale = new Vector3(5f, 1.6f, 1.9f);
            try
            {
                Physics.SyncTransforms();
                Assert.IsTrue(Physics.Linecast(o.At + Vector3.up * 1.45f, me + Vector3.up * 1.2f, Physics.DefaultRaycastLayers & ~(1 << 2), QueryTriggerInteraction.Ignore), "the block is in his line of fire");
                float firedAt = -1f, from = Time.time;
                for (int i = 0; i < 12 * 60 && police.PlayerHits == 0; i++)
                {
                    yield return null;
                    if (firedAt < 0f && police.PoliceShots > 0) firedAt = Time.time;
                }
                Line($"fired {firedAt - from:0.00} s, shots {police.PoliceShots}, hits {police.PlayerHits}; {police.Describe(o)}");
                Assert.Greater(firedAt, 0f, "he fired: " + police.Describe(o));
                Assert.Greater(police.PlayerHits, 0, "a round hit: " + police.Describe(o));
            }
            finally { Object.Destroy(block); }
        }

        /// <summary>The player's rounds hit an officer like a walker: hurt, then dead and lying, and the stars up to three.</summary>
        [UnityTest]
        public IEnumerator ShootingAnOfficerHurtsAndKillsHimAndRaisesTheStars()
        {
            yield return Wanted();
            var o = OfficerAhead(9f);
            yield return Seconds(0.2f);
            Assert.GreaterOrEqual(OpenCity.Combat.PeopleHits.Registered, 1, "the police are people to shoot");
            int shots = 0;
            while (!o.Dead && shots < 6)
            {
                Vector3 chest = motor.transform.position + Vector3.up * 1.4f, at = o.At + Vector3.up * 1.2f;
                var ray = new Ray(chest, (at - chest).normalized);
                Assert.IsTrue(OpenCity.Combat.PeopleHits.Raycast(ray, 60f, out var hit), "the round meets the officer");
                Assert.AreSame(police, hit.Owner);
                hit.Owner.Hurt(hit, 38, ray.direction, 2f, GameSystems.HitReact.HitCause.Shot, true);
                shots++;
                if (shots == 1)
                {
                    Assert.Less(o.Health.Health, 100.0, "hurt");
                    Assert.IsTrue(police.Hostile, "the force turned hostile");
                }
                yield return Seconds(0.3f);
            }
            yield return Seconds(1f);
            Line($"{shots} shots, officer dead {o.Dead}, hit {police.OfficersHit}, killed {police.OfficersKilled}, bark \"{police.Bark}\"; {Where}");
            Assert.IsTrue(o.Dead, "dead");
            Assert.AreEqual(1, police.OfficersKilled);
            Assert.IsFalse(police.Officers.Contains(o), "no longer an officer on duty");
            Assert.IsTrue(police.Fallen.Contains(o), "his body lies");
            Assert.IsNotNull(o.Body, "the body is there");
            Assert.GreaterOrEqual(crime.Stars, 3, "killing an officer: three stars at least");
        }

        /// <summary>
        /// Lane playtest-fix: the owner shot each officer as he got out, and one car (traffic-298) put out eight, one after the other.
        /// Every officer who comes out is shot dead a second later for 90 s (the stars rise with it): no car puts out more officers
        /// than its crew (1-2), a car whose crew all fell stands there empty for good, and the cars that come are bounded by the
        /// stars' demand, the reinforcements and the patrols lent in.
        /// </summary>
        [UnityTest]
        public IEnumerator KillingACarsCrewLeavesItEmptyAndNoOneElseGetsOutOfIt()
        {
            yield return Wanted();
            var q = WantedQuality.Of(police.Tier);
            var outOf = new Dictionary<string, int>();
            var crews = new Dictionary<string, PoliceUnit>();
            var seen = new Dictionary<PoliceHost.Officer, float>();
            var responded = new HashSet<string>();
            int kills = 0, most = 0, maxStars = 0, outOfEmpty = 0;
            var emptied = new HashSet<string>();
            for (int frame = 0; frame < 60 * 90; frame++)
            {
                maxStars = Math.Max(maxStars, crime.Stars);
                foreach (var u in police.Force.Units) if (u.Responding) responded.Add(u.Id);
                foreach (var o in police.Officers.ToList())
                {
                    if (o.Dead) continue;
                    if (!seen.ContainsKey(o))
                    {
                        seen[o] = Time.time;
                        if (o.Unit != null)
                        {
                            outOf[o.Unit.Id] = (outOf.TryGetValue(o.Unit.Id, out int n) ? n : 0) + 1;
                            crews[o.Unit.Id] = o.Unit;
                            if (emptied.Contains(o.Unit.Id)) outOfEmpty++;
                        }
                    }
                    if (Time.time - seen[o] < 1f) continue;
                    var hit = new OpenCity.Combat.PersonHit { Owner = police, Id = o.Id, Point = o.At + Vector3.up * 1.4f, Feet = o.At, Region = GameSystems.HitReact.Region.Chest };
                    police.Hurt(hit, 500, motor.transform.forward, 2f, GameSystems.HitReact.HitCause.Shot, true);
                    if (o.Dead) kills++;
                }
                foreach (var u in police.Force.Units) if (u.Abandoned) emptied.Add(u.Id);
                most = Math.Max(most, police.Officers.Count);
                yield return null;
            }
            var abandoned = police.Force.Units.Where(u => u.Abandoned).ToList();
            Line($"{kills} officers killed out of {outOf.Count} cars ({string.Join(", ", outOf.Select(kv => $"{kv.Key}: {kv.Value} of {crews[kv.Key].Crew}"))}); {police.Emptied} cars left empty, {abandoned.Count} still there; at most {most} officers out at once; {responded.Count} cars responded; stars up to {maxStars}; {Where}");
            Assert.Greater(kills, 0, "nobody got out to be shot: " + Where);
            foreach (var kv in outOf)
                Assert.LessOrEqual(kv.Value, crews[kv.Key].Crew, $"{kv.Key} put out more officers than its crew: " + Where);
            Assert.AreEqual(0, outOfEmpty, "an officer got out of a car whose crew had all fallen");
            Assert.Greater(police.Emptied, 0, "no car was left empty: " + Where);
            foreach (var u in abandoned)
            {
                var car = police.Force.Car(u);
                if (car == null) continue;
                Assert.Less(car.Speed, 0.5, $"{u.Id}, empty, drives off: " + Where);
                Assert.IsFalse(u.Responding || u.Lights || u.Siren, $"{u.Id}, empty, still responds: " + Where);
            }
            int demand = WantedQuality.PlayerDemand(maxStars, q.Units), cap = demand + PoliceRules.Reinforcements(maxStars, demand) + Math.Max(1, q.Units / 2);
            Assert.LessOrEqual(responded.Count, cap, "an endless stream of cars: " + Where);
            Assert.LessOrEqual(most, Math.Max(1, q.Officers), "more officers out at once than the tier's cap");
        }

        /// <summary>A police car shot up: the force hostile and two stars at the first hit, smoke as it weakens, and at 0 its engine dead
        /// (halted where it is, thick smoke) and three stars.</summary>
        [UnityTest]
        public IEnumerator ShootingAPoliceCarTurnsTheForceHostileAndShootsItDead()
        {
            yield return Wanted();
            yield return Until(() => police.Force.Units.Any(u => u.Responding && police.Force.Car(u) != null), 10f, () => "a unit responding: " + Where);
            var unit = police.Force.Units.First(u => u.Responding && police.Force.Car(u) != null);
            var car = police.Force.Car(unit);
            runner.EnginePose(car, out Vector3 at, out _);
            Assert.IsFalse(police.HitCar(at + Vector3.up * 8f, 0.3), "a round over the roof misses");
            Assert.IsTrue(police.HitCar(at + Vector3.up * 0.9f, 0.3), "a round in the car's side hits");
            Assert.IsTrue(police.Hostile, "shooting a police car turns the force hostile");
            yield return Seconds(0.3f);
            Assert.GreaterOrEqual(crime.Stars, 2, "two stars at least: " + Where);
            int puffs = OpenCity.Weapons.ShotEffects.Get().SmokePuffs;
            for (int i = 0; i < 3; i++)
            {
                runner.EnginePose(car, out at, out _);
                police.HitCar(at + Vector3.up * 0.9f, 0.3);
                yield return Seconds(0.4f);
            }
            var harm = police.HarmOf(unit);
            yield return Seconds(1.5f);
            runner.EnginePose(car, out Vector3 still, out _);
            yield return Seconds(1f);
            runner.EnginePose(car, out Vector3 later, out _);
            Line($"car {unit.Id} health {harm?.Health:0.00}, disabled {harm?.Disabled}, hits {harm?.Hits}, moved {Vector3.Distance(still, later):0.00} m in 1 s, smoke puffs {OpenCity.Weapons.ShotEffects.Get().SmokePuffs - puffs}; {Where}");
            Assert.IsNotNull(harm);
            Assert.IsTrue(harm.Disabled, "the car shot dead");
            Assert.AreEqual(1, police.CarsDisabled);
            Assert.Less(Vector3.Distance(still, later), 0.3f, "a dead car stays where it is");
            Assert.Greater(OpenCity.Weapons.ShotEffects.Get().SmokePuffs - puffs, 5, "it smokes");
            Assert.GreaterOrEqual(crime.Stars, 3, "a police car shot dead: three stars at least");
        }

        /// <summary>Lane smoke-flakes: three presses of F inside one frame count three (a slow frame no longer swallows a player's
        /// presses), and the pad's south button counts as well.</summary>
        [UnityTest]
        public IEnumerator EveryStrugglePressInsideOneFrameCounts()
        {
            // a batch-mode editor has no focus: the keyboard's events would be dropped (as AudioMixPlayTests does)
            var background = InputSystem.settings.backgroundBehavior;
            var editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var kb = InputSystem.AddDevice<Keyboard>();
            var pad = InputSystem.AddDevice<Gamepad>();
            var presses = new OpenCity.Session.StrugglePresses();
            try
            {
                yield return null;
                presses.Take();
                for (int i = 0; i < 3; i++)
                {
                    InputSystem.QueueStateEvent(kb, new UnityEngine.InputSystem.LowLevel.KeyboardState(Key.F));
                    InputSystem.QueueStateEvent(kb, new UnityEngine.InputSystem.LowLevel.KeyboardState());
                }
                yield return null;
                int keys = presses.Take();
                InputSystem.QueueStateEvent(pad, new UnityEngine.InputSystem.LowLevel.GamepadState().WithButton(UnityEngine.InputSystem.LowLevel.GamepadButton.South));
                yield return null;
                InputSystem.QueueStateEvent(pad, new UnityEngine.InputSystem.LowLevel.GamepadState());
                yield return null;
                int south = presses.Take();
                Line($"three F presses in one frame counted {keys}, the pad's south button {south}");
                Assert.AreEqual(3, keys, "every F press inside the frame");
                Assert.AreEqual(1, south, "the pad's south button");
                Assert.AreEqual(0, presses.Take(), "taken once");
            }
            finally
            {
                presses.Dispose();
                InputSystem.RemoveDevice(kb);
                InputSystem.RemoveDevice(pad);
                InputSystem.settings.backgroundBehavior = background;
                InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
            }
        }

        /// <summary>The cuffing lasts its 3 s; mashing the struggle key breaks free (the officer down, a star more), not mashing is a bust.</summary>
        [UnityTest]
        public IEnumerator CuffingTakesTwoSecondsAndMashingBreaksFreeWithAStar()
        {
            bool mash = true;
            police.Struggle = () => mash && Time.frameCount % 8 == 0;
            yield return Wanted();
            int stars = crime.Stars;
            var o = OfficerAhead(4f);
            yield return Until(() => police.Cuffing != null, 10f, () => "cuffing: " + Where);
            float start = Time.time;
            Assert.AreSame(o, police.Cuffer);
            Assert.IsTrue(police.Holding, "the player held");
            yield return Until(() => police.BrokeFree > 0 || police.Busts > 0, 4f, () => "the cuffing over: " + Where);
            Line($"broke free after {Time.time - start:0.00} s ({police.LastCuff}), stars {stars} -> {crime.Stars}; {Where}");
            Assert.AreEqual(1, police.BrokeFree, "broke free");
            Assert.AreEqual(0, police.Busts);
            Assert.Greater(crime.Stars, stars, "resisting arrest: a star more");
            // the scanner tells of a suspect fleeing, never of shots nobody fired (2026-12-18 playtest)
            yield return Seconds(0.2f);
            Line($"scanner: \"{police.RadioLine}\" after {police.LastCrime}");
            Assert.AreEqual(GameSystems.Wanted.Crimes.ResistingArrest, police.LastCrime);
            StringAssert.Contains("fleeing", police.RadioLine);
            StringAssert.DoesNotContain("shot", police.RadioLine.ToLowerInvariant());
            Assert.Greater(o.DownUntil, Time.time, "the officer shoved down");
            Assert.IsNull(police.Cuffing);
            Assert.IsFalse(police.Holding);
        }

        /// <summary>A floating-origin shift moves an officer's place, his cover and the spot he goes round to, all by the same delta.</summary>
        [UnityTest]
        public IEnumerator AShiftMovesTheOfficersFlankSpotWithHim()
        {
            var o = OfficerAhead(12f);
            o.Flank = o.At + new Vector3(3f, 0f, 4f);
            Vector3 at = o.At, cover = o.Cover, flank = o.Flank, delta = new Vector3(-768f, 0f, 768f);
            police.Shift(delta);
            Assert.That(Vector3.Distance(o.At, at + delta), Is.LessThan(1e-3f), "his place");
            Assert.That(Vector3.Distance(o.Cover, cover + delta), Is.LessThan(1e-3f), "his cover");
            Assert.That(Vector3.Distance(o.Flank, flank + delta), Is.LessThan(1e-3f), "the spot he goes round to");
            police.Shift(-delta);
            yield return null;
        }

        /// <summary>While one officer holds the player (Cuffer set, before the cuffing starts: the drag out of a car) no other officer fires.</summary>
        [UnityTest]
        public IEnumerator NoOtherOfficerFiresWhileOneHoldsThePlayer()
        {
            var vitals = new Vitals();
            police.Vitals = vitals;
            police.Armed = () => true;
            police.Aim = () => new Ray(motor.transform.position + Vector3.up * 1.4f, motor.transform.forward);
            yield return Stars(2);
            var other = OfficerAhead(7f);
            var holder = OfficerAhead(2f);
            police.HoldForTest(holder);
            for (int i = 0; i < 4 * 60; i++)
            {
                Assert.IsFalse(other.Intent.Fire, "no shot while the player is held: " + police.Describe(other));
                yield return null;
            }
            Line($"shots {police.PoliceShots}, hits {police.PlayerHits}; {Where}");
            Assert.AreEqual(0, police.PoliceShots, "no round fired");
            police.HoldForTest(null);
        }

        [UnityTest]
        public IEnumerator CuffingWithoutAStruggleIsABustAfterTwoSeconds()
        {
            police.Struggle = () => false;
            yield return Wanted();
            OfficerAhead(4f);
            yield return Until(() => police.Cuffing != null, 10f, () => "cuffing: " + Where);
            float start = Time.time;
            yield return Until(() => police.Busts > 0, 5f, () => "busted: " + Where);
            Line($"busted after {Time.time - start:0.00} s of cuffing ({police.LastCuffSeconds:0.00} s); {Where}");
            Assert.GreaterOrEqual(police.LastCuffSeconds, 2.0f, "the cuffing takes 2 s at least");
            Assert.GreaterOrEqual(Time.time - start, 2.0f);
            Assert.AreEqual(CuffResult.Busted, police.LastCuff);
            Assert.AreEqual(0, police.BrokeFree);
        }

        /// <summary>
        /// Lane street-reactions: hands up at three stars, two armed officers near: nobody fires while they are up, one walks up and cuffs
        /// him, and he is arrested unhurt. The same officers do fire at him when he has not given up (the control before it).
        /// </summary>
        [UnityTest]
        public IEnumerator GivingUpAtThreeStarsHoldsTheirFireUntilHeIsCuffed()
        {
            var vitals = new Vitals();
            police.Vitals = vitals;
            police.Armed = () => false;
            var hands = player.AddComponent<HandsUp>();
            hands.Motor = motor;
            hands.CanGiveUp = () => !police.Holding && !police.Busting;
            police.Surrendering = () => hands.Up;
            yield return Stars(3);
            OfficerAhead(14f);
            OfficerAhead(18f);
            yield return Until(() => police.PoliceShots > 0, 15f, () => "they fire at him at three stars: " + Where);
            Assert.IsTrue(hands.Raise());
            yield return Seconds(0.1f);
            int shots = police.PoliceShots;
            double whole = vitals.Health + vitals.Armour;
            float from = Time.time;
            yield return Until(() => police.Cuffing != null, 20f, () => "an officer comes to cuff him: " + Where);
            Line($"cuffed {Time.time - from:0.0} s after giving up, {police.PoliceShots - shots} shots since, hands {hands.Weight:0.0}; {Where}");
            Assert.AreEqual(shots, police.PoliceShots, "not one shot while his hands are up");
            Assert.AreEqual(whole, vitals.Health + vitals.Armour, 1e-6, "unhurt");
            yield return Until(() => police.Busts > 0, 6f, () => "arrested: " + Where);
            Assert.AreEqual(shots, police.PoliceShots);
        }

        /// <summary>Lane street-reactions: moving off ends giving up, so does drawing a gun or the key; the officers fire again.</summary>
        [UnityTest]
        public IEnumerator MovingOffEndsGivingUp()
        {
            var vitals = new Vitals();
            police.Vitals = vitals;
            police.Armed = () => false;
            var hands = player.AddComponent<HandsUp>();
            hands.Motor = motor;
            police.Surrendering = () => hands.Up;
            police.Floored = () => true; // nobody cuffs him in this one
            yield return Stars(3);
            OfficerAhead(16f);
            Assert.IsTrue(hands.Raise());
            yield return Seconds(4f);
            Assert.IsTrue(hands.Up, "they stay up while he stands: " + hands.Ended);
            Assert.AreEqual(1f, hands.Weight);
            var head = motor.Animator.GetBoneTransform(HumanBodyBones.Head).position;
            foreach (var b in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand })
                Assert.Greater(motor.Animator.GetBoneTransform(b).position.y, head.y - 0.12f, b + " by his head");
            Assert.AreEqual(0, police.PoliceShots, "no shot: " + Where);
            motor.Intent.Move = new Vector2(0f, -1f);
            yield return Seconds(0.3f);
            Assert.IsFalse(hands.Up);
            Assert.AreEqual("moved", hands.Ended);
            yield return Until(() => police.PoliceShots > 0, 15f, () => "they fire again: " + Where);
            motor.Intent.Move = Vector2.zero;
            hands.enabled = false;
        }
    }
}
