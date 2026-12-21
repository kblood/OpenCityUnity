using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameSystems.PlayerState;
using GameSystems.Shops;
using NUnit.Framework;
using OpenCity.Hud;
using OpenCity.MissionCars;
using OpenCity.Session;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane car-dealer (BACKLOG 69), without a city: Wren Flat Motors' used cars stand on the lot (out of the physics); at the booth
    /// a used Mote is bought for $240 and is his where it stands (an owned car of the garages, one he can get into); a sold stand is
    /// restocked once he is away. A car driven into the sell bay and stopped opens the sell dialog: a stolen one sells at half, his
    /// own in full less its damage, and the sale takes the car and pays; while wanted the dealer neither sells nor buys, and he never
    /// touches a police car. Silent, no window.
    /// </summary>
    public class CarDealerTests
    {
        readonly List<Object> made = new List<Object>();
        GameObject ground, cameraObject;
        CarDealerHost host;
        GarageHost garages;
        Wallet wallet;
        PlayerCar car;
        Vector3 player;
        bool held, wanted;
        int saves;
        readonly HashSet<PlayerCar> police = new HashSet<PlayerCar>();

        [UnitySetUp]
        public IEnumerator Scene()
        {
            Time.captureFramerate = 60;
            OpenCity.Player.EntryClaims.Reset();
            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2000f, 2f, 2000f);
            box.center = new Vector3(0f, 0.16f - 1f, 0f);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            wallet = new Wallet();
            held = wanted = false;
            saves = 0;
            car = null;
            police.Clear();
            player = Engine(CarDealerHost.DoorX, 0.16, CarDealerHost.DoorZ);

            garages = GarageHost.Create(null);
            made.Add(garages.gameObject);
            garages.Wallet = wallet;
            garages.Car = () => car;
            garages.OnFoot = () => car == null;
            garages.Player = () => car != null && car.Model != null ? car.Model.position : player;
            garages.Hold = on => held = on;
            garages.Held = () => held;
            garages.Counter = () => new Vector2(240f, 140f);

            host = CarDealerHost.Create(null);
            made.Add(host.gameObject);
            host.Wallet = wallet;
            host.Car = () => car;
            host.OnFoot = () => car == null;
            host.Player = () => car != null && car.Model != null ? car.Model.position : player;
            host.Wanted = () => wanted;
            host.Police = c => police.Contains(c);
            host.Owns = c => garages.Owns(c);
            host.Adopt = c => garages.Adopt(c);
            host.Gone = c => { if (!garages.Sell(c)) { CarEntry.Unregister(c); Object.Destroy(c.gameObject); } };
            host.Hold = on => held = on;
            host.Held = () => held;
            host.PutPlayer = (at, yaw) => { car = null; player = at; };
            host.Autosave = (note, said) => { saves++; return true; };
            host.Build();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            foreach (var c in Object.FindObjectsByType<PlayerCar>(FindObjectsInactive.Include, FindObjectsSortMode.None)) { CarEntry.Unregister(c); Object.Destroy(c.gameObject); }
            foreach (var o in made) if (o != null) Object.Destroy(o);
            made.Clear();
            car = null;
            foreach (var fx in Object.FindObjectsByType<CarFireEffects>(FindObjectsSortMode.None)) Object.Destroy(fx.gameObject);
            foreach (var a in Object.FindObjectsByType<CarFireAudio>(FindObjectsSortMode.None)) Object.Destroy(a.gameObject);
            Object.Destroy(cameraObject);
            Object.Destroy(ground);
            yield return null;
            yield return null;
        }

        static Vector3 Engine(double x, double y, double z) => new Vector3((float)-x, (float)y, (float)z);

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

        string Where => $"bought {host.Bought}, sales {host.Sales}, refusals {host.Refusals} ('{host.LastRefusal}'), working {host.Working}, showing {host.Showing}, cash {wallet.Cash}, owned {garages.Owned.Cars.Count}";

        /// <summary>The used cars on their stands, settled and out of the physics.</summary>
        IEnumerator Stocked()
        {
            host.Tick();
            yield return Until(() => host.Stands.All(s => s.Car != null && s.Frozen), 4f,
                () => "the lot is stocked: " + string.Join(", ", host.Stands.Select(s => s.Model + " " + (s.Car != null ? s.Frozen ? "frozen" : "settling" : "none"))));
        }

        /// <summary>A car he sits in, stopped in the sell bay, nose to the back of the lot.</summary>
        IEnumerator InTheBay(string model, string paint = "#3355aa")
        {
            var c = PlayerCar.Spawn(model, Engine(CarDealerHost.BayX, 0.26, CarDealerHost.BayZ), Quaternion.identity, null, paint);
            CarEntry.Register(c);
            c.Parked = false;
            car = c;
            yield return Seconds(0.2f);
            Assert.IsTrue(host.InBay(c), "the car stands in the bay");
        }

        [Test]
        public void TheLotPricesTheMoteAt240AndAnUnknownModelAtTheDefault()
        {
            Assert.AreEqual(240, CarDealerHost.ListPrice("mote_hatch"));
            Assert.AreEqual(DealerRules.DefaultPrice, CarDealerHost.ListPrice("some_new_model"));
        }

        [UnityTest]
        public IEnumerator AUsedMoteBoughtIsHisWhereItStandsAndTheStandFillsAgain()
        {
            yield return Stocked();
            Assert.AreEqual(CarCatalog.Slice.Length, host.Stands.Count, "one stand a catalogue model");
            Assert.AreEqual("mote_hatch", host.Stands[0].Model, "the cheapest first");
            foreach (var s in host.Stands)
            {
                Assert.IsFalse(CarEntry.Cars.Contains(s.Car), "a car on display cannot be driven off");
                Assert.IsTrue(s.Car.Rig.Body.isKinematic, "a car on display stands out of the physics");
            }
            var mote = host.Stands[0];
            var body = mote.Car;

            Assert.IsTrue(host.OpenBuy());
            Assert.IsTrue(held, "the dialog takes the controls");
            var row = host.Screen.Dialog.Items.First(r => r.Id == mote.Id);
            Assert.AreEqual(240, row.Price);
            Assert.IsNull(row.Refusal);
            wallet.Restore(300);
            Assert.IsTrue(host.Screen.Select(mote.Id));
            Assert.AreEqual(ShopResult.Confirm, host.Screen.Press("accept"));
            Assert.AreEqual(ShopResult.Bought, host.Screen.Press("accept"), Where);
            yield return null;

            Assert.AreEqual(60, wallet.Cash, "$240 paid");
            Assert.AreEqual(1, host.Bought, Where);
            Assert.AreSame(body, host.LastBoughtCar, "the car on the stand is the one sold");
            Assert.IsTrue(garages.Owns(body), "an owned car of his");
            var owned = garages.Owned.Cars.Single();
            Assert.AreEqual("mote_hatch", owned.Model);
            Assert.AreEqual(mote.Paint, owned.Paint);
            Assert.IsTrue(owned.OnStreet, "on the street, where it stands");
            Assert.AreEqual(mote.X, owned.Place.X, 0.6, "on the stand");
            Assert.AreEqual(mote.Z, owned.Place.Z, 0.6);
            Assert.IsTrue(CarEntry.Cars.Contains(body), "he can get into it");
            Assert.IsFalse(body.Rig.Body.isKinematic, "back in the physics");
            Assert.IsTrue(body.enabled);
            Assert.IsTrue(mote.Sold);
            Assert.IsNull(mote.Car);
            Assert.IsFalse(host.Screen.Open, "the dialog goes, so he can walk to it");
            Assert.IsFalse(held);
            Assert.AreEqual(1, saves, "the game autosaves");
            var hud = new HudModel();
            host.Fill(hud);
            StringAssert.StartsWith("BOUGHT", hud.Report);
            Assert.AreEqual(1, hud.Blips.Count(b => b.Kind == BlipKind.Dealer));

            // sold out until he is away and the stand is clear
            Assert.IsTrue(host.OpenBuy());
            Assert.AreEqual(DealerRules.SoldOut, host.Screen.Dialog.Items.First(r => r.Id == mote.Id).Refusal);
            host.Screen.Hide();
            player = Engine(CarDealerHost.DoorX + 120, 0.16, CarDealerHost.DoorZ);
            host.Tick();
            Assert.IsTrue(mote.Sold, "his car still stands on it");
            body.Place(Engine(CarDealerHost.LotMinX - 25, 0.26, 250), Quaternion.identity);
            yield return Seconds(0.2f);
            host.Tick();
            Assert.IsFalse(mote.Sold, "restocked once he is away and it is clear");
            Assert.AreEqual(1, host.Restocks);
            Assert.IsNotNull(mote.Car, "a new used Mote on the stand");
            Assert.AreNotSame(body, mote.Car);
        }

        [UnityTest]
        public IEnumerator WantedTheDealerNeitherSellsNorBuys()
        {
            yield return Stocked();
            wanted = true;
            wallet.Restore(1000);
            Assert.IsTrue(host.OpenBuy());
            foreach (var r in host.Screen.Dialog.Items.Where(r => !r.Leave)) Assert.AreEqual(DealerRules.WantedRefusal, r.Refusal, r.Id);
            host.Screen.Select(host.Stands[0].Id);
            Assert.AreEqual(ShopResult.Refused, host.Screen.Press("accept"));
            Assert.AreEqual(1000, wallet.Cash);
            Assert.AreEqual(0, host.Bought);
            host.Screen.Hide();
            yield return null;

            yield return InTheBay("vireo_coupe");
            yield return Until(() => host.Screen.Open && host.Showing == CarDealerHost.Kind.Sell, 2f, () => "stopped in the bay, the sell dialog opens: " + Where);
            var sale = host.Screen.Dialog.Items.First(r => r.Id == CarDealerHost.SellId);
            Assert.AreEqual(DealerRules.WantedRefusal, sale.Refusal);
            Assert.IsTrue(sale.Payout);
            Assert.AreEqual(ShopResult.Refused, host.Screen.Press("accept"));
            Assert.AreEqual(1000, wallet.Cash);
            Assert.IsNotNull(car, "the car stays his to drive off");
            Assert.AreEqual(0, host.Sales);
        }

        [UnityTest]
        public IEnumerator AStolenCarSellsAtHalfHisOwnInFullLessDamageAndNoPoliceCar()
        {
            wallet.Restore(0);
            // a stolen coupe: half, scaled by nothing (it is whole)
            yield return InTheBay("vireo_coupe");
            yield return Until(() => host.Screen.Open && host.Showing == CarDealerHost.Kind.Sell, 2f, () => "the sell dialog opens: " + Where);
            var stolen = car;
            var sale = host.Screen.Dialog.Items.First(r => r.Id == CarDealerHost.SellId);
            int expect = DealerRules.SellPrice(CarDealerHost.ListPrice("vireo_coupe"), CarDealerHost.WearOf(stolen), false);
            Assert.AreEqual(expect, sale.Price);
            Assert.AreEqual(165, sale.Price, "560 x 0.6 x 0.5, down to $5");
            StringAssert.Contains(DealerRules.StolenNote, sale.Note);
            Assert.AreEqual(ShopResult.Confirm, host.Screen.Press("accept"));
            Assert.AreEqual(ShopResult.Bought, host.Screen.Press("accept"), Where);
            yield return Until(() => host.Working, 1f, () => "the sale begins: " + Where);
            Assert.IsTrue(held);
            yield return Until(() => !host.Working, 4f, () => "the sale ends: " + Where);
            yield return null;
            Assert.IsFalse(held);
            Assert.AreEqual(165, wallet.Cash);
            Assert.IsTrue(stolen == null, "the car is gone");
            Assert.IsNull(car, "he is out of it");
            Vector2 at = new Vector2(-player.x, player.z);
            Assert.Less(Mathf.Abs(at.y - (float)CarDealerHost.BayZ), 1f, "he stands beside the bay");
            Assert.Less(at.x, (float)(CarDealerHost.BayX - CarDealerHost.BayHalfX), "west of it");
            Assert.IsFalse(host.LastSaleOwned);
            Assert.AreEqual(0, saves, "no autosave for a stolen car");

            // his own Mote, half its health gone: in full, less the wear
            yield return InTheBay("mote_hatch", "#bb7722");
            var mine = car;
            Assert.IsNotNull(garages.Adopt(mine));
            mine.Rig.Damage.Health = 0.5;
            yield return Until(() => host.Screen.Open && host.Showing == CarDealerHost.Kind.Sell, 2f, () => "the sell dialog opens again: " + Where);
            sale = host.Screen.Dialog.Items.First(r => r.Id == CarDealerHost.SellId);
            Assert.AreEqual(DealerRules.SellPrice(240, CarDealerHost.WearOf(mine), true), sale.Price);
            Assert.AreEqual(100, sale.Price, "240 x 0.6 x 0.7 (wear 0.3)");
            StringAssert.Contains(DealerRules.OwnedNote, sale.Note);
            host.Screen.Press("accept");
            host.Screen.Press("accept");
            yield return Until(() => host.Sales == 2 && !host.Working, 4f, () => "the second sale: " + Where);
            Assert.AreEqual(265, wallet.Cash);
            Assert.AreEqual(0, garages.Owned.Cars.Count, "sold: off his list");
            Assert.AreEqual(1, garages.Sold);
            Assert.IsTrue(host.LastSaleOwned);
            Assert.AreEqual(1, saves, "his own car sold: the game autosaves");

            // a police car: never
            yield return InTheBay("halden_suv", "#ffffff");
            police.Add(car);
            yield return Until(() => host.Screen.Open && host.Showing == CarDealerHost.Kind.Sell, 2f, () => "the sell dialog opens for the police car: " + Where);
            sale = host.Screen.Dialog.Items.First(r => r.Id == CarDealerHost.SellId);
            Assert.AreEqual(DealerRules.PoliceRefusal, sale.Refusal);
            Assert.AreEqual(ShopResult.Refused, host.Screen.Press("accept"));
            Assert.AreEqual(265, wallet.Cash);
            // leaving the bay shuts the dialog
            car.Place(Engine(CarDealerHost.BayX, 0.26, CarDealerHost.BayZ - 15), Quaternion.identity);
            yield return Seconds(0.2f);
            Assert.IsFalse(host.Screen.Open, "out of the bay, the dialog goes");
        }
    }
}
