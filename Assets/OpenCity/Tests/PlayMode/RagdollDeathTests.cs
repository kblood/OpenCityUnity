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

            // the next oldest is frozen once it has had its fall, and the cap holds again
            for (int i = 0; i < 60 * 3 && !rags[1].Frozen; i++) yield return null;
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

            // one drawn as a rig and one drawn as a far figure (a rig is made for the fall)
            int near = -1, far = -1;
            for (int i = 0; i < crowd.DrawnCount; i++)
            {
                var w = crowd.DrawnAt(i); // a copy: no ref locals in an iterator
                bool rig = crowd.Rigs.TryBound(w.Slot, out var body) && body != null && body.Generation == w.Generation;
                if (rig && near < 0) near = i;
                if (!rig && far < 0) far = i;
            }
            Assert.GreaterOrEqual(near, 0, "a walker drawn by a rig");
            Assert.GreaterOrEqual(far, 0, "a walker drawn as a figure");
            int nearSlot = crowd.DrawnAt(near).Slot, nearGen = crowd.DrawnAt(near).Generation;
            int farSlot = crowd.DrawnAt(far).Slot, farGen = crowd.DrawnAt(far).Generation;

            var probes = new List<(string who, PoseProbe probe)>();
            void Probe(string who)
            {
                foreach (var j in Object.FindObjectsByType<CharacterJoint>(FindObjectsSortMode.None))
                {
                    var a = j.GetComponentInParent<Animator>();
                    if (a == null || a.transform.IsChildOf(motor.transform)) continue;
                    bool known = false;
                    foreach (var (_, pr) in probes) known |= pr.For == a;
                    if (!known) { probes.Add((who, new PoseProbe(a, a.transform.position.y))); return; }
                }
            }
            Kill(harm, crowd, nearSlot, nearGen);
            Probe("near");
            Assert.AreEqual(BodyState.Dead, harm.StateOf(nearSlot, nearGen));
            Assert.AreEqual(1, harm.Ragdolls, "the walker drawn near went limp on MINIMAL: " + Ragdoll.LastProblem);
            yield return null;
            Kill(harm, crowd, farSlot, farGen);
            Probe("far");
            Assert.AreEqual(BodyState.Dead, harm.StateOf(farSlot, farGen));
            Assert.AreEqual(2, harm.Ragdolls, "the walker drawn far went limp too: " + Ragdoll.LastProblem);
            Assert.AreEqual(0, harm.RagdollFailures);
            Assert.AreEqual(2, harm.RagdollsActive);
            for (int i = 0; i < 60 * 3; i++) yield return null;
            foreach (var (who, pr) in probes)
            {
                var p = pr.Read();
                string bad = Unnatural(p);
                Debug.Log($"[ragdoll-pose] MINIMAL crowd walker {who}: {p}" + (bad.Length > 0 ? " -- UNNATURAL: " + bad : ""));
            }
            Debug.Log($"[ragdoll-death] MINIMAL: {harm.Kills} kills, {harm.Ragdolls} ragdolls, {harm.Bodies} bodies, live {Ragdoll.Live}");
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
        /// aside), and the joint furthest past its own limits (degrees, read the way the joint reads itself: the twist about its axis
        /// first, then the swing's turn about the bone and its bend sideways, each against its own limit).
        /// </summary>
        sealed class PoseProbe
        {
            /// <summary>How far each part of a body turns about its own bone either way (degrees): a forearm (about 80 from the middle
            /// in a living arm), an upper arm, a thigh, a shin (more with the knee bent), the trunk, the head. The ragdoll keeps its own
            /// turns narrower; a body's weight pressing a limb round a little past them is no break.</summary>
            public static readonly Dictionary<HumanBodyBones, float> Turns = new Dictionary<HumanBodyBones, float>
            {
                { HumanBodyBones.LeftLowerArm, 60f }, { HumanBodyBones.RightLowerArm, 60f },
                { HumanBodyBones.LeftUpperArm, 70f }, { HumanBodyBones.RightUpperArm, 70f },
                { HumanBodyBones.LeftUpperLeg, 40f }, { HumanBodyBones.RightUpperLeg, 40f },
                { HumanBodyBones.LeftLowerLeg, 20f }, { HumanBodyBones.RightLowerLeg, 20f },
                { HumanBodyBones.Spine, 35f }, { HumanBodyBones.Head, 70f },
            };

            /// <summary>How far a straight elbow or knee gives sideways (degrees): an elbow carries its forearm out 10 to 15 degrees
            /// (the carrying angle), a straight knee gives a few under a body's weight. The ragdoll holds both near 5; a limb pinned
            /// under the body pressed out a few degrees more is no break.</summary>
            public static readonly Dictionary<HumanBodyBones, float> Sides = new Dictionary<HumanBodyBones, float>
            {
                { HumanBodyBones.LeftLowerArm, 15f }, { HumanBodyBones.RightLowerArm, 15f },
                { HumanBodyBones.LeftLowerLeg, 10f }, { HumanBodyBones.RightLowerLeg, 10f },
            };

            public struct Pose
            {
                public float Hips, Chest, KneeL, KneeR, HipL, HipR, Trunk, Head, Arch, HeelL, HeelR, Past, Face;
                public string Worst;

                public override string ToString() => System.FormattableString.Invariant(
                    $"face {(Face > 0.5f ? "up" : Face < -0.5f ? "down" : "aside")}, hips {Hips:0.00} m, chest {Chest:0.00} m, knees {KneeL:0}/{KneeR:0}, thighs {HipL:0}/{HipR:0}, trunk {Trunk:0}, head {Head:0}, arch {Arch:0}, feet to hips {HeelL:0.00}/{HeelR:0.00} m, past a limit {Past:0} ({Worst})");
            }

            struct Limit
            {
                public string Name;
                public Transform Child, Parent;
                public Quaternion Rest;
                public Vector3 Axis, Roll, Side;
                public float Low, High, Turn, SideMax;
                // a knee's or an elbow's far end (the foot, the hand), for how far it is folded
                public Transform End;
            }

            readonly Transform hips, spine, neck, head, thighL, kneeL, footL, thighR, kneeR, footR;
            readonly Vector3 pelvisUp, pelvisRight, spineRight, spineFront, headTop;
            readonly float ground, trunk0, head0;
            readonly List<Limit> limits = new List<Limit>();

            /// <summary>Taken the moment he went limp (before a physics step), the joints' frames with it.</summary>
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
                    // a part turns about its own bone, and a straight elbow or knee gives sideways, as far as that part of a body does
                    float turn = j.swing1Limit.limit, side = j.swing2Limit.limit;
                    foreach (var part in Turns) if (j.transform == bone(part.Key)) turn = Mathf.Max(turn, part.Value);
                    foreach (var part in Sides) if (j.transform == bone(part.Key)) side = Mathf.Max(side, part.Value);
                    Transform end = j.transform == bone(HumanBodyBones.LeftLowerArm) ? bone(HumanBodyBones.LeftHand)
                        : j.transform == bone(HumanBodyBones.RightLowerArm) ? bone(HumanBodyBones.RightHand)
                        : j.transform == bone(HumanBodyBones.LeftLowerLeg) ? bone(HumanBodyBones.LeftFoot)
                        : j.transform == bone(HumanBodyBones.RightLowerLeg) ? bone(HumanBodyBones.RightFoot) : null;
                    limits.Add(new Limit
                    {
                        Name = j.name, Child = j.transform, Parent = j.connectedBody.transform,
                        Rest = Quaternion.Inverse(j.connectedBody.transform.rotation) * j.transform.rotation,
                        Axis = axis, Roll = roll, Side = Vector3.Cross(axis, roll).normalized,
                        Low = j.lowTwistLimit.limit, High = j.highTwistLimit.limit,
                        Turn = turn, SideMax = side,
                        End = end,
                    });
                }
            }

            public int Joints => limits.Count;
            public Animator For { get; }

            static float Angle(Vector3 v, Vector3 axis, float w) => 2f * Mathf.Atan2(Vector3.Dot(v, axis), w) * Mathf.Rad2Deg;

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
                    Face = (spine.rotation * spineFront).y,
                };
                foreach (var l in limits)
                {
                    if (l.Child == null || l.Parent == null) continue;
                    // the parent's turn in the child's frame since death (what the joint reads), twist first, then the swing
                    Quaternion q = Quaternion.Inverse(Quaternion.Inverse(l.Rest) * (Quaternion.Inverse(l.Parent.rotation) * l.Child.rotation));
                    if (q.w < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                    Vector3 v = new Vector3(q.x, q.y, q.z);
                    float along = Vector3.Dot(v, l.Axis);
                    float bend = Angle(v, l.Axis, q.w);
                    float n = Mathf.Sqrt(along * along + q.w * q.w);
                    var twist = n > 1e-6f ? new Quaternion(l.Axis.x * along / n, l.Axis.y * along / n, l.Axis.z * along / n, q.w / n) : Quaternion.identity;
                    Quaternion s = q * Quaternion.Inverse(twist);
                    if (s.w < 0f) s = new Quaternion(-s.x, -s.y, -s.z, -s.w);
                    Vector3 sv = new Vector3(s.x, s.y, s.z);
                    float roll = Angle(sv, l.Roll, s.w), side = Angle(sv, l.Side, s.w);
                    // a knee or an elbow folded to a right angle swings "sideways" about the bone above it: that is the thigh's or the
                    // upper arm's own turn, no break; only the part that bends the limb out of line counts (all of it when straight)
                    float fold = l.End != null ? Vector3.Angle(l.Child.position - l.Parent.position, l.End.position - l.Child.position) : 0f;
                    float sideways = Mathf.Abs(side) * Mathf.Abs(Mathf.Cos(fold * Mathf.Deg2Rad));
                    // each axis on its own: the bend, the turn about the bone, the bend sideways
                    float past = Mathf.Max(Mathf.Max(l.Low - bend, bend - l.High), Mathf.Max(Mathf.Abs(roll) - l.Turn, sideways - l.SideMax));
                    if (past > p.Past)
                    {
                        p.Past = past;
                        p.Worst = System.FormattableString.Invariant($"{l.Name} bent {bend:0} in {l.Low:0}..{l.High:0}, turned {roll:0} of {l.Turn:0}, sideways {sideways:0} of {l.SideMax:0}");
                    }
                }
                return p;
            }
        }

        /// <summary>
        /// What a natural dead body's pose is not (empty when it is natural): kneeling or sitting up, a knee folded right under with
        /// the hips on that heel, a thigh swung back past the hip's own reach (about 25 degrees with the knee straight) or swung back
        /// at all over a folded knee (the front thigh muscle runs over both joints: nobody lies back over his folded shins), the trunk
        /// arched back more than 15 degrees from the pose it died in (lying flat on its back it reads up to about 10: this rig's
        /// pelvis rests on its thick trunk), the head thrown back 30 (the neck's own reach is 20 from the pose at death), a joint past
        /// its own range by more than a few degrees on any of its axes: its bend, its bend sideways (a knee's or an elbow's only as
        /// far as it bends the limb out of line, judged by how far a straight one gives, <see cref="PoseProbe.Sides"/>), its turn
        /// about the bone (judged by how far that part of a body turns, <see cref="PoseProbe.Turns"/>). The trunk's line against the thighs' (the arch) is logged, not judged: lying flat on its
        /// back this rig already reads 25 to 40 degrees there, its trunk thicker than its thighs; the trunk and the thighs are judged
        /// each on its own.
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
            if (p.Head < -30f) wrong.Add("head thrown back");
            if (p.Past > 6f) wrong.Add("a joint past its limit");
            return string.Join(", ", wrong);
        }

        /// <summary>
        /// One body dies <paramref name="d"/> at <paramref name="at"/> (facing +z) on the tier now applied and settles the way the
        /// game lets it (a walker frozen once still after 0.8 s, as <see cref="CrowdDamage"/> does; the player simulates on). Its pose
        /// is logged every half second and when it has settled; what is unnatural about it is added to <paramref name="wrong"/>.
        /// </summary>
        IEnumerator Die(string tier, Death d, Vector3 at, List<string> wrong)
        {
            var m = Player(at, 0f);
            if (d.Gait > 0f) m.Intent = new PlayerIntent { Move = Vector2.up, Speed = d.Gait, Jog = d.Gait > 2f };
            for (int i = 0; i < 50; i++) yield return null; // the Animator poses him (mid-stride when walking)
            var anim = m.Animator;
            Assert.IsNotNull(anim, "the player prefab has its Animator");
            Vector3 forward = Vector3.ProjectOnPlane(anim.transform.forward, Vector3.up).normalized, right = Vector3.Cross(Vector3.up, forward);
            Vector3 feet = m.transform.position, pace = Vector3.ProjectOnPlane(m.Velocity, Vector3.up);
            Ragdoll r;
            GameObject car = null;
            if (d.Player)
            {
                var pose = PlayerDeathPose.For(m);
                Assert.IsTrue(pose.Fall(forward * 16f), "he goes limp: " + pose.Problem);
                r = pose.Ragdoll;
            }
            else
            {
                var feetIK = anim.GetComponent<FootIK>();
                if (feetIK != null) feetIK.enabled = false; // as CrowdDamage turns a walker's feet off
                var own = new List<Collider>(m.GetComponentsInChildren<Collider>(true));
                m.Intent = default;
                m.enabled = false;
                r = Ragdoll.Build(anim, own, InjuryQuality.Of(tier).Ragdolls);
                Assert.IsNotNull(r, Ragdoll.LastProblem);
                r.Move(pace); // as CrowdDamage carries a walker's pace into the fall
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
                }
                else
                {
                    var chest = anim.GetBoneTransform(HumanBodyBones.Chest) != null ? anim.GetBoneTransform(HumanBodyBones.Chest) : anim.GetBoneTransform(HumanBodyBones.Spine);
                    r.Push(right * d.Push.x + forward * d.Push.z + Vector3.up * 0.5f, chest.position);
                }
            }
            var probe = new PoseProbe(anim, at.y - 0.02f);
            Assert.Greater(probe.Joints, 8, "the joints are read");
            float born = Time.time, worstPast = 0f, nextLog = 0.5f, settledAt = -1f;
            for (int i = 0; i < 60 * 7; i++)
            {
                yield return null;
                float age = Time.time - born;
                var p = probe.Read();
                worstPast = Mathf.Max(worstPast, p.Past);
                if (age >= nextLog)
                {
                    Debug.Log(System.FormattableString.Invariant($"[ragdoll-pose] {tier} {d.Name} t={age:0.0}: {p}"));
                    nextLog += 0.5f;
                }
                if (!d.Player && !r.Frozen && (age > Ragdoll.MaxSeconds || age > 0.8f && r.Still())) r.Freeze();
                if (settledAt < 0f && (r.Frozen || d.Player && age > 1f && r.Still())) settledAt = age;
                if (settledAt >= 0f && age > settledAt + 0.25f || d.Player && age > 5f) break;
            }
            var end = probe.Read();
            string bad = Unnatural(end);
            string line = System.FormattableString.Invariant($"{tier} {d.Name}: settled at {settledAt:0.00} s, {end}; worst past a limit while falling {worstPast:0}");
            Debug.Log("[ragdoll-pose] " + line + (bad.Length > 0 ? " -- UNNATURAL: " + bad : ""));
            if (bad.Length > 0) wrong.Add(line + " -- " + bad);
            if (car != null) Object.Destroy(car);
            if (m != null)
            {
                if (d.Player) PlayerDeathPose.For(m).Restore();
                Object.Destroy(m.gameObject);
            }
            yield return null;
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
                for (int i = 0; i < Deaths.Length; i++)
                    yield return Die(tier, Deaths[i], new Vector3(-330f + 8f * i, 0.02f, 330f), wrong);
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
        /// and at 40 km/h, and the player shot dead, each settles lying down in a pose a dead body takes: not kneeling on folded shins
        /// with the trunk arched back to the ground (MINIMAL's walkers did), no joint past its limit. On every tier.
        /// </summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator DeadBodiesLieNaturallyOnHigh() => LieNaturally("HIGH");

        [UnityTest, Timeout(300000)]
        public IEnumerator DeadBodiesLieNaturallyOnMedium() => LieNaturally("MEDIUM");

        [UnityTest, Timeout(300000)]
        public IEnumerator DeadBodiesLieNaturallyOnLow() => LieNaturally("LOW");

        [UnityTest, Timeout(300000)]
        public IEnumerator DeadBodiesLieNaturallyOnMinimal() => LieNaturally("MINIMAL");
    }
}
