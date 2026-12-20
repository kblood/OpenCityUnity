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

            Kill(harm, crowd, nearSlot, nearGen);
            Assert.AreEqual(BodyState.Dead, harm.StateOf(nearSlot, nearGen));
            Assert.AreEqual(1, harm.Ragdolls, "the walker drawn near went limp on MINIMAL: " + Ragdoll.LastProblem);
            yield return null;
            Kill(harm, crowd, farSlot, farGen);
            Assert.AreEqual(BodyState.Dead, harm.StateOf(farSlot, farGen));
            Assert.AreEqual(2, harm.Ragdolls, "the walker drawn far went limp too: " + Ragdoll.LastProblem);
            Assert.AreEqual(0, harm.RagdollFailures);
            Assert.AreEqual(2, harm.RagdollsActive);
            for (int i = 0; i < 60 * 3; i++) yield return null;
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
    }
}
