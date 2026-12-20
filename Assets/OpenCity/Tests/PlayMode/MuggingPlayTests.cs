using System.Collections;
using System.Collections.Generic;
using GameSystems.PlayerState;
using GameSystems.Wanted;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Session;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane mugging (BACKLOG 52, 53): the <see cref="Mugger"/> with stand-in people (no crowd) and the <see cref="CashPickups"/>: a gun
    /// aimed at a commuter 5 m off puts their hands up (posed on a real humanoid by IK), after the hold their cash lies at their feet and
    /// they run; walking over it puts it in the wallet and the wad goes back to the pool. A regular squares up and punches the player
    /// only within reach; a shopper calls it in herself only once she has run off; lowering the gun lets them go with nothing paid;
    /// the pickups keep to the tier's cap. Game time.
    /// </summary>
    public class MuggingPlayTests
    {
        /// <summary>People standing where the test puts them.</summary>
        sealed class People : Mugger.IVictims
        {
            public readonly Dictionary<string, Vector3> At = new Dictionary<string, Vector3>();
            public readonly List<string> Held = new List<string>(), Ran = new List<string>();
            public Animator Rig;
            public string RigOf;

            public void Near(Vector3 at, float radius, List<Mugger.Person> into)
            {
                foreach (var kv in At)
                    if (Flat(kv.Value, at) <= radius && !Ran.Contains(kv.Key)) into.Add(new Mugger.Person { Id = kv.Key, Feet = kv.Value });
            }

            public bool Where(string id, out Vector3 feet) => At.TryGetValue(id, out feet);
            public bool Clear(Vector3 a, Vector3 b) => true;
            public void Hold(string id, Vector3 face, double seconds) => Held.Add(id);
            public void RunFrom(string id, Vector3 from) => Ran.Add(id);
            public Animator Body(string id) => id == RigOf ? Rig : null;
        }

        GameObject player, host, rig;
        People people;
        Mugger mugger;
        CashPickups cash;
        Wallet wallet;
        bool aiming;
        readonly List<(MugEvent e, string id)> events = new List<(MugEvent, string)>();
        readonly List<(Vector3 at, string id, bool calls)> reports = new List<(Vector3, string, bool)>();
        int punches;

        [SetUp]
        public void SetUp()
        {
            Time.captureFramerate = 60;
            player = new GameObject("Player");
            host = new GameObject("Mugging");
            people = new People();
            wallet = new Wallet(100);
            cash = CashPickups.Create(host.transform, "HIGH");
            cash.Wallet = wallet;
            cash.Feet = () => player.transform.position;
            mugger = host.AddComponent<Mugger>();
            mugger.Player = player.transform;
            mugger.Victims = people;
            mugger.Cash = cash;
            mugger.District = _ => "downtown";
            aiming = true;
            events.Clear();
            reports.Clear();
            punches = 0;
            mugger.Happened += (e, id) => events.Add((e, id));
            mugger.Reported += (at, id, calls) => reports.Add((at, id, calls));
            mugger.Punched += _ => punches++;
        }

        [TearDown]
        public void TearDown()
        {
            Time.captureFramerate = 0;
            foreach (var go in new[] { player, host, rig }) if (go != null) Object.Destroy(go);
        }

        static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }

        /// <summary>The first id "person-N" of archetype <paramref name="name"/>.</summary>
        static string OfKind(string name)
        {
            for (int i = 0; i < 1000; i++)
            {
                string id = "person-" + i;
                if (MuggingRules.ArchetypeOf(id).Name == name) return id;
            }
            Assert.Fail("no " + name + " in 1000 ids");
            return null;
        }

        /// <summary>The gun aimed from the player's eyes at <paramref name="id"/>'s chest while <see cref="aiming"/>.</summary>
        void AimAt(string id) => mugger.Aim = () =>
        {
            if (!aiming || !people.At.TryGetValue(id, out var feet)) return null;
            Vector3 eye = player.transform.position + Vector3.up * 1.6f;
            return new Ray(eye, (feet + Vector3.up * 1.2f - eye).normalized);
        };

        IEnumerator Until(System.Func<bool> done, float seconds)
        {
            float end = Time.time + seconds;
            while (!done() && Time.time < end) yield return null;
        }

        bool Had(MugEvent e) => events.Exists(x => x.e == e);

        [UnityTest]
        public IEnumerator AimedAtACommuterTheyPutTheirHandsUpDropTheirCashAndRunAndWalkingOverItPaysIt()
        {
            string id = OfKind("commuter");
            people.At[id] = new Vector3(0f, 0f, 5f);
            rig = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource));
            foreach (var b in rig.GetComponentsInChildren<MonoBehaviour>(true)) b.enabled = false;
            foreach (var c in rig.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            foreach (var r in rig.GetComponentsInChildren<Rigidbody>(true)) r.isKinematic = true;
            rig.transform.SetPositionAndRotation(people.At[id], Quaternion.Euler(0f, 180f, 0f));
            people.Rig = rig.GetComponentInChildren<Animator>();
            people.RigOf = id;
            Assert.IsTrue(people.Rig != null && people.Rig.isHuman, "the stand-in's body is a humanoid");
            AimAt(id);

            yield return Until(() => Had(MugEvent.HandsUp), 1f);
            Assert.IsTrue(Had(MugEvent.HandsUp), "hands up within a second of the gun on them");
            Assert.AreEqual(Mugger.HandsUpPrompt, mugger.Prompt);
            Assert.AreEqual(1, reports.Count, "the mugging is reported as the hands go up");
            Assert.AreEqual(id, reports[0].id);
            Assert.IsFalse(reports[0].calls, "a commuter does not call it in himself");
            CollectionAssert.Contains(people.Held, id);
            Assert.IsTrue(mugger.Involved(id), "with the gun on them they are no ordinary witness (CrowdWitnesses.Busy)");
            yield return new WaitForSeconds(0.5f);
            yield return null;
            Assert.Greater(mugger.PosedThisFrame, 0, "the hands-up pose is laid over the rig");
            var hand = people.Rig.GetBoneTransform(HumanBodyBones.RightHand);
            var head = people.Rig.GetBoneTransform(HumanBodyBones.Head);
            Assert.Greater(hand.position.y, head.position.y - 0.12f, $"the right hand is up by the head: hand {hand.position.y:0.00}, head {head.position.y:0.00}");

            yield return Until(() => Had(MugEvent.Paid), 2f);
            Assert.IsTrue(Had(MugEvent.Paid), "they pay once the hold is over");
            CollectionAssert.Contains(people.Ran, id);
            Assert.IsTrue(mugger.Involved(id), "running off they are no ordinary witness either (no ducking with the gun out)");
            Assert.AreEqual(1, cash.Drops.Count, "their cash lies on the ground");
            int amount = cash.Drops.Drops[0].Amount;
            Assert.AreEqual(mugger.LastDropped, amount);
            Assert.That(amount, Is.InRange(CashDrops.Amount(45, "downtown", 0), CashDrops.Amount(45, "downtown", 1)), "a commuter's purse in downtown");
            Assert.Less(Flat(mugger.LastDropAt, people.At[id]), 0.6f, "at their feet");
            yield return null;
            Assert.AreEqual(1, cash.Shown, "drawn as one wad");

            aiming = false;
            player.transform.position = mugger.LastDropAt + new Vector3(0.3f, 0f, 0f);
            yield return null;
            yield return null;
            Assert.AreEqual(100 + amount, wallet.Cash, "walking over it puts it in the wallet");
            Assert.AreEqual(0, cash.Drops.Count);
            Assert.AreEqual(0, cash.Shown, "the wad went back to the pool");
            Assert.AreEqual(1, cash.Made);

        }

        [UnityTest]
        public IEnumerator ARegularSquaresUpAndPunchesOnlyWithinReach()
        {
            string far = OfKind("regular");
            people.At[far] = new Vector3(0f, 0f, 6f);
            AimAt(far);
            yield return Until(() => Had(MugEvent.FightOver), 5f);
            Assert.IsTrue(Had(MugEvent.FightBack) && Had(MugEvent.FightOver), "he fought back, then ran");
            Assert.AreEqual(0, punches, "6 m off his punches do not land");
            Assert.AreEqual(0, cash.Drops.Count, "no cash from a fight");
            CollectionAssert.Contains(people.Ran, far);

            // a second one close by, after the cool-down
            yield return new WaitForSeconds((float)MuggingRules.Cooldown);
            events.Clear();
            string near = null;
            for (int i = 0; i < 2000 && near == null; i++)
            {
                string id = "close-" + i;
                if (MuggingRules.ArchetypeOf(id).Name == "regular") near = id;
            }
            people.At[near] = new Vector3(0f, 0f, 1.5f);
            AimAt(near);
            yield return Until(() => Had(MugEvent.FightOver), 5f);
            Assert.AreEqual(MuggingRules.PunchTimes.Count, punches, "1.5 m off both punches land");
        }

        [UnityTest]
        public IEnumerator AShopperPaysAndCallsItInOnlyOnceSheHasRunOff()
        {
            string id = OfKind("shopper");
            people.At[id] = new Vector3(2f, 0f, 6f);
            AimAt(id);
            yield return Until(() => Had(MugEvent.HandsUp), 1f);
            Assert.IsTrue(reports.Count == 1 && reports[0].calls, "the shopper calls it in herself");
            Assert.IsFalse(mugger.Released(id), "not while her hands are up");
            yield return Until(() => Had(MugEvent.Paid), 2f);
            Assert.AreEqual(1, cash.Drops.Count);
            Assert.IsFalse(mugger.Released(id), "not the moment she turns to run");
            yield return new WaitForSeconds(Mugger.CallAfter + 0.1f);
            Assert.IsTrue(mugger.Released(id), "once she has run off");
        }

        [UnityTest]
        public IEnumerator LoweringTheGunLetsThemGoWithNothingPaid()
        {
            string id = OfKind("commuter");
            people.At[id] = new Vector3(0f, 0f, 4f);
            AimAt(id);
            yield return Until(() => Had(MugEvent.HandsUp), 1f);
            aiming = false;
            yield return Until(() => Had(MugEvent.Cancelled), 1f);
            Assert.IsTrue(Had(MugEvent.Cancelled), "the gun off them: they go");
            Assert.AreEqual(0, cash.Drops.Count);
            CollectionAssert.Contains(people.Ran, id);
            Assert.AreNotEqual(Mugger.HandsUpPrompt, mugger.Prompt);
        }

        [UnityTest]
        public IEnumerator ThePickupsKeepToTheTiersCapAndGoBackToThePool()
        {
            cash.SetTier("MINIMAL");
            for (int i = 0; i < 8; i++) cash.Drop(10, new Vector3(i * 2f + 20f, 0f, 0f), "test");
            yield return null;
            Assert.AreEqual(CashDrops.CapFor("MINIMAL"), cash.Drops.Count);
            Assert.AreEqual(CashDrops.CapFor("MINIMAL"), cash.Shown);
            cash.Drops.Clear();
            yield return null;
            Assert.AreEqual(0, cash.Shown);
            for (int i = 0; i < 3; i++) cash.Drop(10, new Vector3(i * 2f + 20f, 0f, 0f), "test");
            yield return null;
            Assert.AreEqual(CashDrops.CapFor("MINIMAL"), cash.Made, "the wads are reused");
            // the floating origin moves them with the world
            var before = cash.Drops.Drops[0];
            cash.Shift(new Vector3(-100f, 0f, 50f));
            Assert.AreEqual(before.X - 100, cash.Drops.Drops[0].X, 1e-6);
            Assert.AreEqual(before.Z + 50, cash.Drops.Drops[0].Z, 1e-6);
        }
    }
}
