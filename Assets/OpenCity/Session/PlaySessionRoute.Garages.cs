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
            const string GarageLegId = "seagrape-1";

            /// <summary>
            /// Lane garages (BACKLOG 28, 69), about 70 s: a hatch in the street in front of the Seagrape Lock-ups; the player gets in,
            /// drives slowly up over the kerb and into the garage and stops. The store runs by itself: the dip to black, he stands at
            /// the door, the door comes down (a shot), the car is his and the game autosaves (a shot of the line). F9 loads that save:
            /// the same hatch stands in its bay (the door rolls up as he stands there, a shot through it). Then he gets in, backs it out
            /// onto the apron and gets out: it is his car on the street, and the pause map marks it and the garages (a shot). Fails
            /// when the store or the load does not keep the car, or the map has no marker for it.
            /// </summary>
            IEnumerator GaragesLeg()
            {
                meter.Begin("garages");
                var host = s.Garages;
                var spot = GarageHost.SpotOf(GarageLegId);
                if (host == null || !spot.HasValue || host.Building(GarageLegId) == null) { Fail("garages: no garages in the session"); yield break; }
                var g = spot.Value;
                double fx = Math.Sin(g.Yaw), fz = Math.Cos(g.Yaw);
                // own start on the street 12 m out from the door, the traffic near it cleared
                yield return OwnStart("garages", g.X - fx * 12 + 3, g.Z - fz * 12, g.Yaw);
                if (Failed) yield break;
                KeepAliveAll();
                // a garage turns a wanted man away ('Lose the police first'): an earlier leg's crime (witnesses still on the phone on
                // MINIMAL) is forgotten here, and again just before the stop, so this leg tests storing, not the refusal
                if (s.Crime != null && (s.Crime.Stars > 0 || s.Crime.Reporting)) { Say("garages: wanted from an earlier leg, cleared"); s.Crime.ClearWanted(); }
                var traffic = s.Runner.Traffic;
                foreach (var c in traffic.Cars.Where(c => c.Role == "civilian").ToList())
                    if (Math.Abs(c.Pose.X - g.X) < 60 && Math.Abs(c.Pose.Z - (g.Z - fz * 9)) < 14) traffic.Remove(c.Id, "smoke-garages");
                var b = host.Building(GarageLegId);
                Quaternion inward = CitySetup.UnityYaw(g.Yaw);
                Vector3 start = s.City.Ground(g.X - fx * 10.5, g.Z - fz * 10.5);
                var car = PlayerCar.Spawn("mote_hatch", start + Vector3.up * 0.1f, inward, null, "#c8553d");
                CarVehicleLeg.Park(car);
                CarEntry.Register(car);
                s.Cars.Add(car);
                yield return rig.Seconds(1f);
                int owned = host.Owned.Cars.Count, stores = host.Stores, saved = s.Saves.Saves;
                yield return GetIn(car, "64-garage");
                if (Failed) yield break;

                // up over the kerb and in, slowly, along the door's middle
                float t0 = Time.time;
                for (float until = Time.time + 20f; Time.time < until;)
                {
                    Vector3 local = b.transform.InverseTransformPoint(car.Rig.Body.worldCenterOfMass);
                    if (local.z >= 3.3f) break;
                    Vector2 aim = s.City.Js(b.transform.TransformPoint(new Vector3(0f, 0f, Mathf.Max(local.z + 6f, 5f))));
                    Vector2 me = s.City.Js(car.Rig.Body.worldCenterOfMass);
                    float yaw = CitySetup.JsYaw(car.Model);
                    float bearing = Mathf.Atan2(aim.x - me.x, aim.y - me.y);
                    float error = Mathf.DeltaAngle(yaw * Mathf.Rad2Deg, bearing * Mathf.Rad2Deg);
                    float speed = car.Rig.Body.linearVelocity.magnitude;
                    bool w = speed < (local.z < -2f ? 2.6f : 1.8f), left = error > 4f, right = error < -4f;
                    rig.Keys(new[] { w ? Key.W : Key.None, left ? Key.A : right ? Key.D : Key.None }.Where(k => k != Key.None).ToArray());
                    yield return null;
                }
                if (s.Crime != null) s.Crime.ClearWanted();
                rig.Keys(Key.Space);
                for (float until = Time.time + 4f; car.Rig.Body.linearVelocity.magnitude > 0.2f && Time.time < until;) yield return null;
                rig.Keys();
                Vector3 inside = b.transform.InverseTransformPoint(car.Rig.Body.worldCenterOfMass);
                Say(FormattableString.Invariant($"garages: drove in in {Time.time - t0:0.0} s, the hatch at ({inside.x:0.00}, {inside.z:0.00}) in the garage's frame, inside '{host.Inside(car)}', impacts {car.Rig.Crashes.Impacts}"));
                for (float until = Time.time + 3f; !host.Working && host.Stores == stores && Time.time < until;) yield return null;
                if (!host.Working && host.Stores == stores) { Fail($"garages: stopped in the garage, nothing was stored (inside '{host.Inside(car)}', refusal '{host.LastRefusal}', seated {s.CarEntry.State})"); yield break; }
                // the door comes down in front of him
                for (float until = Time.time + 6f; host.Working && (host.Fade > 0.01f || b.Open > 0.55f) && Time.time < until;) yield return null;
                yield return Shot("64a-garage-door-closing");
                for (float until = Time.time + 6f; host.Working && Time.time < until;) yield return null;
                yield return rig.Seconds(0.3f);
                var mine = host.LastStored;
                Say(FormattableString.Invariant($"garages: stored {mine?.Id} ({mine?.Model}, {mine?.Paint}) in {mine?.Garage} bay {mine?.Bay}, door {b.Open:0.00}, {host.Owned.Cars.Count} owned, saves {saved} -> {s.Saves.Saves}, toast '{s.Saves.Toast}', player on foot {s.CarEntry.State == CarEntry.Phase.OnFoot}"));
                if (host.Stores != stores + 1 || mine == null || host.Owned.Cars.Count != owned + 1) { Fail("garages: the hatch was not stored as his"); yield break; }
                if (mine.Model != "mote_hatch" || mine.Paint != car.Paint || mine.Garage != GarageLegId) Fail($"garages: stored as {mine.Model} {mine.Paint} in {mine.Garage}");
                if (b.Open > 0.01f) Fail(FormattableString.Invariant($"garages: the door did not come down ({b.Open:0.00})"));
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) Fail("garages: the player is still in the car");
                if (s.Saves.Saves != saved + 1) Fail($"garages: no autosave after the store ('{s.Saves.Toast}', refusal '{s.Saves.LastRefusal}')");
                yield return Shot("64b-garage-stored");
                if (Failed) yield break;

                // F9: the autosave back; the same hatch in its bay
                int loads = s.Saves.Loads;
                yield return rig.Tap(Key.F9);
                for (float until = Time.realtimeSinceStartup + 30f; s.Saves.Loads == loads && Time.realtimeSinceStartup < until;) yield return null;
                for (float until = Time.realtimeSinceStartup + 5f; s.Saves.Loading && Time.realtimeSinceStartup < until;) yield return null;
                if (s.Saves.Loads != loads + 1) { Fail("garages: F9 did not load the garage's autosave"); yield break; }
                yield return rig.Seconds(2.2f); // the door rolls up as he stands there
                var back = host.Live(mine.Id);
                Say(FormattableString.Invariant($"garages: after F9: {host.Owned.Cars.Count} owned, {mine.Id} {(back != null ? "back as " + back.Data.Id + " " + back.Paint + " inside '" + host.Inside(back) + "'" : "not in the world")}, door {b.Open:0.00}"));
                if (back == null || back.Data.Id != "mote_hatch" || back.Paint != mine.Paint || host.Inside(back) != GarageLegId) { Fail("garages: the stored hatch is not in its garage after the load"); yield break; }
                Vector3 bay = host.BayPoint(GarageLegId, mine.Bay);
                yield return WorldShot("64c-garage-after-load", b.transform.TransformPoint(new Vector3(1.2f, 1.9f, -6.5f)), bay + Vector3.up * 0.7f, 55f);

                // out again: in, back it out onto the apron, out; his car on the street, on the map
                yield return GetIn(back, "64d-garage");
                if (Failed) yield break;
                for (float until = Time.time + 12f; Time.time < until;)
                {
                    Vector3 local = b.transform.InverseTransformPoint(back.Rig.Body.worldCenterOfMass);
                    if (local.z <= -0.9f) break;
                    rig.Keys(back.Rig.Body.linearVelocity.magnitude < 1.6f ? Key.S : Key.None);
                    yield return null;
                }
                rig.Keys(Key.Space);
                for (float until = Time.time + 3f; back.Rig.Body.linearVelocity.magnitude > 0.2f && Time.time < until;) yield return null;
                rig.Keys();
                yield return GetOut();
                if (Failed) yield break;
                yield return rig.Seconds(1.2f); // the 2 Hz tick sees it out
                var street = host.Owned.Find(mine.Id);
                Say(FormattableString.Invariant($"garages: backed out: {street?.Where}, at JS ({street?.Place.X:0.0}, {street?.Place.Z:0.0})"));
                if (street == null || !street.OnStreet) Fail($"garages: the hatch driven out is not his car on the street ({street?.Where})");
                var map = s.Map;
                yield return rig.Tap(Key.M);
                for (int i = 0; i < 4; i++) yield return null;
                bool marked = s.Missions.Model.Blips.Any(m => m.Kind == OpenCity.Hud.BlipKind.OwnedCar) && s.Missions.Model.Blips.Any(m => m.Kind == OpenCity.Hud.BlipKind.Garage);
                yield return Shot("64e-garage-map");
                yield return rig.Tap(Key.M);
                if (map != null && map.Open) Fail("garages: M did not shut the map");
                if (!marked) Fail("garages: the map has no owned-car or garage marker");
                meter.Skip();
            }
        }
    }
}
