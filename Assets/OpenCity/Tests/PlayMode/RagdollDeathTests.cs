using System.Collections;
using System.Collections.Generic;
using GameSystems.HitReact;
using NUnit.Framework;
using OpenCity.Combat;
using OpenCity.Crowd;
using OpenCity.Player;
using OpenCity.Tiers;
using OpenCity.TwoWheel;
using OpenCity.TwoWheel.Ride;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane ragdoll-death ("når de dør skal de have ragdoll effekt"): the player goes limp on foot and comes to rest against the car
    /// beside him without a limb inside it, and stands animated again at the hospital; the dead walkers go limp on MINIMAL too (a rig
    /// drawn near and one drawn as a far figure); past the cap of live ragdolls the oldest is frozen where it lies once it has had
    /// its fall, never a stiff fall. Lane polish-3: a MINIMAL ragdoll is loose (knees and elbows bend one way only, every joint has
    /// room), and the player killed on a motorcycle is thrown off it limp while the bike goes over riderless.
    /// Real player prefab and crowd on a flat floor, game time at 60 frames a second; no AudioListener, so nothing is heard.
    /// </summary>
    [PrebuildSetup(typeof(CrowdMeshesReady))]
    public class RagdollDeathTests
    {
        readonly List<GameObject> made = new List<GameObject>();
        GameObject cameraObject;

        [UnitySetUp]
        public IEnumerator Scene()
        {
            Time.captureFramerate = 60;
            var ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2000f, 2f, 2000f);
            box.center = new Vector3(-300f, -1f, 280f);
            made.Add(ground);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            made.Add(cameraObject);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            foreach (var o in made) if (o != null) Object.Destroy(o);
            made.Clear();
            yield return null;
        }

        PlayerMotor Player(Vector3 at, float yaw)
        {
            var go = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), at, Quaternion.Euler(0f, yaw, 0f));
            made.Add(go);
            var motor = go.GetComponent<PlayerMotor>();
            motor.readDevices = false;
            return motor;
        }

        /// <summary>A hatchback's body as a collider: 1.8 x 1.4 x 4.2 m, 1200 kg, on the Vehicle layer, standing on the floor.</summary>
        GameObject Car(Vector3 at)
        {
            var car = new GameObject("Car stand-in") { layer = PhysicsLayers.Vehicle };
            car.transform.position = at;
            var body = car.AddComponent<BoxCollider>();
            body.size = new Vector3(1.8f, 1.4f, 4.2f);
            body.center = new Vector3(0f, 0.72f, 0f);
            var rb = car.AddComponent<Rigidbody>();
            rb.mass = 1200f;
            made.Add(car);
            return car;
        }

        static float Deepest(Ragdoll r, Collider other)
        {
            float worst = 0f;
            foreach (var c in r.Colliders)
            {
                if (c == null) continue;
                if (Physics.ComputePenetration(c, c.transform.position, c.transform.rotation, other, other.transform.position, other.transform.rotation, out _, out float d))
                    worst = Mathf.Max(worst, d);
            }
            return worst;
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator PlayerRagdollRestsAgainstTheCarBesideHimWithoutSinkingIn()
        {
            Vector3 spot = new Vector3(-295.6f, 0f, 277.7f);
            var car = Car(spot);
            var carBox = car.GetComponent<BoxCollider>();
            // half a metre off its flank, facing it
            var motor = Player(spot + Vector3.right * (0.9f + 0.5f) + Vector3.up * 0.02f, -90f);
            for (int i = 0; i < 30; i++) yield return null;
            var anim = motor.Animator;
            Assert.IsNotNull(anim, "the player prefab has its Animator");
            var hipsBone = anim.GetBoneTransform(HumanBodyBones.Hips);
            int hipsLayer = hipsBone.gameObject.layer;
            Vector3 carWas = car.transform.position;

            var pose = PlayerDeathPose.For(motor);
            int turned = PlayerDeathPose.TurnedFromWall;
            Assert.IsTrue(pose.Fall(-Vector3.right * 16f), "he goes limp: " + pose.Problem);
            Assert.AreEqual(turned + 1, PlayerDeathPose.TurnedFromWall, "pushed toward the car right in front of him, he goes over away from it");
            Assert.AreEqual(PlayerDeathPose.Kind.Ragdoll, pose.Mode);
            Assert.IsFalse(motor.enabled, "the motor stops under the body");
            Assert.IsFalse(anim.enabled, "the Animator lets go");
            float worstCar = 0f, lowest = float.PositiveInfinity;
            for (int i = 0; i < 60 * 3; i++)
            {
                yield return null;
                worstCar = Mathf.Max(worstCar, Deepest(pose.Ragdoll, carBox));
                foreach (var c in pose.Ragdoll.Colliders) lowest = Mathf.Min(lowest, c.bounds.min.y);
            }
            float hips = pose.Hips.y - spot.y;
            string seen = $"deepest into the car {worstCar * 100f:0.0} cm, lowest limb {lowest * 100f:0.0} cm, hips {hips:0.00} m, collapsed {pose.Collapsed:0.00}, resting {pose.Resting}, car moved {Vector3.Distance(car.transform.position, carWas):0.000} m";
            Debug.Log("[ragdoll-death] player beside a car: " + seen);
            Assert.Less(worstCar, 0.04f, "no limb inside the car: " + seen);
            Assert.Greater(lowest, -0.04f, "no limb under the floor: " + seen);
            Assert.Less(hips, 0.75f, "he went down: " + seen);
            Assert.GreaterOrEqual(pose.Collapsed, 0.75f, "down, not kneeling against the car: " + seen);
            Assert.Less(Vector3.Distance(car.transform.position, carWas), 0.05f, "a falling man does not shove a car: " + seen);

            // the hospital: the animated rig back
            pose.Restore();
            yield return null;
            Assert.AreEqual(PlayerDeathPose.Kind.None, pose.Mode);
            Assert.IsTrue(anim.enabled, "the Animator poses him again");
            Assert.IsTrue(motor.enabled, "the motor is back");
            Assert.AreEqual(0, anim.GetComponentsInChildren<Rigidbody>(true).Length, "no physics left on the bones");
            Assert.AreEqual(0, anim.GetComponentsInChildren<CharacterJoint>(true).Length);
            Assert.AreEqual(hipsLayer, hipsBone.gameObject.layer, "the bones on their own layer again");
        }

        /// <summary>Spawns a player rig at <paramref name="at"/> and makes it a MINIMAL ragdoll under the people's cap, added to <paramref name="into"/>.</summary>
        IEnumerator Limp(List<Ragdoll> into, Vector3 at)
        {
            var m = Player(at, 0f);
            yield return null;
            yield return null;
            var anim = m.Animator;
            var own = new List<Collider>(m.GetComponentsInChildren<Collider>(true)); // his capsule: not a thing to land on
            m.enabled = false;
            var r = Ragdoll.Build(anim, own, InjuryQuality.Of("MINIMAL").Ragdolls);
            Assert.IsNotNull(r, $"rig {into.Count} goes limp: {Ragdoll.LastProblem}");
            into.Add(r);
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator PastTheCapTheOldestRagdollFreezesWhereItLiesOnceItHasFallen()
        {
            int cap = InjuryQuality.Of("MINIMAL").Ragdolls;
            Assert.AreEqual(2, cap, "MINIMAL keeps two ragdolls simulating");
            Assert.AreEqual(1, Ragdoll.Overflow(cap), "and one more for a moment while it falls");
            Assert.AreEqual(0, Ragdoll.Live, "none left from an earlier test");
            int frozen0 = Ragdoll.CapFrozen;
            var rags = new List<Ragdoll>();
            for (int i = 0; i < 3; i++)
            {
                yield return Limp(rags, new Vector3(-300f + 3f * i, 0.02f, 300f));
                for (int f = 0; f < 3; f++) yield return null;
            }
            // three falling at once: the third is let fall too rather than freeze one still in the air
            Assert.IsFalse(rags[0].Frozen, "the oldest is still falling: not frozen stiff in the air");
            Assert.AreEqual(0, Ragdoll.CapFrozen - frozen0);
            Assert.AreEqual(3, Ragdoll.Live, "one over the cap while they fall");

            // a fourth past the overflow: the oldest is frozen at once, so the new one always goes limp
            yield return Limp(rags, new Vector3(-291f, 0.02f, 300f));
            Assert.IsTrue(rags[0].Frozen, "the oldest froze to make room");
            Assert.AreEqual(1, Ragdoll.CapFrozen - frozen0);
            Assert.AreEqual(3, Ragdoll.Live);

            // the next oldest is frozen once it has had its fall and lies still (at most SettleSeconds), and the cap holds again
            for (int i = 0; i < 60 * 5 && !rags[1].Frozen; i++) yield return null;
            float fell = Time.time - rags[1].Born;
            Assert.IsTrue(rags[1].Frozen, "the one over the cap froze once down");
            Assert.GreaterOrEqual(fell, Ragdoll.FallSeconds - 0.02f, "not before it had its fall");
            Assert.IsFalse(rags[2].Frozen);
            Assert.IsFalse(rags[3].Frozen);
            Assert.AreEqual(2, Ragdoll.CapFrozen - frozen0);
            Assert.AreEqual(2, Ragdoll.Live, "two simulate");
        }

        /// <summary>
        /// A MINIMAL ragdoll is no plank: every joint has room to bend and turn, and the knees and elbows bend one way only. The trunk,
        /// thighs and upper arms are held; one shin is kicked back and one forward, one forearm forward and one back: the first of each
        /// pair bends far, the second stops at straight.
        /// </summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator MinimalRagdollKneesAndElbowsBendOneWay()
        {
            var m = Player(new Vector3(-310f, 0.02f, 300f), 0f);
            for (int i = 0; i < 30; i++) yield return null;
            var anim = m.Animator;
            var own = new List<Collider>(m.GetComponentsInChildren<Collider>(true));
            m.enabled = false;
            var r = Ragdoll.Build(anim, own, InjuryQuality.Of("MINIMAL").Ragdolls);
            Assert.IsNotNull(r, Ragdoll.LastProblem);
            int jointed = 0;
            foreach (var j in anim.GetComponentsInChildren<CharacterJoint>(true))
            {
                if (!r.Bodies.Contains(j.GetComponent<Rigidbody>())) continue;
                jointed++;
                string range = $"{j.name}: bends {j.lowTwistLimit.limit:0}..{j.highTwistLimit.limit:0}, turns {j.swing1Limit.limit:0}, sideways {j.swing2Limit.limit:0}";
                Debug.Log("[ragdoll-death] MINIMAL joint " + range);
                Assert.Greater(j.highTwistLimit.limit - j.lowTwistLimit.limit, 40f, range);
                Assert.Greater(j.swing1Limit.limit, 0f, range);
                Assert.Greater(j.swing2Limit.limit, 0f, range);
            }
            Assert.AreEqual(r.Bodies.Count - 1, jointed, "a joint for every limb but the hips");

            Transform bone(HumanBodyBones b) => anim.GetBoneTransform(b);
            foreach (var held in new[] { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm })
            {
                var body = bone(held).GetComponent<Rigidbody>();
                Assert.IsNotNull(body, held + " has a body");
                body.collisionDetectionMode = CollisionDetectionMode.Discrete;
                body.isKinematic = true;
            }
            Vector3 right = Vector3.ProjectOnPlane(bone(HumanBodyBones.RightUpperLeg).position - bone(HumanBodyBones.LeftUpperLeg).position, Vector3.up).normalized;
            Vector3 forward = Vector3.Cross(right, Vector3.up);
            // the bend of a joint about its hinge, in the plane it bends in (positive: a knee's shin back, an elbow's forearm forward)
            float Bend(HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones end, Vector3 hinge)
            {
                Vector3 a = Vector3.ProjectOnPlane(bone(lower).position - bone(upper).position, hinge);
                Vector3 b = Vector3.ProjectOnPlane(bone(end).position - bone(lower).position, hinge);
                return Vector3.SignedAngle(a, b, hinge);
            }
            Vector3 Elbow(HumanBodyBones upper, HumanBodyBones lower) =>
                Vector3.Cross(bone(lower).position - bone(upper).position, forward).normalized;
            Vector3 leftElbow = Elbow(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm);
            Vector3 rightElbow = Elbow(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm);

            bone(HumanBodyBones.LeftLowerLeg).GetComponent<Rigidbody>().AddForceAtPosition(-forward * 6f, bone(HumanBodyBones.LeftFoot).position, ForceMode.Impulse);
            bone(HumanBodyBones.RightLowerLeg).GetComponent<Rigidbody>().AddForceAtPosition(forward * 6f, bone(HumanBodyBones.RightFoot).position, ForceMode.Impulse);
            bone(HumanBodyBones.LeftLowerArm).GetComponent<Rigidbody>().AddForceAtPosition(forward * 2f, bone(HumanBodyBones.LeftHand).position, ForceMode.Impulse);
            bone(HumanBodyBones.RightLowerArm).GetComponent<Rigidbody>().AddForceAtPosition(-forward * 2f, bone(HumanBodyBones.RightHand).position, ForceMode.Impulse);
            float kneeBack = float.NegativeInfinity, kneeForward = float.PositiveInfinity, elbowForward = float.NegativeInfinity, elbowBack = float.PositiveInfinity;
            for (int i = 0; i < 45; i++)
            {
                yield return null;
                kneeBack = Mathf.Max(kneeBack, Bend(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, right));
                kneeForward = Mathf.Min(kneeForward, Bend(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, right));
                elbowForward = Mathf.Max(elbowForward, Bend(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, leftElbow));
                elbowBack = Mathf.Min(elbowBack, Bend(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, rightElbow));
            }
            string seen = $"knee kicked back bent to {kneeBack:0} deg, kicked forward to {kneeForward:0}; elbow kicked forward to {elbowForward:0}, back to {elbowBack:0}";
            Debug.Log("[ragdoll-death] MINIMAL " + seen);
            Assert.Greater(kneeBack, 45f, "the knee bends: " + seen);
            Assert.Greater(kneeForward, -12f, "and never the wrong way: " + seen);
            Assert.Greater(elbowForward, 45f, "the elbow bends: " + seen);
            Assert.Greater(elbowBack, -15f, "and never the wrong way: " + seen);
        }

        // ---- killed on a bike ----------------------------------------------------------------------------------------------------

        /// <summary>
        /// Killed riding a motorcycle at 9 m/s: he leaves the seat limp and lands ahead of where he died, the bike goes over riderless
        /// and is left where it falls, the camera follows his hips, the bike taken away later throws nothing, and the hospital stands
        /// him on his own feet again.
        /// </summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator PlayerKilledOnAMotorcycleIsThrownOffLimp()
        {
            Vector3 at = new Vector3(-300f, 0f, 250f);
            var motor = Player(at + new Vector3(-1.6f, 0.02f, -0.6f), 0f);
            foreach (var t in motor.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            var follow = cameraObject.AddComponent<PlayerCamera>();
            follow.target = motor;
            EntryClaims.Reset();
            var entry = BikeCity.AddEntry(motor, cameraObject.GetComponent<Camera>());
            for (int i = 0; i < 20; i++) yield return null;
            var bike = PlayerBike.Spawn(BikeCatalog.Motorcycle, at, Quaternion.identity);
            made.Add(bike.gameObject);
            Assert.IsTrue(entry.MountNow(bike), entry.Problem);
            yield return null;
            bike.Place(at, Quaternion.identity, 9.0);
            for (int i = 0; i < 20; i++) yield return null;
            var rider = entry.Rider;
            Assert.IsNotNull(rider, "the rider's take poses him on the bike");
            Assert.AreEqual(BikeEntry.Phase.Riding, entry.State);
            Assert.AreEqual(BikeRider.Phase.Riding, rider.Current);
            Assert.IsFalse(bike.Crashed, bike.CrashCause.ToString());
            Assert.Greater(bike.Output.SpeedMps, 6.0, "riding along");
            Assert.AreSame(bike, PlayerBike.ClockOwner, "the ride has the physics clock");

            var pose = PlayerDeathPose.For(motor);
            var followWas = follow.followPoint;
            Vector3 died = motor.Animator.GetBoneTransform(HumanBodyBones.Hips).position; // in the saddle
            Assert.IsTrue(entry.ThrowDead(pose), "thrown: " + pose.Problem);
            Assert.AreEqual(PlayerDeathPose.Kind.Ragdoll, pose.Mode);
            Assert.AreEqual(1, pose.Throws);
            Assert.AreEqual(BikeEntry.Phase.OnFoot, entry.State, "off the bike");
            Assert.AreEqual(BikeRider.Phase.OnFoot, rider.Current, "the rider's take lets go of him");
            Assert.IsFalse(bike.Ridden, "the bike goes on riderless");
            Assert.IsTrue(bike.Fallen, "and is left where it falls");
            Assert.IsFalse(motor.enabled, "the motor stops under the body");
            Assert.IsFalse(motor.Controller.enabled, "no standing capsule under him");
            Assert.IsFalse(motor.Animator.enabled, "the Animator lets go");
            Assert.IsNotNull(pose.Ragdoll.Hips);
            Assert.AreSame(pose.Ragdoll.Hips.transform, follow.followPoint, "the camera follows his hips");
            Assert.IsFalse(entry.ThrowDead(pose), "down already: thrown once");
            yield return null;
            Assert.AreNotSame(bike, PlayerBike.ClockOwner, "the clock given back");
            Assert.AreNotEqual(SimulationMode.Script, Physics.simulationMode, "the body falls in the world's own steps");

            float lowest = float.PositiveInfinity, upright = 1f;
            for (int i = 0; i < 60 * 2; i++)
            {
                yield return null;
                if (pose.Ragdoll != null) foreach (var c in pose.Ragdoll.Colliders) if (c != null) lowest = Mathf.Min(lowest, c.bounds.min.y);
                if (bike != null) upright = Mathf.Min(upright, Vector3.Dot(bike.Body.rotation * Vector3.up, Vector3.up));
            }
            Vector3 lies = pose.Hips;
            string seen = $"hips from {died} to {lies}, lowest limb {lowest * 100f:0.0} cm, bike up {upright:0.00} at {bike.transform.position}";
            Debug.Log("[ragdoll-death] killed on a motorcycle: " + seen);
            Assert.Greater(lies.z - died.z, 2.5f, "he carried on ahead with the bike's speed: " + seen);
            Assert.Less(lies.y - at.y, 0.6f, "he lies on the street: " + seen);
            Assert.Greater(lowest, -0.08f, "no limb through the floor: " + seen);
            for (int i = 0; i < 60 * 2 && upright > 0.7f; i++)
            {
                yield return null;
                upright = Mathf.Min(upright, Vector3.Dot(bike.Body.rotation * Vector3.up, Vector3.up));
            }
            Assert.Less(upright, 0.7f, "the riderless bike went over: " + seen);
            Assert.IsFalse(bike.Ridden, "nobody picked it up");

            // the bike taken away while he lies there: nothing throws
            Object.Destroy(bike.gameObject);
            for (int i = 0; i < 20; i++) yield return null;
            Assert.AreEqual(PlayerDeathPose.Kind.Ragdoll, pose.Mode, "he still lies there");

            // the hospital: on his own feet, the camera back on the motor
            pose.Restore();
            yield return null;
            Assert.AreEqual(PlayerDeathPose.Kind.None, pose.Mode);
            Assert.IsTrue(motor.enabled, "the motor is back");
            Assert.IsTrue(motor.Controller.enabled, "his capsule is back");
            Assert.IsTrue(motor.Animator.enabled, "the Animator poses him again");
            Assert.AreEqual(0, motor.Animator.GetComponentsInChildren<Rigidbody>(true).Length, "no physics left on the bones");
            Assert.AreSame(followWas, follow.followPoint, "the camera follows him as before");
        }

        // ---- the crowd on MINIMAL ----------------------------------------------------------------------------------------------

        /// <summary>
        /// Two walkers killed through <see cref="CrowdDamage"/> on MINIMAL while they walk, one drawn as a rig and one drawn as a far
        /// figure (a rig is made for its fall): both go limp, each ragdoll starts moving the way its rig faces at about the walker's
        /// pace (lane limp-green: a walker's pace goes on into the fall, read from its own step), and both settle in a natural pose.
        /// </summary>
        [UnityTest, Timeout(400000)]
        public IEnumerator DeadWalkersGoLimpOnMinimalNearAndFar()
        {
            var motor = Player(new Vector3(-295.6f, 0.02f, 277.7f), 0f);
            foreach (var t in motor.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            var crowdObject = new GameObject("Crowd");
            made.Add(crowdObject);
            var crowd = crowdObject.AddComponent<CrowdDirector>();
            crowd.tier = "MINIMAL";
            crowd.focus = motor.transform;
            var harm = crowdObject.AddComponent<CrowdDamage>();
            for (int i = 0; i < 60 * 60 && !(crowd.Running && crowd.Rigs != null && crowd.Rigs.Ready && crowd.NearShown >= 2 && crowd.DrawnCount > crowd.NearShown + 2); i++)
            {
                yield return null;
                if (crowd.Rigs != null && crowd.Rigs.NearCull)
                {
                    crowd.Rigs.NearCull = false;
                    foreach (var r in crowd.Rigs.All) r.NearCull = false;
                }
            }
            Assert.IsNull(crowd.Problem, crowd.Problem);
            Assert.AreEqual("MINIMAL", crowd.Tier.Name);
            Assert.GreaterOrEqual(crowd.NearShown, 1, "a walker drawn as a rig");

            // one drawn as a rig and one drawn as a far figure, both walking in the same frame
            int nearSlot = -1, nearGen = -1, farSlot = -1, farGen = -1;
            float nearSpeed = 0f, farSpeed = 0f;
            for (int f = 0; f < 60 * 30; f++)
            {
                nearSlot = farSlot = -1;
                for (int i = 0; i < crowd.DrawnCount; i++)
                {
                    var w = crowd.DrawnAt(i); // a copy: no ref locals in an iterator
                    if (w.GroundSpeed < 0.8f) continue;
                    bool rig = crowd.Rigs.TryBound(w.Slot, out var body) && body != null && body.Generation == w.Generation;
                    if (rig && nearSlot < 0 && body.WalkVelocity.magnitude > 0.5f) { nearSlot = w.Slot; nearGen = w.Generation; nearSpeed = w.GroundSpeed; }
                    if (!rig && farSlot < 0 && w.HasSample) { farSlot = w.Slot; farGen = w.Generation; farSpeed = w.GroundSpeed; }
                }
                if (nearSlot >= 0 && farSlot >= 0) break;
                yield return null;
            }
            Assert.GreaterOrEqual(nearSlot, 0, "a walker drawn by a rig, walking");
            Assert.GreaterOrEqual(farSlot, 0, "a walker drawn as a figure, walking");

            var probes = new List<(string who, PoseProbe probe)>();
            var wrong = new List<string>();
            // the ragdoll just made: its pose probed from now, and the way it starts moving against the way its rig faces
            void Probe(string who, float speed)
            {
                foreach (var j in Object.FindObjectsByType<CharacterJoint>(FindObjectsSortMode.None))
                {
                    var a = j.GetComponentInParent<Animator>();
                    if (a == null || a.transform.IsChildOf(motor.transform)) continue;
                    bool known = false;
                    foreach (var (_, pr) in probes) known |= pr.For == a;
                    if (known) continue;
                    var hips = a.GetBoneTransform(HumanBodyBones.Hips);
                    // the floor under the body (the limbs are on Ignore Raycast; the walkers' feet may stand on a kerb's height)
                    float ground = Physics.Raycast(hips.position + Vector3.up * 0.5f, Vector3.down, out var hit, 4f) ? hit.point.y : a.transform.position.y;
                    probes.Add((who, new PoseProbe(a, ground)));
                    var rig = a.GetComponentInParent<CrowdBody>();
                    Vector3 facing = Vector3.ProjectOnPlane(rig != null ? rig.transform.forward : a.transform.forward, Vector3.up).normalized;
                    Vector3 v = Vector3.ProjectOnPlane(hips.GetComponent<Rigidbody>().linearVelocity, Vector3.up);
                    string seen = System.FormattableString.Invariant($"{who}: starts at {v.magnitude:0.00} m/s ({Vector3.Dot(v.normalized, facing):0.00} along the way it faces), walking at {speed:0.00} m/s");
                    Debug.Log("[ragdoll-death] MINIMAL crowd walker " + seen);
                    if (v.magnitude < 0.5f * speed || v.magnitude > 1.5f * speed + 0.3f) wrong.Add("not at the walker's pace: " + seen);
                    if (Vector3.Dot(v.normalized, facing) < 0.7f) wrong.Add("not the way the rig faces: " + seen);
                    return;
                }
                wrong.Add(who + ": no new ragdoll to probe");
            }
            Kill(harm, crowd, nearSlot, nearGen);
            Probe("near", nearSpeed);
            Assert.AreEqual(BodyState.Dead, harm.StateOf(nearSlot, nearGen));
            Assert.AreEqual(1, harm.Ragdolls, "the walker drawn near went limp on MINIMAL: " + Ragdoll.LastProblem);
            Kill(harm, crowd, farSlot, farGen);
            Probe("far", farSpeed);
            Assert.AreEqual(BodyState.Dead, harm.StateOf(farSlot, farGen));
            Assert.AreEqual(2, harm.Ragdolls, "the walker drawn far went limp too: " + Ragdoll.LastProblem);
            Assert.AreEqual(0, harm.RagdollFailures);
            Assert.AreEqual(2, harm.RagdollsActive);
            for (int i = 0; i < 60 * 3; i++) yield return null;
            foreach (var (who, pr) in probes)
            {
                var p = pr.Read();
                string bad = Unnatural(p);
                string line = $"MINIMAL crowd walker {who}: {p}";
                Debug.Log("[ragdoll-pose] " + line + (bad.Length > 0 ? " -- UNNATURAL: " + bad : ""));
                if (bad.Length > 0) wrong.Add(line + " -- " + bad);
            }
            Debug.Log($"[ragdoll-death] MINIMAL: {harm.Kills} kills, {harm.Ragdolls} ragdolls, {harm.Bodies} bodies, live {Ragdoll.Live}");
            Assert.IsEmpty(wrong, "walkers killed on MINIMAL:\n" + string.Join("\n", wrong));
        }

        static void Kill(CrowdDamage harm, CrowdDirector crowd, int slot, int generation)
        {
            int at = crowd.Present(slot, generation);
            Assert.GreaterOrEqual(at, 0, $"walker {slot}#{generation} is drawn");
            ref readonly var w = ref crowd.DrawnAt(at);
            Vector3 feet = crowd.Rigs.TryBound(slot, out var rig) && rig != null && rig.Generation == generation ? rig.transform.position : crowd.Presented(w, crowd.Now);
            var hit = new PersonHit { Distance = 5f, Point = feet + Vector3.up * 1.2f, Normal = Vector3.back, Region = Region.Chest, Owner = harm, Id = slot, Generation = generation, Feet = feet };
            harm.Hurt(hit, 1000, Vector3.forward, 8f, HitCause.Shot, true);
        }

        // ---- natural poses (lane limp-green) ----------------------------------------------------------------------------------

        /// <summary>
        /// One way to die in the pose checks: the gait he was in (m/s, 0 standing), the push the game gives a dead walker (N s, in
        /// his own frame: x right, z forward) at the chest, or a car's front coming from his left at <see cref="CarKmh"/>; or the
        /// player's own fall (<see cref="PlayerDeathPose.Fall"/>, forward).
        /// </summary>
        struct Death
        {
            public string Name;
            public float Gait, CarKmh;
            public Vector3 Push;
            public bool Player;
        }

        // CrowdDamage's push for a dead walker: the shot's way times the weapon's impulse times 4, and half a newton second up; a car
        // hit's impulse is CarImpact.Impulse (at least 12 N s, 1.6 per m/s) times 4, at hip height
        static readonly Death[] Deaths =
        {
            new Death { Name = "shot from the front, standing", Push = new Vector3(0f, 0f, -2.4f * 4f) },
            new Death { Name = "shot in the back, walking", Gait = 1.4f, Push = new Vector3(0f, 0f, 3.8f * 4f) },
            new Death { Name = "shot from the side, standing", Push = new Vector3(5f * 4f, 0f, 0f) },
            new Death { Name = "shot from the front, running", Gait = 3.6f, Push = new Vector3(0f, 0f, -2.4f * 4f) },
            new Death { Name = "a car at 10 km/h", CarKmh = 10f },
            new Death { Name = "a car at 40 km/h, walking", Gait = 1.4f, CarKmh = 40f },
            new Death { Name = "the player, shot", Player = true },
        };

        /// <summary>Moves a kinematic body at a steady velocity each physics step for a while (a car driving through), then stops.</summary>
        sealed class Drive : MonoBehaviour
        {
            public Vector3 Velocity;
            public float Until;
            Rigidbody body;

            void FixedUpdate()
            {
                if (body == null) body = GetComponent<Rigidbody>();
                if (Time.time < Until) body.MovePosition(body.position + Velocity * Time.fixedDeltaTime);
            }
        }

        /// <summary>
        /// A dead body's pose read off its bones in the frame it died in (the pelvis's own up, right and forward kept from that
        /// moment): how high the hips and the top of the chest lie, how far each knee is folded (0 straight), how far each thigh is
        /// swung forward from the pelvis (negative: back, extended), how far the trunk and the head are bent forward since death
        /// (negative: arched back), how far the trunk is bent forward from the line of the thighs (0: the body straight from knee to
        /// neck; negative: arched back over the legs), how near each foot is to the hips, which way the chest faces (up, down or
        /// aside), and two measures of its joints, each read the way the joint reads itself (the twist about its axis first, then
        /// the swing's turn about the bone and its bend sideways):
        /// <list type="bullet">
        /// <item>Past: the joint furthest past its own limits as the joint has them now (read again at every look while the joint
        /// lasts: the hip's backward one moves with the knee, <see cref="Ragdoll"/>'s brace), on any of its three axes; how well the
        /// solver holds the ragdoll's own range.</item>
        /// <item>Beyond: the part turned about its bone or bent sideways furthest past what that part of a living body does
        /// (<see cref="Turns"/>, <see cref="Sides"/>; a knee's or an elbow's sideways bend only as far as it bends the limb out of
        /// line). These tables are a body's, kept apart from the ragdoll's own limits: widening a joint cannot widen them.</item>
        /// </list>
        /// </summary>
        sealed class PoseProbe
        {
            /// <summary>How far each part of a body turns about its own bone either way (degrees): a forearm (about 80 from the middle
            /// in a living arm), an upper arm, a thigh, a shin (more with the knee bent), the trunk, the head.</summary>
            public static readonly Dictionary<HumanBodyBones, float> Turns = new Dictionary<HumanBodyBones, float>
            {
                { HumanBodyBones.LeftLowerArm, 60f }, { HumanBodyBones.RightLowerArm, 60f },
                { HumanBodyBones.LeftUpperArm, 70f }, { HumanBodyBones.RightUpperArm, 70f },
                { HumanBodyBones.LeftUpperLeg, 40f }, { HumanBodyBones.RightUpperLeg, 40f },
                { HumanBodyBones.LeftLowerLeg, 20f }, { HumanBodyBones.RightLowerLeg, 20f },
                { HumanBodyBones.Spine, 35f }, { HumanBodyBones.Head, 70f },
            };

            /// <summary>How far a straight elbow or knee gives sideways (degrees): an elbow carries its forearm out 10 to 15 degrees
            /// (the carrying angle), a straight knee gives a few under a body's weight.</summary>
            public static readonly Dictionary<HumanBodyBones, float> Sides = new Dictionary<HumanBodyBones, float>
            {
                { HumanBodyBones.LeftLowerArm, 15f }, { HumanBodyBones.RightLowerArm, 15f },
                { HumanBodyBones.LeftLowerLeg, 10f }, { HumanBodyBones.RightLowerLeg, 10f },
            };

            public struct Pose
            {
                public float Hips, Chest, KneeL, KneeR, HipL, HipR, Trunk, Head, Arch, HeelL, HeelR, Past, Beyond, Face;
                public string Worst, Odd;

                public override string ToString() => System.FormattableString.Invariant(
                    $"face {(Face > 0.5f ? "up" : Face < -0.5f ? "down" : "aside")}, hips {Hips:0.00} m, chest {Chest:0.00} m, knees {KneeL:0}/{KneeR:0}, thighs {HipL:0}/{HipR:0}, trunk {Trunk:0}, head {Head:0}, arch {Arch:0}, feet to hips {HeelL:0.00}/{HeelR:0.00} m, past its limits {Past:0} ({Worst}), beyond a body's {Beyond:0} ({Odd})");
            }

            sealed class Limit
            {
                public string Name;
                public CharacterJoint Joint;
                public Transform Child, Parent;
                // a knee's or an elbow's far end (the foot, the hand), for how far it is folded
                public Transform End;
                public Quaternion Rest;
                public Vector3 Axis, Roll, Side;
                // the joint's own limits as last read (kept once it is frozen and its joint gone)
                public float Low, High, RollMax, SideMax;
                // how far that part of a body turns about its bone and gives sideways (0: not judged)
                public float Turn, Bow;
            }

            readonly Transform hips, spine, neck, head, thighL, kneeL, footL, thighR, kneeR, footR;
            readonly Vector3 pelvisUp, pelvisRight, spineRight, spineFront, headTop;
            readonly float ground, trunk0, head0;
            readonly List<Limit> limits = new List<Limit>();

            /// <summary>Taken the moment he went limp (before a physics step), the joints' frames with it; <paramref name="ground"/>
            /// is the floor's height under him.</summary>
            public PoseProbe(Animator anim, float ground)
            {
                Transform bone(HumanBodyBones b) => anim.GetBoneTransform(b);
                For = anim;
                this.ground = ground;
                hips = bone(HumanBodyBones.Hips);
                spine = bone(HumanBodyBones.Spine);
                head = bone(HumanBodyBones.Head);
                neck = bone(HumanBodyBones.Neck) != null ? bone(HumanBodyBones.Neck) : head;
                thighL = bone(HumanBodyBones.LeftUpperLeg);
                kneeL = bone(HumanBodyBones.LeftLowerLeg);
                footL = bone(HumanBodyBones.LeftFoot);
                thighR = bone(HumanBodyBones.RightUpperLeg);
                kneeR = bone(HumanBodyBones.RightLowerLeg);
                footR = bone(HumanBodyBones.RightFoot);
                Vector3 up = (head.position - hips.position).normalized;
                Vector3 right = Vector3.ProjectOnPlane(thighR.position - thighL.position, up).normalized;
                pelvisUp = Quaternion.Inverse(hips.rotation) * up;
                pelvisRight = Quaternion.Inverse(hips.rotation) * right;
                spineRight = Quaternion.Inverse(spine.rotation) * right;
                spineFront = Quaternion.Inverse(spine.rotation) * Vector3.Cross(right, up);
                Vector3 headUp = head.position - neck.position;
                headUp = headUp.sqrMagnitude > 1e-6f ? headUp.normalized : up;
                headTop = head.InverseTransformPoint(head.position + headUp * 0.15f);
                var p = Read();
                trunk0 = p.Trunk;
                head0 = p.Head;
                foreach (var j in anim.GetComponentsInChildren<CharacterJoint>(true))
                {
                    if (j.connectedBody == null) continue;
                    Vector3 axis = j.axis.normalized, roll = Vector3.ProjectOnPlane(j.swingAxis, axis).normalized;
                    float turn = 0f, bow = 0f;
                    foreach (var part in Turns) if (j.transform == bone(part.Key)) turn = part.Value;
                    foreach (var part in Sides) if (j.transform == bone(part.Key)) bow = part.Value;
                    Transform end = j.transform == bone(HumanBodyBones.LeftLowerArm) ? bone(HumanBodyBones.LeftHand)
                        : j.transform == bone(HumanBodyBones.RightLowerArm) ? bone(HumanBodyBones.RightHand)
                        : j.transform == bone(HumanBodyBones.LeftLowerLeg) ? bone(HumanBodyBones.LeftFoot)
                        : j.transform == bone(HumanBodyBones.RightLowerLeg) ? bone(HumanBodyBones.RightFoot) : null;
                    var l = new Limit
                    {
                        Name = j.name, Joint = j, Child = j.transform, Parent = j.connectedBody.transform, End = end,
                        Rest = Quaternion.Inverse(j.connectedBody.transform.rotation) * j.transform.rotation,
                        Axis = axis, Roll = roll, Side = Vector3.Cross(axis, roll).normalized,
                        Turn = turn, Bow = bow,
                    };
                    Refresh(l);
                    limits.Add(l);
                }
            }

            public int Joints => limits.Count;
            public Animator For { get; }

            static float Angle(Vector3 v, Vector3 axis, float w) => 2f * Mathf.Atan2(Vector3.Dot(v, axis), w) * Mathf.Rad2Deg;

            /// <summary>The joint's limits as it has them now (as they were when it went, once frozen).</summary>
            static void Refresh(Limit l)
            {
                if (l.Joint == null) return;
                l.Low = l.Joint.lowTwistLimit.limit;
                l.High = l.Joint.highTwistLimit.limit;
                l.RollMax = l.Joint.swing1Limit.limit;
                l.SideMax = l.Joint.swing2Limit.limit;
            }

            /// <summary>The joint's bend since death (degrees, bending positive), its turn about the bone and its bend sideways.</summary>
            static void Measure(Limit l, out float bend, out float roll, out float side)
            {
                // the parent's turn in the child's frame since death (what the joint reads), twist first, then the swing
                Quaternion q = Quaternion.Inverse(Quaternion.Inverse(l.Rest) * (Quaternion.Inverse(l.Parent.rotation) * l.Child.rotation));
                if (q.w < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                Vector3 v = new Vector3(q.x, q.y, q.z);
                float along = Vector3.Dot(v, l.Axis);
                bend = Angle(v, l.Axis, q.w);
                float n = Mathf.Sqrt(along * along + q.w * q.w);
                var twist = n > 1e-6f ? new Quaternion(l.Axis.x * along / n, l.Axis.y * along / n, l.Axis.z * along / n, q.w / n) : Quaternion.identity;
                Quaternion s = q * Quaternion.Inverse(twist);
                if (s.w < 0f) s = new Quaternion(-s.x, -s.y, -s.z, -s.w);
                Vector3 sv = new Vector3(s.x, s.y, s.z);
                roll = Angle(sv, l.Roll, s.w);
                side = Angle(sv, l.Side, s.w);
            }

            /// <summary>The bend of the joint on <paramref name="bone"/> since death (degrees, bending positive) and its backward
            /// limit now; NaN when no joint is on that bone.</summary>
            public float BendOf(Transform bone, out float low)
            {
                low = float.NaN;
                foreach (var l in limits)
                {
                    if (l.Child != bone || l.Parent == null) continue;
                    Refresh(l);
                    Measure(l, out float bend, out _, out _);
                    low = l.Low;
                    return bend;
                }
                return float.NaN;
            }

            public Pose Read()
            {
                Vector3 up = hips.rotation * pelvisUp, right = hips.rotation * pelvisRight;
                float Thigh(Transform t, Transform k) => Vector3.SignedAngle(-up, Vector3.ProjectOnPlane(k.position - t.position, right), -right);
                Vector3 trunk = neck.position - spine.position;
                Vector3 sRight = spine.rotation * spineRight;
                var p = new Pose
                {
                    Hips = hips.position.y - ground,
                    Chest = neck.position.y - ground,
                    KneeL = Vector3.Angle(kneeL.position - thighL.position, footL.position - kneeL.position),
                    KneeR = Vector3.Angle(kneeR.position - thighR.position, footR.position - kneeR.position),
                    HipL = Thigh(thighL, kneeL),
                    HipR = Thigh(thighR, kneeR),
                    Trunk = Vector3.SignedAngle(up, Vector3.ProjectOnPlane(trunk, right), right) - trunk0,
                    Head = Vector3.SignedAngle(trunk, Vector3.ProjectOnPlane(head.TransformPoint(headTop) - head.position, sRight), sRight) - head0,
                    Arch = Mathf.Min(Vector3.SignedAngle(thighL.position - kneeL.position, Vector3.ProjectOnPlane(neck.position - hips.position, right), right),
                        Vector3.SignedAngle(thighR.position - kneeR.position, Vector3.ProjectOnPlane(neck.position - hips.position, right), right)),
                    HeelL = Vector3.Distance(hips.position, footL.position),
                    HeelR = Vector3.Distance(hips.position, footR.position),
                    Worst = "none",
                    Odd = "none",
                    Face = (spine.rotation * spineFront).y,
                };
                foreach (var l in limits)
                {
                    if (l.Child == null || l.Parent == null) continue;
                    Refresh(l);
                    Measure(l, out float bend, out float roll, out float side);
                    // against the joint's own limits, each axis on its own: the bend, the turn about the bone, the bend sideways
                    float past = Mathf.Max(Mathf.Max(l.Low - bend, bend - l.High), Mathf.Max(Mathf.Abs(roll) - l.RollMax, Mathf.Abs(side) - l.SideMax));
                    if (past > p.Past)
                    {
                        p.Past = past;
                        p.Worst = System.FormattableString.Invariant($"{l.Name} bent {bend:0} in {l.Low:0}..{l.High:0}, turned {roll:0} of {l.RollMax:0}, sideways {side:0} of {l.SideMax:0}");
                    }
                    // against a body's: a knee or an elbow folded to a right angle swings "sideways" about the bone above it, which is
                    // the thigh's or the upper arm's own turn; only the part that bends the limb out of line counts (all of it when straight)
                    float fold = l.End != null ? Vector3.Angle(l.Child.position - l.Parent.position, l.End.position - l.Child.position) : 0f;
                    float sideways = Mathf.Abs(side) * Mathf.Abs(Mathf.Cos(fold * Mathf.Deg2Rad));
                    float beyond = Mathf.Max(l.Turn > 0f ? Mathf.Abs(roll) - l.Turn : 0f, l.Bow > 0f ? sideways - l.Bow : 0f);
                    if (beyond > p.Beyond)
                    {
                        p.Beyond = beyond;
                        p.Odd = System.FormattableString.Invariant($"{l.Name} turned {roll:0} of {l.Turn:0}, sideways {sideways:0} of {l.Bow:0}");
                    }
                }
                return p;
            }
        }

        /// <summary>A lying body's trunk this far back over the line of its thighs (degrees) is arched back over its legs. Flat on
        /// its back this rig reads -14 to -39 there (its trunk is thicker than its thighs, so the neck lies higher off the floor
        /// than the knees); kneeling on folded shins with the trunk back on the ground read below -90.</summary>
        const float ArchBack = -50f;
        /// <summary>The head bent this far forward since death (degrees) is a chin folded onto the chest (a neck bends about 45
        /// forward from upright). The ragdoll's neck bends 30 from the pose at death; face down the weight on it reads up to 37.</summary>
        const float HeadFold = 45f;
        /// <summary>The head bent this far back since death (degrees) is thrown back: the neck's own reach is 20 from the pose at
        /// death, and face up the head lying on the ground behind the thick trunk reads down to -28.</summary>
        const float HeadBack = -40f;
        /// <summary>How far past its own limits (degrees) a settled body's joint may be held by the weight on it (it reads up to 8),
        /// and how far one may be wrenched past them while the body falls and lands (up to 43 with the limbs' spin, up to 51 to 90
        /// without it, when shins and forearms were twisted round).</summary>
        const float PastSettled = 15f, PastFalling = 60f;
        /// <summary>How far past what a body does (degrees) a settled body's part may be turned or bent sideways.</summary>
        const float BeyondSettled = 6f;

        /// <summary>
        /// What a natural dead body's pose is not (empty when it is natural): kneeling or sitting up, a knee folded right under with
        /// the hips on that heel, a thigh swung back past the hip's own reach (about 25 degrees with the knee straight) or swung back
        /// at all over a folded knee (the front thigh muscle runs over both joints: nobody lies back over his folded shins), the trunk
        /// arched back more than 15 degrees from the pose it died in (lying flat on its back it reads up to about 10: this rig's
        /// pelvis rests on its thick trunk), the trunk arched back over the line of the thighs past <see cref="ArchBack"/>, the head
        /// thrown back past <see cref="HeadBack"/> or folded onto the chest past <see cref="HeadFold"/>, a
        /// joint held past its own limits by more than <see cref="PastSettled"/>, or a part turned about its bone or bent sideways
        /// past what a body does by more than <see cref="BeyondSettled"/> (<see cref="PoseProbe.Turns"/>,
        /// <see cref="PoseProbe.Sides"/>).
        /// </summary>
        static string Unnatural(PoseProbe.Pose p)
        {
            var wrong = new List<string>();
            if (p.Hips > 0.32f) wrong.Add("hips up");
            if (p.Chest > 0.42f) wrong.Add("chest up");
            if (p.KneeL > 115f && p.HeelL < 0.33f || p.KneeR > 115f && p.HeelR < 0.33f) wrong.Add("knee folded under the hips");
            if (p.HipL < -25f || p.HipR < -25f) wrong.Add("thigh swung back past the hip's reach");
            if (p.KneeL > 90f && p.HipL < -8f || p.KneeR > 90f && p.HipR < -8f) wrong.Add("lying back over a folded knee");
            if (p.Trunk < -15f) wrong.Add("trunk arched back");
            if (p.Arch < ArchBack) wrong.Add("arched back over the legs");
            if (p.Head < HeadBack) wrong.Add("head thrown back");
            if (p.Head > HeadFold) wrong.Add("chin folded onto the chest");
            if (p.Past > PastSettled) wrong.Add("a joint held past its limit");
            if (p.Beyond > BeyondSettled) wrong.Add("a part turned past what a body does");
            return string.Join(", ", wrong);
        }

        /// <summary>One body's death in the pose checks: how it lay once settled, how far a joint went past its limits while it fell
        /// (and which), which way it lies (its head from its hips along the way it was pushed, 1 the same way) and what was
        /// unnatural ("" nothing).</summary>
        struct Outcome
        {
            public string Name, Bad, Falling;
            public PoseProbe.Pose End;
            public float WorstPast, Lies, Settled;
        }

        /// <summary>How many times the pose checks run each set of deaths (OPENCITY_RAGDOLL_RUNS, 1 to 10; default once), each run a
        /// little apart (a few decimetres), for the spread of the poses.</summary>
        static int Runs => int.TryParse(System.Environment.GetEnvironmentVariable("OPENCITY_RAGDOLL_RUNS"), out int n) ? Mathf.Clamp(n, 1, 10) : 1;

        /// <summary>Joint settings to compare with the ragdoll's own on HIGH (OPENCITY_RAGDOLL_VARIANTS, e.g.
        /// "wide-knees:Knee.Roll=20,Knee.Side=12;thigh-side-40:Thigh.Side=40"): each is run as often as the pose checks, logged with
        /// its spread and not judged.</summary>
        static List<(string name, string settings)> Variants
        {
            get
            {
                var list = new List<(string, string)>();
                string all = System.Environment.GetEnvironmentVariable("OPENCITY_RAGDOLL_VARIANTS");
                if (string.IsNullOrWhiteSpace(all)) return list;
                foreach (var one in all.Split(';'))
                {
                    int colon = one.IndexOf(':');
                    if (colon > 0) list.Add((one.Substring(0, colon).Trim(), one.Substring(colon + 1).Trim()));
                }
                return list;
            }
        }

        static readonly System.Reflection.FieldInfo PartsField = typeof(Ragdoll).GetField("Parts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        /// <summary>Sets a variant's joint settings on the ragdoll's parts (a field of every part of a kind of joint: "Knee.Side=10"),
        /// returning the parts as they were.</summary>
        static object[] Tune(string settings)
        {
            Assert.IsNotNull(PartsField, "the ragdoll's parts table");
            var parts = (System.Array)PartsField.GetValue(null);
            var was = new object[parts.Length];
            for (int i = 0; i < parts.Length; i++) was[i] = parts.GetValue(i);
            foreach (var setting in settings.Split(','))
            {
                var pair = setting.Split('=');
                var key = pair[0].Trim().Split('.');
                float value = float.Parse(pair[1], System.Globalization.CultureInfo.InvariantCulture);
                int hits = 0;
                for (int i = 0; i < parts.Length; i++)
                {
                    object part = parts.GetValue(i);
                    var type = part.GetType();
                    if (type.GetField("Joint").GetValue(part).ToString() != key[0]) continue;
                    var field = type.GetField(key[1]);
                    Assert.IsNotNull(field, "no part field " + key[1]);
                    field.SetValue(part, value);
                    parts.SetValue(part, i);
                    hits++;
                }
                Assert.Greater(hits, 0, "no joint of the kind " + key[0]);
            }
            return was;
        }

        static void Untune(object[] was)
        {
            var parts = (System.Array)PartsField.GetValue(null);
            for (int i = 0; i < was.Length; i++) parts.SetValue(was[i], i);
        }

        /// <summary>
        /// Makes the posed rig of <paramref name="m"/> a ragdoll under <paramref name="cap"/> the way <see cref="CrowdDamage"/> kills
        /// a walker: its pace carried into the fall and the push of death <paramref name="d"/> at its chest, or a car's front coming
        /// from its left (<paramref name="car"/>, driving through for half a second). <paramref name="push"/> is the way it was
        /// pushed (flat).
        /// </summary>
        Ragdoll Shoot(PlayerMotor m, Death d, int cap, out GameObject car, out Vector3 push)
        {
            var anim = m.Animator;
            Vector3 forward = Vector3.ProjectOnPlane(anim.transform.forward, Vector3.up).normalized, right = Vector3.Cross(Vector3.up, forward);
            Vector3 feet = m.transform.position, pace = Vector3.ProjectOnPlane(m.Velocity, Vector3.up);
            var feetIK = anim.GetComponent<FootIK>();
            if (feetIK != null) feetIK.enabled = false; // as CrowdDamage turns a walker's feet off
            var own = new List<Collider>(m.GetComponentsInChildren<Collider>(true));
            m.Intent = default;
            m.enabled = false;
            var r = Ragdoll.Build(anim, own, cap);
            Assert.IsNotNull(r, Ragdoll.LastProblem);
            r.Move(pace); // as CrowdDamage carries a walker's pace into the fall
            car = null;
            if (d.CarKmh > 0f)
            {
                float v = d.CarKmh / 3.6f;
                // a car from his left, its front a hand off his hip, driving to his right for a moment, then braking to a stop
                car = Car(feet - right * (2.1f + 0.35f));
                car.transform.rotation = Quaternion.LookRotation(right, Vector3.up);
                var body = car.GetComponent<Rigidbody>();
                body.isKinematic = true;
                body.interpolation = RigidbodyInterpolation.None;
                var drive = car.AddComponent<Drive>();
                drive.Velocity = right * v;
                drive.Until = Time.time + 0.5f;
                r.Push(right * (Mathf.Max(12f, v * 1.6f) * 4f) + Vector3.up * 0.5f, feet + Vector3.up * 0.9f);
                push = right;
            }
            else
            {
                var chest = anim.GetBoneTransform(HumanBodyBones.Chest) != null ? anim.GetBoneTransform(HumanBodyBones.Chest) : anim.GetBoneTransform(HumanBodyBones.Spine);
                r.Push(right * d.Push.x + forward * d.Push.z + Vector3.up * 0.5f, chest.position);
                push = (right * d.Push.x + forward * d.Push.z).normalized;
            }
            return r;
        }

        /// <summary>Which way a body lies: its head from its hips (flat), along <paramref name="way"/> (1 the same way, -1 back).</summary>
        static float Lies(Animator anim, Vector3 way)
        {
            var neck = anim.GetBoneTransform(HumanBodyBones.Neck) != null ? anim.GetBoneTransform(HumanBodyBones.Neck) : anim.GetBoneTransform(HumanBodyBones.Head);
            Vector3 d = Vector3.ProjectOnPlane(neck.position - anim.GetBoneTransform(HumanBodyBones.Hips).position, Vector3.up);
            return d.sqrMagnitude > 1e-6f ? Vector3.Dot(d.normalized, way) : 0f;
        }

        /// <summary>
        /// One body dies <paramref name="d"/> at <paramref name="at"/> (facing +z) on the tier now applied and settles the way the
        /// game lets it (a walker frozen once still after 0.8 s, as <see cref="CrowdDamage"/> does; the player simulates on). Its pose
        /// is logged every half second and when it has settled; how it lay is added to <paramref name="outcomes"/> and what is
        /// unnatural about it (or a joint wrenched past <see cref="PastFalling"/> while it fell, or the player not lying the way he
        /// was pushed) to <paramref name="wrong"/>.
        /// </summary>
        IEnumerator Die(string tier, string variant, Death d, Vector3 at, List<string> wrong, List<Outcome> outcomes)
        {
            var m = Player(at, 0f);
            if (d.Gait > 0f) m.Intent = new PlayerIntent { Move = Vector2.up, Speed = d.Gait, Jog = d.Gait > 2f };
            for (int i = 0; i < 50; i++) yield return null; // the Animator poses him (mid-stride when walking)
            var anim = m.Animator;
            Assert.IsNotNull(anim, "the player prefab has its Animator");
            Ragdoll r;
            GameObject car = null;
            Vector3 push;
            if (d.Player)
            {
                var pose = PlayerDeathPose.For(m);
                push = Vector3.ProjectOnPlane(anim.transform.forward, Vector3.up).normalized;
                Assert.IsTrue(pose.Fall(push * 16f), "he goes limp: " + pose.Problem);
                r = pose.Ragdoll;
            }
            else r = Shoot(m, d, InjuryQuality.Of(tier).Ragdolls, out car, out push);
            var probe = new PoseProbe(anim, at.y - 0.02f);
            Assert.Greater(probe.Joints, 8, "the joints are read");
            float born = Time.time, worstPast = 0f, nextLog = 0.5f, settledAt = -1f;
            string worstWhy = "none";
            string label = variant.Length > 0 ? $"{tier} [{variant}]" : tier;
            for (int i = 0; i < 60 * 7; i++)
            {
                yield return null;
                float age = Time.time - born;
                var p = probe.Read();
                if (p.Past > worstPast)
                {
                    worstPast = p.Past;
                    worstWhy = System.FormattableString.Invariant($"{p.Worst} at {age:0.00} s");
                }
                if (age >= nextLog)
                {
                    Debug.Log(System.FormattableString.Invariant($"[ragdoll-pose] {label} {d.Name} t={age:0.0}: {p}"));
                    nextLog += 0.5f;
                }
                if (!d.Player && !r.Frozen && (age > Ragdoll.MaxSeconds || age > 0.8f && r.Still())) r.Freeze();
                if (settledAt < 0f && (r.Frozen || d.Player && age > 1f && r.Still())) settledAt = age;
                if (settledAt >= 0f && age > settledAt + 0.25f || d.Player && age > 5f) break;
            }
            var end = probe.Read();
            float lies = Lies(anim, push);
            string bad = Unnatural(end);
            if (worstPast > PastFalling) bad += (bad.Length > 0 ? ", " : "") + "a joint wrenched far past its limit as it fell";
            if (d.Player && lies < 0.3f) bad += (bad.Length > 0 ? ", " : "") + "not lying the way he was pushed";
            string line = System.FormattableString.Invariant($"{label} {d.Name}: settled at {settledAt:0.00} s, {end}; lies {lies:0.00} along the push; worst past its limits while falling {worstPast:0} ({worstWhy})");
            Debug.Log("[ragdoll-pose] " + line + (bad.Length > 0 ? " -- UNNATURAL: " + bad : ""));
            if (bad.Length > 0) wrong.Add(line + " -- " + bad);
            outcomes.Add(new Outcome { Name = d.Name, Bad = bad, Falling = worstWhy, End = end, WorstPast = worstPast, Lies = lies, Settled = settledAt });
            if (car != null) Object.Destroy(car);
            if (m != null)
            {
                if (d.Player) PlayerDeathPose.For(m).Restore();
                Object.Destroy(m.gameObject);
            }
            yield return null;
        }

        /// <summary>The spot for death <paramref name="i"/> of run <paramref name="run"/> (a few decimetres apart from run to run).</summary>
        static Vector3 Spot(int i, int run) => new Vector3(-330f + 8f * i + 0.37f * run, 0.02f, 330f + 0.23f * run);

        /// <summary>Logs the spread of each death's numbers over the runs (least..most), and of the worst of them.</summary>
        static void Spread(string label, List<Outcome> outcomes)
        {
            string Span(List<Outcome> of, System.Func<Outcome, float> f, string format)
            {
                float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
                foreach (var o in of) { float x = f(o); lo = Mathf.Min(lo, x); hi = Mathf.Max(hi, x); }
                return lo.ToString(format, System.Globalization.CultureInfo.InvariantCulture) + ".." + hi.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
            }
            string Line(List<Outcome> of)
            {
                int bad = 0;
                foreach (var o in of) if (o.Bad.Length > 0) bad++;
                return $"x{of.Count}: hips {Span(of, o => o.End.Hips, "0.00")} m, chest {Span(of, o => o.End.Chest, "0.00")} m, knees {Span(of, o => Mathf.Max(o.End.KneeL, o.End.KneeR), "0")}, " +
                    $"thighs {Span(of, o => Mathf.Min(o.End.HipL, o.End.HipR), "0")}, trunk {Span(of, o => o.End.Trunk, "0")}, head {Span(of, o => o.End.Head, "0")}, arch {Span(of, o => o.End.Arch, "0")}, " +
                    $"past {Span(of, o => o.End.Past, "0")}, beyond {Span(of, o => o.End.Beyond, "0")}, past while falling {Span(of, o => o.WorstPast, "0")}, lies {Span(of, o => o.Lies, "0.00")}, " +
                    $"settled {Span(of, o => o.Settled, "0.00")} s, unnatural {bad}/{of.Count}";
            }
            var names = new List<string>();
            foreach (var o in outcomes) if (!names.Contains(o.Name)) names.Add(o.Name);
            foreach (var name in names)
            {
                var of = outcomes.FindAll(o => o.Name == name);
                Outcome worst = of[0];
                foreach (var o in of) if (o.WorstPast > worst.WorstPast) worst = o;
                Debug.Log($"[ragdoll-spread] {label} {name} {Line(of)}; worst while falling: {worst.Falling}");
            }
            Debug.Log($"[ragdoll-spread] {label} all {Line(outcomes)}");
        }

        IEnumerator LieNaturally(string tier)
        {
            int before = QualitySettings.GetQualityLevel();
            Assert.IsTrue(QualityTiers.Apply(tier), tier);
            // every frame a sixtieth of a second, however fast the editor runs: the same physics steps and tone every run
            Time.captureDeltaTime = 1f / 60f;
            try
            {
                var wrong = new List<string>();
                var outcomes = new List<Outcome>();
                int runs = Runs;
                for (int run = 0; run < runs; run++)
                    for (int i = 0; i < Deaths.Length; i++)
                        yield return Die(tier, "", Deaths[i], Spot(i, run), wrong, outcomes);
                Spread(tier, outcomes);
                // other joint settings side by side (logged, not judged)
                if (tier == "HIGH")
                    foreach (var (name, settings) in Variants)
                    {
                        var was = Tune(settings);
                        var seen = new List<Outcome>();
                        try
                        {
                            for (int run = 0; run < runs; run++)
                                for (int i = 0; i < Deaths.Length; i++)
                                    yield return Die(tier, name, Deaths[i], Spot(i, run), new List<string>(), seen);
                        }
                        finally { Untune(was); }
                        Spread($"{tier} [{name}: {settings}]", seen);
                    }
                Assert.IsEmpty(wrong, "dead bodies settle in natural poses on " + tier + ":\n" + string.Join("\n", wrong));
            }
            finally
            {
                Time.captureDeltaTime = 0f;
                QualitySettings.SetQualityLevel(before, true);
            }
        }

        /// <summary>
        /// Lane limp-green: a body killed standing, walking or running, shot from the front, the back or the side, hit by a car at 10
        /// and at 40 km/h, and the player shot dead (he lies the way he was pushed), each settles lying down in a pose a dead body
        /// takes: not kneeling on folded shins with the trunk arched back to the ground (MINIMAL's walkers did), no joint held past
        /// its limits nor any part past what a body does, and no joint wrenched far past its limits as it falls. The physics is the
        /// same on every tier (only the cap differs), so HIGH and MINIMAL stand for all four. OPENCITY_RAGDOLL_RUNS repeats it for
        /// the spread; OPENCITY_RAGDOLL_VARIANTS compares other joint settings on HIGH.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator DeadBodiesLieNaturallyOnHigh() => LieNaturally("HIGH");

        [UnityTest, Timeout(1800000)]
        public IEnumerator DeadBodiesLieNaturallyOnMinimal() => LieNaturally("MINIMAL");

        /// <summary>
        /// Lane limp-green: three people die within a fall of each other on MINIMAL (a cap of two simulating, and one more while they
        /// fall): none is frozen half way down; each is frozen once it lies still (as the walkers are) or by the cap once settled,
        /// never more than three simulate, and every frozen body lies naturally.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator DeadBodiesUnderTheCapLieNaturallyOnMinimal()
        {
            int before = QualitySettings.GetQualityLevel();
            Assert.IsTrue(QualityTiers.Apply("MINIMAL"));
            Time.captureDeltaTime = 1f / 60f;
            try
            {
                var wrong = new List<string>();
                var outcomes = new List<Outcome>();
                for (int run = 0; run < Runs; run++) yield return UnderTheCap(run, wrong, outcomes);
                Spread("MINIMAL under the cap", outcomes);
                Assert.IsEmpty(wrong, "bodies frozen under MINIMAL's cap lie naturally:\n" + string.Join("\n", wrong));
            }
            finally
            {
                Time.captureDeltaTime = 0f;
                QualitySettings.SetQualityLevel(before, true);
            }
        }

        IEnumerator UnderTheCap(int run, List<string> wrong, List<Outcome> outcomes)
        {
            int cap = InjuryQuality.Of("MINIMAL").Ragdolls;
            var deaths = new[] { Deaths[0], Deaths[1], Deaths[2] };
            var men = new PlayerMotor[deaths.Length];
            for (int i = 0; i < deaths.Length; i++)
            {
                men[i] = Player(new Vector3(-300f + 6f * i + 0.37f * run, 0.02f, 360f + 0.23f * run), 0f);
                if (deaths[i].Gait > 0f) men[i].Intent = new PlayerIntent { Move = Vector2.up, Speed = deaths[i].Gait, Jog = deaths[i].Gait > 2f };
            }
            for (int i = 0; i < 50; i++) yield return null;
            Assert.AreEqual(0, Ragdoll.Live, "none left from an earlier death");
            int frozen0 = Ragdoll.CapFrozen, most = 0;
            var rags = new Ragdoll[deaths.Length];
            var probes = new PoseProbe[deaths.Length];
            var pushes = new Vector3[deaths.Length];
            var froze = new float[deaths.Length];
            var cars = new List<GameObject>();
            // the game's own rule for a walker's body: frozen once still after 0.8 s, or after MaxSeconds
            void Settle()
            {
                most = Mathf.Max(most, Ragdoll.Live);
                for (int k = 0; k < rags.Length; k++)
                {
                    var r = rags[k];
                    if (r == null) continue;
                    float age = Time.time - r.Born;
                    if (!r.Frozen && (age > Ragdoll.MaxSeconds || age > 0.8f && r.Still())) r.Freeze();
                    if (r.Frozen && froze[k] <= 0f) froze[k] = age;
                }
            }
            for (int i = 0; i < deaths.Length; i++)
            {
                // a quarter of a second apart: all three within the first one's fall
                if (i > 0) for (int f = 0; f < 15; f++) { yield return null; Settle(); }
                rags[i] = Shoot(men[i], deaths[i], cap, out var car, out pushes[i]);
                if (car != null) cars.Add(car);
                probes[i] = new PoseProbe(men[i].Animator, men[i].transform.position.y - 0.02f);
                most = Mathf.Max(most, Ragdoll.Live);
            }
            bool AllFrozen() { foreach (var r in rags) if (!r.Frozen) return false; return true; }
            for (int f = 0; f < 60 * 8 && !AllFrozen(); f++) { yield return null; Settle(); }
            for (int f = 0; f < 15; f++) yield return null;
            string label = System.FormattableString.Invariant($"MINIMAL under the cap (run {run}, cap {cap}, {Ragdoll.CapFrozen - frozen0} frozen by it, at most {most} simulating)");
            if (most > cap + Ragdoll.Overflow(cap)) wrong.Add(label + ": more simulating than the cap and its overflow");
            for (int i = 0; i < deaths.Length; i++)
            {
                var end = probes[i].Read();
                float lies = Lies(men[i].Animator, pushes[i]);
                string bad = Unnatural(end);
                if (!rags[i].Frozen) bad += (bad.Length > 0 ? ", " : "") + "never frozen";
                string line = System.FormattableString.Invariant($"{label} {deaths[i].Name}: frozen at {froze[i]:0.00} s, {end}; lies {lies:0.00} along the push");
                Debug.Log("[ragdoll-pose] " + line + (bad.Length > 0 ? " -- UNNATURAL: " + bad : ""));
                if (bad.Length > 0) wrong.Add(line + " -- " + bad);
                outcomes.Add(new Outcome { Name = deaths[i].Name, Bad = bad, Falling = "", End = end, Lies = lies, Settled = froze[i] });
            }
            foreach (var car in cars) if (car != null) Object.Destroy(car);
            foreach (var m in men) if (m != null) Object.Destroy(m.gameObject);
            yield return null;
        }

        // ---- the front thigh muscle never kicks (lane limp-green) -------------------------------------------------------------

        /// <summary>Turns <paramref name="upper"/> so the bone from it to <paramref name="lower"/> points along <paramref name="way"/>.</summary>
        static void Aim(Transform upper, Transform lower, Vector3 way) =>
            upper.rotation = Quaternion.FromToRotation(lower.position - upper.position, way) * upper.rotation;

        /// <summary>A runner's stride on a rig whose Animator is off: the right thigh 15 degrees behind straight with that knee folded
        /// to a right angle, the left thigh 30 forward with its knee bent 20.</summary>
        static void Stride(Animator anim)
        {
            Transform bone(HumanBodyBones b) => anim.GetBoneTransform(b);
            Vector3 up = (bone(HumanBodyBones.Head).position - bone(HumanBodyBones.Hips).position).normalized;
            Vector3 right = Vector3.ProjectOnPlane(bone(HumanBodyBones.RightUpperLeg).position - bone(HumanBodyBones.LeftUpperLeg).position, up).normalized;
            Vector3 forward = Vector3.Cross(right, up);
            void Leg(HumanBodyBones thigh, HumanBodyBones knee, HumanBodyBones foot, float swing, float fold)
            {
                Vector3 t = -up * Mathf.Cos(swing * Mathf.Deg2Rad) + forward * Mathf.Sin(swing * Mathf.Deg2Rad);
                Aim(bone(thigh), bone(knee), t);
                Vector3 back = Vector3.ProjectOnPlane(-forward, t).normalized;
                Aim(bone(knee), bone(foot), t * Mathf.Cos(fold * Mathf.Deg2Rad) + back * Mathf.Sin(fold * Mathf.Deg2Rad));
            }
            Leg(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, -15f, 90f);
            Leg(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 30f, 20f);
        }

        /// <summary>
        /// Lane limp-green: a runner shot mid-stride, his rear thigh 15 degrees behind straight and that knee folded to a right
        /// angle, is not kicked forward by his hip (Ragdoll's brace, the front thigh muscle over hip and knee): the hip's backward
        /// limit only ever closes up behind the thigh, never in front of it. A second runner in the same stride has that limit set 12
        /// degrees in front of his thigh at once (what the brace did before) to show what a kick looks like.
        /// </summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator RunnerShotMidStrideIsNotKickedForwardByHisHip()
        {
            Time.captureDeltaTime = 1f / 60f;
            try
            {
                var runners = new[] { Player(new Vector3(-320f, 0.02f, 240f), 0f), Player(new Vector3(-315f, 0.02f, 240f), 0f) };
                for (int i = 0; i < 30; i++) yield return null;
                var joints = new CharacterJoint[2];
                var hinges = new Vector3[2];
                var rests = new Quaternion[2];
                var probes = new PoseProbe[2];
                for (int k = 0; k < 2; k++)
                {
                    var m = runners[k];
                    var anim = m.Animator;
                    var feetIK = anim.GetComponent<FootIK>();
                    if (feetIK != null) feetIK.enabled = false;
                    m.enabled = false;
                    anim.enabled = false;
                    Stride(anim);
                    Vector3 forward = Vector3.ProjectOnPlane(anim.transform.forward, Vector3.up).normalized;
                    var r = Ragdoll.Build(anim, new List<Collider>(m.GetComponentsInChildren<Collider>(true)), InjuryQuality.Of("HIGH").Ragdolls);
                    Assert.IsNotNull(r, Ragdoll.LastProblem);
                    r.Move(forward * 3.6f); // running
                    var chest = anim.GetBoneTransform(HumanBodyBones.Chest) != null ? anim.GetBoneTransform(HumanBodyBones.Chest) : anim.GetBoneTransform(HumanBodyBones.Spine);
                    r.Push(-forward * (2.4f * 4f) + Vector3.up * 0.5f, chest.position); // shot from the front
                    var thigh = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                    joints[k] = thigh.GetComponent<CharacterJoint>();
                    Assert.IsNotNull(joints[k], "the rear hip's joint");
                    var pelvis = joints[k].connectedBody;
                    var body = thigh.GetComponent<Rigidbody>();
                    hinges[k] = Quaternion.Inverse(pelvis.rotation) * (body.rotation * -joints[k].axis.normalized);
                    rests[k] = Quaternion.Inverse(pelvis.rotation) * body.rotation;
                    probes[k] = new PoseProbe(anim, 0.02f);
                }
                float built = joints[0].lowTwistLimit.limit;
                // the second: closed 12 in front of where it was built at once, as the brace did with the knee past a right angle
                joints[1].lowTwistLimit = new SoftJointLimit { limit = joints[1].lowTwistLimit.limit + 12f };
                // over the first tenth of a second (the first six frames), when a limit in front of the thigh throws it: how fast the
                // thigh swings forward about the hip's hinge against the pelvis (rad/s), and how far forward it comes (degrees)
                var peak = new float[2];
                var ahead = new float[2];
                float lastLow = built, worstAhead = float.NegativeInfinity;
                var trail = new List<string>();
                var swings = new List<string>();
                for (int f = 0; f < 20; f++)
                {
                    yield return null;
                    var bends = new float[2];
                    for (int k = 0; k < 2; k++)
                    {
                        var body = joints[k].GetComponent<Rigidbody>();
                        var pelvis = joints[k].connectedBody;
                        if (body == null || pelvis == null) continue;
                        Vector3 hinge = pelvis.rotation * hinges[k];
                        float rate = Vector3.Dot(body.angularVelocity - pelvis.angularVelocity, hinge);
                        bends[k] = probes[k].BendOf(joints[k].transform, out _);
                        if (f < 6)
                        {
                            peak[k] = Mathf.Max(peak[k], rate);
                            ahead[k] = Mathf.Max(ahead[k], bends[k]);
                        }
                    }
                    swings.Add(System.FormattableString.Invariant($"{bends[0]:0.0}/{bends[1]:0.0}"));
                    // a limit the brace sets is never ahead of where the thigh is (it sets it 2 behind)
                    float bend = probes[0].BendOf(joints[0].transform, out float low);
                    if (Mathf.Abs(low - lastLow) > 0.25f)
                    {
                        worstAhead = Mathf.Max(worstAhead, low - bend);
                        trail.Add(System.FormattableString.Invariant($"{low:0.0} at {bend:0.0}"));
                        lastLow = low;
                    }
                }
                string seen = System.FormattableString.Invariant(
                    $"in the first 0.1 s the rear thigh swings forward at {peak[0]:0.00} rad/s at most and comes {ahead[0]:0.0} degrees forward, kicked {peak[1]:0.00} rad/s and {ahead[1]:0.0}; frame by frame (braced/kicked) {string.Join(" ", swings)}; its limit built at {built:0.0}, set {(trail.Count > 0 ? string.Join(", ", trail) : "never")} (the thigh's bend after it)");
                Debug.Log("[ragdoll-death] runner shot mid-stride: " + seen);
                Assert.Greater(ahead[1], 6f, "a limit closed 12 degrees in front of the thigh throws it forward: " + seen);
                Assert.Less(ahead[0], 0.5f * ahead[1], "the braced hip does not: " + seen);
                // the peak rate is one frame's reading and swings with the solver (4.78 against 4.31 kicked in one run that still
                // came only 7 degrees forward against 20): the distance travelled above is the judge, the rate only logged
                Assert.LessOrEqual(built, -2f, "built behind the pose at death: " + seen);
                if (trail.Count > 0) Assert.Less(worstAhead, -0.5f, "never set ahead of the thigh: " + seen);
            }
            finally { Time.captureDeltaTime = 0f; }
        }
    }
}
