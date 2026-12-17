using GameSystems.HitReact;
using NUnit.Framework;
using OpenCity.Combat;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>Lane npc-damage: the analytic hit shapes of a standing person (<see cref="PeopleHits"/>).</summary>
    public class PeopleHitsTests
    {
        [Test]
        public void ARayMeetsTheBodyCapsuleAndTheHeadByHeight()
        {
            var feet = new Vector3(0f, 0f, 10f);
            Assert.IsTrue(PeopleHits.Standing(new Ray(new Vector3(0f, 1.2f, 0f), Vector3.forward), 50f, feet, 1f, out float d, out var n, out var region));
            Assert.AreEqual(10f - PeopleHits.BodyRadius, d, 1e-3f, "the front of the chest");
            Assert.AreEqual(Region.Chest, region);
            Assert.Less(n.z, -0.9f, "the normal faces the shooter");
            Assert.IsTrue(PeopleHits.Standing(new Ray(new Vector3(0f, 1.62f, 0f), Vector3.forward), 50f, feet, 1f, out d, out _, out region));
            Assert.AreEqual(Region.Head, region);
            Assert.AreEqual(10f - PeopleHits.HeadRadius, d, 1e-3f);
            Assert.IsTrue(PeopleHits.Standing(new Ray(new Vector3(0f, 0.5f, 0f), Vector3.forward), 50f, feet, 1f, out _, out _, out region));
            Assert.AreEqual(Region.Leg, region);
            Assert.IsTrue(PeopleHits.Standing(new Ray(new Vector3(0.2f, 1.2f, 0f), Vector3.forward), 50f, feet, 1f, out _, out _, out region));
            Assert.AreEqual(Region.Arm, region, "off to the side at chest height");
        }

        [Test]
        public void ARayBesideOrShortOfThePersonMisses()
        {
            var feet = new Vector3(0f, 0f, 10f);
            Assert.IsFalse(PeopleHits.Standing(new Ray(new Vector3(0.4f, 1.2f, 0f), Vector3.forward), 50f, feet, 1f, out _, out _, out _), "beside");
            Assert.IsFalse(PeopleHits.Standing(new Ray(new Vector3(0f, 1.2f, 0f), Vector3.forward), 9f, feet, 1f, out _, out _, out _), "short of");
            Assert.IsFalse(PeopleHits.Standing(new Ray(new Vector3(0f, 2.1f, 0f), Vector3.forward), 50f, feet, 1f, out _, out _, out _), "over the head");
            Assert.IsFalse(PeopleHits.Standing(new Ray(new Vector3(0f, 1.2f, 0f), Vector3.back), 50f, feet, 1f, out _, out _, out _), "behind the shooter");
        }

        [Test]
        public void APersonLyingDownIsHitAlongTheGround()
        {
            // lying along +x from feet at (0, 0, 10): a round from above at x 1.2 finds the chest, at x 1.55 the head
            var feet = new Vector3(0f, 0f, 10f);
            Assert.IsTrue(PeopleHits.Lying(new Ray(new Vector3(1.2f, 3f, 10f), Vector3.down), 50f, feet, Vector3.right, out float d, out _, out var region));
            Assert.AreEqual(3f - PeopleHits.BodyRadius, d, 1e-3f);
            Assert.AreEqual(Region.Chest, region);
            Assert.IsTrue(PeopleHits.Lying(new Ray(new Vector3(1.55f, 3f, 10f), Vector3.down), 50f, feet, Vector3.right, out _, out _, out region));
            Assert.AreEqual(Region.Head, region);
            Assert.IsFalse(PeopleHits.Lying(new Ray(new Vector3(1.2f, 3f, 10f), Vector3.forward), 50f, feet, Vector3.right, out _, out _, out _), "a ray over them");
        }

        [Test]
        public void ACrouchedPersonIsLower()
        {
            var feet = new Vector3(0f, 0f, 10f);
            Assert.IsFalse(PeopleHits.Standing(new Ray(new Vector3(0f, 1.6f, 0f), Vector3.forward), 50f, feet, 0.7f, out _, out _, out _), "over a crouch");
            Assert.IsTrue(PeopleHits.Standing(new Ray(new Vector3(0f, 0.9f, 0f), Vector3.forward), 50f, feet, 0.7f, out _, out _, out _));
        }
    }
}
