using System;
using System.Collections;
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
        /// <summary>The kerb spots the burning car may take (JS, on the parked row's kerb, north and south of it), the first that is free.</summary>
        static readonly double[] WreckSpotsZ = { 307.5, 316, 265, 256 };
        const double WreckKerbX = 298.65;

        sealed partial class Play
        {
            /// <summary>
            /// Lane car-damage (BACKLOG 41): a parked car on the kerb is shot from across the street with the pistol. Into the engine bay
            /// until it smokes black (a shot), then twice low in the back: the tank leaks and the second round sets it alight (a shot of
            /// the fire); the fuse runs out and it blows up (a shot of the blast), and the charred wreck smoulders (a shot). The player,
            /// 11 m off, is out of reach; the wreck has no power and offers no seat. Fails when the car never burns or never explodes.
            /// </summary>
            IEnumerator Wreck()
            {
                meter.Begin("wreck");
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = false; }
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                var w = s.Weapons;
                var wrecks = s.Wrecks;
                if (w == null || wrecks == null) { Fail("no guns or no car wrecks in the session"); yield break; }
                KeepAliveAll();

                // the car: a hatch on the first free kerb spot
                PlayerCar car = null;
                foreach (double z in WreckSpotsZ)
                {
                    Vector3 at = s.City.Ground(WreckKerbX, z);
                    Quaternion yaw = CitySetup.UnityYaw(0);
                    if (Physics.CheckBox(at + Vector3.up * 1.1f, new Vector3(1.3f, 0.8f, 3f), yaw, Physics.DefaultRaycastLayers & ~(1 << 2), QueryTriggerInteraction.Ignore)) continue;
                    car = PlayerCar.Spawn("mote_hatch", at + Vector3.up * 0.1f, yaw);
                    CarVehicleLeg.Park(car);
                    CarEntry.Register(car);
                    s.Cars.Add(car);
                    Say(FormattableString.Invariant($"wreck: a mote_hatch parked at JS ({WreckKerbX}, {z})"));
                    break;
                }
                if (car == null) { Say("wreck: no free kerb spot for the car; leg left out"); yield break; }
                yield return rig.Seconds(1.5f);
                if (car.Model.up.y < 0.9f) { Fail("the car to burn did not settle upright on the kerb"); yield break; }

                // the player across the street, the pistol drawn and full
                Vector2 js = s.City.Js(car.Model.position);
                Vector3 stand = s.City.Ground(FarKerbX, js.y - 6.5) + Vector3.up * 0.05f;
                Vector3 look = car.Model.position - stand;
                s.Motor.Teleport(stand, Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg);
                yield return rig.Seconds(0.6f);
                yield return rig.Tap(Key.Digit1);
                yield return rig.Seconds(0.5f);
                if (!w.Shown) { Fail("1 did not draw the pistol for the car"); yield break; }
                w.CurrentAmmo?.Pickup(w.CurrentAmmo.ReserveMax);
                Vector3 dims = car.Data.DimensionsM;
                Vector3 Bonnet() => car != null ? car.Model.TransformPoint(0f, dims.y * 0.55f, dims.z * 0.36f) : Vector3.zero;
                Vector3 Tank() => car != null ? car.Model.TransformPoint(0f, dims.y * 0.28f, -dims.z * 0.36f) + Side() * (dims.x * 0.3f) : Vector3.zero;
                Vector3 Side() => Vector3.ProjectOnPlane(s.Motor.transform.position - car.Model.position, Vector3.up).normalized;
                float started = Time.time;
                int fired = 0, hits0 = wrecks.Hits;

                IEnumerator Fire(Func<Vector3> at)
                {
                    KeepAliveAll();
                    yield return AimAt(at, 5);
                    Buttons(right: true, left: true);
                    yield return null;
                    yield return null;
                    Buttons(right: true);
                    fired++;
                    yield return rig.Seconds(0.3f);
                    if (w.CurrentAmmo != null && w.CurrentAmmo.Rounds == 0) { yield return rig.Tap(Key.R); yield return rig.Seconds(1.4f); }
                }

                // the engine bay until it smokes black
                while (car.Burn.Stage < EngineStage.Dark && fired < 30) yield return Fire(Bonnet);
                Buttons();
                float dark = Time.time - started;
                if (car.Burn.Stage < EngineStage.Dark) { Fail(FormattableString.Invariant($"30 shots and the car does not smoke black ({car.Burn.Stage}, health {car.Burn.State.Health:0.00}, engine {car.Burn.State.Engine:0.00}, {wrecks.Hits - hits0} hits)")); yield break; }
                bool fireFirst = car.Burn.Burning;
                yield return rig.Seconds(1.6f);
                Vector3 c0 = car.Model.position;
                yield return WorldShot("30-car-black-smoke", c0 + Side() * 6.5f - car.Model.forward * 3.5f + Vector3.up * 2.2f, c0 + Vector3.up * 1.6f + car.Model.forward * 1.2f, 55f);

                // the tank: a leak, then fire
                int leaks0 = wrecks.Leaks;
                while (!car.Burn.Burning && fired < 50) yield return Fire(Tank);
                Buttons();
                if (!car.Burn.Burning) { Fail(FormattableString.Invariant($"the car does not catch fire ({car.Burn.Stage}, tank hits {car.Burn.TankHits}, leaking {car.Burn.Leaking})")); yield break; }
                float burning = Time.time - started;
                bool tankFire = !fireFirst && wrecks.Leaks > leaks0;
                yield return rig.Seconds(1.4f);
                if (!car.Wrecked)
                    yield return WorldShot("31-car-fire", c0 + Side() * 6.5f + car.Model.forward * 3.5f + Vector3.up * 2f, c0 + Vector3.up * 1.1f, 55f);

                // the fuse, the blast
                FaceAt(c0);
                s.Motor.cameraPitch = 0.15f;
                int blasts0 = wrecks.Explosions;
                for (float until = Time.time + (float)CarBurn.FireFuseSeconds + 4f; !car.Wrecked && Time.time < until;) yield return null;
                if (!car.Wrecked) { Fail($"the burning car never blew up ({car.Burn.FuseLeft:0.0} s of fuse left)"); yield break; }
                float blew = Time.time - started;
                yield return rig.Seconds(0.12f);
                yield return Shot("32-car-explosion");
                double took = wrecks.LastPlayerDamage;
                int people = wrecks.LastPeopleHurt, cars = wrecks.LastCarsReached;
                yield return rig.Seconds(5f);
                c0 = car.Model.position;
                yield return WorldShot("33-car-wreck", c0 + Side() * 5f - car.Model.forward * 2.5f + Vector3.up * 2.4f, c0 + Vector3.up * 0.6f, 50f);

                // a wreck: no power, no seat
                if (car.Power != 0) Fail($"the wreck still has power ({car.Power})");
                if (!car.Charred) Fail("the wreck is not charred");
                Vector3 door = car.Model.position - car.Model.right * (dims.x * 0.5f + 0.9f);
                s.Motor.Teleport(door + Vector3.up * 0.05f, car.Model.eulerAngles.y + 90f);
                yield return rig.Seconds(0.5f);
                bool offered = s.CarEntry.Candidate(out var best, out _, out _) && best == car;
                if (offered) Fail("the wreck offers a seat");
                Say(FormattableString.Invariant($"wreck: black smoke at {dark:0.0} s, fire at {burning:0.0} s ({(tankFire ? "the tank: a leak, then a second round" : fireFirst ? "the engine bay" : "the engine")}), blew up at {blew:0.0} s after {fired} shots ({wrecks.Hits - hits0} hits); the blast: player took {took:0.0}, {people} people hurt, {cars} cars reached; wreck power {car.Power}, seat offered {offered}; {wrecks.Explosions - blasts0} explosion(s), {wrecks.Ignitions} fire(s) in all"));
                if (wrecks.Explosions - blasts0 != 1) Fail($"{wrecks.Explosions - blasts0} explosions, one expected");
                KeepAliveAll();
                if (s.Crime != null && s.Crime.Stars > 0) { Say(Wanted("wreck") + ": cleared before the next leg"); s.Crime.Level.Clear(); }
                yield return rig.Seconds(0.5f);
            }
        }
    }
}
