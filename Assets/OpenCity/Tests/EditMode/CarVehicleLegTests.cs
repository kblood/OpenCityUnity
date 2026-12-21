using NUnit.Framework;
using OpenCity.MissionCars;
using OpenCity.Missions;

namespace OpenCity.Tests
{
    /// <summary>Which missions the car leg takes in this build, and why the others are refused (lane U5e; the people are the
    /// cast's since lane mission-objectives).</summary>
    public class CarVehicleLegTests
    {
        [TestCase("corner-courier", null)]
        [TestCase("night-manifest", CarVehicleLeg.NoModel)]
        [TestCase("glass-invoice", null)]
        [TestCase("last-address", null)]
        public void RefusesTheMissionsThisBuildCannotPlay(string id, string refusal) =>
            Assert.AreEqual(refusal, CarVehicleLeg.RefusalFor(MissionContent.Load().Catalog.Find(id)));
    }
}
