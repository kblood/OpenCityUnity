using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using GameSystems.Parking;
using GameSystems.Wanted;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Session;
using OpenCity.Vehicles;
using OpenCity.Wanted;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Parked cars (BACKLOG 30) and locked cars (BACKLOG 18) on flat ground: no parked car stands in a junction or on a crossing
    /// (the slot file and the cars actually drawn), the pool round the player stays at its tier's bounds on HIGH and MINIMAL while he
    /// walks across town, breaking into a locked car with an alarm takes the window out, sets off the alarm (lamps and horn) and is
    /// reported to the wanted level by the people who see it, and an unlocked parked car opens as any other. Game time (60 frames a
    /// second captured), no sound (the automation mute), no window.
    /// </summary>
    public class ParkedCarsTests
    {
        GameObject ground, cameraObject, walker, player, wanted, host;
        readonly List<PlayerCar> taken = new List<PlayerCar>();
        ParkedCars parked;
        PlayerMotor motor;
        CarEntry entry;
        CarBreakIn breakIn;
        CrimeReporter crime;
        People people;
        readonly List<string> reported = new List<string>();

        /// <summary>Stand-in witnesses: people standing where the test puts them (as in <see cref="WantedTests"/>).</summary>
        sealed class People : CrimeReporter.IWitnesses
        {
            public readonly List<CrimeReporter.Candidate> All = new List<CrimeReporter.Candidate>();
            public int Calls;

            public void Add(string id, Vector3 feet) => All.Add(new CrimeReporter.Candidate { Id = id, Feet = feet });

            public void Near(Vector3 at, float radius, List<CrimeReporter.Candidate> into)
            {
                foreach (var c in All) if (Vector3.Distance(c.Feet, at) <= radius) into.Add(c);
            }

            public bool Valid(CrimeReporter.Candidate who) => true;
            public void Calling(CrimeReporter.Candidate who, Vector3 crime, CallTimeline call, bool phone, bool gunOut) => Calls++;

            public bool Where(CrimeReporter.Candidate who, out Vector3 feet)
            {
                feet = who.Feet;
                return true;
            }

            public void Stopped(CrimeReporter.Candidate who, Vector3 from, CallStop why, bool cower) { }

            public bool Victim(string victim, Vector3 at, out CrimeReporter.Candidate who)
            {
                who = default;
                return false;
            }
        }

        [UnitySetUp]
        public IEnumerator Scene()
        {
            Time.captureFramerate = 60;
            EntryClaims.Reset();
            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(1400f, 2f, 1400f);
            box.center = new Vector3(0f, -1f, 0f);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            if (player != null) Object.Destroy(player);
            if (host != null) Object.Destroy(host); // drops the real cars still on their slots
            foreach (var car in taken)
            {
                if (car == null) continue;
                CarEntry.Unregister(car);
                Object.Destroy(car.gameObject);
            }
            taken.Clear();
            reported.Clear();
            if (walker != null) Object.Destroy(walker);
            if (wanted != null) Object.Destroy(wanted);
            Object.Destroy(cameraObject);
            Object.Destroy(ground);
            yield return null;
            yield return null;
            Assert.IsNull(EntryClaims.Engaged, "nothing holds the entry claim");
        }

        static void Line(FormattableString s) => TestContext.WriteLine(s.ToString(CultureInfo.InvariantCulture));

        static IEnumerator Seconds(float s)
        {
            for (int i = Mathf.CeilToInt(s * 60f); i > 0; i--) yield return null;
        }

        static IEnumerator Until(Func<bool> done, float seconds, Func<string> what)
        {
            for (int i = Mathf.CeilToInt(seconds * 60f); i > 0 && !done(); i--) yield return null;
            Assert.IsTrue(done(), what());
        }

        static Vector3 Engine(double jsX, double jsZ) => new Vector3((float)-jsX, 0f, (float)jsZ);

        static List<double[]> Zones(ParkedCars.SlotFile file)
        {
            var zones = new List<double[]>();
            foreach (var set in new[] { file.junctions, file.crossings })
                foreach (var z in set)
                {
                    var poly = new double[z.poly.Length];
                    for (int i = 0; i < poly.Length; i++) poly[i] = z.poly[i];
                    zones.Add(poly);
                }
            return zones;
        }

        /// <summary>The zone <paramref name="footprint"/> touches, or -1.</summary>
        static int Touches(double[] footprint, List<double[]> zones)
        {
            double cx = (footprint[0] + footprint[4]) / 2, cz = (footprint[1] + footprint[5]) / 2;
            for (int i = 0; i < zones.Count; i++)
            {
                var p = zones[i];
                double near = double.MaxValue;
                for (int k = 0; k < p.Length; k += 2) near = Math.Min(near, (p[k] - cx) * (p[k] - cx) + (p[k + 1] - cz) * (p[k + 1] - cz));
                if (near > 60 * 60) continue; // no junction or crossing is 60 m across
                if (SlotGeometry.Overlaps(footprint, p)) return i;
            }
            return -1;
        }

        /// <summary>The junctions with the most slots round them (the busiest corners), as JS points.</summary>
        static List<Vector2> BusyCorners(ParkedCars.SlotFile file, int count)
        {
            var slots = ParkedCars.SlotsOf(file);
            var corners = new List<(int n, Vector2 at)>();
            foreach (var j in file.junctions)
            {
                double x = 0, z = 0;
                for (int k = 0; k < j.poly.Length; k += 2) { x += j.poly[k]; z += j.poly[k + 1]; }
                x /= j.poly.Length / 2; z /= j.poly.Length / 2;
                int n = 0;
                foreach (var s in slots) if ((s.X - x) * (s.X - x) + (s.Z - z) * (s.Z - z) < 40 * 40) n++;
                corners.Add((n, new Vector2((float)x, (float)z)));
            }
            corners.Sort((a, b) => b.n.CompareTo(a.n));
            var list = new List<Vector2>();
            for (int i = 0; i < count && i < corners.Count; i++) list.Add(corners[i].at);
            return list;
        }

        ParkedCars Host(string tier, Transform who, ParkedCars.SlotFile file = null)
        {
            host = new GameObject("Parked");
            parked = host.AddComponent<ParkedCars>();
            parked.Player = who;
            Assert.IsTrue(parked.Begin(tier, file), "the slot file is in Resources");
            return parked;
        }

        /// <summary>Walks a stand-in player (a bare transform) from corner to corner in 4 m steps, stepping the stream each step.</summary>
        IEnumerator Walk(List<Vector2> corners, Action each)
        {
            for (int c = 1; c < corners.Count; c++)
            {
                Vector2 a = corners[c - 1], b = corners[c];
                int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 4f));
                for (int i = 0; i <= steps; i++)
                {
                    Vector2 p = Vector2.Lerp(a, b, i / (float)steps);
                    walker.transform.position = Engine(p.x, p.y) + Vector3.up * 0.02f;
                    parked.Step();
                    each();
                    yield return null;
                }
                for (int i = 0; i < 6; i++) { parked.Step(); each(); yield return null; } // a pause at the corner: the reals come in
            }
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator NoParkedCarInAJunctionOrOnACrossing()
        {
            var file = ParkedCars.Load();
            Assert.IsNotNull(file, "parking-slots.json is in Resources");
            var zones = Zones(file);
            Assert.That(zones.Count, Is.GreaterThan(100), "the junctions and crossings came with the slots");
            var slots = ParkedCars.SlotsOf(file);
            Assert.AreEqual(file.kerb + file.driveway + file.lot, slots.Count);
            int bad = 0;
            foreach (var s in slots)
            {
                int z = Touches(SlotGeometry.Footprint(s.X, s.Z, s.Yaw, file.car[0], file.car[1]), zones);
                if (z < 0) continue;
                if (bad++ < 5) Line($"slot {s.Id} ({s.Kind}) at {s.X:0.0},{s.Z:0.0} touches zone {z}");
            }
            Assert.AreEqual(0, bad, "slots in a junction or on a crossing");

            // the cars actually drawn (the scatter on top) round the busiest corners
            walker = new GameObject("Walker");
            Host("HIGH", walker.transform, file);
            int seen = 0;
            double widest = 0;
            var drawn = new HashSet<int>();
            void Check()
            {
                foreach (var v in parked.Views)
                {
                    if (!drawn.Add(v.slot)) continue;
                    var fp = SlotGeometry.Footprint(-v.at.x, v.at.z, v.yaw, file.car[0], file.car[1]);
                    int z = Touches(fp, zones);
                    Assert.Less(z, 0, FormattableString.Invariant($"the car on slot {v.slot} at {-v.at.x:0.0},{v.at.z:0.0} stands in zone {z}"));
                    // a kerb car keeps off the lane: its side toward the traffic within KerbReach of the strip's centreline
                    var s = parked.Stream.Grid.Slots[v.slot];
                    if (s.Kind == SlotKind.Kerb && parked.Stream.OccupantAt(v.slot) is Occupant occ)
                    {
                        double out_ = (-v.at.x - s.X) * Math.Cos(s.Yaw) - (v.at.z - s.Z) * Math.Sin(s.Yaw) + ParkedCars.HalfWidth(parked.ModelAt(v.slot));
                        Assert.LessOrEqual(out_, ParkedCars.KerbReach + 0.05, FormattableString.Invariant($"the {OpenCity.Traffic.CarCatalog.Models[parked.ModelAt(v.slot)]} car on kerb slot {v.slot} reaches {out_:0.00} m toward the lane"));
                        widest = Math.Max(widest, out_);
                    }
                    seen++;
                }
                foreach (var car in parked.RealCars)
                {
                    Vector3 p = car.Model.position;
                    float yaw = car.Model.eulerAngles.y * Mathf.Deg2Rad;
                    // engine yaw y° about up turns the engine forward (sin, cos); the JS frame mirrors x
                    var fp = SlotGeometry.Footprint(-p.x, p.z, -yaw, file.car[0], file.car[1]);
                    Assert.Less(Touches(fp, zones), 0, FormattableString.Invariant($"the real car {car.name} at {-p.x:0.0},{p.z:0.0} stands in a zone"));
                }
            }
            yield return Walk(BusyCorners(file, 6), Check);
            Line($"{seen} drawn cars checked against {zones.Count} zones, {parked.Promotions} promoted; the kerb cars reach {widest:0.00} m toward the lane at most");
            Assert.That(seen, Is.GreaterThan(100), "the walk drew parked cars");
            Assert.That(parked.Promotions, Is.GreaterThan(0), "the walker on foot got real cars");
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator ThePoolStaysBounded([Values("HIGH", "MINIMAL")] string tierName)
        {
            walker = new GameObject("Walker");
            var file = ParkedCars.Load();
            Host(tierName, walker.transform, file);
            var tier = ParkingTier.For(tierName);
            int cars0 = CarEntry.Cars.Count, mostCars = 0;
            yield return Walk(BusyCorners(file, 6), () =>
            {
                Assert.LessOrEqual(parked.ViewCount, tier.MaxViews, "drawn cars over the tier's cap");
                Assert.LessOrEqual(parked.RealCount, tier.MaxReal, "real cars over the tier's cap");
                Assert.LessOrEqual(parked.ViewCount + parked.PooledViews, tier.MaxViews, "view objects made past the cap: the pool leaks");
                mostCars = Mathf.Max(mostCars, CarEntry.Cars.Count - cars0);
            });
            yield return null; // the demoted cars' Destroy lands
            Line($"{tierName}: peak {parked.PeakViews} drawn (cap {tier.MaxViews}), peak {parked.PeakReal} real (cap {tier.MaxReal}), {parked.PeakObjects} view objects, {parked.Promotions} promotions, now {parked.ViewCount} drawn + {parked.PooledViews} pooled");
            Assert.That(parked.PeakViews, Is.GreaterThan(tier.MaxViews / 2), "the walk went through busy streets");
            Assert.LessOrEqual(parked.PeakObjects, tier.MaxViews);
            Assert.That(parked.Promotions, Is.GreaterThan(parked.PeakReal), "real cars came and went");
            Assert.LessOrEqual(mostCars, tier.MaxReal, "the enterable cars stay at the tier's few");
            Assert.LessOrEqual(CarEntry.Cars.Count - cars0, tier.MaxReal);

            // driving: no new real cars, nothing changes in view
            parked.OnFoot = () => false;
            int promoted = parked.Promotions;
            var corners = BusyCorners(file, 8);
            yield return Walk(new List<Vector2> { corners[6], corners[7] }, () => { });
            Assert.AreEqual(promoted, parked.Promotions, "no real cars promoted while driving");
        }

        // ---- the break-in ------------------------------------------------------------------------------------------------------------

        /// <summary>Eight kerb slots in a row along JS z = 0 (heading east), downtown.</summary>
        static ParkedCars.SlotFile Kerb()
        {
            var slots = new List<float>();
            for (int i = 0; i < 8; i++) slots.AddRange(new[] { -21f + 6f * i, 0f, Mathf.PI / 2f, 0f, 0f });
            return new ParkedCars.SlotFile
            {
                schema = "test",
                car = new[] { 1.9f, 4.8f },
                kinds = new[] { "kerb", "driveway", "lot" },
                districts = new[] { "downtown" },
                kerb = 8,
                slots = slots.ToArray(),
                junctions = new ParkedCars.Zone[0],
                crossings = new ParkedCars.Zone[0],
            };
        }

        /// <summary>Lane night-manifest: a box truck at the kerb keeps the slots its 7.6 m reach into empty (4.5 m round its middle did not: a
        /// parked car stood under its nose), and the missions' cars keep their own spots free.</summary>
        [UnityTest]
        public IEnumerator NoCarParksUnderATruckOrOnAMissionCarsSpot()
        {
            walker = new GameObject("Walker");
            walker.transform.position = Engine(0, -8) + Vector3.up * 0.02f;
            Host("HIGH", walker.transform, Kerb());
            parked.OnFoot = () => false;
            parked.Step();
            var full = new List<Vector3>();
            foreach (var v in parked.Views) full.Add(v.at);
            full.Sort((a, b) => b.x.CompareTo(a.x)); // along JS x
            int at = full.FindIndex(p => full.Exists(q => q != p && Vector3.Distance(p, q) < 6.7f));
            Assert.GreaterOrEqual(at, 0, "two cars parked nose to tail to begin with");
            Object.Destroy(host);
            yield return null;

            var truck = PlayerCar.Spawn("tolvan_box", full[at] + Vector3.up * 0.1f, Quaternion.Euler(0f, 90f, 0f));
            taken.Add(truck);
            CarEntry.Register(truck);
            Host("HIGH", walker.transform, Kerb());
            parked.OnFoot = () => false;
            parked.Step();
            float reach = truck.Data.DimensionsM.z * 0.5f + ParkedCars.SlotHalf, nearest = float.MaxValue;
            foreach (var v in parked.Views) nearest = Mathf.Min(nearest, Vector2.Distance(new Vector2(v.at.x, v.at.z), new Vector2(full[at].x, full[at].z)));
            Line($"{full.Count} cars parked without the truck, {parked.ViewCount} with it, the nearest {nearest:0.0} m from its middle ({reach:0.0} m would touch)");
            Assert.Greater(nearest, reach);
            Assert.Greater(parked.ViewCount, 0, "the slots further on are still used");

            var content = OpenCity.Missions.MissionContent.Load();
            var anchor = content.Place(content.Catalog.Find("night-manifest").Vehicle.Anchor);
            bool kept = false;
            foreach (var r in PlaySession.MissionCarsReserved(content))
                kept |= Vector2.Distance(new Vector2(r.x, r.y), new Vector2((float)anchor.X, (float)anchor.Z)) < 0.01f && r.z > reach;
            Assert.IsTrue(kept, "Night Manifest's truck keeps the kerb at its anchor");
        }

        /// <summary>The production player 3 m off the kerb, the session's wiring of the break-in to the wanted level, and the
        /// nearest real parked car once it is in.</summary>
        IEnumerator Street(Action<PlayerCar> got)
        {
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3(0f, 0.02f, -3f), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            motor.readDevices = false;
            cameraObject.AddComponent<PlayerCamera>().target = motor;
            entry = player.AddComponent<CarEntry>();
            entry.readKeys = false;
            breakIn = player.AddComponent<CarBreakIn>();
            breakIn.readKeys = false;

            people = new People();
            people.Add("walker-1", new Vector3(8f, 0f, -9f));
            wanted = new GameObject("Wanted");
            crime = wanted.AddComponent<CrimeReporter>();
            crime.Reseed(7001);
            crime.Player = player.transform;
            crime.Witnesses = people;
            breakIn.BrokeIn += (car, at, alarm) => { reported.Add(Crimes.BreakIn); crime.Report(Crimes.BreakIn, at); };
            breakIn.AlarmTripped += car => { reported.Add(Crimes.CarAlarm); crime.Report(Crimes.CarAlarm, car.Model.position); };

            Host("HIGH", player.transform, Kerb());
            parked.Entry = entry;
            parked.OnFoot = () => entry.State == CarEntry.Phase.OnFoot;
            parked.Taken += car => taken.Add(car);
            yield return Until(() => parked.RealCount > 0, 3f, () => "a real parked car next to the player");
            PlayerCar best = null;
            foreach (var car in parked.RealCars)
                if (best == null || Vector3.Distance(car.Model.position, player.transform.position) < Vector3.Distance(best.Model.position, player.transform.position))
                    best = car;
            yield return Seconds(1f); // it settles on its wheels
            got(best);
        }

        /// <summary>Puts the player a step outside <paramref name="car"/>'s driver's door, facing it.</summary>
        IEnumerator ToDoor(PlayerCar car) => ToDoor(car, CarEntry.Driver);

        /// <summary>Puts the player a step outside <paramref name="car"/>'s door of <paramref name="seat"/>, facing it.</summary>
        IEnumerator ToDoor(PlayerCar car, string seat)
        {
            Assert.IsTrue(CarBreakIn.DoorOf(car, seat, out Vector3 door, out _), "no door for " + seat);
            Vector3 outward = Vector3.Project(door - car.Model.position, car.Model.right);
            outward.y = 0f;
            outward.Normalize();
            Vector3 at = door + outward * 0.9f;
            motor.Teleport(new Vector3(at.x, 0.02f, at.z), Mathf.Atan2(-outward.x, -outward.z) * Mathf.Rad2Deg);
            yield return Seconds(0.4f);
        }

        static int Panes(PlayerCar car)
        {
            int n = 0;
            foreach (var t in car.Model.GetComponentsInChildren<Transform>(false))
                if (t.name.StartsWith("Glass_Door", StringComparison.Ordinal)) n++;
            return n;
        }

        string Where => FormattableString.Invariant($"entry {entry.State} ({entry.Message}), break-in {breakIn.Prompt}/{breakIn.BreakIns}, claim {EntryClaims.Engaged}, stars {crime.Stars} heat {crime.Level.Heat:0.0}, witnessed {crime.Witnessed}, last {crime.LastCrime}, reals {parked.RealCount}, taken {parked.TakenCount}");

        [UnityTest, Timeout(300000)]
        public IEnumerator BreakingIntoALockedCarSetsOffTheAlarmAndIsReported()
        {
            PlayerCar car = null;
            yield return Street(c => car = c);
            car.Locked = true;
            car.Alarmed = true;
            int panes = Panes(car);
            Assert.That(panes, Is.GreaterThan(0), "the car has door glass");
            yield return ToDoor(car);
            Assert.AreEqual(CarBreakIn.BreakPrompt, breakIn.Prompt, "F breaks the window of a locked car: " + Where);
            Assert.AreNotSame(car, entry.Car, "the door of a locked car does not open");

            breakIn.Press();
            yield return Until(() => breakIn.BreakIns == 1, 1.2f, () => "the window goes: " + Where);
            Assert.AreEqual(panes - 1, Panes(car), "one door pane gone");
            Assert.That(GlassShards.Live, Is.GreaterThan(0), "glass flies");
            Assert.AreEqual(new[] { Crimes.BreakIn, Crimes.CarAlarm }, reported.ToArray(), "the break-in and the alarm reach the wanted level");
            Assert.That(crime.Witnessed, Is.GreaterThanOrEqualTo(1), "the walker saw it: " + Where);
            Assert.That(people.Calls, Is.GreaterThanOrEqualTo(1), "and takes the phone out");
            var siren = car.GetComponent<CarAlarmSiren>();
            Assert.IsNotNull(siren, "the alarm goes off");
            Assert.IsTrue(siren.Active);

            bool on = false, off = false, horn = false;
            for (int i = 0; i < 60; i++)
            {
                if (car.Flash) on = true; else off = true;
                horn |= siren.Alarm.HornOn;
                yield return null;
            }
            Assert.IsTrue(on && off, "the lamps flash");
            Assert.IsTrue(horn, "the horn sounds");

            yield return Until(() => entry.State == CarEntry.Phase.Seated, 15f, () => "he gets in through the broken window's door: " + Where);
            Assert.AreSame(car, entry.Car);
            Assert.IsFalse(car.Locked);
            yield return Until(() => taken.Contains(car), 1f, () => "the session owns the car now: " + Where);
            Assert.AreEqual(1, parked.TakenCount);
            Assert.IsFalse(parked.IsParked(car), "the slot let go of it");

            yield return Until(() => car.GetComponent<CarAlarmSiren>() == null, 12f, () => "the alarm runs out once he is in: " + Where);
            yield return Until(() => crime.Stars >= 1, 14f, () => "the call about the break-in gives a star: " + Where);
            Line($"break-in reported, {crime.Stars} star(s), heat {crime.Level.Heat:0.0}");
        }

        /// <summary>Lane playtest-fix: a car parked at the kerb shows the pavement its passenger side; F there breaks that window and
        /// the player climbs over to the wheel.</summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator BreakingInFromThePavementSideTakesThePassengersWindow()
        {
            PlayerCar car = null;
            yield return Street(c => car = c);
            car.Locked = true;
            car.Alarmed = false;
            int panes = Panes(car);
            yield return ToDoor(car, CarEntry.Passenger);
            Assert.AreEqual(CarBreakIn.BreakPrompt, breakIn.Prompt, "F at the passenger's door of a locked car: " + Where);
            breakIn.Press();
            yield return Until(() => breakIn.BreakIns == 1, 1.2f, () => "the window goes: " + Where);
            Assert.AreEqual(CarEntry.Passenger, breakIn.Seat);
            Assert.AreEqual(panes - 1, Panes(car), "one door pane gone");
            yield return Until(() => entry.State == CarEntry.Phase.Seated, 15f, () => "he gets in through the passenger's door: " + Where);
            Assert.AreSame(car, entry.Car);
            Assert.AreEqual(CarEntry.Driver, entry.ClaimSeat.id, "over to the wheel");
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator AnUnlockedParkedCarOpensAsNormal()
        {
            PlayerCar car = null;
            yield return Street(c => car = c);
            car.Locked = false;
            car.Alarmed = true; // an alarm only goes off when the window does
            int panes = Panes(car);
            yield return ToDoor(car);
            Assert.IsNull(breakIn.Prompt, "nothing to break: " + Where);
            entry.Press();
            yield return Until(() => entry.State == CarEntry.Phase.Seated, 15f, () => "he gets in: " + Where);
            Assert.AreSame(car, entry.Car);
            yield return Until(() => taken.Contains(car), 1f, () => "the session owns the car now: " + Where);
            Assert.AreEqual(0, breakIn.BreakIns);
            Assert.AreEqual(panes, Panes(car), "the windows stay");
            Assert.IsNull(car.GetComponent<CarAlarmSiren>(), "no alarm");
            Assert.AreEqual(0, reported.Count, "no crime");
        }
    }
}
