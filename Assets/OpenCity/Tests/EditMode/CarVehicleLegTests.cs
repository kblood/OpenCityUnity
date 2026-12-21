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
        [TestCase("night-manifest", CarVehicleLeg.NoModel)] // its tolvan_box is drivable (BACKLOG 24) but held back until BACKLOG 25
        [TestCase("glass-invoice", null)]
        [TestCase("last-address", null)]
        public void RefusesTheMissionsThisBuildCannotPlay(string id, string refusal) =>
            Assert.AreEqual(refusal, CarVehicleLeg.RefusalFor(MissionContent.Load().Catalog.Find(id)));

        /// <summary>BACKLOG 24: the Tolvan is a drivable car now; only its mission waits for BACKLOG 25, by an explicit hold.</summary>
        [Test]
        public void TheTolvanIsDrivableButItsMissionIsHeldBack()
        {
            CollectionAssert.Contains(OpenCity.Vehicles.CarCatalog.Slice, "tolvan_box");
            CollectionAssert.Contains(CarVehicleLeg.HeldBack, "tolvan_box");
            Assert.AreEqual("tolvan_box", MissionContent.Load().Catalog.Find("night-manifest").Vehicle.Model);
        }
    }
}
