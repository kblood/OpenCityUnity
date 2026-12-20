using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameSystems.Smashables;
using OpenCity.Crowd;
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
            /// Lane smash-props (BACKLOG 85; --skip=smash leaves it out), in the vehicles group: the player's car, through the keys (W, then
            /// Space), into a street bin, a hydrant and a lamp of the city near by, each from 16 m back on a clear run angled in from the
            /// road: the bin tumbles and spills (80), the hydrant breaks off and sprays (81), the lamp snaps and falls with its light out
            /// (82). Said, not failed: a prop with no clear run in reach, one the car did not break. The rules are GameSystems
            /// smashables' (tested there); PlayMode tests break a lamp and stop a car at a bollard.
            /// </summary>
            IEnumerator SmashLeg()
            {
                meter.Begin("smash");
                var smash = s.Smash;
                if (smash == null) { Fail("no street smash in the session"); yield break; }
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = false; }
                Say($"smash: {smash.PropCount} props in the loaded tiles ({smash.Tier.Name}: {smash.Tier.LiveDebris} moving, {smash.Tier.Pieces} pieces, {smash.Tier.Jets} jets)");

                PlayerCar car = null;
                var runs = new[] { (SmashKind.Bin, "80-smash-bin", 0.3f), (SmashKind.Hydrant, "81-smash-hydrant", 1.4f), (SmashKind.Lamp, "82-smash-lamp", 0.55f) };
                int broke = 0;
                foreach (var (kind, shot, delay) in runs)
                {
                    if (Failed) yield break;
                    var looked = System.Diagnostics.Stopwatch.StartNew();
                    bool runFound = FindRun(smash, kind, car, out var prop, out Vector3 start, out Vector3 dir, out Vector3 road);
                    Say(FormattableString.Invariant($"smash: looked for a {SmashKinds.Name(kind)} run in {looked.Elapsed.TotalMilliseconds:0} ms"));
                    if (!runFound)
                    {
                        Say($"smash: no {SmashKinds.Name(kind)} with a clear run within {RunReach} m; left out");
                        continue;
                    }
                    var rot = Quaternion.LookRotation(dir, Vector3.up);
                    if (car == null)
                    {
                        car = PlayerCar.Spawn("vireo_coupe", start, rot);
                        CarVehicleLeg.Park(car);
                        CarEntry.Register(car);
                        s.Cars.Add(car);
                        yield return rig.Seconds(0.8f);
                        Vector3 door = car.Model.position - car.Model.right * 1.6f;
                        s.Motor.Teleport(door + Vector3.up * 0.05f, car.Model.eulerAngles.y);
                        yield return rig.Seconds(0.4f);
                        yield return GetIn(car, "80-smash-car");
                        if (Failed) yield break;
                    }
                    else
                    {
                        car.Place(start, rot);
                        yield return rig.Seconds(0.6f);
                    }
                    double health = car.Rig.Damage.Health;
                    // nobody walks into the run: wait a little for the corridor to clear, else leave this prop out
                    bool clear = false;
                    for (float until = Time.time + 6f; !(clear = !WalkerIn(start, dir, Flat(start, prop.World))) && Time.time < until;) yield return null;
                    if (!clear)
                    {
                        Say($"smash: walkers kept to the {SmashKinds.Name(kind)}'s run; left out");
                        continue;
                    }
                    rig.Keys(Key.W);
                    float hitAt = -1f, speed = 0f;
                    for (float until = Time.time + 6f; Time.time < until && !Failed;)
                    {
                        speed = new Vector2(car.Rig.Body.linearVelocity.x, car.Rig.Body.linearVelocity.z).magnitude;
                        if (prop.State == StreetSmash.PropState.Broken) { hitAt = Time.time; break; }
                        // past it (it missed, or something turned the car): stop driving on into the street
                        if (Vector3.Dot(car.Model.position - prop.World, dir) > 1f || Flat(car.Model.position, start) > RunBack + 4f) break;
                        yield return null;
                    }
                    if (hitAt < 0f)
                    {
                        yield return Stop(car);
                        Say(FormattableString.Invariant($"smash: the car ({speed:0.0} m/s) did not break the {SmashKinds.Name(kind)} at {prop.World.x:0.0},{prop.World.z:0.0}"));
                        continue;
                    }
                    broke++;
                    rig.Keys();
                    // the shot: from the road, across the car's path, at the prop as it goes
                    Vector3 across = Vector3.Cross(Vector3.up, dir);
                    if (Vector3.Dot(across, road) < 0f) across = -across;
                    float height = kind == SmashKind.Lamp ? 2.6f : 1.4f;
                    Vector3 eye = prop.World + across * (kind == SmashKind.Lamp ? 11f : 7f) + dir * 3.5f + Vector3.up * (kind == SmashKind.Lamp ? 2.4f : 1.9f);
                    Vector3 at = prop.World + dir * (kind == SmashKind.Lamp ? 2.2f : 1.2f) + Vector3.up * height;
                    for (float until = hitAt + delay; Time.time < until;)
                    {
                        if (Time.time > hitAt + 0.25f) rig.Keys(Key.Space, Key.S);
                        yield return null;
                    }
                    yield return WorldShot(shot, eye, at, kind == SmashKind.Lamp ? 58f : 52f);
                    yield return Stop(car);
                    var piece = smash.PieceOf(prop);
                    string light = prop.Light != null ? (prop.Light.gameObject.activeSelf ? "on" : "out") : "-";
                    Say(FormattableString.Invariant(
                        $"smash: {SmashKinds.Name(kind)} broken at {speed:0.0} m/s; piece {(piece != null ? $"{Vector3.Angle(piece.up, Vector3.up):0} deg over" : "-")}, light {light}, jet {(smash.JetOf(prop) != null ? smash.JetOf(prop).particleCount.ToString() : "-")} particles, car health {health:0.000} -> {car.Rig.Damage.Health:0.000}, {smash.LiveDebris} moving"));
                }
                Say(FormattableString.Invariant($"smash: {broke} of {runs.Length} props broken, {smash.Smashed} in all, {smash.JetsStarted} jets, {smash.SpillBursts} spills; StreetSmash worst frame {smash.WorstMs:0.00} ms, mean {(smash.Frames > 0 ? smash.TotalMs / smash.Frames : 0):0.000} ms over {smash.Frames} frames"));
                if (car != null && s.CarEntry.State == CarEntry.Phase.Seated) { yield return Stop(car); yield return GetOut(); }
            }

            /// <summary>Brakes (Space, S) until <paramref name="car"/> stands (at most 4 s), then lets go of the keys.</summary>
            IEnumerator Stop(PlayerCar car)
            {
                rig.Keys(Key.Space, Key.S);
                for (float until = Time.time + 4f; Time.time < until;)
                {
                    var v = car.Rig.Body.linearVelocity;
                    if (new Vector2(v.x, v.z).magnitude < 0.3f) break;
                    yield return null;
                }
                yield return rig.Seconds(0.2f);
                rig.Keys();
            }

            const float RunReach = 260f, RunBack = 16f;

            /// <summary>
            /// An intact <paramref name="kind"/> within <see cref="RunReach"/> m of the player with a clear run at it: the car's start
            /// 16 m back along the kerb and 2.6 m out over the road (the way the nearest lamp's arm points; a prop with no lamp near
            /// is left out), on the road below the kerb, and nothing in the corridor up to 8 m past the prop: no building or real car
            /// (the physics), no parked car (drawn ones have no collider), no other prop (a signal pole would stop the car short), no
            /// traffic car and no walker.
            /// </summary>
            bool FindRun(StreetSmash smash, SmashKind kind, PlayerCar own, out StreetSmash.Prop found, out Vector3 start, out Vector3 dir, out Vector3 road)
            {
                found = null; start = dir = road = Vector3.zero;
                Vector3 me = s.Motor.transform.position;
                var all = smash.Props.ToList();
                var lamps = all.Where(p => p.Kind == SmashKind.Lamp).ToList();
                var parked = new List<Vector3>();
                if (s.Parked != null)
                {
                    foreach (var v in s.Parked.Views) parked.Add(v.at);
                    foreach (var c in s.Parked.RealCars) if (c != null && c != own) parked.Add(c.Model.position);
                }
                foreach (var c in s.Cars) if (c != null && c != own && c.Model != null) parked.Add(c.Model.position);
                int mask = Physics.DefaultRaycastLayers & ~(1 << 2);
                foreach (var p in all.Where(p => p.Kind == kind && p.State == StreetSmash.PropState.Intact)
                             .Where(p => Flat(p.World, me) < RunReach).OrderBy(p => Flat(p.World, me)).Take(40))
                {
                    Vector3 side;
                    if (p.Kind == SmashKind.Lamp) side = p.Facing;
                    else
                    {
                        var lamp = lamps.OrderBy(l => Flat(l.World, p.World)).FirstOrDefault();
                        if (lamp == null || Flat(lamp.World, p.World) > 30f) continue;
                        side = lamp.Facing;
                    }
                    foreach (float k in new[] { 1f, -1f })
                    {
                        Vector3 along = Vector3.Cross(Vector3.up, side) * k;
                        Vector3 from = p.World + side * 2.6f - along * RunBack;
                        Vector3 d = p.World - from;
                        d.y = 0f;
                        float len = d.magnitude;
                        d /= len;
                        // on the road, below the kerb the prop stands on
                        if (!Physics.Raycast(from + Vector3.up * 6f, Vector3.down, out var ground, 12f, 1, QueryTriggerInteraction.Ignore)) continue;
                        float drop = p.World.y - ground.point.y;
                        if (drop < 0.06f || drop > 0.6f) continue;
                        Vector3 end = p.World + d * 8f;
                        Vector3 mid = (from + end) * 0.5f;
                        float span = Flat(from, end);
                        var turn = Quaternion.LookRotation(d, Vector3.up);
                        if (Physics.CheckBox(new Vector3(mid.x, ground.point.y + 1.1f, mid.z), new Vector3(1.4f, 0.65f, span * 0.5f + 2.6f), turn, mask, QueryTriggerInteraction.Ignore))
                            continue;
                        bool In(Vector3 at, float before, float after, float width)
                        {
                            Vector3 rel = at - from;
                            float t = Vector3.Dot(rel, d);
                            rel.y = 0f;
                            float off = Vector3.Cross(d, rel).magnitude;
                            return t > -before && t < len + after && off < width;
                        }
                        if (all.Any(o => o != p && In(o.World, 3f, 2f, 1.9f))) continue;
                        if (parked.Any(c => In(c, 4f, 8f, 3.2f))) continue;
                        if (s.Runner != null && s.Runner.Traffic != null && s.Runner.Traffic.Cars.Any(c =>
                            { s.Runner.EnginePose(c, out Vector3 cp, out _); return Flat(cp, mid) < span * 0.5f + 10f; }))
                            continue;
                        if (WalkerIn(from, d, len)) continue;
                        found = p;
                        start = new Vector3(from.x, ground.point.y + 0.1f, from.z);
                        dir = d;
                        road = side;
                        return true;
                    }
                }
                return false;
            }

            readonly List<CrowdDirector.Walker> walkers = new List<CrowdDirector.Walker>();

            /// <summary>A walker in the run from <paramref name="from"/> along <paramref name="d"/> to the prop <paramref name="len"/> m on,
            /// or within 8 m past it (where a car that broke a prop rolls on), 3.5 m either side.</summary>
            bool WalkerIn(Vector3 from, Vector3 d, float len)
            {
                if (s.Crowd == null) return false;
                walkers.Clear();
                s.Crowd.WalkersNear(from + d * (len * 0.5f + 4f), len * 0.5f + 12f, walkers);
                foreach (var w in walkers)
                {
                    Vector3 rel = s.Crowd.EngineOf(w) - from;
                    float t = Vector3.Dot(rel, d);
                    rel.y = 0f;
                    if (t > -3f && t < len + 8f && Vector3.Cross(d, rel).magnitude < 3.5f) return true;
                }
                return false;
            }
        }
    }
}
