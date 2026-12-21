using System;
using System.Collections;
using System.Linq;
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
            /// BACKLOG 106 (--skip=firetruck leaves it out), about 2 min: a hatch parked on the kerb takes rounds in its engine bay until it
            /// burns and blows up. The fire truck comes with its bar flashing (a shot as it pulls up), throws water on the wreck (a shot)
            /// until it is out, and the player across the street walks round to its door and takes it with F (the seat, the kit on the
            /// stolen truck, a shot), drives it off and leaves it. Fails when no truck comes, when the wreck is not put out, or when the
            /// truck cannot be taken, has lost its kit, or does not drive.
            /// </summary>
            IEnumerator FireTruckLeg()
            {
                meter.Begin("fire-truck");
                var fire = s.Fire;
                var wrecks = s.Wrecks;
                if (fire == null || wrecks == null) { Fail("no fire response or no car wrecks in the session"); yield break; }
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = false; }
                yield return OwnStart("fire-truck", PlaySession.Starts[0]);
                if (Failed) yield break;
                Tow("fire-truck");
                KeepAliveAll();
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
                    break;
                }
                if (car == null) { Fail("fire truck: no free kerb spot for the car to burn"); yield break; }
                yield return rig.Seconds(1.2f);
                Vector2 js = s.City.Js(car.Model.position);
                Vector3 stand = s.City.Ground(FarKerbX, js.y - 9) + Vector3.up * 0.05f, look = car.Model.position - stand;
                s.Motor.Teleport(stand, Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg);
                yield return rig.Seconds(0.5f);

                // alight, and the fuse
                fire.enabled = true;
                int sent = fire.Dispatches, came = fire.Arrivals, put = fire.PutOut, water = CarFireEffects.Get().WaterPuffs;
                var an = CarFireAnchors.Of(car.Data.Id);
                for (int i = 0; i < 40 && !car.Burn.Burning; i++) { wrecks.HitCar(car, car.Model.TransformPoint(an.Engine + Vector3.up * CarFireAnchors.UnderHood), 0.105, false); yield return rig.Seconds(0.08f); }
                if (!car.Burn.Burning) { Fail($"fire truck: the hatch does not catch fire ({car.Burn.Stage})"); yield break; }
                float alight = Time.time;
                string State() { var t = fire.TruckId != null ? s.Runner.Traffic.Get(fire.TruckId) : null; return t == null ? $"{fire.State}, no truck, {fire.Calls} calls" : FormattableString.Invariant($"{fire.State}, {fire.TruckId} at JS ({t.Pose.X:0.0}, {t.Pose.Z:0.0}) {t.Speed:0.0} m/s, {fire.Calls} calls"); }

                // it comes: watched from the kerb, a shot once it is near
                for (float until = Time.time + 45f; fire.Dispatches == sent && Time.time < until;) { KeepAliveAll(); yield return null; }
                if (fire.Dispatches == sent) { Fail($"fire truck: none was sent within 45 s of the fire ({State()})"); yield break; }
                Say(FormattableString.Invariant($"fire truck: {fire.TruckId} sent {Time.time - alight:0.0} s after the car caught fire"));
                bool shot = false, siren = false;
                Vector3 wreckAt = car.Model.position;
                for (float until = Time.time + FireResponse.LongestDrive + 10f; fire.Arrivals == came && Time.time < until;)
                {
                    KeepAliveAll();
                    siren |= fire.SirenPlaying;
                    var t = fire.TruckId != null ? s.Runner.Traffic.Get(fire.TruckId) : null;
                    if (t == null && fire.State == FireResponse.Phase.Idle) break;
                    if (t != null)
                    {
                        s.Runner.EnginePose(t, out Vector3 p, out Quaternion r);
                        FaceAt(p);
                        if (!shot && Flat(p, wreckAt) < 38f)
                        {
                            shot = true;
                            yield return WorldShot("70-firetruck-coming", p + r * new Vector3(-4.6f, 0f, 9.5f) + Vector3.up * 2.4f, p + Vector3.up * 1.8f, 55f);
                        }
                    }
                    yield return null;
                }
                if (fire.Arrivals == came) { Fail($"fire truck: it never got to the fire ({State()})"); yield break; }
                if (!siren) Fail("fire truck: no siren was heard on its way");
                string id = fire.TruckId;
                var truck = s.Runner.Traffic.Get(id);
                s.Runner.EnginePose(truck, out Vector3 at0, out Quaternion rot);
                Say(FormattableString.Invariant($"fire truck: there {Time.time - alight:0.0} s after the fire started, {Flat(at0, wreckAt):0.0} m from the wreck"));
                FaceAt(wreckAt);
                for (float until = Time.time + 15f; CarFireEffects.Get().WaterPuffs - water < 20 && Time.time < until;) yield return null;
                if (CarFireEffects.Get().WaterPuffs - water < 20) { Fail($"fire truck: it throws no water ({State()})"); yield break; }
                Vector3 mid = (at0 + wreckAt) * 0.5f, across = Vector3.ProjectOnPlane(s.Motor.transform.position - mid, Vector3.up).normalized;
                yield return Shot("71-firetruck-player-view");
                yield return WorldShot("72-firetruck-water", mid + across * 11f + Vector3.up * 3.2f, mid + Vector3.up * 1.6f, 62f);
                yield return Fps("by the fire truck");
                for (float until = Time.time + 25f; fire.PutOut == put && Time.time < until;) { KeepAliveAll(); yield return null; }
                if (fire.PutOut == put) { Fail($"fire truck: the wreck was not put out ({State()})"); yield break; }

                // the player takes it: at its passenger's door as from the pavement, F
                truck = s.Runner.Traffic.Get(id);
                if (truck == null) { Fail("fire truck: it went before the player got to it"); yield break; }
                s.Runner.EnginePose(truck, out at0, out rot);
                string model = OpenCity.Traffic.CarCatalog.Models[OpenCity.Traffic.CarCatalog.ModelOf(truck)];
                Say(FormattableString.Invariant($"fire truck: the wreck is out {Time.time - alight:0.0} s after the fire started; the player goes to the {model}'s door"));
                int steals = s.Jack.Steals;
                bool Offered() => s.Leg.Hud().Prompt.StartsWith(CarJack.StealPrompt, StringComparison.Ordinal);
                foreach (string which in new[] { CarEntry.Driver, CarEntry.Passenger })
                {
                    var seat = CarEntryData.Car(model)?.Seat(which);
                    if (seat?.entry == null) continue;
                    Vector3 door = at0 + rot * CarFrame.Point(seat.entry), outward = Vector3.ProjectOnPlane(Vector3.Project(door - at0, rot * Vector3.right), Vector3.up).normalized;
                    var spot = OpenCity.Wanted.CrimeReporter.Js(door + outward * 0.5f);
                    TreeClearTraffic(door, "smoke-firetruck");
                    s.Motor.Teleport(s.City.Ground(spot.X, spot.Z) + Vector3.up * 0.05f, Mathf.Atan2(-outward.x, -outward.z) * Mathf.Rad2Deg);
                    for (float until = Time.time + 1.5f; !Offered() && Time.time < until;) yield return null;
                    if (Offered()) break;
                }
                if (!Offered()) { Fail($"fire truck: no steal prompt at its doors ('{s.Leg.Hud().Prompt}', {State()})"); yield break; }
                yield return Shot("73-firetruck-door");
                yield return rig.Tap(Key.F);
                if (s.Jack.Steals != steals + 1 || s.Jack.StolenId != id) { Fail($"fire truck: F took {(s.Jack.Steals == steals ? "nothing" : s.Jack.StolenId)}, not {id}"); yield break; }
                for (float until = Time.time + 25f; s.CarEntry.State != CarEntry.Phase.Seated && Time.time < until;) yield return null;
                if (s.CarEntry.State != CarEntry.Phase.Seated) { Fail($"fire truck: the player did not get to its wheel ({s.CarEntry.State}, {s.CarEntry.Message})"); yield break; }
                var stolen = s.CarEntry.Car;
                var kit = stolen != null && stolen.Model != null ? stolen.Model.Find("FireKit") : null;
                if (kit == null) { Fail($"fire truck: the stolen {(stolen != null ? stolen.Data.Id : "car")} has no kit"); yield break; }
                Vector3 from = stolen.Model.position;
                yield return WorldShot("74-firetruck-stolen", from + stolen.Model.forward * 9f - stolen.Model.right * 6.5f + Vector3.up * 3.4f, from + Vector3.up * 1.8f, 55f);
                yield return WorldShot("75-firetruck-stolen-rear", from - stolen.Model.forward * 9f - stolen.Model.right * 6f + Vector3.up * 4.6f, from + Vector3.up * 2f, 55f);
                TreeClearTraffic(from, "smoke-firetruck");
                float ahead = Room(stolen, stolen.Model.forward), behind = Room(stolen, -stolen.Model.forward);
                bool back = ahead < 10f && behind > ahead;
                rig.Keys(back ? Key.S : Key.W);
                yield return rig.Seconds(3f);
                rig.Keys(Key.Space);
                for (float until = Time.time + 6f; stolen.Rig.Body.linearVelocity.magnitude > 0.3f && Time.time < until;) yield return null;
                rig.Keys();
                float moved = (stolen.Model.position - from).magnitude;
                Say(FormattableString.Invariant($"fire truck: taken with its kit, driven {(back ? "back" : "off")} {moved:0.0} m; response {fire.State}"));
                if (moved < 1.5f) Fail(FormattableString.Invariant($"fire truck: the stolen truck moved only {moved:0.0} m"));
                if (fire.TruckId != null) Fail($"fire truck: the response still counts the stolen truck ({State()})");
                yield return GetOut();
                if (Failed) yield break;
                fire.enabled = false;
                foreach (var c in new[] { stolen, car })
                {
                    if (c == null) continue;
                    CarEntry.Unregister(c);
                    s.Cars.Remove(c);
                    UnityEngine.Object.Destroy(c.gameObject);
                }
                if (s.Crime != null) s.Crime.Level.Clear();
                KeepAliveAll();
                yield return rig.Seconds(0.3f);
            }
        }
    }
}
