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
        [TestCase("night-manifest", null)] // BACKLOG 25: its Tolvan box truck
        [TestCase("glass-invoice", null)]
        [TestCase("last-address", null)]
        public void RefusesTheMissionsThisBuildCannotPlay(string id, string refusal) =>
            Assert.AreEqual(refusal, CarVehicleLeg.RefusalFor(MissionContent.Load().Catalog.Find(id)));

        /// <summary>BACKLOG 25: Night Manifest's truck is the Tolvan, parked locked (broken into), and in the build.</summary>
        [Test]
        public void NightManifestHasItsLockedTolvan()
        {
            var truck = MissionContent.Load().Catalog.Find("night-manifest").Vehicle;
            Assert.AreEqual("tolvan_box", truck.Model);
            Assert.IsTrue(truck.Locked);
            CollectionAssert.Contains(OpenCity.Vehicles.CarCatalog.Slice, truck.Model);
        }

        [Test]
        public void RefusesAModelTheBuildDoesNotHave() =>
            Assert.AreEqual(CarVehicleLeg.NoModel, CarVehicleLeg.RefusalFor(new GameSystems.Missions.MissionDefinition { Vehicle = new GameSystems.Missions.MissionVehicle { Model = "no_such_car" } }));
    }
}
