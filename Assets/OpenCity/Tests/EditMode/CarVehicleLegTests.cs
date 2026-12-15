using NUnit.Framework;
using OpenCity.MissionCars;
using OpenCity.Missions;

namespace OpenCity.Tests
{
    /// <summary>Which missions the car leg takes in this build, and why the others are refused (lane U5e).</summary>
    public class CarVehicleLegTests
    {
        [TestCase("corner-courier", null)]
        [TestCase("night-manifest", CarVehicleLeg.NoModel)]
        [TestCase("glass-invoice", CarVehicleLeg.NoPeople)]
        [TestCase("last-address", CarVehicleLeg.NoPeople)]
        public void RefusesTheMissionsThisBuildCannotPlay(string id, string refusal) =>
            Assert.AreEqual(refusal, CarVehicleLeg.RefusalFor(MissionContent.Load().Catalog.Find(id)));
    }
}
