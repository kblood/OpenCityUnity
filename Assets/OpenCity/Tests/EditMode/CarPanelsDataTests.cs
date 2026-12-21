using System.Collections.Generic;
using System.Linq;
using GameSystems.Vehicles;
using NUnit.Framework;
using OpenCity.Vehicles;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane doors-passengers (BACKLOG 44, 45): the panels CarEntry json carries for E (tools/vehicles/export-entry.mjs from
    /// vehicle.json) against the imported models, the anchors the player stands at, the seats Shift+F picks and the ways out of a
    /// tipped car as the game's own data and the GameSystems rules give them.
    /// </summary>
    public class CarPanelsDataTests
    {
        static string[] Cars() => CarCatalog.Slice;

        [Test]
        public void EveryCarHasDoorsABonnetARearOpeningAndAFuelFlap([ValueSource(nameof(Cars))] string id)
        {
            var car = CarEntryData.Car(id);
            Assert.IsNotNull(car?.panels, $"{id}: panels (run tools/vehicles/export-entry.mjs)");
            Assert.AreEqual(3, car.dimensionsM?.Length ?? 0, "dimensionsM");
            var kinds = car.panels.Select(p => CarPanelSet.KindOf(p.kind)).ToList();
            Assert.Contains(PanelKind.Door, kinds);
            Assert.Contains(PanelKind.Hood, kinds);
            Assert.Contains(PanelKind.Trunk, kinds);
            Assert.Contains(PanelKind.FuelFlap, kinds);
            foreach (var d in car.doors) Assert.IsTrue(car.panels.Any(p => p.id == d.id && p.node == d.node), $"door {d.id} is a panel");
            var prefab = CarCatalog.Model(id);
            Assert.IsNotNull(prefab, $"Resources/CarModels/{id}");
            var model = Object.Instantiate(prefab);
            try
            {
                foreach (var p in car.panels)
                {
                    Assert.IsNotNull(CarEntry.FindDeep(model.transform, p.node), $"{id}: node {p.node} of {p.id}");
                    Assert.AreEqual(3, p.pivot?.Length ?? 0, $"{p.id} pivot");
                    Assert.AreEqual(3, p.axis?.Length ?? 0, $"{p.id} axis");
                    Assert.Greater(Mathf.Abs(p.openAngle), 0.3f, $"{p.id} openAngle");
                    Assert.Greater(p.openSeconds, 0f, $"{p.id} openSeconds");
                }
            }
            finally { Object.DestroyImmediate(model); }
        }

        /// <summary>The anchors E is offered at stand outside the car's box, beside the panel they open.</summary>
        [Test]
        public void PanelAnchorsStandOutsideTheCar([ValueSource(nameof(Cars))] string id)
        {
            var car = CarEntryData.Car(id);
            var set = CarPanels.Build(id);
            Assert.AreEqual(car.panels.Length, set.Panels.Count);
            float hw = car.dimensionsM[0] * 0.5f, hl = car.dimensionsM[2] * 0.5f;
            foreach (var p in set.Panels)
            {
                Vec3 a = p.Anchor;
                bool outside = System.Math.Abs(a.X) > hw - 0.05 || System.Math.Abs(a.Z) > hl - 0.05;
                Assert.IsTrue(outside, $"{id} {p.Id}: anchor ({a.X:0.00}, {a.Z:0.00}) inside the {hw * 2:0.00} x {hl * 2:0.00} m box");
                switch (p.Type)
                {
                    case PanelKind.Hood: Assert.Greater(a.Z, hl - 0.05, $"{p.Id} ahead of the nose"); break;
                    case PanelKind.Trunk: Assert.Less(a.Z, -hl + 0.05, $"{p.Id} behind the tail"); break;
                    case PanelKind.Door:
                    case PanelKind.FuelFlap:
                        Assert.AreEqual(System.Math.Sign(p.Pivot.X), System.Math.Sign(a.X), $"{p.Id} on its own side"); break;
                }
            }
            // a door's anchor is its seat's entry point
            foreach (var s in car.seats.Where(s => s.id == CarEntry.Driver || s.id == CarEntry.Passenger))
            {
                var p = set.Find(s.door);
                Assert.IsNotNull(p, s.door);
                Assert.AreEqual(s.entry[0], p.Anchor.X, 1e-3, $"{s.door} x");
                Assert.AreEqual(s.entry[2], p.Anchor.Z, 1e-3, $"{s.door} z");
            }
        }

        /// <summary>Shift+F at the driver's door takes the seat behind it; at the passenger's door the passenger seat; never the driver's.
        /// A two-seater has the passenger seat only.</summary>
        [Test]
        public void ShiftFPicksTheNearestSeatButTheDriversOne([ValueSource(nameof(Cars))] string id)
        {
            var car = CarEntryData.Car(id);
            var spots = car.seats.Select(s => new SeatSpot { Id = s.id, Driver = s.id == CarEntry.Driver, Usable = s.HasAnchors && s.entry != null,
                Entry = new Vec3(s.entry[0], s.entry[1], s.entry[2]) }).ToList();
            var order = new List<int>();
            Vec3 At(string seat) { var e = car.Seat(seat).entry; return new Vec3(e[0], e[1], e[2]); }
            if (!car.seats.Any(s => s.role == CarEntry.Rear))
            {
                // a two-seater (BACKLOG 24: the Skarv GT, the Tolvan): at the passenger's door the passenger seat; the driver's door is
                // out of reach of any other seat, and the driver's seat is never offered
                CarSeats.ByDistance(spots, At(CarEntry.Passenger), car.entryRange, true, order);
                Assert.IsNotEmpty(order);
                Assert.AreEqual(CarEntry.Passenger, car.seats[order[0]].id);
                CarSeats.ByDistance(spots, At(CarEntry.Driver), car.entryRange, true, order);
                CollectionAssert.DoesNotContain(order.Select(i => car.seats[i].id).ToList(), CarEntry.Driver);
                return;
            }
            CarSeats.ByDistance(spots, At(CarEntry.Driver), car.entryRange, true, order);
            Assert.IsNotEmpty(order);
            Assert.AreEqual("rear-left", car.seats[order[0]].id, "behind the driver");
            CollectionAssert.DoesNotContain(order.Select(i => car.seats[i].id).ToList(), CarEntry.Driver);
            CarSeats.ByDistance(spots, At(CarEntry.Passenger), car.entryRange, true, order);
            Assert.AreEqual(CarEntry.Passenger, car.seats[order[0]].id);
            CarSeats.ByDistance(spots, At("rear-right"), car.entryRange, true, order);
            Assert.AreEqual("rear-right", car.seats[order[0]].id);
            // someone in it: the next one
            spots[car.seats.ToList().FindIndex(s => s.id == "rear-right")] = new SeatSpot { Id = "rear-right", Usable = true, Taken = true, Entry = At("rear-right") };
            CarSeats.ByDistance(spots, At("rear-right"), car.entryRange, true, order);
            Assert.AreEqual(CarEntry.Passenger, car.seats[order[0]].id);
            // the rear seats sit behind the front ones, on their own sides, through a door of their side
            foreach (var s in car.seats.Where(s => s.role == CarEntry.Rear))
            {
                var front = car.Seat(s.side < 0 ? CarEntry.Driver : CarEntry.Passenger);
                Assert.Less(s.anchors.seat[2], front.anchors.seat[2] - 0.5f, $"{s.id} behind {front.id}");
                Assert.AreEqual(System.Math.Sign(front.anchors.seat[0]), System.Math.Sign(s.anchors.seat[0]), $"{s.id} side");
                var door = car.Door(s.door);
                Assert.IsNotNull(door, $"{s.id}: door {s.door}");
                Assert.AreEqual(System.Math.Sign(front.anchors.hinge[0]), System.Math.Sign(door.pivot[0]), $"{s.id}: its door on its side");
            }
        }

        /// <summary>A car on its right flank (Unity frame: +X is the driver's side): the way out is that side, landing towards the roof.</summary>
        [Test]
        public void ATippedCarIsLeftThroughItsTopSide()
        {
            var car = CarEntryData.Car("halden_suv");
            Vector3 half = new Vector3(car.dimensionsM[0], car.dimensionsM[1], car.dimensionsM[2]) * 0.5f;
            var q = Quaternion.Euler(0f, 30f, 90f);
            Vector3 right = q * Vector3.right, up = q * Vector3.up, fwd = q * Vector3.forward, centre = new Vector3(4f, half.x, -2f);
            Vec3 V(Vector3 v) => new Vec3(v.x, v.y, v.z);
            var ways = CarSeats.Escapes(V(centre), V(right), V(up), V(fwd), V(half), CarSeats.BoxSides);
            Assert.AreEqual(3, ways.Count, "the side it lies on is no way out");
            Assert.AreEqual(1, ways[0].Side, "the +X side faces up");
            Vector3 land = new Vector3((float)ways[0].Landing.X, (float)ways[0].Landing.Y, (float)ways[0].Landing.Z);
            Vector3 roof = Vector3.ProjectOnPlane(up, Vector3.up).normalized;
            Assert.Greater(Vector3.Dot(land - centre, roof), half.y, "dropped off past the roof");
            CollectionAssert.DoesNotContain(ways.Select(w => w.Side).ToList(), 0);
        }
    }
}
