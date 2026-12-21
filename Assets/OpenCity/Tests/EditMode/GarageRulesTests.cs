using System;
using System.Collections.Generic;
using System.Linq;
using GameSystems.Garages;
using GameSystems.Saves;
using NUnit.Framework;
using OpenCity.Hud;
using OpenCity.Session;
using UnityEngine.UIElements;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane garages (BACKLOG 28, 69): the lock-ups by the start, the rules a car is stored by (a police car never, a full garage
    /// not, a wreck or a chase not), the owned cars kept by a save and put back (bays, street places, the impound, damage), the
    /// street cars put away far off and brought back near, towed when left in a lane or a chase, and the map's two new blips.
    /// </summary>
    public class GarageRulesTests
    {
        static OwnedCars Fresh() => new OwnedCars(GarageHost.Spots.Select(g => new GarageSpec(g.Id, g.Name, g.Bays)));

        static double Flat(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

        [Test]
        public void TwoOrThreeSmallGaragesStandNearTheStart()
        {
            var spawn = PlaySession.Starts[0];
            Assert.That(GarageHost.Spots.Length, Is.InRange(2, 3));
            Assert.AreEqual(GarageHost.Spots.Length, GarageHost.Spots.Select(g => g.Id).Distinct().Count(), "ids are unique");
            foreach (var g in GarageHost.Spots)
            {
                Assert.That(g.Bays, Is.InRange(1, 2), g.Id + " holds one or two cars");
                Assert.Less(Flat(g.X, g.Z, spawn.X, spawn.Z), 70, g.Id + " is near the start");
                foreach (var car in PlaySession.CarSpots)
                    Assert.Greater(Flat(g.X, g.Z, car.X, car.Z), 12, $"{g.Id} is clear of the session's {car.Id}");
            }
            // no two garages overlap (each is at most 2 bays wide and 7.2 m deep)
            for (int i = 0; i < GarageHost.Spots.Length; i++)
                for (int j = i + 1; j < GarageHost.Spots.Length; j++)
                    Assert.Greater(Flat(GarageHost.Spots[i].X, GarageHost.Spots[i].Z, GarageHost.Spots[j].X, GarageHost.Spots[j].Z), 9.0);
        }

        [Test]
        public void TheKerbInFrontOfEachDoorIsKeptFree()
        {
            var circles = GarageHost.ParkingReserved().ToList();
            foreach (var g in GarageHost.Spots)
            {
                // the apron 4 m to 6 m out from the door, along the drive-in heading
                for (double d = 4; d <= 6; d += 1)
                {
                    double x = g.X - Math.Sin(g.Yaw) * d, z = g.Z - Math.Cos(g.Yaw) * d;
                    Assert.IsTrue(circles.Exists(c => Flat(c.x, c.y, x, z) < c.z), FormattableString.Invariant($"{g.Id}: JS ({x:0.0}, {z:0.0}) is kept free of parked cars"));
                }
            }
        }

        [Test]
        public void APoliceCarIsNeverStored()
        {
            var owned = Fresh();
            Assert.AreEqual("They'd find it here", owned.StoreRefusal("seagrape-1", null, new StoreFacts { Police = true }));
            // even a wreck in a chase: the police reason comes first
            Assert.AreEqual(OwnedCars.PoliceRefusal, owned.StoreRefusal("seagrape-1", null, new StoreFacts { Police = true, Wrecked = true, Wanted = true }));
            Assert.AreEqual(OwnedCars.WreckRefusal, owned.StoreRefusal("seagrape-1", null, new StoreFacts { Wrecked = true }));
            Assert.AreEqual(OwnedCars.WantedRefusal, owned.StoreRefusal("seagrape-1", null, new StoreFacts { Wanted = true }));
            Assert.IsNull(owned.StoreRefusal("seagrape-1", null, default));
        }

        [Test]
        public void AGarageHoldsItsBaysAndNoMore()
        {
            var owned = Fresh();
            var place = new SavedPlace(266, 0.16, 266, 0);
            var a = owned.Store("seagrape-1", null, "mote_hatch", "#396c6b", null, place);
            var b = owned.Store("seagrape-1", null, "vireo_coupe", "#aa2222", null, place);
            Assert.AreEqual(1, a.Bay);
            Assert.AreEqual(2, b.Bay);
            Assert.AreEqual(OwnedCars.FullRefusal, owned.StoreRefusal("seagrape-1", null, default), "two bays, two cars");
            Assert.IsNull(owned.StoreRefusal("seagrape-1", a.Id, default), "his own car already in there is never 'full'");
            var c = owned.Store("seagrape-2", null, "halden_suv", "#222222", null, place);
            Assert.AreEqual(OwnedCars.FullRefusal, owned.StoreRefusal("seagrape-2", null, default), "the end garage holds one");
            // driving one out frees its bay
            Assert.IsTrue(owned.Leave(c.Id, new SavedPlace(250, 0, 250, 0)));
            Assert.IsNull(owned.StoreRefusal("seagrape-2", null, default));
        }

        [Test]
        public void ASaveKeepsTheOwnedCarsAndALoadPutsThemBack()
        {
            var owned = Fresh();
            var bay = new SavedPlace(266.2, 0.16, 266.0, 0);
            var stored = owned.Store("seagrape-1", null, "vireo_coupe", "#aa2222",
                new Dictionary<string, double> { [CarDamageRecord.ZonePrefix + "front"] = 0.35, [CarDamageRecord.TyrePrefix + "0"] = 3, [CarDamageRecord.Engine] = 0.2 }, bay);
            var street = owned.Store("cinder-row", null, "mote_hatch", "#396c6b", null, bay);
            owned.Leave(street.Id, new SavedPlace(300.5, 0.1, 240.25, 1.2));
            var towed = owned.Store("seagrape-2", null, "halden_suv", "#ffffff", null, bay);
            owned.Leave(towed.Id, new SavedPlace(290, 0, 250, 0));
            Assert.IsTrue(owned.Towed(towed.Id, new SavedPlace(234.7, 0.16, 119.4, 0)));

            var save = new SaveGame { Health = 100, Cash = 900 };
            save.Cars.Add(new SavedCar { Model = "hatch", Paint = "#000000", Role = SavedCar.LastDriven, Place = new SavedPlace(1, 0, 2, 0) });
            save.Cars.AddRange(owned.ToSaved());
            var back = SaveGame.FromJson(save.ToJson());

            var loaded = Fresh();
            loaded.FromSaved(back.Cars);
            Assert.AreEqual(3, loaded.Cars.Count, "the last-driven car is not his");
            var v = loaded.Find(stored.Id);
            Assert.IsTrue(v.InGarage);
            Assert.AreEqual("seagrape-1", v.Garage);
            Assert.AreEqual(1, v.Bay);
            Assert.AreEqual("vireo_coupe", v.Model);
            Assert.AreEqual("#aa2222", v.Paint);
            Assert.AreEqual(0.35, v.Damage[CarDamageRecord.ZonePrefix + "front"], 1e-9);
            Assert.AreEqual(3, v.Damage[CarDamageRecord.TyrePrefix + "0"], 1e-9);
            var s = loaded.Find(street.Id);
            Assert.IsTrue(s.OnStreet);
            Assert.AreEqual(300.5, s.Place.X, 1e-9);
            Assert.AreEqual(1.2, s.Place.Yaw, 1e-9);
            Assert.IsTrue(loaded.Find(towed.Id).Impounded);
            Assert.AreEqual(1, loaded.Impounded().Count());
            // a new store after the load does not reuse a loaded id
            var next = loaded.Store("seagrape-1", null, "mote_hatch", "#1", null, bay);
            Assert.IsFalse(new[] { stored.Id, street.Id, towed.Id }.Contains(next.Id));
        }

        [Test]
        public void AnOldSaveWithoutOwnedCarsLoadsWithNone()
        {
            // a save from before lane garages: a last-driven car only, with no id, garage, bay or damage in its text
            var old = new SaveGame { Health = 100, Cash = 200 };
            old.Cars.Add(new SavedCar { Model = "mote_hatch", Paint = "#396c6b", Role = SavedCar.LastDriven, Place = new SavedPlace(3, 0, 4, 0) });
            string text = old.ToJson();
            StringAssert.DoesNotContain("garage", text);
            StringAssert.DoesNotContain("damage", text);
            var save = SaveGame.FromJson(text);
            Assert.AreEqual(1, save.Cars.Count);
            var owned = Fresh();
            owned.FromSaved(save.Cars);
            Assert.AreEqual(0, owned.Cars.Count);
        }

        [Test]
        public void StreetCarsComeAndGoWithThePlayerAndATowNeedsAReason()
        {
            var car = new OwnedCar { Id = "car-1", Model = "mote_hatch", Where = CarWhere.Street };
            Assert.IsTrue(OwnedCars.ShouldSpawn(car, 100, live: false));
            Assert.IsFalse(OwnedCars.ShouldSpawn(car, 100, live: true), "already there");
            Assert.IsFalse(OwnedCars.ShouldSpawn(car, 170, live: false), "too far yet");
            Assert.IsTrue(OwnedCars.ShouldDespawn(car, 200, live: true, driven: false));
            Assert.IsFalse(OwnedCars.ShouldDespawn(car, 200, live: true, driven: true), "never the one he drives");
            Assert.IsFalse(OwnedCars.ShouldDespawn(car, 170, live: true, driven: false), "a margin between coming and going");
            Assert.IsFalse(OwnedCars.TowOnDespawn(inTrafficLane: false, leftWhileWanted: false), "parked properly, it waits");
            Assert.IsTrue(OwnedCars.TowOnDespawn(true, false));
            Assert.IsTrue(OwnedCars.TowOnDespawn(false, true));
            car.Where = CarWhere.Impound;
            Assert.IsFalse(OwnedCars.ShouldSpawn(car, 10, false), "an impounded car waits at the lot");
            Assert.AreEqual("$150 to get it back", OwnedCars.FetchRefusal(car, 149));
            Assert.IsNull(OwnedCars.FetchRefusal(car, 150));
            Assert.AreEqual(150, OwnedCars.ImpoundFee);
        }

        [Test]
        public void TheMapShowsGaragesAndOwnedCars()
        {
            Assert.AreEqual("Garage", MapStyle.Name(BlipKind.Garage));
            Assert.AreEqual("Owned car", MapStyle.Name(BlipKind.OwnedCar));
            // not just different: far enough apart to tell at a glance (the first orange garage read as a mission on the map)
            static float Apart(BlipKind a, BlipKind b)
            {
                UnityEngine.Color x = MapStyle.Colour(a), y = MapStyle.Colour(b);
                return UnityEngine.Mathf.Sqrt((x.r - y.r) * (x.r - y.r) + (x.g - y.g) * (x.g - y.g) + (x.b - y.b) * (x.b - y.b));
            }
            foreach (BlipKind k in System.Enum.GetValues(typeof(BlipKind)))
            {
                if (k != BlipKind.Garage) Assert.Greater(Apart(k, BlipKind.Garage), 0.2f, "a garage stands out from " + k);
                if (k != BlipKind.OwnedCar) Assert.Greater(Apart(k, BlipKind.OwnedCar), 0.2f, "an owned car stands out from " + k);
            }
            // the earlier kinds keep their numbers (the HUD tests count on them)
            Assert.AreEqual(14, (int)BlipKind.Crime);
            var rows = new PauseMapView().Query<Label>().ToList().Select(l => l.text).ToList();
            CollectionAssert.Contains(rows, "Garage");
            CollectionAssert.Contains(rows, "Owned car");
        }

        [Test]
        public void ARestoredEngineNeverStartsBurning()
        {
            Assert.Less(GameSystems.Vehicles.CarBurn.FireAt - CarDamageRecord.FireMargin, GameSystems.Vehicles.CarBurn.FireAt);
            Assert.Greater(CarDamageRecord.FireMargin, 0);
        }
    }
}
