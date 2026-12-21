using System;
using System.Linq;
using GameSystems.Shops;
using NUnit.Framework;
using OpenCity.Hud;
using OpenCity.Session;
using OpenCity.Vehicles;
using UnityEngine.UIElements;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane car-dealer (BACKLOG 69): Wren Flat Motors' prices and refusals, where the lot and the station's impound lot lie, and the
    /// map's new blips (the lot, cash on the ground).
    /// </summary>
    public class CarDealerRulesTests
    {
        [Test]
        public void EveryCatalogueCarHasAUsedPriceAndTheMoteIs240()
        {
            Assert.AreEqual(240, CarDealerHost.ListPrice("mote_hatch"));
            foreach (var id in CarCatalog.Slice)
            {
                Assert.IsTrue(CarDealerHost.Prices.ContainsKey(id), id + " is listed");
                Assert.Greater(CarDealerHost.ListPrice(id), 0);
            }
            Assert.Less(CarDealerHost.ListPrice("mote_hatch"), CarDealerHost.ListPrice("vireo_coupe"), "the hatch is the cheapest");
            Assert.Less(CarDealerHost.ListPrice("vireo_coupe"), CarDealerHost.ListPrice("halden_suv"));
            Assert.AreEqual(DealerRules.DefaultPrice, CarDealerHost.ListPrice("a_model_from_a_later_lane"));
            Assert.GreaterOrEqual(CarDealerHost.StandX.Length, CarCatalog.Slice.Length, "a stand for every catalogue car");
        }

        [Test]
        public void AStolenCarSellsForHalfAndNothingSellsForMoreThanItCosts()
        {
            foreach (var id in CarCatalog.Slice)
            {
                int list = CarDealerHost.ListPrice(id);
                int own = DealerRules.SellPrice(list, 0, true), stolen = DealerRules.SellPrice(list, 0, false);
                Assert.Less(own, list, id + ": bought back for less than it sells for");
                Assert.LessOrEqual(stolen, own / 2 + DealerRules.Rounding, id + ": no papers, half");
                Assert.Greater(stolen, 0);
                Assert.Less(DealerRules.SellPrice(list, 0.8, true), own, id + ": a wreck of it is worth less");
            }
            Assert.AreEqual(140, DealerRules.SellPrice(240, 0, true), "the used Mote bought back");
            Assert.AreEqual(70, DealerRules.SellPrice(240, 0, false), "a stolen Mote");
        }

        [Test]
        public void TheDealerTurnsAwayPoliceCarsScrapAndWantedMen()
        {
            Assert.AreEqual(DealerRules.PoliceRefusal, DealerRules.SaleRefusal(new SaleFacts { Police = true, Wanted = true }));
            Assert.AreEqual(DealerRules.WreckRefusal, DealerRules.SaleRefusal(new SaleFacts { Wrecked = true, Wanted = true }));
            Assert.AreEqual(DealerRules.WantedRefusal, DealerRules.SaleRefusal(new SaleFacts { Wanted = true, Owned = true }));
            Assert.IsNull(DealerRules.SaleRefusal(new SaleFacts { Owned = false }), "a stolen car is fine");
            Assert.AreEqual(DealerRules.WantedRefusal, DealerRules.BuyRefusal(true, true));
            Assert.AreEqual(DealerRules.SoldOut, DealerRules.BuyRefusal(false, false));
            var row = DealerRules.SaleRow(CarDealerHost.SellId, "Sell the Mote", 240, new SaleFacts { Police = true });
            Assert.IsTrue(row.Payout);
            Assert.AreEqual(0, row.Price);
            Assert.AreEqual(DealerRules.PoliceRefusal, row.Refusal);
        }

        [Test]
        public void TheLotLiesOnTheForecourtByTheStartClearOfTheGarages()
        {
            var start = PlaySession.Starts[0];
            double cx = (CarDealerHost.LotMinX + CarDealerHost.LotMaxX) / 2, cz = (CarDealerHost.LotMinZ + CarDealerHost.LotMaxZ) / 2;
            Assert.Less(Math.Sqrt((cx - start.X) * (cx - start.X) + (cz - start.Z) * (cz - start.Z)), 120, "near the start");
            foreach (var g in GarageHost.Spots)
                Assert.IsFalse(g.X > CarDealerHost.LotMinX - 4 && g.X < CarDealerHost.LotMaxX + 4 && g.Z > CarDealerHost.LotMinZ - 4 && g.Z < CarDealerHost.LotMaxZ, g.Id + " stays clear of the lot");
            Assert.IsTrue(CarDealerHost.BayX - CarDealerHost.BayHalfX > CarDealerHost.LotMinX && CarDealerHost.BayX + CarDealerHost.BayHalfX < CarDealerHost.LotMaxX, "the bay on the lot");
            Assert.Less(CarDealerHost.BayZ + CarDealerHost.BayHalfZ, CarDealerHost.StandZ - 2.5, "the bay in front of the stands");
            foreach (double x in CarDealerHost.StandX)
                Assert.Greater(x - 1.1, CarDealerHost.BoothX + CarDealerHost.BoothWidth / 2, "a car drives off its stand past the booth");
            Assert.IsTrue(CarDealerHost.ParkingReserved().Any(), "the kerb in front of the bay is kept free");
        }

        [Test]
        public void AFetchedCarWaitsBesideTheStationFacingTheStreet()
        {
            var st = PoliceStation.Current;
            var lot = PlaySession.StationLotOf(st);
            Assert.AreEqual(st.Yaw, lot.Yaw, 1e-9, "nose to the street, like the door");
            if (st.Body.Width > 0)
            {
                bool inside = lot.X > st.Body.MinX - 2 && lot.X < st.Body.MaxX + 2 && lot.Z > st.Body.MinZ - 2 && lot.Z < st.Body.MaxZ + 2;
                Assert.IsFalse(inside, "beside the building, not in it");
            }
            double d = Math.Sqrt((lot.X - st.X) * (lot.X - st.X) + (lot.Z - st.Z) * (lot.Z - st.Z));
            Assert.Less(d, 60, "a short walk from the counter");
            Assert.Greater(d, 10);
        }

        [Test]
        public void TheMapShowsTheLotAndCashOnTheGround()
        {
            Assert.AreEqual("Car lot", MapStyle.Name(BlipKind.Dealer));
            Assert.AreEqual("Cash", MapStyle.Name(BlipKind.Cash));
            Assert.IsTrue(MapStyle.Round(BlipKind.Dealer));
            Assert.IsTrue(MapStyle.Round(BlipKind.Cash));
            Assert.Less(MapStyle.Scale(BlipKind.Cash), 1f, "cash is a small dot");
            Assert.AreEqual(1f, MapStyle.Scale(BlipKind.Dealer));
            static float Apart(BlipKind a, BlipKind b)
            {
                UnityEngine.Color x = MapStyle.Colour(a), y = MapStyle.Colour(b);
                return UnityEngine.Mathf.Sqrt((x.r - y.r) * (x.r - y.r) + (x.g - y.g) * (x.g - y.g) + (x.b - y.b) * (x.b - y.b));
            }
            foreach (BlipKind k in Enum.GetValues(typeof(BlipKind)))
            {
                if (k != BlipKind.Dealer) Assert.Greater(Apart(k, BlipKind.Dealer), 0.2f, "the lot stands out from " + k);
                if (k != BlipKind.Cash) Assert.Greater(Apart(k, BlipKind.Cash), 0.2f, "cash stands out from " + k);
            }
            var rows = new PauseMapView().Query<Label>().ToList().Select(l => l.text).ToList();
            CollectionAssert.Contains(rows, "Car lot");
            CollectionAssert.Contains(rows, "Cash");
        }
    }
}
