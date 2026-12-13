using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.TwoWheel;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    /// <summary>
    /// The U7a player on the production bikes at a fixed 60 fps: hands on the grips within 1 cm, feet over a whole crank turn (or on the
    /// pegs) within 1.5 cm, the knee range, the planted foot at foot-down within 2 cm and its drift, mount and dismount with no
    /// bone moving more than 5 cm in a frame, and a crash ending on foot with the PlayerMotor enabled and grounded. The
    /// numbers go to the test log and to test-results/rider/rider-tests.txt.
    /// </summary>
    public class BikeRiderTests
    {
        static readonly Vector3 BikeAt = new Vector3(-8f, 0f, 0f);
        GameObject stub, player, wall;
        PlayerMotor motor;
        BikeRider rider;
        RiderPoseBike bike;
        static readonly StringBuilder Numbers = new StringBuilder();

        [UnitySetUp]
        public IEnumerator Spawn()
        {
            Time.captureFramerate = 60;
            stub = LocomotionStub.Build();
            var prefab = Resources.Load<GameObject>(PlayerRoute.PrefabResource);
            Assert.IsNotNull(prefab, "Resources/" + PlayerRoute.PrefabResource);
            player = Object.Instantiate(prefab, BikeAt + new Vector3(-3f, 0.02f, -3f), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            motor.readDevices = false;
            motor.Intent = default;
            yield return null;
            Physics.SyncTransforms();
            for (int i = 0; i < 20; i++) yield return null;
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            Object.Destroy(player);
            Object.Destroy(stub);
            if (bike != null) Object.Destroy(bike.Root.gameObject);
            if (wall != null) Object.Destroy(wall);
            yield return null;
            try
            {
                string dir = Path.Combine(Directory.GetCurrentDirectory(), "test-results", "rider");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "rider-tests.txt"), Numbers.ToString());
            }
            catch (IOException) { }
        }

        void Line(string s)
        {
            TestContext.WriteLine(s);
            Numbers.AppendLine(s);
        }

        static string Cm(float m) => (m * 100f).ToString("0.00", CultureInfo.InvariantCulture);

        BikeSpec Make(string id)
        {
            var spec = BikeSpec.Load(id);
            bike = new RiderPoseBike(spec);
            bike.SetPose(BikeAt, 0f, 0f, 0f, 0f, 0f);
            rider = player.AddComponent<BikeRider>();
            Assert.IsTrue(rider.Setup(bike.Root, spec), rider.Problem);
            Line($"[{id}] {rider.Log[0]}");
            return spec;
        }

        // ------------------------------------------------------------------------------------------------------------
        // Riding poses

        [UnityTest] public IEnumerator TallowRidingPose() => Riding("tallow_city");
        [UnityTest] public IEnumerator BasaltRidingPose() => Riding("basalt_roadster");

        IEnumerator Riding(string id)
        {
            var spec = Make(id);
            rider.AutoPose = false;
            rider.Input = new BikeRiderInput { SpeedMps = 5f, State = RiderState.Riding };
            Assert.IsTrue(rider.Mount(instant: true), rider.Problem);
            yield return null;

            float hand = 0f, foot = 0f, kneeMin = 999f, kneeMax = 0f, elbowMin = 999f, elbowMax = 0f;
            float soleToPedal = 0f, headRollRatio = 0f;
            void Sample()
            {
                rider.PoseNow();
                hand = Mathf.Max(hand, Mathf.Max(rider.HandError(true), rider.HandError(false)));
                foot = Mathf.Max(foot, Mathf.Max(rider.FootError(true), rider.FootError(false)));
                soleToPedal = Mathf.Max(soleToPedal, Vector3.Distance(rider.SolePoint(true), rider.FootTarget(true)),
                    Vector3.Distance(rider.SolePoint(false), rider.FootTarget(false)));
                if (Mathf.Abs(rider.Input.LeanRad) > 0.01f)
                {
                    var head = rider.Skeleton.Head.rotation * Quaternion.Inverse(rider.Skeleton.HeadOffset);
                    Vector3 forward = head * Vector3.forward;
                    float roll = Vector3.Angle(head * Vector3.up, Vector3.ProjectOnPlane(Vector3.up, forward));
                    headRollRatio = Mathf.Max(headRollRatio, roll * Mathf.Deg2Rad / Mathf.Abs(rider.Input.LeanRad));
                }
                foreach (bool left in new[] { true, false })
                {
                    float k = rider.KneeFlexionDeg(left), e = rider.ElbowFlexionDeg(left);
                    kneeMin = Mathf.Min(kneeMin, k); kneeMax = Mathf.Max(kneeMax, k);
                    elbowMin = Mathf.Min(elbowMin, e); elbowMax = Mathf.Max(elbowMax, e);
                }
            }

            // A whole crank turn (or the pegs held still), upright.
            for (int deg = 0; deg < 360; deg += 5)
            {
                bike.SetPose(BikeAt, 0f, 0f, 0f, 0f, deg * Mathf.Deg2Rad);
                Sample();
            }
            float pedalHand = hand, pedalFoot = foot, pedalKneeMin = kneeMin, pedalKneeMax = kneeMax;
            Line($"[{id}] crank/pegs: hand {Cm(pedalHand)} cm, foot {Cm(pedalFoot)} cm (sole to pedal top {Cm(soleToPedal)} cm), knee flexion {pedalKneeMin:0.0}..{pedalKneeMax:0.0} deg, elbow {elbowMin:0.0}..{elbowMax:0.0} deg");

            // Lean sweeps at a walking pace (bicycle counter-lean) and at speed, steering a little, the crank turning.
            foreach (float speed in new[] { 2f, 9f })
            {
                rider.Input.SpeedMps = speed;
                for (int i = 0; i <= 40; i++)
                {
                    float lean = Mathf.Lerp(-spec.MaxLeanRad, spec.MaxLeanRad, i / 40f);
                    float steer = -lean * 0.08f;
                    rider.Input.LeanRad = lean;
                    rider.Input.SteerRad = steer;
                    bike.SetPose(BikeAt, 0f, lean, 0f, steer, i * 0.31f);
                    Sample();
                }
            }
            Line($"[{id}] lean sweep (+-{spec.MaxLeanRad:0.00} rad, 2 and 9 m/s): hand {Cm(hand)} cm, foot {Cm(foot)} cm, knee {kneeMin:0.0}..{kneeMax:0.0} deg, max head roll {headRollRatio:P1} of bike lean");

            for (int i = 0; i <= 32; i++)
            {
                float steer = Mathf.Lerp(-0.56f, 0.56f, i / 32f);
                rider.Input = new BikeRiderInput { SpeedMps = 2f, State = RiderState.Riding, SteerRad = steer };
                bike.SetPose(BikeAt, 0f, 0f, 0f, steer, i * 0.16f);
                Sample();
            }
            Line($"[{id}] steer sweep (+-0.56 rad): cumulative hand {Cm(hand)} cm, foot {Cm(foot)} cm");

            // Wheelie and stoppie (and the throttle and brake cues).
            rider.Input = new BikeRiderInput { SpeedMps = 6f, State = RiderState.Wheelie, PitchRad = 0.35f, Throttle = 1f };
            bike.SetPose(BikeAt, 0f, 0f, 0.35f, 0f, 1f);
            Sample();
            float wheelieElbow = (rider.ElbowFlexionDeg(true) + rider.ElbowFlexionDeg(false)) * 0.5f;
            rider.Input = new BikeRiderInput { SpeedMps = 6f, State = RiderState.Stoppie, PitchRad = -0.2f, Brake = 1f };
            bike.SetPose(BikeAt, 0f, 0f, -0.2f, 0f, 1f);
            Sample();
            float stoppieElbow = (rider.ElbowFlexionDeg(true) + rider.ElbowFlexionDeg(false)) * 0.5f;
            Line($"[{id}] wheelie 0.35 rad: elbows {wheelieElbow:0.0} deg; stoppie -0.2 rad: elbows {stoppieElbow:0.0} deg; all riding: hand {Cm(hand)} cm, foot {Cm(foot)} cm");

            // Foot down: stopped, the bike leaned onto the spec's side, the blend over FootDownBlendSeconds, then held.
            float fdLean = spec.FootDownLeanRad * (spec.FootDownLeft ? 1f : -1f);
            rider.Input = new BikeRiderInput { SpeedMps = 0f, State = RiderState.FootDown, LeanRad = fdLean };
            bike.SetPose(BikeAt, 0f, fdLean, 0f, 0f, 1.2f);
            Physics.SyncTransforms();
            for (int i = 0; i < 20; i++) { rider.PoseNow(); yield return null; }
            Assert.GreaterOrEqual(rider.FootDownWeight, 0.999f, "foot-down blend");
            float plant = rider.PlantedError();
            Vector3 first = rider.SolePoint(spec.FootDownLeft);
            float drift = 0f, plantMax = plant;
            float otherFoot = rider.FootError(!spec.FootDownLeft);
            for (int i = 0; i < 60; i++)
            {
                rider.PoseNow();
                plantMax = Mathf.Max(plantMax, rider.PlantedError());
                drift = Mathf.Max(drift, Vector3.Distance(first, rider.SolePoint(spec.FootDownLeft)));
                hand = Mathf.Max(hand, Mathf.Max(rider.HandError(true), rider.HandError(false)));
                yield return null;
            }
            float plantedKnee = rider.KneeFlexionDeg(spec.FootDownLeft);
            Line($"[{id}] foot down: planted foot {Cm(plantMax)} cm from its ground point, drift over 1 s {Cm(drift)} cm, other foot on its pedal/peg {Cm(otherFoot)} cm, planted knee {plantedKnee:0.0} deg, hips moved {Cm(Vector3.Distance(rider.LastTargets.HipMid, bike.Root.Find("Body/HP_Seat").position))} cm from the seat point");

            Assert.LessOrEqual(hand, 0.01f, $"hand to grip {Cm(hand)} cm");
            Assert.LessOrEqual(foot, 0.015f, $"foot to pedal/peg {Cm(foot)} cm");
            Assert.LessOrEqual(soleToPedal, 0.015f, $"sole to pedal/peg top {Cm(soleToPedal)} cm");
            Assert.LessOrEqual(otherFoot, 0.015f, $"supported foot to pedal/peg {Cm(otherFoot)} cm");
            Assert.LessOrEqual(plantMax, 0.02f, $"planted foot {Cm(plantMax)} cm");
            Assert.LessOrEqual(drift, 0.005f, $"planted foot drift {Cm(drift)} cm");
            Assert.LessOrEqual(headRollRatio, 0.30f, "head roll relative to bike lean");
            Assert.Greater(kneeMin, 1f, "a knee went straight or past it");
            Assert.Less(kneeMax, 150f, "a knee folded past 150 degrees");
        }

        // ------------------------------------------------------------------------------------------------------------
        // Mount and dismount

        [UnityTest] public IEnumerator TallowMountDismount() => MountDismount("tallow_city", RiderState.Riding);
        [UnityTest] public IEnumerator BasaltMountDismount() => MountDismount("basalt_roadster", RiderState.FootDown);

        IEnumerator MountDismount(string id, RiderState endState)
        {
            var spec = Make(id);
            var anim = player.GetComponentInChildren<Animator>();
            float fdLean = spec.FootDownLeanRad * (spec.FootDownLeft ? 1f : -1f);
            // Parked with the foot down's lean while the rider gets on; upright if it ends riding.
            bike.SetPose(BikeAt, 0f, endState == RiderState.FootDown ? fdLean : 0f, 0f, 0f, 0.4f);
            Physics.SyncTransforms();
            motor.Teleport(rider.EntryWorld, rider.EntryYawDeg);
            for (int i = 0; i < 30; i++) yield return null;

            rider.Input = new BikeRiderInput { State = endState, LeanRad = endState == RiderState.FootDown ? fdLean : 0f };
            bool mounted = false;
            rider.Mounted += _ => mounted = true;
            Assert.IsTrue(rider.Mount(), rider.Problem);
            Assert.IsFalse(anim.enabled, "the Animator is off on the bike");
            Assert.IsFalse(motor.enabled, "the PlayerMotor is off on the bike");
            for (int i = 0; i < 300 && !mounted; i++) yield return null;
            Assert.IsTrue(mounted, "mounted within 5 s");
            float mountSeconds = rider.TransitionSeconds;
            for (int i = 0; i < 30; i++) yield return null;
            float hand = Mathf.Max(rider.HandError(true), rider.HandError(false));
            float foot = endState == RiderState.Riding ? Mathf.Max(rider.FootError(true), rider.FootError(false)) : rider.PlantedError();

            bool off = false, back = false;
            rider.Dismounted += _ => off = true;
            rider.Recovered += _ => back = true;
            Assert.IsTrue(rider.Dismount(), rider.Problem);
            for (int i = 0; i < 360 && !back; i++) yield return null;
            Assert.IsTrue(off && back, "dismounted and handed back within 6 s");
            for (int i = 0; i < 10; i++) yield return null;

            var m = rider.Jumps[BikeRider.Phase.Mounting];
            var d = rider.Jumps[BikeRider.Phase.Dismounting];
            var h = rider.Jumps[BikeRider.Phase.HandingBack];
            float standOff = Vector3.Distance(new Vector3(player.transform.position.x, 0f, player.transform.position.z), new Vector3(rider.EntryWorld.x, 0f, rider.EntryWorld.z));
            Line($"[{id}] mount ({endState}) {mountSeconds:0.00} s: {m}; seated: hand {Cm(hand)} cm, foot {Cm(foot)} cm");
            Line($"[{id}] dismount: {d}; hand-back: {h}; stands {Cm(standOff)} cm from the entry point, motor {(motor.enabled ? "on" : "off")}, animator {(anim.enabled ? "on" : "off")}, controller {(motor.Controller.enabled ? "on" : "off")}");
            Assert.IsTrue(motor.enabled && anim.enabled && motor.Controller.enabled, "handed back");
            Assert.Less(standOff, 0.05f, "stands at the entry point");
            Assert.That(m.Seconds, Is.InRange(0.8f, 1.1f), "mount duration");
            Assert.That(d.Seconds, Is.InRange(0.8f, 1.1f), "dismount duration");
            Assert.LessOrEqual(m.MaxStepM, 0.05f, $"mount: a bone moved {Cm(m.MaxStepM)} cm in a frame ({m.MaxStepBone})");
            Assert.LessOrEqual(d.MaxStepM, 0.05f, $"dismount: a bone moved {Cm(d.MaxStepM)} cm in a frame ({d.MaxStepBone})");
            Assert.LessOrEqual(h.MaxStepM, 0.05f, $"hand-back: a bone moved {Cm(h.MaxStepM)} cm in a frame ({h.MaxStepBone})");
            Assert.LessOrEqual(hand, 0.01f, "seated hand to grip");
        }

        // ------------------------------------------------------------------------------------------------------------
        // Crash and recovery

        [UnityTest] public IEnumerator TallowCrashRecovers() => CrashRecovers("tallow_city", 7f);
        [UnityTest] public IEnumerator BasaltCrashRecovers() => CrashRecovers("basalt_roadster", 14f);

        [UnityTest]
        public IEnumerator BasaltCrashRecoversOnVehicleSurface()
        {
            Make("basalt_roadster");
            wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "VehicleRoof";
            wall.layer = OpenCity.Tiers.PhysicsLayers.Vehicle;
            wall.transform.position = BikeAt + new Vector3(0f, 0.5f, 0.8f);
            wall.transform.localScale = new Vector3(4f, 1f, 6f);
            bike.SetPose(BikeAt + Vector3.up, 0f, 0f, 0f, 0f, 0f);
            Physics.SyncTransforms();
            Bounds roof = wall.GetComponent<Collider>().bounds;
            Assert.IsTrue(rider.Mount(instant: true), rider.Problem);
            yield return null;
            yield return null;
            Assert.IsTrue(rider.Crash(Vector3.forward * 1.5f), rider.Problem);
            float minimum = float.PositiveInfinity;
            string lowest = "";
            for (int i = 0; i < 520 && rider.Current != BikeRider.Phase.OnFoot; i++)
            {
                yield return null;
                foreach (var bone in rider.Skeleton.Bones)
                {
                    Vector3 p = bone.position;
                    if (p.x < roof.min.x || p.x > roof.max.x || p.z < roof.min.z || p.z > roof.max.z || p.y >= minimum) continue;
                    minimum = p.y;
                    lowest = $"{bone.name} at {p} during {rider.Current}";
                }
            }
            for (int i = 0; i < 10; i++) yield return null;
            Line($"[basalt_roadster] vehicle surface: lowest bone {Cm(minimum - roof.max.y)} cm above roof ({lowest}), feet at y={player.transform.position.y:0.00} m, motor {motor.enabled}, grounded {motor.Grounded}");
            Assert.AreEqual(BikeRider.Phase.OnFoot, rider.Current);
            Assert.IsTrue(motor.enabled && motor.Grounded);
            Assert.That(player.transform.position.y, Is.EqualTo(1f).Within(0.03f));
            Assert.IsFalse(float.IsInfinity(minimum), "the rider passed above the vehicle");
            Assert.GreaterOrEqual(minimum, 0.98f, $"a bone crossed the vehicle roof ({lowest})");
        }

        IEnumerator CrashRecovers(string id, float speed)
        {
            Make(id);
            // A wall across the way 6 m on: the rider must not pass through it.
            float wallZ = BikeAt.z + 7.5f;
            wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "CrashWall";
            if (id == "basalt_roadster") wall.layer = OpenCity.Tiers.PhysicsLayers.Vehicle;
            wall.transform.position = new Vector3(BikeAt.x, 1f, wallZ + 0.25f);
            wall.transform.localScale = new Vector3(6f, 2f, 0.5f);
            Physics.SyncTransforms();
            rider.Input = new BikeRiderInput { SpeedMps = speed, State = RiderState.Riding };
            Assert.IsTrue(rider.Mount(instant: true), rider.Problem);
            float z = BikeAt.z - 2f;
            for (int i = 0; i < 20; i++)
            {
                z += speed / 60f;
                bike.SetPose(new Vector3(BikeAt.x, 0f, z), 0f, 0f, 0f, 0f, i * 0.2f);
                bike.Roll(speed / 60f);
                yield return null;
            }
            bool recovered = false;
            rider.Recovered += _ => recovered = true;
            Assert.IsTrue(rider.Crash(Vector3.forward * speed), rider.Problem);
            // The bike falls over where it is (the caller's job; here it just lies down).
            bike.SetPose(new Vector3(BikeAt.x, 0f, z), 0f, 1.45f, 0f, 0f, 0f);
            float lowest = 9f, furthest = -9f;
            var bones = new List<Transform>(rider.Skeleton.Bones);
            for (int i = 0; i < 600 && !recovered; i++)
            {
                yield return null;
                foreach (var b in bones)
                {
                    lowest = Mathf.Min(lowest, b.position.y);
                    furthest = Mathf.Max(furthest, b.position.z);
                }
            }
            Assert.IsTrue(recovered, $"recovered within 10 s (phase {rider.Current})");
            for (int i = 0; i < 20; i++) yield return null;
            var c = rider.Jumps[BikeRider.Phase.Crashing];
            var l = rider.Jumps[BikeRider.Phase.Lying];
            var g = rider.Jumps[BikeRider.Phase.GettingUp];
            var h = rider.Jumps[BikeRider.Phase.HandingBack];
            Line($"[{id}] crash at {speed:0} m/s: tumble {c}; lie {l}; get up {g}; hand-back {h}; lowest bone {Cm(lowest)} cm, furthest bone z {furthest - wallZ:+0.00;-0.00} m from the wall face; on foot at ({player.transform.position.x:0.00}, {player.transform.position.y:0.00}, {player.transform.position.z:0.00}), motor {(motor.enabled ? "on" : "off")}, grounded {motor.Grounded}");
            Assert.IsTrue(motor.enabled, "PlayerMotor on again");
            Assert.IsTrue(motor.Grounded, "grounded");
            Assert.Greater(lowest, -0.02f, "a bone went through the floor");
            Assert.Greater(furthest, wallZ - 0.6f, "the crash reached the test wall");
            Assert.Less(furthest, wallZ + 0.02f, "a bone went through the wall");
            Assert.LessOrEqual(g.MaxSnapM, 0.05f, "get-up snapped");
            Assert.LessOrEqual(h.MaxStepM, 0.05f, "hand-back jumped");
        }
    }
}
