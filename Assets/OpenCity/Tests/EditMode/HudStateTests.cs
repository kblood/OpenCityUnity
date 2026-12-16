using GameSystems.PlayerState;
using GameSystems.Vehicles;
using NUnit.Framework;
using OpenCity.Hud;
using OpenCity.MissionCars;
using OpenCity.Missions;

namespace OpenCity.Tests
{
    /// <summary>Backlog 1-3: the HUD's values follow the player's vitals, the wallet and the car's damage model.</summary>
    public class HudStateTests
    {
        [Test]
        public void MissionPayGoesIntoTheGamesWallet()
        {
            var content = MissionContent.Load();
            var me = content.Place("corner-courier/start");
            var wallet = new Wallet();
            using var d = new MissionDirector(content, () => me, null, wallet);
            Assert.AreEqual(350, d.Wallet);
            d.Interact();
            for (int i = 0; i < 20 && d.ObjectiveIndex == 0; i++) d.Tick(1 / 60.0);
            me = content.Place("corner-courier/1");
            for (int i = 0; i < 20 && d.Mission != null; i++) d.Tick(1 / 60.0);
            Assert.IsNull(d.Mission);
            Assert.AreEqual(465, wallet.Cash);
            Assert.AreEqual(115, d.Earned);
        }

        [Test]
        public void TheEngineLineFollowsTheSmokeStage()
        {
            Assert.AreEqual(("OK", 0), CarVehicleLeg.EngineLine(EngineStage.Clean, true));
            Assert.AreEqual(("OFF", 1), CarVehicleLeg.EngineLine(EngineStage.Clean, false));
            Assert.AreEqual(("SMOKING", 1), CarVehicleLeg.EngineLine(EngineStage.Light, true));
            Assert.AreEqual(("FAILING", 2), CarVehicleLeg.EngineLine(EngineStage.Dark, true));
            Assert.AreEqual(("ON FIRE", 2), CarVehicleLeg.EngineLine(EngineStage.Fire, true));
            Assert.AreEqual(("DEAD", 2), CarVehicleLeg.EngineLine(EngineStage.Wreck, false));
            // the kit's stages from the engine damage a crash leaves
            var damage = new DamageState();
            VehicleDamage.Accumulate(damage, 0.4, new Vec3(0, 0, 2), new Vec3(0, 0, 1), new Vec3(1.8, 1.4, 4.2));
            Assert.AreEqual(EngineStage.Light, VehicleDamage.Stage(damage.Engine, damage.Health <= 0, EngineStage.Clean));
        }

        [Test]
        public void TyresPackInWheelOrder()
        {
            var tires = TireModel.NewTires();
            Assert.AreEqual(0, CarVehicleLeg.PackTyres(tires));
            tires[1].Condition = TireCondition.Punctured;
            tires[2].Condition = TireCondition.Rim;
            tires[3].Condition = TireCondition.Detached;
            int packed = CarVehicleLeg.PackTyres(tires);
            Assert.AreEqual(HudModel.PackTyres(0, 1, 2, 3), packed);
            for (int i = 0; i < 4; i++) Assert.AreEqual(i, HudModel.Tyre(packed, i));
            tires[0].Condition = TireCondition.Flat;
            Assert.AreEqual(2, HudModel.Tyre(CarVehicleLeg.PackTyres(tires), 0));
            Assert.AreEqual(0, CarVehicleLeg.PackTyres(null));
        }

        [Test]
        public void ACrashHurtsTheDriverModestly()
        {
            var v = new Vitals();
            var injury = new CrashInjury();
            // a 20 km/h knock (5.6 m/s of delta-v) does nothing; a 50 km/h wall about 15 points, armour first
            Assert.AreEqual(0, injury.Report(1, 5.6));
            v.Damage(injury.Report(2, 13.9), "crash");
            Assert.That(v.Health + v.Armour, Is.InRange(140 - 16.0, 140 - 14.0));
            Assert.Less(v.Armour, 40);
        }
    }
}
