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
                var cameIn = s.CarEntry.State != CarEntry.Phase.OnFoot ? s.CarEntry.Car : null;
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
                    // not within the blast of the car the player came in (the drivers leg's car, left 9 m off, went up with it; lane playtest-fix)
                    if (cameIn != null && cameIn.Model != null && Vector3.Distance(cameIn.Model.position, at) < (float)CarBurn.BlastRadius + 2f)
                    {
                        Say(FormattableString.Invariant($"wreck: the {cameIn.Data.Id} the player came in stands {Vector3.Distance(cameIn.Model.position, at):0.0} m from the kerb spot at JS z {z}: the next"));
                        continue;
                    }
                    car = PlayerCar.Spawn("mote_hatch", at + Vector3.up * 0.1f, yaw);
                    CarVehicleLeg.Park(car);
                    CarEntry.Register(car);
                    s.Cars.Add(car);
                    Say(FormattableString.Invariant($"wreck: a mote_hatch parked at JS ({WreckKerbX}, {z})"));
                    break;
                }
                if (car == null) { Say("wreck: no free kerb spot for the car; leg left out"); yield break; }
                yield return rig.Seconds(1.5f);
                yield return Fps("before the fire");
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
                Vector3 Tank() => car != null ? CarWrecks.TankAim(car, Side()) : Vector3.zero;
                Vector3 Side() => Vector3.ProjectOnPlane(s.Motor.transform.position - car.Model.position, Vector3.up).normalized;
                float started = Time.time;
                int fired = 0, hits0 = wrecks.Hits, blasts0 = wrecks.Explosions;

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
                // lane car-damage-polish: a shot-up car keeps its doors shut (only people open them; a blast may blow one ajar)
                string open = OpenDoors(car);
                Say($"wreck: {wrecks.Hits - hits0} rounds in, parts {Parts(car)}");
                if (open.Length > 0) { Fail($"the shot-up car shows open doors ({open})"); yield break; }

                // the tank: a leak, then fire
                int leaks0 = wrecks.Leaks;
                while (!car.Burn.Burning && fired < 50) yield return Fire(Tank);
                Buttons();
                if (!car.Burn.Burning) { Fail(FormattableString.Invariant($"the car does not catch fire ({car.Burn.Stage}, tank hits {car.Burn.TankHits}, leaking {car.Burn.Leaking})")); yield break; }
                float burning = Time.time - started;
                bool tankFire = !fireFirst && wrecks.Leaks > leaks0;
                yield return rig.Seconds(1.4f);
                if (!car.Wrecked)
                {
                    yield return WorldShot("31-car-fire", c0 + Side() * 6.5f + car.Model.forward * 3.5f + Vector3.up * 2f, c0 + Vector3.up * 1.1f, 55f);
                    Say($"wreck: on fire ({(tankFire ? "the tank" : "the engine bay")}), flames rooted at {FireNote(car)}; {ShadowedLightsNear(c0)}");
                    // the same view without the fire's light: what the light adds to the wall behind (no shadow blotches)
                    CarFireEffects.LightsOff = true;
                    yield return null;
                    yield return null;
                    if (!car.Wrecked) yield return WorldShot("31c-car-fire-unlit", c0 + Side() * 6.5f + car.Model.forward * 3.5f + Vector3.up * 2f, c0 + Vector3.up * 1.1f, 55f);
                    CarFireEffects.LightsOff = false;
                    if (OpenDoors(car).Length > 0) Fail($"the burning car shows open doors ({OpenDoors(car)})");
                }
                if (!car.Wrecked) yield return Fps("by the fire");

                // the fuse, the blast
                FaceAt(c0);
                s.Motor.cameraPitch = 0.15f;
                for (float until = Time.time + (float)CarBurn.FireFuseSeconds + 4f; !car.Wrecked && Time.time < until;) yield return null;
                if (!car.Wrecked) { Fail($"the burning car never blew up ({car.Burn.FuseLeft:0.0} s of fuse left)"); yield break; }
                float blew = Time.time - started;
                yield return rig.Seconds(0.12f);
                yield return Shot("32-car-explosion");
                Say($"wreck: blown up, parts {Parts(car)}; doors blown ajar {wrecks.DoorsAjar}");
                yield return Fps("by the wreck");
                double took = wrecks.LastPlayerDamage;
                int people = wrecks.LastPeopleHurt, cars = wrecks.LastCarsReached;
                yield return rig.Seconds(5f);
                c0 = car.Model.position;
                yield return WorldShot("33-car-wreck", c0 + Side() * 5f - car.Model.forward * 2.5f + Vector3.up * 2.4f, c0 + Vector3.up * 0.6f, 50f);
                yield return Blotches(c0 + Side() * 5f - car.Model.forward * 2.5f + Vector3.up * 2.4f, c0 + Vector3.up * 0.6f);

                // a wreck: no power, no seat
                if (car.Power != 0) Fail($"the wreck still has power ({car.Power})");
                if (!car.Charred) Fail("the wreck is not charred");
                Vector3 door = car.Model.position - car.Model.right * (dims.x * 0.5f + 0.9f);
                s.Motor.Teleport(door + Vector3.up * 0.05f, car.Model.eulerAngles.y + 90f);
                yield return rig.Seconds(0.5f);
                bool offered = s.CarEntry.Candidate(out var best, out _, out _) && best == car;
                if (offered) Fail("the wreck offers a seat");
                Say(FormattableString.Invariant($"wreck: black smoke at {dark:0.0} s, fire at {burning:0.0} s ({(tankFire ? "the tank: a leak, then a second round" : fireFirst ? "the engine bay" : "the engine")}), blew up at {blew:0.0} s after {fired} shots ({wrecks.Hits - hits0} hits); the blast: player took {took:0.0}, {people} people hurt, {cars} cars reached; wreck power {car.Power}, seat offered {offered}; {wrecks.ExplosionsOf(car)} explosion(s) of the hatch, {wrecks.Explosions - blasts0 - wrecks.ExplosionsOf(car)} of other cars, {wrecks.Ignitions} fire(s) in all"));
                // only the hatch's own: a car or traffic its fire or blast reached may go up too (lane flakes-2)
                if (wrecks.ExplosionsOf(car) != 1) Fail($"the hatch blew up {wrecks.ExplosionsOf(car)} times, once expected");
                var police = s.Police;
                Say($"wreck: police rounds that cars took this session {(police != null ? police.CarRounds : 0)} ({wrecks.OtherHits} into session cars)");
                foreach (var (id, shot) in new[] { ("vireo_coupe", "31b-car-fire-coupe"), ("halden_suv", "31d-car-fire-suv"), ("mote_hatch", "31e-car-fire-hatch") })
                    if (!Failed) yield return SecondFire(id, shot);
                KeepAliveAll();
                if (s.Crime != null && s.Crime.Stars > 0) { Say(Wanted("wreck") + ": cleared before the next leg"); s.Crime.Level.Clear(); }
                yield return rig.Seconds(0.5f);
            }

            /// <summary>
            /// Lane car-damage-polish: the wreck's view, right after shot 33 (a dark dithered blotch showed on the wall there, live but not
            /// with time stopped), without each suspect in turn while time runs: the fire's lights, its particles, the STP upscaler; then
            /// everything on with time stopped. A few frames between each so the upscaler's history settles; everything back after.
            /// </summary>
            IEnumerator Blotches(Vector3 eye, Vector3 at)
            {
                var fx = CarFireEffects.Get();
                var urp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
                var renderers = fx != null ? fx.GetComponentsInChildren<ParticleSystemRenderer>() : new ParticleSystemRenderer[0];
                IEnumerator Settle() { for (int i = 0; i < 6; i++) yield return null; }
                CarFireEffects.LightsOff = true;
                yield return Settle();
                yield return WorldShot("33x-wreck-no-fire-light", eye, at, 50f);
                CarFireEffects.LightsOff = false;
                foreach (var r in renderers) r.enabled = false;
                yield return Settle();
                yield return WorldShot("33y-wreck-no-particles", eye, at, 50f);
                foreach (var r in renderers) r.enabled = true;
                string upscaler = urp != null ? urp.upscalingFilter.ToString() : "none";
                if (urp != null)
                {
                    var was = urp.upscalingFilter;
                    urp.upscalingFilter = UnityEngine.Rendering.Universal.UpscalingFilterSelection.Linear;
                    yield return Settle();
                    yield return WorldShot("33z-wreck-no-stp", eye, at, 50f);
                    urp.upscalingFilter = was;
                }
                float scale = Time.timeScale;
                Time.timeScale = 0f;
                for (int i = 0; i < 12; i++) yield return null;
                yield return WorldShot("33w-wreck-still", eye, at, 50f);
                Time.timeScale = scale;
                Say($"wreck: blotch A/B shots 33x-33z live, 33w time stopped ({renderers.Length} fire particle renderers; upscaler {upscaler}, render scale {(urp != null ? urp.renderScale : 1f):0.00})");
            }

            /// <summary>
            /// Lane car-damage-polish: one model's engine fire, close, to see the flames rise through its bonnet (the leg's own car may burn at
            /// its tank): the model parked on a free kerb spot, rounds put into its engine bay until it burns, a shot, and it goes before its
            /// fuse runs out (the leg's one explosion is the hatch's).
            /// </summary>
            IEnumerator SecondFire(string id, string shot)
            {
                var wrecks = s.Wrecks;
                PlayerCar car = null;
                foreach (double z in WreckSpotsZ)
                {
                    Vector3 at = s.City.Ground(WreckKerbX, z);
                    Quaternion yaw = CitySetup.UnityYaw(0);
                    if (Physics.CheckBox(at + Vector3.up * 1.1f, new Vector3(1.3f, 0.8f, 3f), yaw, Physics.DefaultRaycastLayers & ~(1 << 2), QueryTriggerInteraction.Ignore)) continue;
                    car = PlayerCar.Spawn(id, at + Vector3.up * 0.1f, yaw);
                    CarVehicleLeg.Park(car);
                    CarEntry.Register(car);
                    s.Cars.Add(car);
                    break;
                }
                if (car == null) { Say($"wreck: no free kerb spot for the {id} fire; left out"); yield break; }
                yield return rig.Seconds(1.2f);
                var an = CarFireAnchors.Of(car.Data.Id);
                int rounds = 0;
                while (!car.Burn.Burning && rounds < 40) { wrecks.Hit(car.Model.TransformPoint(an.Engine + Vector3.up * CarFireAnchors.UnderHood), 0.105, true); rounds++; yield return rig.Seconds(0.08f); }
                if (!car.Burn.Burning) { Fail($"the {id} does not catch fire after {rounds} rounds into its engine bay ({car.Burn.Stage})"); yield break; }
                yield return rig.Seconds(1.2f);
                Vector3 c = car.Model.position, side = -car.Model.right;
                Vector3 toPlayer = Vector3.ProjectOnPlane(s.Motor.transform.position - c, Vector3.up);
                if (Vector3.Dot(side, toPlayer) < 0f) side = -side;
                yield return WorldShot(shot, c + side * 4.2f + car.Model.forward * 3.4f + Vector3.up * 1.9f, car.Model.TransformPoint(an.Engine) + Vector3.up * 0.3f, 50f);
                Say($"wreck: the {id} on fire after {rounds} rounds into its bonnet, flames rooted at {FireNote(car)}, parts {Parts(car)}");
                if (OpenDoors(car).Length > 0) Fail($"the burning {id} shows open doors ({OpenDoors(car)})");
                CarEntry.Unregister(car);
                s.Cars.Remove(car);
                UnityEngine.Object.Destroy(car.gameObject);
                yield return rig.Seconds(0.3f);
            }

            /// <summary>The front doors (and any other) the damage swung open or tore off, by node name ("" when all are shut).</summary>
            static string OpenDoors(PlayerCar car)
            {
                if (car == null || car.Parts == null) return "";
                var open = new System.Collections.Generic.List<string>();
                foreach (var kv in car.Parts.Modes()) if (kv.Key.StartsWith("Door_", StringComparison.Ordinal)) open.Add(kv.Key + " " + kv.Value);
                return string.Join(", ", open);
            }

            static string Parts(PlayerCar car)
            {
                if (car == null || car.Parts == null) return "none";
                var all = new System.Collections.Generic.List<string>();
                foreach (var kv in car.Parts.Modes()) all.Add(kv.Key + " " + kv.Value);
                return all.Count == 0 ? "all whole" : string.Join(", ", all);
            }

            /// <summary>Where the last flames rose, in the car's model frame, against its engine anchor and bonnet top.</summary>
            static string FireNote(PlayerCar car)
            {
                var fx = CarFireEffects.Get();
                var an = CarFireAnchors.Of(car.Data.Id);
                Vector3 l = car.Model.InverseTransformPoint(fx.LastFlameAt);
                return FormattableString.Invariant($"model ({l.x:0.00}, {l.y:0.00}, {l.z:0.00}), engine ({an.Engine.x:0.00}, {an.Engine.y:0.00}, {an.Engine.z:0.00}), bonnet top {an.HoodTop:0.00} (from the Hood node {an.FromHood}), box {an.Box.min.z:0.00}..{an.Box.max.z:0.00}");
            }

            /// <summary>The enabled lights near a point that cast shadows (the fire's must not).</summary>
            static string ShadowedLightsNear(Vector3 at)
            {
                var list = new System.Collections.Generic.List<string>();
                foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                {
                    if (!l.isActiveAndEnabled || l.type == LightType.Directional || l.shadows == LightShadows.None) continue;
                    if ((l.transform.position - at).sqrMagnitude > 60f * 60f) continue;
                    list.Add(FormattableString.Invariant($"{l.name} {l.type} {l.shadows} range {l.range:0}"));
                }
                return list.Count == 0 ? "no shadowed lights within 60 m" : "shadowed lights near: " + string.Join("; ", list) + $" (fire lights shadowed {CarFireEffects.Get().ShadowedLights})";
            }

            /// <summary>The frame rate over the next 60 frames (p50 and the slowest tenth), for the notes.</summary>
            IEnumerator Fps(string what)
            {
                var ms = new System.Collections.Generic.List<float>();
                for (int i = 0; i < 60; i++) { yield return null; ms.Add(Time.unscaledDeltaTime * 1000f); }
                ms.Sort();
                float p50 = ms[ms.Count / 2], p90 = ms[ms.Count * 9 / 10];
                var fx = CarFireEffects.Get();
                Say(FormattableString.Invariant($"wreck fps {what}: {1000f / p50:0} fps (p50 {p50:0.0} ms, p90 {p90:0.0} ms); fire lights lit {fx.LitFires}, puffs {fx.Puffs}, flame puffs {fx.FlamePuffs}"));
            }
        }
    }
}
