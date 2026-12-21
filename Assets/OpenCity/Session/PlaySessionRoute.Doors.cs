using System;
using System.Collections;
using System.Linq;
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
            /// <summary>Lane smoke-flakes: a leg's own start, whatever the legs before it left (a group may run alone or after another): on
            /// foot, the gun away, no stars, the police stood down and off, the cars the drivers left in the road towed; given a JS spot, the
            /// player set down there facing <paramref name="yaw"/> (JS radians) and a second for the street round him.</summary>
            IEnumerator OwnStart(string leg, double x = double.NaN, double z = double.NaN, double yaw = Math.PI)
            {
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = false; }
                s.Crime?.Level.Clear();
                if (s.Weapons != null && s.Weapons.Slots != null && !s.Weapons.Slots.Holstered) s.Weapons.Slots.Holster();
                Tow(leg);
                if (double.IsNaN(x)) yield break;
                s.Motor.Teleport(s.City.Ground(x, z) + Vector3.up * 0.05f, CitySetup.UnityYaw(yaw).eulerAngles.y);
                yield return rig.Seconds(1f);
                Say(FormattableString.Invariant($"{leg}: own start at JS ({Me.x:0.0}, {Me.y:0.0})"));
            }

            /// <summary>Its own start (<see cref="PlaySession.Starts"/>[0]).</summary>
            IEnumerator OwnStart(string leg, PlaySession.Place at) => OwnStart(leg, at.X, at.Z, at.Yaw);

            /// <summary>
            /// Lane doors-passengers (BACKLOG 44, 45), about 25 s: at the car the parked leg left in the road, E at its nose opens the
            /// bonnet and E at the driver's door opens it (a shot of both open), then Shift+F takes the seat behind the driver through
            /// that door (a shot through the side window of the player on the back seat) and F gets out again. Fails when a prompt is
            /// missing or a key does nothing.
            /// </summary>
            IEnumerator DoorsLeg()
            {
                meter.Begin("doors");
                yield return OwnStart("doors");
                if (Failed) yield break;
                // lane smoke-flakes: the leg's own coupe on the session's kerb row (x 298.65, kept free of parked cars; nose south, the driver's
                // side to the sidewalk), not whatever car the legs before left near the player: without the parked leg's car (the leg run alone,
                // the player left at the market by the shops) there was none within 30 m, and that car stopped against the next car of the
                // parked row boxed in the walk to its driver's door
                PlayerCar car = null;
                foreach (double z in WreckSpotsZ)
                {
                    Vector3 at = s.City.Ground(WreckKerbX, z);
                    Quaternion yaw = CitySetup.UnityYaw(0);
                    if (Physics.CheckBox(at + Vector3.up * 1.1f, new Vector3(1.3f, 0.8f, 3f), yaw, Physics.DefaultRaycastLayers & ~(1 << 2), QueryTriggerInteraction.Ignore)) continue;
                    car = PlayerCar.Spawn("vireo_coupe", at + Vector3.up * 0.1f, yaw);
                    CarVehicleLeg.Park(car);
                    CarEntry.Register(car);
                    s.Cars.Add(car);
                    break;
                }
                if (car == null) { Fail(FormattableString.Invariant($"no free kerb spot at JS x {WreckKerbX} for the doors leg's car")); yield break; }
                yield return rig.Seconds(1.2f);
                {
                    // the player 2.5 m ahead of its nose, a little to the sidewalk side, facing it
                    Vector3 stand = car.Model.position + car.Model.forward * (car.Data.DimensionsM.z * 0.5f + 2.5f) + car.Model.right * 1.2f;
                    Vector2 sj = s.City.Js(stand);
                    Vector3 look = car.Model.position - stand;
                    s.Motor.Teleport(s.City.Ground(sj.x, sj.y) + Vector3.up * 0.05f, Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg);
                    yield return rig.Seconds(0.6f);
                    Vector2 cj = s.City.Js(car.Model.position);
                    Say(FormattableString.Invariant($"doors: its own {car.Data.Id} on the kerb at JS ({cj.x:0.0}, {cj.y:0.0}), the player at its nose"));
                }
                var set = CarPanels.Layout(car.Data.Id);
                var hood = set?.Panels.FirstOrDefault(p => p.Type == PanelKind.Hood);
                var door = set?.Find("door_fl");
                if (hood == null || door == null) { Fail($"{car.Data.Id} has no bonnet or driver's door panel"); yield break; }
                s.Crime?.Level.Clear();

                // E at the nose: the bonnet
                // straight to the nose, else a front corner: a traffic car that pulls up tight in front of it leaves no room at the nose
                // itself (ps-high14: the player stood at that car, its steal line up and no bonnet line; lane playtest-fix)
                string prompt = "";
                bool HoodOffered() => prompt.Contains("E  Open " + hood.Label);
                foreach (float side in new[] { 0f, 1.15f, -1.15f })
                {
                    yield return rig.WalkTo(() => CarPanels.World(car, hood.Anchor) + car.Model.right * side, 0.35f, side == 0f ? 12f : 8f);
                    yield return rig.Seconds(0.4f);
                    prompt = s.Leg.Hud().Prompt;
                    if (HoodOffered())
                    {
                        if (side != 0f) Say($"doors: the nose of the {car.Data.Id} was boxed in; E at its {(side > 0f ? "right" : "left")} front corner");
                        break;
                    }
                }
                if (!HoodOffered()) { Fail(FormattableString.Invariant($"the prompt at the nose is '{prompt}' (panels '{s.Panels.Prompt}', {Vector3.Distance(s.Motor.transform.position, CarPanels.World(car, hood.Anchor)):0.00} m from the bonnet's spot)")); yield break; }
                yield return rig.Tap(Key.E);
                yield return rig.Seconds((float)hood.OpenSeconds + 0.4f);
                var worked = CarPanels.Find(car);
                if (worked == null || worked.Shown(hood.Id) < 0.9f) { Fail("E did not open the bonnet"); yield break; }

                // E at the driver's door: the door; then Shift+F into the seat behind it
                yield return rig.WalkTo(() => CarPanels.World(car, door.Anchor), 0.3f, 12f);
                yield return rig.Seconds(0.4f);
                prompt = s.Leg.Hud().Prompt;
                if (!prompt.Contains("E  Open door") || !prompt.Contains(CarEntry.BackSeatPrompt)) { Fail($"the prompt at the driver's door is '{prompt}' (entry '{s.CarEntry.Prompt}', panels '{s.Panels.Prompt}')"); yield break; }
                yield return rig.Tap(Key.E);
                yield return rig.Seconds((float)door.OpenSeconds + 0.4f);
                if (worked.Shown(door.Id) < 0.9f) { Fail("E did not open the driver's door"); yield break; }
                {
                    // from ahead and above the driver's side (Unity +X), clear of a parked row beside it
                    Vector3 c = car.Model.position, f = car.Model.forward, r = car.Model.right;
                    yield return WorldShot("60-doors-hood-open", c + f * 4.8f + r * 1.2f + Vector3.up * 3.3f, c + r * 0.5f + Vector3.up * 0.6f + f * 0.3f, 55f);
                }
                rig.Set(Key.LeftShift, true);
                yield return rig.Tap(Key.F);
                rig.Set(Key.LeftShift, false);
                for (float until = Time.time + 15f; s.CarEntry.State != CarEntry.Phase.Seated && s.CarEntry.State != CarEntry.Phase.OnFoot && Time.time < until;) yield return null;
                if (s.CarEntry.State != CarEntry.Phase.Seated || !s.CarEntry.Riding) { Fail($"Shift+F did not seat the player as a passenger ({s.CarEntry.State}, {s.CarEntry.Message})"); yield break; }
                string seat = s.CarEntry.ClaimSeat.id;
                if (s.CarEntry.ClaimSeat.role != CarEntry.Rear) Fail($"Shift+F at the driver's door took '{seat}', not the seat behind it");
                yield return rig.Seconds(0.8f);
                {
                    Vector3 at = car.Model.TransformPoint(CarFrame.Point(s.CarEntry.ClaimSeat.anchors.seat)) + Vector3.up * 0.35f;
                    // across the car through both side windows, from the side away from the seat, and from behind
                    Vector3 r = car.Model.right, f = car.Model.forward;
                    float away = -Mathf.Sign(Vector3.Dot(at - car.Model.position, r));
                    yield return WorldShot("61-rear-seat", at + r * (away * 2.8f) + f * 0.5f + Vector3.up * 0.4f, at, 45f);
                    yield return WorldShot("61b-rear-seat-behind", at - f * 3.8f + r * (away * 0.6f) + Vector3.up * 0.9f, at, 45f);
                }
                Say(FormattableString.Invariant($"doors: {car.Data.Id}: bonnet and driver's door opened with E ({s.Panels.Uses} uses), Shift+F into {seat}, seat error {s.CarEntry.Log.Enter.SeatErrM * 100f:0.0} cm; engine {(car.Running ? "on" : "off")}, input {car.AcceptInput}"));
                yield return GetOut();
                if (Failed) yield break;
                Say($"doors: out of {seat} through {s.CarEntry.Log.ExitSeat} ({s.CarEntry.Log.ExitDoor})");
            }
        }
    }
}
