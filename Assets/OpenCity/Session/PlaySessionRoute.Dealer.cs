using System;
using System.Collections;
using System.Linq;
using GameSystems.Shops;
using OpenCity.Hud;
using OpenCity.Look;
using OpenCity.MissionCars;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    public static partial class PlaySessionRoute
    {
        sealed partial class Play
        {
            /// <summary>
            /// Lane car-dealer (BACKLOG 69), about 50 s: Wren Flat Motors by the start. The used cars stand on the lot (a shot from the
            /// street); at the booth's door E opens the dialog (a shot), the used Mote bought for $240 (Enter, Enter): it is his where it
            /// stands, on his list, and the game autosaves (shots of the car and the banner). Then a dented SUV he took (no papers) on
            /// the street in front: he drives it into the amber bay and stops, the sell dialog opens by itself (a shot) at half price
            /// for the stolen car, scaled by its damage; sold (Enter, Enter), behind the fade he stands beside the bay, the car gone, the
            /// cash his. Last, cash dropped on the pavement is a small green blip on the minimap (a shot) and goes once picked up.
            /// Fails when the dialog does not open, the car is not his, the sale does not pay what it offered, or the blip is missing.
            /// </summary>
            IEnumerator DealerLeg()
            {
                meter.Begin("dealer");
                var host = s.Dealer;
                var garages = s.Garages;
                if (host == null || garages == null) { Fail("dealer: no car lot or no garages in the session"); yield break; }
                // at the booth's door, facing it (west)
                yield return OwnStart("dealer", CarDealerHost.DoorX + 0.4, CarDealerHost.DoorZ, -Math.PI / 2);
                if (Failed) yield break;
                KeepAliveAll();
                if (s.Crime != null && (s.Crime.Stars > 0 || s.Crime.Reporting)) { Say("dealer: wanted from an earlier leg, cleared"); s.Crime.ClearWanted(); }

                // the stock on its stands
                for (float until = Time.time + 12f; Time.time < until && host.Stands.Any(st => !st.Sold && (st.Car == null || !st.Frozen));) { host.Tick(); yield return rig.Seconds(0.25f); }
                Say($"dealer: the lot holds [{string.Join(", ", host.Stands.Select(st => st.Model + (st.Car != null ? (st.Frozen ? " on its stand" : " settling") : " missing")))}]");
                if (host.Stands.Count == 0 || host.Stands.Any(st => st.Car == null)) { Fail("dealer: the used cars are not on the lot"); yield break; }
                Vector3 lot = s.City.Ground((CarDealerHost.LotMinX + CarDealerHost.LotMaxX) / 2, (CarDealerHost.LotMinZ + CarDealerHost.LotMaxZ) / 2);
                yield return WorldShot("65-dealer-lot", s.City.Engine(CarDealerHost.BayX + 7, lot.y + 4.2, 257.5), s.City.Engine(214, lot.y + 0.8, 281), 62f);

                // E at the booth: the used cars, the Mote at $240
                s.Motor.cameraYaw = CitySetup.UnityYaw(-Math.PI / 2).eulerAngles.y;
                s.Motor.cameraPitch = 0.12f;
                yield return rig.Seconds(0.5f);
                string prompt = s.Leg.Hud().Prompt;
                Say($"dealer: at the booth, prompt '{prompt}'");
                if (prompt != CarDealerHost.BuyPrompt) Fail($"dealer: no prompt at the booth's door ('{prompt}')");
                yield return rig.Tap(Key.E);
                for (float until = Time.time + 1f; !host.Screen.Open && Time.time < until;) yield return null;
                if (!host.Screen.Open || host.Showing != CarDealerHost.Kind.Buy) { Fail("dealer: E at the booth did not open the dialog"); yield break; }
                var d = host.Screen.Dialog;
                Say($"dealer: the booth: '{d.Title}', rows [{string.Join(" | ", d.Items.Select(r => r.Label + " " + ShopDialog.PriceText(r) + (d.Why(r) != null ? " (" + d.Why(r) + ")" : "")))}], cash ${s.Wallet.Cash}");
                var mote = host.Stands.FirstOrDefault(st => st.Model == "mote_hatch");
                if (mote == null) { Fail("dealer: no Mote on the lot"); yield break; }
                var row = d.Items.FirstOrDefault(r => r.Id == mote.Id);
                if (row == null || row.Price != 240) Fail($"dealer: the used Mote is not $240 ({row?.Price})");
                if (s.Wallet.Cash < 240) s.Wallet.Credit(240 - s.Wallet.Cash + 60);
                int cash = s.Wallet.Cash, owned = garages.Owned.Cars.Count, saved = s.Saves.Saves;
                host.Screen.Select(mote.Id);
                yield return rig.Seconds(0.3f);
                // one amount on the screen: the HUD beside the dialog shows the wallet, not a count on its way there (lane perf-dealer)
                if (s.Missions.Model.Cash != GameSystems.PlayerState.Wallet.Format(s.Wallet.Cash)) Fail($"dealer: the HUD shows {s.Missions.Model.Cash} beside the dialog, the wallet has ${s.Wallet.Cash}");
                yield return Shot("65a-dealer-buy-dialog");
                var bodyBefore = mote.Car;
                yield return rig.Tap(Key.Enter);
                if (d.Phase != ShopPhase.Confirming) { Fail($"dealer: Enter on the Mote did not ask to confirm ({d.Phase}, '{d.Message}')"); yield break; }
                yield return rig.Tap(Key.Enter);
                yield return rig.Seconds(0.4f);
                var bought = host.LastBoughtCar;
                Say(FormattableString.Invariant($"dealer: bought: {host.Bought} car(s), {bought?.Data?.Id} {bought?.Paint}, his {garages.Owns(bought)}, registered {CarEntry.Cars.Contains(bought)}, {owned} -> {garages.Owned.Cars.Count} owned, cash ${cash} -> ${s.Wallet.Cash}, saves {saved} -> {s.Saves.Saves}, banner '{s.Missions.Model.Report}', dialog {(host.Screen.Open ? "open" : "shut")}, controls {(s.Held ? "held" : "free")}"));
                if (host.Bought != 1 || bought == null || bought != bodyBefore) { Fail("dealer: the Mote on the lot was not sold to him"); yield break; }
                if (!garages.Owns(bought) || garages.Owned.Cars.Count != owned + 1) Fail("dealer: the bought Mote is not one of his cars");
                if (!CarEntry.Cars.Contains(bought)) Fail("dealer: he cannot get into the car he bought");
                if (s.Wallet.Cash != cash - 240) Fail($"dealer: the Mote cost ${cash - s.Wallet.Cash}, not $240");
                if (s.Saves.Saves != saved + 1) Say($"dealer: no autosave after the buy ('{s.Saves.Toast}', refusal '{s.Saves.LastRefusal}')");
                if (host.Screen.Open || s.Held) Fail("dealer: the dialog stayed up after the buy");
                yield return Shot("65b-dealer-bought");
                Vector3 mine = bought.Model.position;
                yield return WorldShot("65c-dealer-bought-car", mine + bought.Model.forward * 6.5f + bought.Model.right * 2.5f + Vector3.up * 2.2f, mine + Vector3.up * 0.7f, 50f);
                if (Failed) yield break;

                // a dented SUV he took, on the street in front of the bay, nose to the lot (south)
                const double laneZ = 255.2;
                var traffic = s.Runner.Traffic;
                foreach (var c in traffic.Cars.Where(c => c.Role == "civilian").ToList())
                    if (Math.Abs(c.Pose.X - CarDealerHost.BayX) < 50 && Math.Abs(c.Pose.Z - laneZ) < 9) traffic.Remove(c.Id, "smoke-dealer");
                Quaternion south = CitySetup.UnityYaw(0);
                Vector3 start = s.City.Ground(CarDealerHost.BayX, laneZ);
                if (Physics.CheckBox(start + Vector3.up * 1.1f, new Vector3(1.3f, 0.8f, 3f), south, Physics.DefaultRaycastLayers & ~(1 << 2), QueryTriggerInteraction.Ignore))
                    Say("dealer: something stands on the SUV's spot; spawning anyway");
                var car = PlayerCar.Spawn("halden_suv", start + Vector3.up * 0.1f, south, null, "#3d5a40");
                CarVehicleLeg.Park(car);
                CarEntry.Register(car);
                s.Cars.Add(car);
                yield return rig.Seconds(1.2f);
                if (s.Wrecks != null)
                {
                    Vector3 side = car.Model.TransformPoint(car.Data.DimensionsM.x * 0.5f, car.Data.DimensionsM.y * 0.5f, 0.4f);
                    for (int i = 0; i < 3; i++) s.Wrecks.HitCar(car, side, 0.105, false);
                }
                Vector3 kerbSide = car.Model.position - car.Model.right * 2.4f;
                var kerbJs = s.City.Js(kerbSide);
                s.Motor.Teleport(s.City.Ground(kerbJs.x, kerbJs.y) + Vector3.up * 0.05f, car.Model.eulerAngles.y + 90f);
                yield return rig.Seconds(0.5f);
                yield return GetIn(car, "66-dealer");
                if (Failed) yield break;
                if (s.Crime != null && (s.Crime.Stars > 0 || s.Crime.Reporting)) s.Crime.ClearWanted(); // the leg sells; the refusal is the PlayMode tests'

                // up over the kerb into the bay: steer at its middle, slow, and stop in it
                float t0 = Time.time;
                for (float until = Time.time + 16f; Time.time < until;)
                {
                    Vector2 me = s.City.Js(car.Rig.Body.worldCenterOfMass);
                    double dx = CarDealerHost.BayX - me.x, dz = CarDealerHost.BayZ - me.y;
                    if (host.Screen.Open || host.InBay(car) && Math.Abs(dz) < 1.4) break; // the dialog up: no drive key may reach it
                    float yaw = CitySetup.JsYaw(car.Model);
                    float bearing = Mathf.Atan2((float)dx, (float)dz);
                    float error = Mathf.DeltaAngle(yaw * Mathf.Rad2Deg, bearing * Mathf.Rad2Deg);
                    float speed = car.Rig.Body.linearVelocity.magnitude;
                    bool w = speed < 2.6f, left = error > 5f, right = error < -5f;
                    rig.Keys(new[] { w ? Key.W : Key.None, left ? Key.A : right ? Key.D : Key.None }.Where(k => k != Key.None).ToArray());
                    yield return null;
                }
                rig.Keys();
                if (!host.Screen.Open)
                {
                    rig.Keys(Key.Space); // Space is the dialog's accept too: brake only while it is shut
                    for (float until = Time.time + 4f; car.Rig.Body.linearVelocity.magnitude > 0.3f && !host.Screen.Open && Time.time < until;) yield return null;
                    rig.Keys();
                }
                if (s.Crime != null && (s.Crime.Stars > 0 || s.Crime.Reporting)) s.Crime.ClearWanted();
                if (!host.InBay(car))
                {
                    Vector2 jsAt = s.City.Js(car.Model.position);
                    Say(FormattableString.Invariant($"dealer: the drive in did not end in the bay (at JS {jsAt.x:0.0}, {jsAt.y:0.0}, impacts {car.Rig.Crashes.Impacts}); the SUV put in it"));
                    car.Place(s.City.Ground(CarDealerHost.BayX, CarDealerHost.BayZ) + Vector3.up * 0.1f, south);
                    yield return rig.Seconds(1f);
                }
                else Say(FormattableString.Invariant($"dealer: drove into the bay in {Time.time - t0:0.0} s, impacts {car.Rig.Crashes.Impacts}"));
                for (float until = Time.time + 5f; !host.Screen.Open && Time.time < until;) yield return null;
                if (!host.Screen.Open || host.Showing != CarDealerHost.Kind.Sell) { Fail($"dealer: stopped in the bay, the sell dialog did not open (latched {host.Latched}, in bay {host.InBay(car)}, seated {s.CarEntry.State})"); yield break; }
                d = host.Screen.Dialog;
                var facts = host.FactsOf(car);
                var sale = d.Items.FirstOrDefault(r => r.Id == CarDealerHost.SellId);
                int expect = DealerRules.SellPrice(CarDealerHost.ListPrice("halden_suv"), facts.Wear, false);
                Say(FormattableString.Invariant($"dealer: the bay: '{d.Title}', note '{host.Screen.Note?.Invoke()}', row '{sale?.Label}' {ShopDialog.PriceText(sale)} ('{sale?.Note}', refusal '{sale?.Refusal}'), wear {facts.Wear:0.00}, owned {facts.Owned}, expected ${expect}"));
                if (sale == null || sale.Refusal != null) { Fail($"dealer: the SUV is not for sale ('{sale?.Refusal}')"); yield break; }
                if (facts.Owned) Fail("dealer: the SUV he took counts as his own");
                if (sale.Price != expect || sale.Price > DealerRules.SellPrice(CarDealerHost.ListPrice("halden_suv"), 0, true) / 2) Fail($"dealer: offered ${sale.Price} for a stolen SUV, expected ${expect} (half the price of an owned one)");
                yield return rig.Seconds(0.3f);
                yield return Shot("66a-dealer-sell-dialog");
                cash = s.Wallet.Cash;
                int offered = sale.Price, sales = host.Sales;
                yield return rig.Tap(Key.Enter);
                if (d.Phase != ShopPhase.Confirming) { Fail($"dealer: Enter on the sale did not ask to confirm ({d.Phase}, '{d.Message}')"); yield break; }
                yield return rig.Tap(Key.Enter);
                for (float until = Time.time + 1f; !host.Working && host.Sales == sales && Time.time < until;) yield return null;
                for (float until = Time.time + 6f; host.Working && Time.time < until;) yield return null;
                yield return rig.Seconds(0.3f);
                Say(FormattableString.Invariant($"dealer: sold: {host.Sales} sale(s), paid ${host.LastSalePrice}, cash ${cash} -> ${s.Wallet.Cash}, the SUV {(car == null ? "gone" : "still there")}, in the session's cars {s.Cars.Contains(car)}, on foot {s.CarEntry.State == CarEntry.Phase.OnFoot}, banner '{s.Missions.Model.Report}', controls {(s.Held ? "held" : "back")}"));
                if (host.Sales != sales + 1 || s.Wallet.Cash != cash + offered) Fail($"dealer: the sale paid ${s.Wallet.Cash - cash}, not the ${offered} offered");
                if (car != null) Fail("dealer: the sold SUV is still in the world");
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) Fail("dealer: the player is still seated after the sale");
                if (s.Held) Fail("dealer: no controls after the sale");
                yield return Shot("66b-dealer-sold");
                if (Failed) yield break;

                // cash on the pavement: a small green blip on the minimap while it lies there
                var cashDrops = s.Cash;
                if (cashDrops == null) { Fail("dealer: no cash pickups in the session"); yield break; }
                // 14 m ahead on the lot, so its dot stands clear of the player's arrow on the minimap
                Vector2 dropJs = s.City.Js(s.Motor.transform.position + s.Motor.transform.forward * 14f);
                Vector3 drop = s.City.Ground(dropJs.x, dropJs.y);
                int id = cashDrops.Drop(35, drop, "smoke");
                yield return rig.Seconds(0.6f);
                int blips = s.Missions.Model.Blips.Count(b => b.Kind == BlipKind.Cash);
                Say($"dealer: cash dropped (id {id}): {cashDrops.Drops.Drops.Count} wad(s) lying, {blips} cash blip(s) on the map");
                if (id == 0 || blips < 1) Fail("dealer: the cash on the ground has no blip on the map");
                yield return Shot("67-cash-blip");
                int before = s.Wallet.Cash;
                s.Motor.Teleport(drop + Vector3.up * 0.05f, s.Motor.transform.eulerAngles.y);
                for (float until = Time.time + 3f; cashDrops.Drops.Drops.Any(x => x.Id == id) && Time.time < until;) yield return null;
                yield return rig.Seconds(0.3f);
                bool gone = !s.Missions.Model.Blips.Any(b => b.Kind == BlipKind.Cash) || !cashDrops.Drops.Drops.Any(x => x.Id == id);
                Say($"dealer: walked over the cash: ${before} -> ${s.Wallet.Cash}, blip {(gone ? "gone" : "still there")}");
                if (!gone) Fail("dealer: the cash blip stayed after the pickup");
                meter.Skip();
            }
        }
    }
}
