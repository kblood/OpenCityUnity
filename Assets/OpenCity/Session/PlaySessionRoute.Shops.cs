using System;
using System.Collections;
using System.Linq;
using GameSystems.Shops;
using GameSystems.Vehicles;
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
            /// Lane respray-shop (BACKLOG 55, 62, 67): a hatch on Wren Service Row's kerb lane east of Slant Motor Works, shot up a little
            /// (smoke, a dent), the player wanted (two stars, the car described) with no police near; he drives it into the garage's bay
            /// and stops, the dialog opens by itself (a shot), a respray in Brick (the confirm step, a shot), the fade, and the stars go
            /// with the description (a shot of the HUD; the paint before and after from the street). Then on foot at Wren Corner Market's
            /// door: E, the counter (a shot), a first aid kit bought, Esc. Fails when the garage does not open, the respray does not clear
            /// the stars or repair the car, or the counter does not sell.
            /// </summary>
            IEnumerator Shops()
            {
                meter.Begin("shops");
                var host = s.Shops;
                var p = s.Police;
                if (host == null || s.Wrecks == null) { Fail("no shops or no car wrecks in the session"); yield break; }
                if (p != null) { p.StandDown(); p.enabled = false; }
                s.Crime.Level.Clear();
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                KeepAliveAll();

                // the street in front of the garage cleared of traffic, the hatch on the kerb lane 18 m east of the bay, nose west
                const double laneZ = 126.4, startX = ShopHost.BayX + 18;
                var traffic = s.Runner.Traffic;
                foreach (var c in traffic.Cars.Where(c => c.Role == "civilian").ToList())
                    if (Math.Abs(c.Pose.X - ShopHost.BayX) < 60 && Math.Abs(c.Pose.Z - laneZ) < 12) traffic.Remove(c.Id, "smoke-shops");
                Quaternion west = CitySetup.UnityYaw(-Math.PI / 2);
                Vector3 start = s.City.Ground(startX, laneZ);
                if (Physics.CheckBox(start + Vector3.up * 1.1f, new Vector3(1.3f, 0.8f, 3f), west, Physics.DefaultRaycastLayers & ~(1 << 2), QueryTriggerInteraction.Ignore))
                    Say("shops: something stands on the start spot; spawning anyway");
                var car = PlayerCar.Spawn("mote_hatch", start + Vector3.up * 0.1f, west);
                CarVehicleLeg.Park(car);
                CarEntry.Register(car);
                s.Cars.Add(car);
                yield return rig.Seconds(1.2f);
                Vector3 kerbSide = car.Model.position + car.Model.right * 2.2f;
                var kerbJs = s.City.Js(kerbSide);
                s.Motor.Teleport(s.City.Ground(kerbJs.x, kerbJs.y) + Vector3.up * 0.05f, car.Model.eulerAngles.y - 90f);
                yield return rig.Seconds(0.5f);
                yield return GetIn(car, "60-shop");
                if (Failed) yield break;

                // shot up a little: smoke from the engine bay and a dent
                Vector3 bonnet = car.Model.TransformPoint(0f, car.Data.DimensionsM.y * 0.6f, car.Data.DimensionsM.z * 0.45f);
                for (int i = 0; i < 5; i++) s.Wrecks.HitCar(car, bonnet, 0.105, false);
                yield return rig.Seconds(1f);
                string paint = car.Paint;
                Say(FormattableString.Invariant($"shops: the hatch shot up: {car.Burn.Stage}, health {car.Burn.State.Health:0.00}, dent {car.Dents.MaxDisplacementM:0.000} m, paint {paint}"));
                if (!ShopHost.Damaged(car)) Fail("shops: the rounds did not damage the hatch");

                // wanted in it: two stars, the car described, nobody near
                var at = OpenCity.Wanted.CrimeReporter.Js(s.Motor.transform.position);
                s.Crime.Level.Witnessed(GameSystems.Wanted.Crimes.Carjack, at, Time.time, atLeastStars: 2, officer: "smoke-officer");
                s.Crime.Level.Identify("smoke-officer", at, s.Crime.Vehicle?.Invoke(), s.Outfit != null ? s.Outfit.Id : null, null, Time.time);
                yield return rig.Seconds(0.3f);
                int stars = s.Crime.Stars;
                if (stars < 1) { Fail("shops: the report brought no star"); yield break; }

                // into the bay: steer at its middle, slow, and stop in it
                host.enabled = false; // the paint before, from the street, without the dialog
                bool drove = false;
                float t0 = Time.time;
                for (float until = Time.time + 14f; Time.time < until;)
                {
                    Vector2 me = s.City.Js(car.Rig.Body.worldCenterOfMass);
                    double dx = ShopHost.BayX - me.x, dz = ShopHost.BayZ - me.y;
                    float speed = car.Rig.Body.linearVelocity.magnitude;
                    if (host.InBay(car) && Math.Abs(dx) < 1.6) { drove = true; break; }
                    float yaw = CitySetup.JsYaw(car.Model);
                    float bearing = Mathf.Atan2((float)dx, (float)dz);
                    float error = Mathf.DeltaAngle(yaw * Mathf.Rad2Deg, bearing * Mathf.Rad2Deg);
                    bool w = speed < 2.6f, left = error > 6f, right = error < -6f;
                    rig.Keys(new[] { w ? Key.W : Key.None, left ? Key.A : right ? Key.D : Key.None }.Where(k => k != Key.None).ToArray());
                    yield return null;
                }
                rig.Keys(Key.Space);
                for (float until = Time.time + 4f; car.Rig.Body.linearVelocity.magnitude > 0.3f && Time.time < until;) yield return null;
                rig.Keys();
                if (!host.InBay(car))
                {
                    Vector2 jsAt = s.City.Js(car.Model.position);
                    float nearestParked = float.PositiveInfinity;
                    if (s.Parked != null)
                    {
                        foreach (var v in s.Parked.Views) nearestParked = Mathf.Min(nearestParked, Vector3.Distance(v.at, car.Model.position));
                        foreach (var r in s.Parked.RealCars) if (r != null && r.Model != null) nearestParked = Mathf.Min(nearestParked, Vector3.Distance(r.Model.position, car.Model.position));
                    }
                    Say(FormattableString.Invariant($"shops: the drive in did not end in the bay (at JS {jsAt.x:0.0}, {jsAt.y:0.0}, {car.Rig.Body.linearVelocity.magnitude:0.0} m/s; controls {(s.Held ? "held" : "free")}, input {car.AcceptInput}, running {car.Running}, {car.Burn.Stage}, seated {s.CarEntry.State}, nearest parked car {nearestParked:0.0} m); the hatch put in it"));
                    car.Place(s.City.Ground(ShopHost.BayX, ShopHost.BayZ) + Vector3.up * 0.1f, west);
                    yield return rig.Seconds(1f);
                }
                else Say(FormattableString.Invariant($"shops: drove into the bay in {Time.time - t0:0.0} s (steered {(drove ? "to its middle" : "and stopped short")})"));
                Vector3 bay = s.City.Ground(ShopHost.BayX, ShopHost.BayZ);
                Vector3 street = s.City.Engine(ShopHost.BayX - 4.5, bay.y + 2.4, ShopHost.BayZ + 10.5);
                yield return WorldShot("60a-shop-paint-before", street, car.Model.position + Vector3.up * 0.8f, 50f);
                yield return WorldShot("60b-shop-front", s.City.Engine(ShopHost.BayX + 2, bay.y + 3.4, ShopHost.BayZ + 17), s.City.Engine(ShopHost.BayX, bay.y + 2.6, 120.4), 55f);
                host.enabled = true;

                for (float until = Time.time + 5f; !host.Screen.Open && Time.time < until;) yield return null;
                if (!host.Screen.Open) { Fail($"shops: stopped in the bay, the garage did not open (latched {host.Latched}, in bay {host.InBay(car)}, speed {car.Rig.Body.linearVelocity.magnitude:0.0}, seated {s.CarEntry.State})"); yield break; }
                var d = host.Screen.Dialog;
                Say($"shops: the garage opened: '{d.Title}', note '{host.Screen.Note?.Invoke()}', rows [{string.Join(" | ", d.Items.Select(r => r.Label + " " + ShopDialog.PriceText(r) + (d.Why(r) != null ? " (" + d.Why(r) + ")" : "")))}], cash ${s.Wallet.Cash}, {s.Crime.Stars} star(s), seen {s.Perception != null && s.Perception.AnyIdentified}");
                if (Time.timeScale != 1f) Fail("shops: the dialog stopped the world");
                if (!s.Held) Fail("shops: the dialog left the player the controls");
                yield return rig.Seconds(0.3f);
                yield return Shot("61-shop-garage-dialog");
                var brick = GarageRules.Paints[4];
                if (s.Wallet.Cash < GarageRules.ResprayPrice) s.Wallet.Credit(GarageRules.ResprayPrice);
                int cash = s.Wallet.Cash;
                // down to Brick with the keys, Enter, then Enter on the confirm
                for (int i = 0; i < 12 && d.Selected != null && d.Selected.Id != brick.Id; i++) yield return rig.Tap(Key.DownArrow);
                if (d.Selected == null || d.Selected.Id != brick.Id) { Fail($"shops: the arrow keys did not reach Brick ({d.Selected?.Id})"); yield break; }
                yield return rig.Tap(Key.Enter);
                if (d.Phase != ShopPhase.Confirming) { Fail($"shops: Enter on Brick did not ask to confirm ({d.Phase}, '{d.Message}')"); yield break; }
                yield return Shot("61b-shop-confirm");
                yield return rig.Tap(Key.Enter);
                for (float until = Time.time + 1f; !host.Working && host.Screen.Open && Time.time < until;) yield return null;
                if (!host.Working && host.Resprays == 0) { Fail($"shops: the respray did not start ('{d.Message}')"); yield break; }
                for (float until = Time.time + 6f; host.Working && Time.time < until;) yield return null;
                yield return rig.Seconds(0.2f);
                Say(FormattableString.Invariant($"shops: resprayed {paint} -> {car.Paint}, {stars} star(s) -> {s.Crime.Stars}, description broken {host.LastBrokeDescription}, lost the police {host.LastLostPolice}, {car.Burn.Stage}, dent {car.Dents.MaxDisplacementM:0.000} m, cash ${cash} -> ${s.Wallet.Cash}, banner '{s.Missions.Model.Report}', controls {(s.Held ? "held" : "back")}"));
                if (car.Paint != brick.Hex) Fail($"shops: the paint is {car.Paint}, not Brick {brick.Hex}");
                if (s.Crime.Stars != 0) Fail("shops: still wanted after a respray out of sight");
                if (!host.LastBrokeDescription) Fail("shops: the respray did not break the police's description");
                if (ShopHost.Damaged(car)) Fail("shops: the respray left the hatch damaged");
                if (s.Wallet.Cash != cash - GarageRules.ResprayPrice) Fail($"shops: the respray cost ${cash - s.Wallet.Cash}, not ${GarageRules.ResprayPrice}");
                if (s.Held) Fail("shops: no controls after the respray");
                yield return Shot("62-shop-resprayed");
                yield return WorldShot("62a-shop-paint-after", street, car.Model.position + Vector3.up * 0.8f, 50f);

                // on foot at the market's door: the counter
                yield return GetOut();
                if (Failed) yield break;
                s.Motor.Teleport(s.City.Ground(ShopHost.DoorX, ShopHost.DoorZ - 1.1) + Vector3.up * 0.05f, CitySetup.UnityYaw(0).eulerAngles.y);
                s.Motor.cameraYaw = CitySetup.UnityYaw(0).eulerAngles.y;
                s.Motor.cameraPitch = 0.15f;
                s.Vitals.Damage(30, "smoke");
                double health = s.Vitals.Health;
                yield return rig.Seconds(1f);
                string prompt = s.Leg.Hud().Prompt;
                Say($"shops: at the market's door, prompt '{prompt}'");
                if (prompt != ShopHost.CounterPrompt) Fail($"shops: no counter prompt at the market's door ('{prompt}')");
                yield return rig.Tap(Key.E);
                for (float until = Time.time + 1f; !host.Screen.Open && Time.time < until;) yield return null;
                if (!host.Screen.Open || host.Showing != ShopHost.Kind.Counter) { Fail("shops: E at the market's door did not open the counter"); yield break; }
                yield return rig.Seconds(0.3f);
                yield return Shot("63-shop-market-counter");
                cash = s.Wallet.Cash;
                yield return rig.Tap(Key.Enter);
                yield return rig.Tap(Key.Enter);
                yield return rig.Seconds(0.2f);
                Say(FormattableString.Invariant($"shops: first aid at the counter: health {health:0} -> {s.Vitals.Health:0}, cash ${cash} -> ${s.Wallet.Cash}, '{host.Screen.Dialog?.Message}'"));
                if (s.Vitals.Health <= health || s.Wallet.Cash != cash - CounterRules.FirstAidPrice) Fail("shops: the counter did not sell the first aid kit");
                yield return Shot("63b-shop-market-bought");
                yield return rig.Tap(Key.Escape);
                if (host.Screen.Open || s.Held) Fail("shops: Esc did not leave the counter");
                if (p != null) p.enabled = true;
            }
        }
    }
}
