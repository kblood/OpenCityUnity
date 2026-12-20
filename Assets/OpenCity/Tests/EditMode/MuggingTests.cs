using GameSystems.PlayerState;
using GameSystems.Wanted;
using NUnit.Framework;
using OpenCity.Session;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>Lane mugging (BACKLOG 52, 53): the mugger's aim test, the walker ids it shares with the crime reporter, and the cash numbers it uses.</summary>
    public class MuggingTests
    {
        [Test]
        public void TheAimIsOnSomeoneWhenItsLinePassesCloseToTheirMiddleInFront()
        {
            var feet = new Vector3(0f, 0f, 6f);
            var eye = new Vector3(0f, 1.6f, 0f);
            Assert.Less(Mugger.Off(new Ray(eye, (feet + Vector3.up * 1.2f - eye).normalized), feet), 0.01f, "straight at the chest");
            Assert.Less(Mugger.Off(new Ray(eye, Vector3.forward), feet), Mugger.AimWidth, "level at the head");
            Assert.Greater(Mugger.Off(new Ray(eye, (feet + new Vector3(2f, 1.2f, 0f) - eye).normalized), feet), Mugger.AimWidth, "2 m to the side");
            Assert.IsTrue(float.IsPositiveInfinity(Mugger.Off(new Ray(eye, Vector3.back), feet)), "behind the camera");
            Assert.Greater(Mugger.Off(new Ray(eye, Vector3.down), feet), Mugger.AimWidth, "at the ground");
        }

        [Test]
        public void WalkerIdsRoundTripAndOthersAreRefused()
        {
            string id = CrowdVictims.Id(12, 3);
            Assert.AreEqual("walker:12#3", id, "the crowd's witness id (CrowdWitnesses, CrowdDamage reports)");
            Assert.IsTrue(CrowdVictims.Parse(id, out int slot, out int generation));
            Assert.AreEqual(12, slot);
            Assert.AreEqual(3, generation);
            Assert.IsFalse(CrowdVictims.Parse("jack:car-4", out _, out _));
            Assert.IsFalse(CrowdVictims.Parse("walker:#3", out _, out _));
            Assert.IsFalse(CrowdVictims.Parse("walker:7", out _, out _));
            Assert.IsFalse(CrowdVictims.Parse(null, out _, out _));
        }

        [Test]
        public void TheStreetHoldsEveryKindAndAWalletIsWorthWhatItsKindCarries()
        {
            var seen = new System.Collections.Generic.HashSet<string>();
            for (int i = 0; i < 400; i++) seen.Add(MuggingRules.ArchetypeOf(CrowdVictims.Id(i, 1)).Name);
            CollectionAssert.AreEquivalent(new[] { "commuter", "student", "regular", "shopper" }, seen);
            Assert.AreEqual(MuggingRules.ArchetypeOf("walker:5#2"), MuggingRules.ArchetypeOf("walker:5#2"), "the same person, the same kind");
            Assert.Greater(CashDrops.Amount(61, "downtown", 0.5), CashDrops.Amount(61, "docks", 0.5), "downtown pays better than the docks");
            Assert.AreEqual(5, CashDrops.CapFor("MINIMAL"));
            Assert.AreEqual(20, CashDrops.CapFor("HIGH"));
        }
    }
}
