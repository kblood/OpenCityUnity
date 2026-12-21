using System;
using System.Collections;
using System.Linq;
using GameSystems.Traffic;
using OpenCity.Look;
using OpenCity.MissionCars;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    public static partial class PlaySessionRoute
    {
        /// <summary>The cars lane car-models brought in (BACKLOG 24), each driven by the models leg.</summary>
        public static readonly string[] NewModels = { "linden_saloon", "skarv_gt", "tolvan_box" };

        sealed partial class Play
        {
            /// <summary>
            /// Lane car-models (BACKLOG 24; --skip=models leaves it out), about 40 s a car: each of the Linden saloon, the Skarv GT and the
            /// Tolvan box truck parked on a free kerb spot (a shot), F from the sidewalk into it (the door and seated shots), driven 40 m
            /// down the lane beside the kerb with W, A, S, D (a shot on the way), F out, then Shift+F into its passenger seat (a shot) and F
            /// out again; the car goes before the next. Fails when a car cannot be entered, driven, sat in as a passenger or left.
            /// </summary>
            IEnumerator ModelsLeg()
            {
                meter.Begin("models");
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = false; }
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                // the street these cars pull out onto, cleared of the earlier legs' cars: the doors leg's vireo on the next kerb spot and
                // the wreck leg's burnt-out halden 20 m on stood in the way of the Linden and the truck (150 s each, vehicles smoke)
                Tow("models");
                double fromZ = WreckSpotsZ.Min() - 12, toZ = WreckSpotsZ.Max() + 70;
                var inTheWay = CarEntry.Cars.Where(o =>
                {
                    if (o == null || o.Model == null || o == s.CarEntry.Car) return false;
                    Vector2 js = s.City.Js(o.Model.position);
                    return js.x > WreckKerbX - 3.0 && js.x < WreckKerbX + 5.5 && js.y > fromZ && js.y < toZ;
                }).ToList();
                foreach (var o in inTheWay)
                {
                    CarEntry.Unregister(o);
                    s.Cars.Remove(o);
                    UnityEngine.Object.Destroy(o.gameObject);
                }
                if (inTheWay.Count > 0) Say($"models: cleared {inTheWay.Count} earlier leg car(s) off the kerb and lane ({string.Join(", ", inTheWay.Select(o => o.Data.Id))})");
                yield return null;
                foreach (string id in NewModels)
                {
                    yield return OneModel(id);
                    if (Failed) yield break;
                }
            }

            /// <summary>
            /// Lane night-manifest: the Linden's and Skarv's lamps at dusk (the light turned down for two shots and back up): the engine and the
            /// lamps on, from behind (the tail lamps go across the boot lid's edge, not only the corners) and from the front (the daytime strips).
            /// </summary>
            IEnumerator DuskLamps(string tag, PlayerCar car, Vector3 dims)
            {
                var look = s.City.Look;
                if (look == null) yield break;
                float night = look.Night;
                bool lights = car.Lights, running = car.Running;
                look.Night = 0.6f;
                car.Lights = car.Running = true;
                yield return rig.Seconds(0.8f);
                Vector3 c = car.Model.position, f = car.Model.forward, r = car.Model.right;
                Vector3 mid = c + Vector3.up * (dims.y * 0.5f);
                yield return WorldShot(tag + "-dusk-rear", c - f * (dims.z * 0.5f + 3.4f) - r * 1.4f + Vector3.up * 1.5f, mid, 42f);
                yield return WorldShot(tag + "-dusk-front", c + f * (dims.z * 0.5f + 3.4f) - r * 1.4f + Vector3.up * 1.3f, mid, 42f);
                look.Night = night;
                car.Lights = lights;
                car.Running = running;
                yield return rig.Seconds(0.8f);
            }

            IEnumerator OneModel(string id)
            {
                string tag = "62-" + VehicleClips.Short(id);
                var dims = CarCatalog.Load(id).DimensionsM;
                // a kerb spot with room for the whole car (the truck is 7.6 m long)
                PlayerCar car = null;
                var half = new Vector3(dims.x / 2f + 0.2f, 0.8f, dims.z / 2f + 0.3f);
                // and room ahead to pull out: the doors leg leaves its vireo on the next spot (316), and the pilot's way out of 307.5
                // ran into it, so the Linden stood there 150 s (vehicles smoke, both tiers)
                bool RoomAhead(double z) => !CarEntry.Cars.Any(o =>
                {
                    if (o == null || o.Model == null) return false;
                    Vector2 js = s.City.Js(o.Model.position);
                    double ahead = js.y - z;
                    return Math.Abs(js.x - WreckKerbX) < 3.0 && ahead > -(dims.z / 2 + 3.0) && ahead < dims.z / 2 + 16.0;
                });
                var spots = WreckSpotsZ.Where(RoomAhead).Concat(WreckSpotsZ.Where(z => !RoomAhead(z))).ToArray();
                if (!RoomAhead(spots[0])) Say($"models: WARNING no kerb spot with room ahead for the {id}; trying the free ones");
                foreach (double z in spots)
                {
                    Vector3 at = s.City.Ground(WreckKerbX, z);
                    Quaternion yaw = CitySetup.UnityYaw(0);
                    if (Physics.CheckBox(at + Vector3.up * (half.y + 0.3f), half, yaw, Physics.DefaultRaycastLayers & ~(1 << 2), QueryTriggerInteraction.Ignore)) continue;
                    car = PlayerCar.Spawn(id, at + Vector3.up * 0.1f, yaw);
                    CarVehicleLeg.Park(car);
                    CarEntry.Register(car);
                    s.Cars.Add(car);
                    break;
                }
                if (car == null) { Fail($"models: no free kerb spot for the {id}"); yield break; }
                yield return rig.Seconds(1.2f);
                s.Crime?.Level.Clear();
                Vector3 c = car.Model.position, f = car.Model.forward, r = car.Model.right;
                float len = dims.z;
                // the sidewalk is on the car's Unity +x (JS west, the driver's side: CitySetup.Js negates x), the lane on its -x
                // the shot from over the lane: the sidewalk side has a lamp post at every slot
                yield return WorldShot(tag + "-parked", c + f * (len * 0.5f + 3.2f) - r * 3.4f + Vector3.up * (dims.y + 0.6f), c + Vector3.up * (dims.y * 0.45f), 50f);
                if (id != "tolvan_box") yield return DuskLamps(tag, car, dims);

                s.Motor.Teleport(c - f * (len * 0.5f + 1.2f) + r * (dims.x * 0.5f + 1.0f) + Vector3.up * 0.05f, Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg);
                yield return rig.Seconds(0.4f);

                // F: in, along the lane, out
                yield return GetIn(car, tag);
                if (Failed) yield break;
                Vector2 pos = s.City.Js(car.Model.position);
                double pull = ArcS(South, pos.x, pos.y);
                var lane = s.Roads.ById.Get(South);
                double end = Math.Min(lane.Length - 4, pull + 18 + 40);
                yield return LookBack(South, pull);
                // and the wait for a gap: a traffic car that came alongside just as the pilot pulled out stopped there for the nose, and
                // the pilot waited for it in turn (150 s, vehicles smoke on MINIMAL); one standing behind (a queue) cannot come alongside
                {
                    Vector3 along0 = car.Model.forward, outward = -car.Model.right;
                    along0.y = 0f;
                    along0.Normalize();
                    outward.y = 0f;
                    outward.Normalize();
                    string Beside()
                    {
                        foreach (var t in s.Runner.Traffic.Cars)
                        {
                            s.Runner.EnginePose(t, out Vector3 q, out _);
                            Vector3 dq = q - car.Model.position;
                            dq.y = 0f;
                            float a = Vector3.Dot(dq, along0), o = Vector3.Dot(dq, outward);
                            if (t.Speed < 1.0 && a < -(dims.z * 0.5f + 1.5f)) continue; // standing behind it (a queue at the lights)
                            if (o > 1f && o < 4.6f && a > -35f && a < dims.z * 0.5f + 8f)
                                return FormattableString.Invariant($"{t.Id} {a:0.0} m along, {o:0.0} m out, {t.Speed * 3.6:0} km/h");
                        }
                        return null;
                    }
                    float looked = Time.time;
                    string way = Beside();
                    for (float until = Time.time + 45f; way != null && Time.time < until; way = Beside()) yield return rig.Seconds(0.25f);
                    if (way != null) Say("models: WARNING the lane did not clear in 45 s, pulling out anyway: " + way);
                    else if (Time.time - looked > 0.1f) Say(FormattableString.Invariant($"models: the lane cleared after {Time.time - looked:0.0} s"));
                }
                var pilot = PilotFor(s, car).Point(pos.x, pos.y).Point(pos.x + 0.3, pos.y + 4).Point(pos.x + 2.2, pos.y + 12);
                if (end <= pull + 22 || !pilot.Lanes(South, pull + 18, South, end)) { Fail($"models: no lane ahead of the {id} to drive"); yield break; }
                float whole = pilot.Length;
                bool shot = false;
                float topSpeed = 0f;
                yield return DriveAlong(pilot, at =>
                {
                    topSpeed = Mathf.Max(topSpeed, (float)car.Rig.SignedSpeed);
                    if (!shot && at > whole * 0.55f) { shot = true; return Shot(tag + "-driving"); }
                    return null;
                });
                if (Failed) yield break;
                Vector2 now = s.City.Js(car.Model.position);
                float moved = (now - pos).magnitude;
                Say(FormattableString.Invariant($"models: {id} entered ({s.CarEntry.Log.Enter.SeatErrM * 100f:0.0} cm seat error), driven {moved:0} m along the lane, top {topSpeed * 3.6f:0} km/h"));
                if (moved < 20f) { Fail($"models: the {id} moved only {moved:0.0} m"); yield break; }
                yield return GetOut();
                if (Failed) yield break;
                yield return Shot(tag + "-out");

                // Shift+F at the passenger's door: that seat, then out. Out of the driver's door he is on the far side: round the car's
                // nearer end first (WalkTo goes straight, into the body)
                var data = CarEntryData.Car(id);
                {
                    Vector3 me = car.Model.InverseTransformPoint(s.Motor.transform.position);
                    float side = Mathf.Sign(CarFrame.Point(data.Seat(CarEntry.Passenger).entry).x), wide = dims.x * 0.5f + 0.9f;
                    float front = dims.z * 0.5f + (float)(car.Data.Tuning != null ? car.Data.Tuning.ChassisOffsetM.Z : 0) + 1.0f;
                    float back = front - dims.z - 2.0f;
                    if (Mathf.Sign(me.x) != side && Mathf.Abs(me.x) >= 0.3f)
                    {
                        float endZ = Mathf.Abs(me.z - front) <= Mathf.Abs(me.z - back) ? front : back;
                        yield return rig.WalkTo(() => car.Model.TransformPoint(new Vector3(-side * wide, 0f, endZ)), 0.6f, 12f);
                        yield return rig.WalkTo(() => car.Model.TransformPoint(new Vector3(side * wide, 0f, endZ)), 0.6f, 12f);
                    }
                }
                yield return rig.WalkTo(() => car.Model.TransformPoint(CarFrame.Point(data.Seat(CarEntry.Passenger).entry)), 0.35f, 20f);
                yield return rig.Seconds(0.4f);
                rig.Set(Key.LeftShift, true);
                yield return rig.Tap(Key.F);
                rig.Set(Key.LeftShift, false);
                for (float until = Time.time + 15f; s.CarEntry.State != CarEntry.Phase.Seated && s.CarEntry.State != CarEntry.Phase.OnFoot && Time.time < until;) yield return null;
                for (float until = Time.time + 15f; s.CarEntry.State != CarEntry.Phase.Seated && Time.time < until;) yield return null;
                if (s.CarEntry.State != CarEntry.Phase.Seated || !s.CarEntry.Riding || s.CarEntry.Car != car)
                {
                    Fail($"models: Shift+F did not seat the player as a passenger of the {id} ({s.CarEntry.State}, {s.CarEntry.Message})");
                    yield break;
                }
                string seat = s.CarEntry.ClaimSeat.id;
                if (seat != CarEntry.Passenger) { Fail($"models: Shift+F at the {id}'s passenger door took '{seat}', not the front passenger's seat"); yield break; }
                yield return rig.Seconds(0.8f);
                {
                    Vector3 at = car.Model.TransformPoint(CarFrame.Point(s.CarEntry.ClaimSeat.anchors.seat)) + Vector3.up * 0.35f;
                    Vector3 cr = car.Model.right, cf = car.Model.forward;
                    float away = -Mathf.Sign(Vector3.Dot(at - car.Model.position, cr));
                    yield return WorldShot(tag + "-passenger", at + cr * (away * (dims.x * 0.5f + 1.6f)) + cf * 0.8f + Vector3.up * 0.5f, at, 45f);
                }
                yield return GetOut();
                if (Failed) yield break;
                Say($"models: {id}: Shift+F into {seat}, out through {s.CarEntry.Log.ExitDoor}; {(seat == CarEntry.Passenger ? "the front passenger's seat" : "not the front passenger's seat")}");
                CarEntry.Unregister(car);
                s.Cars.Remove(car);
                UnityEngine.Object.Destroy(car.gameObject);
                yield return rig.Seconds(0.3f);
            }
        }
    }
}
