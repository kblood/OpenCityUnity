using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameSystems.Garages;
using GameSystems.PlayerState;
using GameSystems.Saves;
using GameSystems.Vehicles;
using NUnit.Framework;
using OpenCity.Hud;
using OpenCity.MissionCars;
using OpenCity.Player;
using OpenCity.Session;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane garages (BACKLOG 28, 69), without a city: a car driven into a lock-up and stopped is stored (he stands outside, the
    /// door comes down, the car is his with its model, paint and damage); a save of it and a load bring the same car back into its
    /// bay, dented as it was; a stolen police car and a car for a full garage are turned away; a street car far away is put away
    /// and comes back near, towed when it was left in a lane, and fetched from the impound for $150. Silent, no window.
    /// </summary>
    public class GarageTests
    {
        readonly List<Object> made = new List<Object>();
        readonly List<PlayerCar> cars = new List<PlayerCar>();
        GameObject ground, cameraObject;
        GarageHost host;
        Wallet wallet;
        PlayerCar car;
        Vector3 player;
        bool held, wanted, lane;
        string notice;
        readonly HashSet<PlayerCar> police = new HashSet<PlayerCar>();

        static readonly GarageSpot One = GarageHost.Spots.First(g => g.Bays == 1);

        [UnitySetUp]
        public IEnumerator Scene()
        {
            Time.captureFramerate = 60;
            EntryClaims.Reset();
            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2000f, 2f, 2000f);
            box.center = new Vector3(0f, 0.16f - 1f, 0f);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            wallet = new Wallet();
            held = wanted = lane = false;
            notice = null;
            police.Clear();
            player = Engine(One.X, 0.16, One.Z - 20);
            host = NewHost();
            yield return null;
        }

        GarageHost NewHost()
        {
            var h = GarageHost.Create(null);
            made.Add(h.gameObject);
            h.Wallet = wallet;
            h.Car = () => car;
            h.OnFoot = () => car == null;
            h.Player = () => car != null && car.Model != null ? car.Model.position : player;
            h.Wanted = () => wanted;
            h.Police = c => police.Contains(c);
            h.Hold = on => held = on;
            h.Held = () => held;
            h.PutPlayer = (at, yaw) => { car = null; player = at; };
            h.Added = c => { if (!cars.Contains(c)) cars.Add(c); };
            h.Removed = c => cars.Remove(c);
            h.Notice = (text, bad) => notice = text;
            h.InLane = (x, z) => lane;
            h.Counter = () => new Vector2(240f, 230f);
            h.Build();
            return h;
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            foreach (var c in Object.FindObjectsByType<PlayerCar>(FindObjectsSortMode.None)) { CarEntry.Unregister(c); Object.Destroy(c.gameObject); }
            foreach (var o in made) if (o != null) Object.Destroy(o);
            made.Clear();
            cars.Clear();
            car = null;
            foreach (var fx in Object.FindObjectsByType<CarFireEffects>(FindObjectsSortMode.None)) Object.Destroy(fx.gameObject);
            foreach (var a in Object.FindObjectsByType<CarFireAudio>(FindObjectsSortMode.None)) Object.Destroy(a.gameObject);
            Object.Destroy(cameraObject);
            Object.Destroy(ground);
            yield return null;
            yield return null;
        }

        static Vector3 Engine(double x, double y, double z) => new Vector3((float)-x, (float)y, (float)z);

        GarageBuilding Door(GarageSpot g) => host.Building(g.Id);

        /// <summary>A car he sits in, in front of a garage's door, facing in.</summary>
        IEnumerator Drive(GarageSpot g, string id = "mote_hatch", string paint = "#aa2222")
        {
            var b = Door(g);
            var c = PlayerCar.Spawn(id, b.transform.TransformPoint(new Vector3(0f, 0.1f, -6f)), b.transform.rotation, null, paint);
            CarEntry.Register(c);
            c.Parked = false;
            cars.Add(c);
            car = c;
            yield return Seconds(0.3f);
            Assert.IsNull(host.Inside(c), "the car waits outside");
        }

        /// <summary>The car rolls in through the door (moved, as the stop is what counts) and stands still.</summary>
        IEnumerator RollIn(GarageSpot g, int bayHint = 1)
        {
            var b = Door(g);
            yield return Until(() => b.Open > 0.99f, 3f, () => $"the door rolls up as he comes near (open {b.Open:0.00})");
            float inner = b.Bays * GarageBuilding.BayWidth;
            car.Place(b.transform.TransformPoint(new Vector3(-inner / 2f + (bayHint - 0.5f) * GarageBuilding.BayWidth, 0.1f, 3.6f)), b.transform.rotation);
            yield return Seconds(0.2f);
            Assert.AreEqual(g.Id, host.Inside(car), "the car is inside");
        }

        static void Silent()
        {
            foreach (var s in Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None)) s.mute = true;
        }

        static IEnumerator Seconds(float s)
        {
            for (int i = Mathf.CeilToInt(s * 60f); i > 0; i--) { Silent(); yield return null; }
        }

        static IEnumerator Until(Func<bool> done, float seconds, Func<string> what)
        {
            for (int i = Mathf.CeilToInt(seconds * 60f); i > 0 && !done(); i--) { Silent(); yield return null; }
            Assert.IsTrue(done(), what());
        }

        string Where => $"stores {host.Stores}, refusals {host.Refusals} ('{host.LastRefusal}'), working {host.Working}, owned {host.Owned.Cars.Count}, notice '{notice}'";

        [UnityTest]
        public IEnumerator DrivingInStoresTheCarAndTheDoorComesDown()
        {
            yield return Drive(One);
            var damaged = car;
            damaged.Rig.Damage.Zones[(int)DamageZone.Front] = 0.4;
            damaged.Tyres.Spiked(1);
            yield return RollIn(One);
            yield return Until(() => host.Working, 2f, () => "stopped inside, the store begins: " + Where);
            Assert.IsTrue(held, "the controls are his again only after the door is down");
            yield return Until(() => !host.Working, 6f, () => "the store ends: " + Where);
            Assert.IsFalse(held);
            Assert.AreEqual(1, host.Stores, Where);
            Assert.IsNull(car, "he is out of the car");
            var b = Door(One);
            Assert.AreEqual(0f, b.Open, 1e-3, "the door is down");
            Vector3 local = b.transform.InverseTransformPoint(player);
            Assert.Less(local.z, -3f, "he stands outside the door");
            var owned = host.Owned.Cars.Single();
            Assert.IsTrue(owned.InGarage);
            Assert.AreEqual(One.Id, owned.Garage);
            Assert.AreEqual("mote_hatch", owned.Model);
            Assert.AreEqual("#aa2222", owned.Paint);
            Assert.AreEqual(0.4, owned.Damage[CarDamageRecord.ZonePrefix + "front"], 1e-3);
            Assert.IsTrue(owned.Damage.ContainsKey(CarDamageRecord.TyrePrefix + "1"), "the burst tyre is kept");
            Assert.IsTrue(host.Owns(damaged));
            // standing in front of it, the door stays down; walking right up to it, it rolls up
            yield return Seconds(0.5f);
            Assert.AreEqual(0f, b.Open, 1e-3, "the door stays down while he stands back");
        }

        [UnityTest]
        public IEnumerator ASaveAndALoadBringTheStoredCarBack()
        {
            yield return Drive(One, "vireo_coupe", "#2255cc");
            car.Rig.Damage.Zones[(int)DamageZone.Left] = 0.3;
            yield return RollIn(One);
            yield return Until(() => host.Stores == 1 && !host.Working, 8f, () => "stored: " + Where);
            var first = host.Owned.Cars.Single();
            var save = new SaveGame { Health = 100, Cash = wallet.Cash };
            save.Cars.AddRange(host.Saved());
            string text = save.ToJson();

            // the quickload: his cars here put away, the save's brought back where the player stands
            var loaded = SaveGame.FromJson(text);
            host.Restore(loaded.Cars);
            yield return null;
            Assert.AreEqual(0, cars.Count, "the old body is put away");
            player = Engine(One.X, 0.16, One.Z - 5);
            host.Settle();
            var back = host.Live(first.Id);
            Assert.IsNotNull(back, "the stored car is back: " + Where);
            Assert.AreEqual("vireo_coupe", back.Data.Id);
            Assert.AreEqual("#2255cc", back.Paint);
            Assert.AreEqual(One.Id, host.Inside(back), "in its garage");
            Assert.AreEqual(0.3, back.Rig.Damage.Zones[(int)DamageZone.Left], 1e-3, "dented as it was");
            Assert.AreEqual(1, cars.Count);
        }

        [UnityTest]
        public IEnumerator AStolenPoliceCarIsTurnedAway()
        {
            yield return Drive(One);
            police.Add(car);
            yield return RollIn(One);
            yield return Until(() => host.Refusals > 0, 2f, () => "refused: " + Where);
            Assert.AreEqual("They'd find it here", notice);
            Assert.AreEqual(0, host.Owned.Cars.Count);
            Assert.IsFalse(host.Working);
            Assert.IsNotNull(car, "he stays in it");
        }

        [UnityTest]
        public IEnumerator AFullGarageTakesNoMore()
        {
            host.Owned.Store(One.Id, null, "halden_suv", "#ffffff", null, host.PlaceOf(host.BayPoint(One.Id, 1), Door(One).transform.forward));
            yield return Drive(One);
            yield return RollIn(One);
            yield return Until(() => host.Refusals > 0, 2f, () => "refused: " + Where);
            Assert.AreEqual(OwnedCars.FullRefusal, notice);
            Assert.AreEqual(1, host.Owned.Cars.Count);
        }

        [UnityTest]
        public IEnumerator AStreetCarComesBackNearAndATowedOneIsFetchedForAFee()
        {
            var spot = new SavedPlace(One.X + 30, 0.16, One.Z - 30, 0);
            var parked = host.Owned.Store(One.Id, null, "mote_hatch", "#00aa00", null, spot);
            host.Owned.Leave(parked.Id, spot);
            player = Engine(spot.X + 400, 0.16, spot.Z);
            host.Tick();
            Assert.IsNull(host.Live(parked.Id), "far away, it waits unseen");
            player = Engine(spot.X + 20, 0.16, spot.Z);
            host.Tick();
            var body = host.Live(parked.Id);
            Assert.IsNotNull(body, "near again, it is back");
            Vector3 p = body.Model.position;
            Assert.Less(new Vector2(-p.x - (float)spot.X, p.z - (float)spot.Z).magnitude, 0.5f, "where he left it");
            var hud = new HudModel();
            host.Fill(hud);
            Assert.AreEqual(1, hud.Blips.Count(x => x.Kind == BlipKind.OwnedCar), "his street car is on the map");
            Assert.AreEqual(GarageHost.Spots.Length, hud.Blips.Count(x => x.Kind == BlipKind.Garage), "and every garage");
            Assert.AreEqual(1, hud.Blips.Count(x => x.Kind == BlipKind.Garage && !x.Local), "the nearest garage shows from afar");

            // left in a traffic lane: put away far off, it is towed
            lane = true;
            player = Engine(spot.X + 400, 0.16, spot.Z);
            host.Tick();
            yield return null;
            Assert.IsTrue(host.Owned.Find(parked.Id).Impounded, "towed");
            Assert.AreEqual(0, cars.Count);

            // the impound: $150, into a free garage bay
            wallet.Restore(100);
            player = Engine(240, 0.16, 230);
            Assert.IsFalse(host.Fetch(), "not enough cash");
            Assert.AreEqual("$150 to get it back", notice);
            wallet.Restore(400);
            Assert.IsTrue(host.Fetch(), Where);
            Assert.AreEqual(250, wallet.Cash);
            var fetched = host.Owned.Find(parked.Id);
            Assert.IsTrue(fetched.InGarage, "delivered into a garage");
        }

        /// <summary>Lane car-dealer: E at the counter opens the impound's dialog; "Pick it up here" leaves the car on the station's lot,
        /// standing there at once; with no lot the row says why.</summary>
        [UnityTest]
        public IEnumerator TheImpoundDialogLeavesTheCarOnTheStationLot()
        {
            var lot = new SavedPlace(262, 0.16, 236, Math.PI);
            host.StationLot = () => lot;
            bool press = false;
            host.Pressed = () => press;
            var spot = new SavedPlace(One.X + 30, 0.16, One.Z - 30, 0);
            var parked = host.Owned.Store(One.Id, null, "mote_hatch", "#00aa00", null, spot);
            host.Owned.Leave(parked.Id, spot);
            Assert.IsTrue(host.Owned.Towed(parked.Id, new SavedPlace(240, 0.16, 230, 0)));
            wallet.Restore(400);
            player = Engine(240, 0.16, 230);
            yield return null;
            StringAssert.Contains("Impound", host.PromptNow);
            press = true;
            yield return null;
            press = false;
            yield return null;
            Assert.IsTrue(host.Screen.Open, "E at the counter opens the impound's dialog");
            Assert.IsTrue(host.Busy);
            Assert.IsTrue(held, "the dialog takes the controls");
            var rows = host.Screen.Dialog.Items;
            var deliver = rows.First(r => r.Id == GarageHost.DeliverId);
            var here = rows.First(r => r.Id == GarageHost.LotId);
            Assert.AreEqual(OwnedCars.ImpoundFee, deliver.Price);
            Assert.AreEqual(OwnedCars.ImpoundFee, here.Price);
            Assert.IsNull(deliver.Refusal);
            Assert.IsNull(here.Refusal);
            Assert.IsTrue(host.Screen.Select(GarageHost.LotId));
            Assert.AreEqual(GameSystems.Shops.ShopResult.Confirm, host.Screen.Press("accept"));
            Assert.AreEqual(GameSystems.Shops.ShopResult.Bought, host.Screen.Press("accept"), Where);
            yield return null;
            Assert.IsFalse(host.Screen.Open, "done: the dialog goes");
            Assert.IsFalse(held);
            Assert.AreEqual(250, wallet.Cash);
            Assert.AreEqual(GarageHost.LotId, host.LastFetchTo);
            var waiting = host.Owned.Find(parked.Id);
            Assert.IsTrue(waiting.OnStreet, "on the station's lot, not in a garage");
            Assert.AreEqual(lot.X, waiting.Place.X, 1e-6);
            Assert.AreEqual(lot.Z, waiting.Place.Z, 1e-6);
            var body = host.Live(parked.Id);
            Assert.IsNotNull(body, "it stands there now");
            Vector3 p = body.Model.position;
            Assert.Less(new Vector2(-p.x - (float)lot.X, p.z - (float)lot.Z).magnitude, 0.5f);

            // no lot: the row says why, a garage bay still takes it
            host.StationLot = null;
            var rows2 = host.ImpoundRows().ToList();
            Assert.AreEqual(GarageHost.NoLotRefusal, rows2.First(r => r.Id == GarageHost.LotId).Refusal);
            Assert.IsNull(rows2.First(r => r.Id == GarageHost.DeliverId).Refusal);
        }
    }
}
