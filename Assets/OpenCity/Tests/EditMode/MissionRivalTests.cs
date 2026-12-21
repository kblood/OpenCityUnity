using NUnit.Framework;
using OpenCity.MissionCars;

namespace OpenCity.Tests
{
    /// <summary>The mission rival's pure rules: the point it heads for ahead of the player, the ids that draw a given model, and its speed into a turn.</summary>
    public class MissionRivalTests
    {
        [Test]
        public void LeadsADrivingPlayerAlongHisHeading()
        {
            // heading of any length: the point is LeadMetres ahead
            MissionRival.LeadPoint(10, 20, 0, 3, 12, out double x, out double z);
            Assert.AreEqual(10, x, 1e-9);
            Assert.AreEqual(20 + MissionRival.LeadMetres, z, 1e-9);
            MissionRival.LeadPoint(0, 0, 1, 1, 8, out x, out z);
            Assert.AreEqual(MissionRival.LeadMetres, System.Math.Sqrt(x * x + z * z), 1e-9);
        }

        [Test]
        public void LeadsBehindAReversingPlayer()
        {
            MissionRival.LeadPoint(0, 0, 1, 0, -5, out double x, out double z);
            Assert.AreEqual(-MissionRival.LeadMetres, x, 1e-9);
            Assert.AreEqual(0, z, 1e-9);
        }

        [TestCase(0.0, 1.0, 0.5)]   // standing
        [TestCase(0.0, 0.0, 15.0)]  // no heading
        [TestCase(double.NaN, 1.0, 15.0)]
        public void AimsAtAPlayerWhoIsNotDriving(double hx, double hz, double speed)
        {
            MissionRival.LeadPoint(4, -7, hx, hz, speed, out double x, out double z);
            Assert.AreEqual(4, x, 1e-9);
            Assert.AreEqual(-7, z, 1e-9);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void PicksSerialsTheCatalogueDrawsAsTheModel(int model)
        {
            int s = MissionRival.SerialFor(model, 1);
            Assert.GreaterOrEqual(s, 1);
            Assert.AreEqual(model, OpenCity.Traffic.CarCatalog.ModelOf("traffic-" + s.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        [Test]
        public void AnyModelKeepsTheSerial() => Assert.AreEqual(42, MissionRival.SerialFor(-1, 42));

        [Test]
        public void ClosesFlatOutStraightOnAndSlowerIntoATurn()
        {
            // facing +z (yaw 0), the goal straight ahead
            Assert.AreEqual(MissionRival.ClosingSpeed, MissionRival.ChaseSpeed(0, 0, 0, 0, 30), 1e-9);
            double side = MissionRival.ChaseSpeed(0, 0, 0, 30, 0); // 90 degrees off
            Assert.Less(side, MissionRival.ClosingSpeed);
            Assert.GreaterOrEqual(side, MissionRival.TurnSpeed);
            Assert.AreEqual(MissionRival.TurnSpeed, MissionRival.ChaseSpeed(0, 0, 0, 0, -30), 1e-9); // behind it
        }
    }
}
