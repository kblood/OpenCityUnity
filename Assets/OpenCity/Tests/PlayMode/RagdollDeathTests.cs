using System.Collections;
using System.Collections.Generic;
using GameSystems.HitReact;
using NUnit.Framework;
using OpenCity.Combat;
using OpenCity.Crowd;
using OpenCity.Player;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane ragdoll-death ("når de dør skal de have ragdoll effekt"): the player goes limp on foot and comes to rest against the car
    /// beside him without a limb inside it, and stands animated again at the hospital; the dead walkers go limp on MINIMAL too (a rig
    /// drawn near and one drawn as a far figure); past the cap of live ragdolls the oldest is frozen where it lies, never a stiff fall.
    /// Real player prefab and crowd on a flat floor, game time at 60 frames a second.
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

        [UnityTest, Timeout(120000)]
        public IEnumerator PastTheCapTheOldestRagdollFreezesWhereItLies()
        {
            int frozen0 = Ragdoll.CapFrozen;
            var rags = new List<Ragdoll>();
            for (int i = 0; i < 3; i++)
            {
                var m = Player(new Vector3(-300f + 3f * i, 0.02f, 300f), 0f);
                yield return null;
                yield return null;
                var anim = m.Animator;
                var own = new List<Collider>(m.GetComponentsInChildren<Collider>(true)); // his capsule: not a thing to land on
                m.enabled = false;
                var r = Ragdoll.Build(anim, own, InjuryQuality.Of("MINIMAL").Ragdolls);
                Assert.IsNotNull(r, $"rig {i} goes limp: {Ragdoll.LastProblem}");
                rags.Add(r);
                for (int f = 0; f < 3; f++) yield return null;
            }
            Assert.AreEqual(2, InjuryQuality.Of("MINIMAL").Ragdolls, "MINIMAL keeps two ragdolls simulating");
            Assert.IsTrue(rags[0].Frozen, "the oldest froze to make room");
            Assert.IsFalse(rags[1].Frozen);
            Assert.IsFalse(rags[2].Frozen);
            Assert.AreEqual(1, Ragdoll.CapFrozen - frozen0);
            Assert.AreEqual(2, Ragdoll.Live, "two simulate");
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
