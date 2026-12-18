using System;
using System.Collections;
using System.Collections.Generic;
using GameSystems.Traffic;
using NUnit.Framework;
using OpenCity.Traffic;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    /// <summary>
    /// Traffic cars move like cars (GameSystems.Traffic bicycle bodies through TrafficRunner): a car finds the player standing in its lane,
    /// brakes and stops at least 1 m short, its drawn body never moving sideways (the rear axle's velocity across the heading ~0) and its
    /// proxy collider never touching him; a player at the lane's edge is passed slowly, by steering round, with room to spare.
    /// </summary>
    public class TrafficMotionTests
    {
        const float LaneM = 300, PlayerAtM = 70, PlayerRadius = 0.35f, PlayerHeight = 1.8f;
        readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void Clean()
        {
            foreach (var go in made) if (go != null) UnityEngine.Object.Destroy(go);
            made.Clear();
        }

        /// <summary>One straight lane along +z (JS frame, Unity x is -x), no junctions.</summary>
        static LaneGraph Straight()
        {
            var graph = new LaneGraph();
            graph.Nodes.Add(new LaneNode { Id = "n0", X = 0, Z = 0 });
            graph.Nodes.Add(new LaneNode { Id = "n1", X = 0, Z = LaneM });
            graph.Edges.Add(new LaneEdge
            {
                Id = "lane:test#0:f0", Kind = "lane", From = "n0", To = "n1", SpeedLimit = 13.4, DirectionX = 0, DirectionZ = 1,
                Path = new List<GraphPoint> { new GraphPoint(0, 0), new GraphPoint(0, LaneM) }, Class = "local", LaneIndex = 0, Lanes = 1, Next = new List<string>(),
            });
            return graph;
        }

        /// <summary>Two lanes the same way along +z, 3.2 m apart (JS x 0 and 3.2), no junctions.</summary>
        static LaneGraph TwoLanes()
        {
            var graph = new LaneGraph();
            for (int i = 0; i < 2; i++)
            {
                double x = i * 3.2;
                graph.Nodes.Add(new LaneNode { Id = "a" + i, X = x, Z = 0 });
                graph.Nodes.Add(new LaneNode { Id = "b" + i, X = x, Z = LaneM });
                graph.Edges.Add(new LaneEdge
                {
                    Id = "lane:road#" + i + ":f0", Kind = "lane", From = "a" + i, To = "b" + i, SpeedLimit = 13.4, DirectionX = 0, DirectionZ = 1,
                    Path = new List<GraphPoint> { new GraphPoint(x, 0), new GraphPoint(x, LaneM) }, Class = "arterial", LaneIndex = i, Lanes = 2,
                    Neighbor = "lane:road#" + (1 - i) + ":f0", Next = new List<string>(),
                });
            }
            return graph;
        }

        /// <summary>The separation of two boxes on the ground (m; negative: overlap), as the play-session meter measures it.</summary>
        static double BoxGap(double ax, double az, double ayaw, double al, double aw, double bx, double bz, double byaw, double bl, double bw)
        {
            double worst = double.NegativeInfinity, dx = bx - ax, dz = bz - az;
            void Axis(double nx, double nz)
            {
                double Reach(double yaw, double l, double w) => Math.Abs(Math.Sin(yaw) * nx + Math.Cos(yaw) * nz) * l / 2 + Math.Abs(Math.Cos(yaw) * nx - Math.Sin(yaw) * nz) * w / 2;
                worst = Math.Max(worst, Math.Abs(dx * nx + dz * nz) - Reach(ayaw, al, aw) - Reach(byaw, bl, bw));
            }
            Axis(Math.Sin(ayaw), Math.Cos(ayaw));
            Axis(Math.Cos(ayaw), -Math.Sin(ayaw));
            Axis(Math.Sin(byaw), Math.Cos(byaw));
            Axis(Math.Cos(byaw), -Math.Sin(byaw));
            return worst;
        }

        struct Run
        {
            public double MinBumperM, MaxSlip, MinClearM, PassSpeed, EndSpeed;
            public bool Touched, Passed;
            public double SimS, WallS;
            public int Frames;
        }

        IEnumerator Drive(GameSystems.Traffic.Quality quality, float playerSide, float seconds, Action<Run> done, int frameSleepMs = 0)
        {
            var player = new GameObject("Player");
            made.Add(player);
            player.transform.position = new Vector3(-playerSide, 0, PlayerAtM); // JS x = playerSide
            var capsule = player.AddComponent<CapsuleCollider>();
            capsule.radius = PlayerRadius;
            capsule.height = PlayerHeight;
            capsule.center = new Vector3(0, PlayerHeight / 2, 0);

            var host = new GameObject("TrafficMotionTest");
            made.Add(host);
            var runner = host.AddComponent<TrafficRunner>();
            runner.observer = player.transform;
            runner.ProxyFocus = player.transform;
            runner.Density = 0;
            runner.TimeScale = 2;
            runner.Begin(Straight(), 5, quality);
            var car = runner.Traffic.Spawn("lane:test#0:f0", 8, new SpawnOptions { Speed = 13.4 });
            Assert.That(car, Is.Not.Null, "spawned");

            var run = new Run { MinBumperM = double.PositiveInfinity, MinClearM = double.PositiveInfinity };
            Transform view = null;
            Vector3 lastRear = default;
            float lastYaw = 0;
            double lastAt = double.NaN;
            var box = new Collider[8];
            // run for `seconds` of the runner's clock at TimeScale 1 (sim seconds = seconds * TimeScale), not wall seconds: the runner
            // takes at most 0.1 s of wall time per frame, so on a loaded machine (slow frames) a wall-clock loop ended with the car still
            // braking (end speed 2.48 m/s at 4.18 m, job umxpq4418b19b). The wall cap only guards a hung editor.
            double simStart = runner.SimTime, simSeconds = seconds * runner.TimeScale;
            float wallStart = Time.realtimeSinceStartup;
            while (runner.SimTime - simStart < simSeconds && Time.realtimeSinceStartup - wallStart < seconds * 20)
            {
                run.Frames++;
                if (frameSleepMs > 0) System.Threading.Thread.Sleep(frameSleepMs); // a slow machine: frames longer than the runner's 0.1 s step
                runner.SetAgent("player", "player", playerSide, PlayerAtM, 0, 0, 0.6);
                yield return null;
                if (runner.Traffic.Get(car.Id) == null) break;
                // the drawn body: its rear axle's velocity across the heading
                if (view == null) foreach (Transform c in host.transform.Find("Traffic")) if (c.name == "Car" && c.gameObject.activeSelf) { view = c; break; }
                if (view != null)
                {
                    Vector3 fwd = view.forward, rear = view.position - fwd * (float)(car.Wheelbase / 2);
                    float yaw = view.eulerAngles.y;
                    if (!double.IsNaN(lastAt) && runner.SimTime > lastAt)
                    {
                        Vector3 mid = Quaternion.Euler(0, lastYaw + Mathf.DeltaAngle(lastYaw, yaw) / 2, 0) * Vector3.forward;
                        Vector3 right = new Vector3(mid.z, 0, -mid.x);
                        double slip = Math.Abs(Vector3.Dot(rear - lastRear, right)) / (runner.SimTime - lastAt);
                        run.MaxSlip = Math.Max(run.MaxSlip, slip);
                    }
                    lastRear = rear; lastYaw = yaw; lastAt = runner.SimTime;
                    // bumper to the player's capsule along the car, and the side clearance once alongside
                    Vector3 to = player.transform.position - view.position;
                    to.y = 0;
                    float ahead = Vector3.Dot(to, fwd), across = Mathf.Abs(Vector3.Dot(to, new Vector3(fwd.z, 0, -fwd.x)));
                    if (ahead > 0 && across < TrafficRunner.CarWidthM / 2 + PlayerRadius) run.MinBumperM = Math.Min(run.MinBumperM, ahead - car.Length / 2 - PlayerRadius);
                    if (Mathf.Abs(ahead) < (float)car.Length / 2 + PlayerRadius)
                    {
                        run.MinClearM = Math.Min(run.MinClearM, across - TrafficRunner.CarWidthM / 2 - PlayerRadius);
                        run.PassSpeed = Math.Max(run.PassSpeed, car.Speed);
                    }
                    if (ahead < -(car.Length / 2 + 2)) run.Passed = true;
                }
                int hits = Physics.OverlapCapsuleNonAlloc(player.transform.position + Vector3.up * PlayerRadius, player.transform.position + Vector3.up * (PlayerHeight - PlayerRadius), PlayerRadius, box);
                for (int i = 0; i < hits; i++) if (box[i] != capsule && box[i].gameObject.layer == TrafficRunner.ProxyLayer) run.Touched = true;
                if (run.Passed && car.S > PlayerAtM + 15) break;
            }
            run.EndSpeed = car.Speed;
            run.SimS = runner.SimTime - simStart;
            run.WallS = Time.realtimeSinceStartup - wallStart;
            Debug.Log($"[traffic-motion] {quality} side {playerSide} m: bumper {run.MinBumperM:0.00} m, slip {run.MaxSlip:0.0000} m/s (runner {runner.MaxLateralSlip:0.0000}), " +
                $"clear {run.MinClearM:0.00} m at {run.PassSpeed:0.0} m/s, passed {run.Passed}, end speed {run.EndSpeed:0.00}, touched {run.Touched}, hard stops {runner.Traffic.HardStops}, view snaps {runner.ViewSnaps}, sim {run.SimS:0.0} s in {run.WallS:0.0} s wall over {run.Frames} frames");
            done(run);
        }

        [UnityTest]
        public IEnumerator CarStopsShortOfThePlayerInItsLane([Values(GameSystems.Traffic.Quality.Minimal, GameSystems.Traffic.Quality.High)] GameSystems.Traffic.Quality quality)
        {
            Run run = default;
            yield return Drive(quality, 0.2f, 9f, r => run = r);
            Assert.That(run.SimS, Is.GreaterThanOrEqualTo(17.9), "the sim ran its 18 s (a hung editor otherwise)");
            Assert.That(run.EndSpeed, Is.LessThan(0.05), "stopped");
            Assert.That(run.MinBumperM, Is.GreaterThanOrEqualTo(1.0), "stops at least 1 m short");
            Assert.That(run.MaxSlip, Is.LessThan(0.05), "no sideways motion (m/s)");
            Assert.That(run.Touched, Is.False, "its collider never reaches the player");
            Assert.That(run.Passed, Is.False);
        }

        /// <summary>The same stop on a machine that draws ~6 frames a second (the runner then gets 0.1 s per frame, the sim runs slow).</summary>
        [UnityTest]
        public IEnumerator CarStopsShortOfThePlayerOnSlowFrames()
        {
            Run run = default;
            yield return Drive(GameSystems.Traffic.Quality.High, 0.2f, 9f, r => run = r, 160);
            Assert.That(run.SimS, Is.GreaterThanOrEqualTo(17.9), "the sim ran its 18 s");
            Assert.That(run.EndSpeed, Is.LessThan(0.05), "stopped");
            Assert.That(run.MinBumperM, Is.GreaterThanOrEqualTo(1.0), "stops at least 1 m short");
            Assert.That(run.Touched, Is.False, "its collider never reaches the player");
            Assert.That(run.Passed, Is.False);
        }

        /// <summary>
        /// A standoff (GameSystems traffic 0.5.0): the player's motorcycle stands head on in the lane. The car stops short, honks and backs
        /// off about 2.5 m once; its drawn body goes back with it (no view snap) and stays with the sim's body.
        /// </summary>
        [UnityTest]
        public IEnumerator CarBacksOffFromThePlayersBikeHeadOn()
        {
            var bike = new GameObject("Bike");
            made.Add(bike);
            bike.transform.SetPositionAndRotation(new Vector3(0, 0, PlayerAtM), Quaternion.Euler(0, 180, 0)); // facing the car (JS -z)
            var body = bike.AddComponent<Rigidbody>();
            body.isKinematic = true;
            var host = new GameObject("TrafficStandoffTest");
            made.Add(host);
            var runner = host.AddComponent<TrafficRunner>();
            runner.observer = bike.transform;
            runner.PlayerBody = body;
            runner.PlayerLengthM = 2.1;
            runner.PlayerWidthM = 0.7;
            runner.Density = 0;
            runner.TimeScale = 2;
            runner.Begin(Straight(), 5, GameSystems.Traffic.Quality.High);
            var car = runner.Traffic.Spawn("lane:test#0:f0", 8, new SpawnOptions { Speed = 13.4 });
            Assert.That(car, Is.Not.Null, "spawned");
            double simStart = runner.SimTime, stoppedS = double.NaN, leastS = double.PositiveInfinity, worstView = 0;
            float wallStart = Time.realtimeSinceStartup;
            Transform view = null;
            while (runner.SimTime - simStart < 24 && Time.realtimeSinceStartup - wallStart < 240)
            {
                yield return null;
                if (double.IsNaN(stoppedS) && car.Speed < 0.05 && runner.SimTime - simStart > 4) stoppedS = car.S;
                if (!double.IsNaN(stoppedS)) leastS = Math.Min(leastS, car.S);
                if (view == null) foreach (Transform c in host.transform.Find("Traffic")) if (c.name == "Car" && c.gameObject.activeSelf) { view = c; break; }
                if (view != null && !double.IsNaN(stoppedS)) worstView = Math.Max(worstView, Math.Abs(view.position.z - car.Pose.Z));
            }
            double backed = stoppedS - leastS, bumper = PlayerAtM - car.Pose.Z - car.Length / 2 - 1.05;
            Debug.Log($"[traffic-motion] standoff: backed {backed:0.00} m, bumper to the bike {bumper:0.00} m, {runner.Honks} honks, {runner.Traffic.Reversals} reversals, view off the body by up to {worstView:0.00} m, view snaps {runner.ViewSnaps}");
            Assert.That(backed, Is.InRange(2.0, 2.6), "backs off about 2.5 m");
            Assert.That(runner.Traffic.Reversals, Is.EqualTo(1), "once");
            Assert.That(runner.Honks, Is.GreaterThanOrEqualTo(1), "honks");
            Assert.That(bumper, Is.GreaterThan(2.5), "and keeps its distance");
            Assert.That(runner.ViewSnaps, Is.Zero, "the drawn body backs with it");
            Assert.That(worstView, Is.LessThan(0.6), "and stays with the sim's body (m)");
        }

        /// <summary>
        /// The player's motorcycle (a rigidbody at 3 m/s, 2.1 x 0.8 m) rides the middle of the right lane of a two-lane road; a car comes
        /// up behind it at the limit. On the game clock: the car never comes within 0.5 m of the bike (box to box), goes by it in the
        /// other lane with at least the kit's pass clearance from its side, and its proxy collider never touches the bike's.
        /// </summary>
        [UnityTest]
        public IEnumerator CarPassesASlowBikeWithRoom()
        {
            const float BikeLength = 2.1f, BikeWidth = 0.8f, BikeMps = 3f;
            var bike = new GameObject("Bike");
            made.Add(bike);
            bike.transform.position = new Vector3(0, 0.6f, 40);
            var body = bike.AddComponent<Rigidbody>();
            body.useGravity = false;
            body.constraints = RigidbodyConstraints.FreezeRotation | RigidbodyConstraints.FreezePositionY | RigidbodyConstraints.FreezePositionX;
            body.linearDamping = 0;
            var shape = bike.AddComponent<BoxCollider>();
            shape.size = new Vector3(BikeWidth, 1.2f, BikeLength);
            shape.isTrigger = true;
            var host = new GameObject("TrafficPassTest");
            made.Add(host);
            var runner = host.AddComponent<TrafficRunner>();
            runner.observer = bike.transform;
            runner.PlayerBody = body;
            runner.PlayerLengthM = BikeLength;
            runner.PlayerWidthM = BikeWidth;
            runner.Density = 0;
            runner.GameClock = true;
            runner.Begin(TwoLanes(), 5, GameSystems.Traffic.Quality.High);
            var car = runner.Traffic.Spawn("lane:road#0:f0", 8, new SpawnOptions { Speed = 13.4 });
            Assert.That(car, Is.Not.Null, "spawned");
            double simStart = runner.SimTime, least = double.PositiveInfinity, alongside = double.PositiveInfinity;
            bool passed = false, touched = false;
            float wallStart = Time.realtimeSinceStartup;
            var box = new Collider[8];
            while (runner.SimTime - simStart < 50 && Time.realtimeSinceStartup - wallStart < 300 && !(passed && car.S > bike.transform.position.z + 25))
            {
                body.linearVelocity = new Vector3(0, 0, BikeMps);
                yield return null;
                if (runner.Traffic.Get(car.Id) == null) break;
                Vector3 at = bike.transform.position;
                double gap = BoxGap(car.Pose.X, car.Pose.Z, car.Pose.Yaw, car.Length, TrafficRunner.CarWidthM, -at.x, at.z, 0, BikeLength, BikeWidth);
                least = Math.Min(least, gap);
                double ahead = car.Pose.Z - at.z;
                if (Math.Abs(ahead) < (car.Length + BikeLength) / 2) alongside = Math.Min(alongside, gap);
                if (ahead > (car.Length + BikeLength) / 2 + 2) passed = true;
                int hits = Physics.OverlapBoxNonAlloc(at, shape.size / 2, box, bike.transform.rotation);
                for (int i = 0; i < hits; i++) if (box[i] != shape && box[i].gameObject.layer == TrafficRunner.ProxyLayer) touched = true;
            }
            Debug.Log($"[traffic-motion] slow bike: least gap {least:0.00} m, alongside {alongside:0.00} m, passed {passed}, touched {touched}, lane changes {runner.Traffic.Stats().LaneChanges}, sim {runner.SimTime - simStart:0.0} s");
            Assert.That(least, Is.GreaterThanOrEqualTo(0.5), "never within 0.5 m of the bike");
            Assert.That(passed, Is.True, "goes by it");
            Assert.That(alongside, Is.GreaterThanOrEqualTo(TrafficSystem.PassClearance), "with room to its side");
            Assert.That(touched, Is.False, "its collider never reaches the bike");
        }

        [UnityTest]
        public IEnumerator CarSteersSlowlyRoundThePlayerAtTheLaneEdge()
        {
            Run run = default;
            yield return Drive(GameSystems.Traffic.Quality.High, 1.45f, 12f, r => run = r);
            Assert.That(run.Passed, Is.True, "passes him");
            Assert.That(run.MinClearM, Is.GreaterThan(0.3), "with room to spare");
            Assert.That(run.PassSpeed, Is.LessThan(5.5), "slowly");
            Assert.That(run.MaxSlip, Is.LessThan(0.05), "by steering, not sliding (m/s)");
            Assert.That(run.Touched, Is.False);
        }
    }
}
