using System.Collections;
using NUnit.Framework;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    public class TierSwitchTests
    {
        int before;

        [SetUp] public void Remember() => before = QualitySettings.GetQualityLevel();
        [TearDown] public void Restore() => QualitySettings.SetQualityLevel(before, true);

        [UnityTest]
        public IEnumerator EveryTierCanBeApplied()
        {
            foreach (string tier in QualityTiers.Names)
            {
                Assert.IsTrue(QualityTiers.Apply(tier), tier);
                yield return null;
                Assert.AreEqual(tier, QualityTiers.Current);
            }
        }
    }
}
