using NUnit.Framework;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane polish-4 (issue 4): which vehicle F takes on foot. CarEntry, CarBreakIn, CarJack and BikeEntry each offer
    /// <see cref="EntryClaims.Score"/>; the least wins, and on a tie the earlier offer, the bike's (execution order -180). What the
    /// player faces or is nearest to wins; a car door wins a tie with a bike. The device-level runs are the PlayMode CarBikeTests.
    /// </summary>
    public class EntryClaimsTests
    {
        static readonly Vector3 Feet = new Vector3(412f, 3f, -87f);
        static readonly Vector3 Ahead = Vector3.forward, Behind = Vector3.back, Left = Vector3.left, Right = Vector3.right;

        /// <summary>A car door <paramref name="door"/> m away, its car towards <paramref name="carAt"/>, and a bike <paramref name="bike"/> m
        /// away towards <paramref name="bikeAt"/>, the player facing <paramref name="facing"/>: true when F takes the car (the bike
        /// keeps a tie, as EntryClaims.Wins gives it to the earlier offer).</summary>
        static bool CarTakesF(float door, Vector3 carAt, float bike, Vector3 bikeAt, Vector3 facing)
        {
            float car = EntryClaims.Score(door, Feet, facing, Feet + carAt * 1.5f);
            float two = EntryClaims.Score(bike, Feet, facing, Feet + bikeAt * 0.6f, EntryClaims.BikeYield);
            return car < two;
        }

        [Test]
        public void FacingCountsNothingAheadHalfAtTheSideAndAllBehind()
        {
            Assert.AreEqual(1f, EntryClaims.Score(1f, Feet, Ahead, Feet + Ahead * 2f), 1e-5f, "ahead");
            Assert.AreEqual(1f + EntryClaims.FacingWeight * 0.5f, EntryClaims.Score(1f, Feet, Ahead, Feet + Right * 2f), 1e-5f, "at the side");
            Assert.AreEqual(1f + EntryClaims.FacingWeight, EntryClaims.Score(1f, Feet, Ahead, Feet + Behind * 2f), 1e-5f, "behind");
            Assert.AreEqual(1f, EntryClaims.Score(1f, Feet, Ahead, Feet + Ahead * 2f + Vector3.up * 3f), 1e-5f, "height does not count");
            Assert.AreEqual(1f, EntryClaims.Score(1f, Feet, Ahead + Vector3.down, Feet + Ahead * 2f), 1e-5f, "a tilted facing is flattened");
            Assert.AreEqual(1f, EntryClaims.Score(1f, Feet, Ahead, Feet + Behind * 0.05f), 1e-5f, "under the feet counts as ahead");
            Assert.AreEqual(1f, EntryClaims.Score(1f, Feet, Vector3.zero, Feet + Behind * 2f), 1e-5f, "no facing, no penalty");
            Assert.AreEqual(1.25f, EntryClaims.Score(1f, Feet, Ahead, Feet + Ahead * 2f, 0.25f), 1e-5f, "the yield adds");
        }

        [Test]
        public void TheCarDoorWinsATieWithABike()
        {
            Assert.IsTrue(CarTakesF(0.4f, Ahead, 0.4f, Ahead, Ahead), "both ahead, as far");
            Assert.IsTrue(CarTakesF(0.4f, Left, 0.4f, Right, Ahead), "both at the side, as far");
            // the issue: both within 0.5 m, the bike's centre line a little nearer than the door's point, facing neither
            for (float door = 0.1f; door <= 0.5f + 1e-4f; door += 0.05f)
            for (float bike = Mathf.Max(0f, door - 0.2f); bike <= 0.5f + 1e-4f; bike += 0.05f)
                Assert.IsTrue(CarTakesF(door, Left, bike, Right, Ahead), $"door {door:0.00} m, bike {bike:0.00} m, side-on: the door");
        }

        [Test]
        public void WhatThePlayerFacesWins()
        {
            Assert.IsFalse(CarTakesF(0.2f, Behind, 0.45f, Ahead, Ahead), "facing the bike, the door nearer but behind: the bike");
            Assert.IsTrue(CarTakesF(0.45f, Ahead, 0.2f, Behind, Ahead), "facing the car, the bike nearer but behind: the car");
            Assert.IsTrue(CarTakesF(0.45f, Ahead, 0.3f, Right, Ahead), "facing the car, the bike nearer at the side: the car");
            // 0.35 + 0.8 * 0.5 = 0.75 against 0.45 + 0.25 = 0.70 (at 0.3 m it is an exact tie, left to float rounding)
            Assert.IsFalse(CarTakesF(0.35f, Right, 0.45f, Ahead, Ahead), "facing the bike, the door nearer at the side: the bike");
        }

        [Test]
        public void AMuchNearerVehicleStillWins()
        {
            Assert.IsFalse(CarTakesF(1.4f, Left, 0.5f, Right, Ahead), "side-on, the bike a metre nearer: the bike");
            Assert.IsTrue(CarTakesF(0.3f, Behind, 1.5f, Ahead, Ahead), "a door at the back against a bike far ahead: the door");
            Assert.IsFalse(CarTakesF(2.2f, Ahead, 0.4f, Behind, Ahead), "a far door ahead against a bike at the heel: the bike");
        }
    }
}
