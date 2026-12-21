using System;
using System.Collections;
using System.Collections.Generic;
using GameSystems.HitReact;
using OpenCity.Combat;
using OpenCity.Crowd;
using OpenCity.Tiers;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    public static partial class PlaySessionRoute
    {
        sealed partial class Play
        {
            /// <summary>The closing speed of the passing car in the car death (m/s, 81 km/h): a car hit kills a full-health
            /// person only from <see cref="CarImpact.KillSpeed"/> (20.4 m/s, 73 km/h); at 40 km/h it knocks them down.</summary>
            const double DeathsCarMps = 22.5;
            /// <summary>The leg's own time box (s): a later death is left out past it.</summary>
            const float DeathsBudget = 80f;

            CrowdBody deathsPick;
            readonly List<Transform> deathsBodies = new List<Transform>();

            /// <summary>
            /// Lane limp-green (core group, after the harm; --skip=deaths leaves it out): several NPC deaths that settle as ragdolls,
            /// each looked at close up from the side once it lies still, its pose logged, so the owner can judge on HIGH and MINIMAL
            /// whether the dead lie in natural poses.
            /// <list type="bullet">
            /// <item>Two walkers shot with the rifle by real input (aim and trigger), one held facing the player (shot from the front,
            /// deaths-shot-1), one held facing away (shot in the back, deaths-shot-2).</item>
            /// <item>A walker killed by a car (deaths-car): a car passing at 81 km/h through the crowd's real car-hit path
            /// (<see cref="CrowdDamage.CollectCars"/>, its Knock and TakeDown).</item>
            /// <item>The bodies together from above when they lie near each other (deaths-all).</item>
            /// </list>
            /// Never fails the session for a walker it cannot find or kill (it says why and goes on); the wanted level is cleared
            /// after it and the rifle goes back on the sling.
            /// </summary>
            IEnumerator Deaths()
            {
                meter.Begin("deaths");
                var harm = s.Harm;
                if (harm == null || s.Crowd == null || !s.Crowd.Running) { Say("deaths: no crowd, skipped"); yield break; }
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { Say("deaths: not on foot, skipped"); yield break; }
                float begun = Time.time;
                deathsBodies.Clear();
                Buttons();
                if (s.Crime != null && s.Crime.Stars > 0) { Say(Wanted("harm") + ": cleared before the deaths"); s.Crime.Level.Clear(); }
                int kills0 = harm.Kills, ragdolls0 = harm.Ragdolls, carHits0 = harm.CarHits;
                var w = s.Weapons;
                if (w.Slots.Current != "corvid" || !w.Shown)
                {
                    yield return rig.Tap(Key.Digit3); // the rifle (from the sling, or in place of another gun)
                    yield return rig.Seconds(0.8f);
                }
                if (w.Slots.Current != "corvid" || !w.Shown) Say($"deaths: 3 did not put the rifle in the hand (slot {w.Slots.Current}, shown {w.Shown}), the shot deaths skipped");
                else
                {
                    yield return DeathsShoot("deaths-shot-1", false, 16f);
                    if (!Failed && Time.time - begun < DeathsBudget - 25f) yield return DeathsShoot("deaths-shot-2", true, 14f);
                    else if (!Failed) Say(FormattableString.Invariant($"deaths: {Time.time - begun:0} s gone, the second shot death left out"));
                }
                Buttons();
                if (!Failed && Time.time - begun < DeathsBudget - 15f) yield return DeathsCar(begun);
                else if (!Failed) Say(FormattableString.Invariant($"deaths: {Time.time - begun:0} s gone, the car death left out"));
                if (!Failed) yield return DeathsAll();
                Say(FormattableString.Invariant($"deaths: {harm.Kills - kills0} killed, {harm.Ragdolls - ragdolls0} ragdolls made, {harm.CarHits - carHits0} car hits, {harm.RagdollFailures} rigs that could not go limp, {Ragdoll.Live} simulating, {Ragdoll.CapFrozen} frozen by the cap, {harm.Bodies} bodies lying ({QualityTiers.Current}), {Time.time - begun:0} s"));
                if (harm.Kills > kills0 && harm.Ragdolls == ragdolls0) Say("deaths: WARNING the dead did not go limp: " + Ragdoll.LastProblem);
                // the kills may have made the player wanted: the later legs start with none (the police leg brings its own star)
                if (s.Crime != null && s.Crime.Stars > 0) { Say(Wanted("deaths") + ": cleared"); s.Crime.Level.Clear(); }
                Buttons();
                if (w.Shown && !w.Slots.Holstered)
                {
                    yield return rig.Tap(Key.Digit3); // back on the sling
                    yield return rig.Seconds(0.8f);
                }
                if (!w.Slots.Holstered || w.Shown) Say($"deaths: the rifle did not go back on the sling (slot {w.Slots.Current}, shown {w.Shown})");
                meter.Skip();
            }

            /// <summary>
            /// The nearest walker drawn close, <paramref name="near"/>-<paramref name="far"/> m off (after 6 s anyone up to 30 m), not
            /// running or cowering, with a clear line to the chest from the gun and from the camera (as the harm's); in
            /// <see cref="deathsPick"/>, null when there is none in <paramref name="seconds"/>.
            /// </summary>
            IEnumerator DeathsPick(float near, float far, float seconds)
            {
                deathsPick = null;
                float start = Time.time;
                for (float until = Time.time + seconds; deathsPick == null && Time.time < until;)
                {
                    Vector3 me = s.Motor.transform.position;
                    float best = float.PositiveInfinity, reach = Time.time - start < 6f ? far : Mathf.Max(far, 30f);
                    foreach (var r in s.Crowd.NearRigs())
                    {
                        if (r == null || r.Culled) continue;
                        float d = Vector3.Distance(r.transform.position, me);
                        if (d < near || d > reach || d >= best) continue;
                        int at = s.Crowd.Present(r.Slot, r.Generation);
                        if (at < 0) continue;
                        string mode = s.Crowd.DrawnAt(at).Mode;
                        if (mode == "flee" || mode == "cower") continue;
                        Vector3 chest = r.transform.position + Vector3.up * 1.25f;
                        const int clear = ~(1 << 2);
                        if (Physics.Linecast(me + Vector3.up * 1.4f, chest, clear, QueryTriggerInteraction.Ignore)) continue;
                        Vector3 back = me - Vector3.ProjectOnPlane(chest - me, Vector3.up).normalized * 2.2f + Vector3.up * 1.7f;
                        if (Physics.Linecast(back, chest, clear, QueryTriggerInteraction.Ignore)) continue;
                        if (FireNearCar(me, chest)) continue;
                        best = d;
                        deathsPick = r;
                    }
                    if (deathsPick == null) yield return rig.Seconds(0.5f);
                }
            }

            /// <summary>Where the held walker looks: at the player, or straight away from him.</summary>
            Vector3 DeathsFace(Transform body, bool away)
            {
                Vector3 me = s.Motor.transform.position;
                if (!away) return me;
                Vector3 off = Vector3.ProjectOnPlane(body.position - me, Vector3.up);
                return body.position + (off.sqrMagnitude > 1e-4f ? off.normalized : Vector3.forward) * 6f;
            }

            /// <summary>How far the body is turned from facing the player (deg; 0 facing him, 180 its back to him).</summary>
            float DeathsFacing(Transform body)
            {
                Vector3 to = Vector3.ProjectOnPlane(s.Motor.transform.position - body.position, Vector3.up);
                Vector3 fwd = Vector3.ProjectOnPlane(body.forward, Vector3.up);
                return to.sqrMagnitude > 1e-4f && fwd.sqrMagnitude > 1e-4f ? Vector3.Angle(fwd, to) : -1f;
            }

            /// <summary>A walker held (facing the player, or <paramref name="fromBehind"/> facing away) and shot with the rifle in short
            /// bursts until dead; once settled its pose is logged and it is shot close up from the side as <paramref name="name"/>.</summary>
            IEnumerator DeathsShoot(string name, bool fromBehind, float seconds)
            {
                var harm = s.Harm;
                yield return DeathsPick(5f, 16f, seconds);
                var target = deathsPick;
                if (target == null) { Say($"deaths: {name}: no walker drawn 5-30 m off in a clear line of fire and not running, skipped"); yield break; }
                int slot = target.Slot, generation = target.Generation;
                var body = target.transform;
                s.Crowd.Witness(slot, generation, 30, DeathsFace(body, fromBehind));
                yield return rig.Seconds(0.6f); // turned to the held facing
                if (body == null) { Say($"deaths: {name}: the walker went before the shot, skipped"); yield break; }
                float facing = DeathsFacing(body);
                Vector3 last = body.position + Vector3.up * 1.2f;
                Vector3 Chest()
                {
                    if (body == null) return last;
                    var anim = body.GetComponentInChildren<Animator>();
                    var spine = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Chest) : null;
                    return last = spine != null ? spine.position : body.position + Vector3.up * 1.2f;
                }
                yield return AimAt(Chest, 30);
                int hits0 = harm.Hits, shots0 = s.Weapons.Shots, kills0 = harm.Kills;
                for (int i = 0; i < 8 && harm.Kills == kills0 && !Failed; i++)
                {
                    var ammo = s.Weapons.CurrentAmmo;
                    if (ammo != null && ammo.Rounds == 0 && !ammo.Reloading)
                    {
                        yield return rig.Tap(Key.R);
                        for (float until = Time.time + 3f; ammo.Reloading && Time.time < until;) yield return null;
                    }
                    if (harm.Walking(slot, generation)) s.Crowd.Witness(slot, generation, 30, body != null ? DeathsFace(body, fromBehind) : last);
                    yield return AimAt(Chest, 8);
                    yield return HoldButtons(0.2f, right: true, left: true, frames: 10);
                    Buttons(right: true);
                    yield return rig.Seconds(0.35f);
                }
                Buttons();
                string Stats() => FormattableString.Invariant($"{s.Weapons.Shots - shots0} shots, {harm.Hits - hits0} hits, state {harm.StateOf(slot, generation)}, facing {facing:0} deg from the player ({(fromBehind ? "held facing away" : "held facing him")}), {Vector3.Distance(last, s.Motor.transform.position):0.0} m off");
                if (harm.Kills == kills0 || body == null) { Say($"deaths: {name}: not killed in eight bursts, skipped: " + Stats()); yield break; }
                Say($"deaths: {name}: killed ({Stats()})");
                deathsBodies.Add(body);
                yield return DeathsSettled(name, body);
            }

            /// <summary>
            /// A walker held facing the player and hit side-on by a car passing at <see cref="DeathsCarMps"/>: the car is added to the
            /// cars the crowd's damage collects each frame (<see cref="CrowdDamage.CollectCars"/>), so the hit goes through its own
            /// CarsHit, Knock and TakeDown as a traffic car's would (a car with no traffic id: no driver to halt, no crime for the player).
            /// The player's hatch is not driven at them: it waits at the kerb for the drive leg, and only 73 km/h and more kills.
            /// </summary>
            IEnumerator DeathsCar(float begun)
            {
                var harm = s.Harm;
                Say(FormattableString.Invariant($"deaths: car: by the crowd's car-hit path (CarsHit, Knock), a passing car of {DeathsCarMps * 3.6:0} km/h (a hit kills from {CarImpact.KillSpeed * 3.6:0} km/h; the hatch stays at the kerb for the drive)"));
                for (int attempt = 1; attempt <= 3 && !Failed; attempt++)
                {
                    if (Time.time - begun > DeathsBudget) { Say(FormattableString.Invariant($"deaths: car: {Time.time - begun:0} s gone, given up")); yield break; }
                    yield return DeathsPick(4f, 14f, attempt == 1 ? 14f : 6f);
                    var target = deathsPick;
                    if (target == null) { Say($"deaths: car: no walker drawn 4-30 m off and not running (attempt {attempt}), skipped"); yield break; }
                    int slot = target.Slot, generation = target.Generation;
                    var body = target.transform;
                    s.Crowd.Witness(slot, generation, 30, s.Motor.transform.position);
                    yield return rig.Seconds(0.5f);
                    if (body == null || !harm.Walking(slot, generation)) continue;
                    // across the player's view of them, from his left to his right (browser frame: forward (sin yaw, cos yaw))
                    s.Crowd.ToBrowser(body.position, out double px, out double pz);
                    s.Crowd.ToBrowser(s.Motor.transform.position, out double mx, out double mz);
                    double vx = px - mx, vz = pz - mz, len = Math.Sqrt(vx * vx + vz * vz);
                    if (len < 1e-3) continue;
                    double fx = -vz / len, fz = vx / len;
                    var car = new CrowdDamage.Car { Id = null, Player = false, X = px - fx * 7.5, Z = pz - fz * 7.5, Yaw = Math.Atan2(fx, fz), Speed = DeathsCarMps, HalfLength = 2.2, HalfWidth = 0.9 };
                    var before = harm.CollectCars;
                    harm.CollectCars = list => { before?.Invoke(list); list.Add(car); };
                    int carHits0 = harm.CarHits, kills0 = harm.Kills;
                    try
                    {
                        // 7.5 m to them and 6 m past at 22.5 m/s, moved on each frame (the crowd's damage sweeps it over the frame)
                        for (double went = 0; went < 13.5 && harm.CarHits == carHits0; went += DeathsCarMps * Time.deltaTime)
                        {
                            car.X += fx * DeathsCarMps * Time.deltaTime;
                            car.Z += fz * DeathsCarMps * Time.deltaTime;
                            yield return null;
                        }
                        yield return null; // the frame of the hit
                    }
                    finally { harm.CollectCars = before; }
                    string Stats() => FormattableString.Invariant($"car hits {harm.CarHits - carHits0}, kills {harm.Kills - kills0}, state {harm.StateOf(slot, generation)}, {(body != null ? Vector3.Distance(body.position, s.Motor.transform.position) : -1f):0.0} m off");
                    if (harm.CarHits == carHits0) { Say($"deaths: car: the passing car hit no one (attempt {attempt}: {Stats()})"); continue; }
                    if (harm.StateOf(slot, generation) != BodyState.Dead || body == null)
                    {
                        Say($"deaths: car: the car hit someone, the held walker not killed (attempt {attempt}: {Stats()})");
                        if (harm.Kills == kills0) continue;
                        yield break;
                    }
                    Say($"deaths: car: killed ({Stats()})");
                    deathsBodies.Add(body);
                    yield return DeathsSettled("deaths-car", body);
                    yield break;
                }
                Say("deaths: car: no walker killed by the car in 3 tries");
            }

            /// <summary>2.5 s for the body to settle, then its pose logged and the close-up from the side along it.</summary>
            IEnumerator DeathsSettled(string name, Transform body)
            {
                yield return rig.Seconds(2.5f);
                if (body == null) { Say($"deaths: {name}: the body went before it settled"); yield break; }
                Say($"deaths: {name}: " + DeathsPose(body));
                var anim = body.GetComponentInChildren<Animator>();
                Transform Bone(HumanBodyBones b) => anim != null && anim.isHuman ? anim.GetBoneTransform(b) : null;
                var hipsT = Bone(HumanBodyBones.Hips);
                var headT = Bone(HumanBodyBones.Head);
                var lf = Bone(HumanBodyBones.LeftFoot);
                var rf = Bone(HumanBodyBones.RightFoot);
                Vector3 hips = hipsT != null ? hipsT.position : body.position;
                Vector3 head = headT != null ? headT.position : hips + body.forward * 0.8f;
                Vector3 feet = lf != null && rf != null ? (lf.position + rf.position) * 0.5f : hips - (head - hips);
                Vector3 axis = Vector3.ProjectOnPlane(head - feet, Vector3.up);
                if (axis.sqrMagnitude < 0.04f) axis = Vector3.ProjectOnPlane(body.forward, Vector3.up);
                axis = axis.sqrMagnitude > 1e-4f ? axis.normalized : Vector3.forward;
                Vector3 mid = (head + feet) * 0.5f;
                mid.y = hips.y;
                // across the body, on the player's side (the player behind the camera, not in the frame)
                Vector3 side = Vector3.Cross(Vector3.up, axis);
                if (Vector3.Dot(side, s.Motor.transform.position - mid) < 0f) side = -side;
                yield return WorldShot(name, mid + side * 2.2f + Vector3.up * 1.0f, mid + Vector3.up * 0.1f, 50f);
            }

            /// <summary>The settled body's numbers: the knee bends (0 straight), the spine's bend at the hips (the line hips to chest against
            /// the line knees to hips: + arched back, - folded forward, 0 straight), the hips, chest and head over the ground under them.</summary>
            string DeathsPose(Transform body)
            {
                var anim = body.GetComponentInChildren<Animator>();
                if (anim == null || !anim.isHuman) return "no humanoid bones to measure";
                Transform Bone(HumanBodyBones b) => anim.GetBoneTransform(b);
                Transform hips = Bone(HumanBodyBones.Hips), chest = Bone(HumanBodyBones.Chest) ?? Bone(HumanBodyBones.UpperChest) ?? Bone(HumanBodyBones.Spine), head = Bone(HumanBodyBones.Head);
                Transform lu = Bone(HumanBodyBones.LeftUpperLeg), ll = Bone(HumanBodyBones.LeftLowerLeg), lf = Bone(HumanBodyBones.LeftFoot);
                Transform ru = Bone(HumanBodyBones.RightUpperLeg), rl = Bone(HumanBodyBones.RightLowerLeg), rf = Bone(HumanBodyBones.RightFoot);
                if (hips == null || chest == null || head == null || lu == null || ll == null || lf == null || ru == null || rl == null || rf == null) return "bones missing";
                float Knee(Transform u, Transform l, Transform f) => Vector3.Angle(l.position - u.position, f.position - l.position);
                Vector3 knees = (ll.position + rl.position) * 0.5f;
                Vector3 thighs = hips.position - knees, torso = chest.position - hips.position;
                float bend = Vector3.Angle(thighs, torso);
                // about the body's right (left hip to right hip): + turns the torso toward the front (folded), so - is a backbend
                float signedFold = Vector3.SignedAngle(thighs, torso, ru.position - lu.position);
                float Over(Vector3 p)
                {
                    float ground = float.NaN, nearest = float.PositiveInfinity;
                    foreach (var h in Physics.RaycastAll(p + Vector3.up * 2f, Vector3.down, 12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    {
                        if (h.transform.IsChildOf(body) || h.collider.GetComponentInParent<Animator>() != null) continue; // bodies, the player
                        if (h.distance < nearest) { nearest = h.distance; ground = h.point.y; }
                    }
                    return float.IsNaN(ground) ? float.NaN : p.y - ground;
                }
                return FormattableString.Invariant($"pose ({QualityTiers.Current}) knees {Knee(lu, ll, lf):0}/{Knee(ru, rl, rf):0} deg, spine backbend {-signedFold:0} deg ({bend:0} deg off straight; + arched back, - folded), over the ground: hips {Over(hips.position):0.00} m, chest {Over(chest.position):0.00} m, head {Over(head.position):0.00} m; hips {hips.position.y - body.position.y:0.00} m over the body's root");
            }

            /// <summary>The leg's bodies together from above and the player's side, when two or more lie within 30 m of each other.</summary>
            IEnumerator DeathsAll()
            {
                deathsBodies.RemoveAll(b => b == null);
                if (deathsBodies.Count < 2) { Say($"deaths: {deathsBodies.Count} body left lying, no wide shot"); yield break; }
                Vector3 c = Vector3.zero;
                foreach (var b in deathsBodies) c += b.position;
                c /= deathsBodies.Count;
                float spread = 0f;
                foreach (var b in deathsBodies) spread = Mathf.Max(spread, Vector3.Distance(b.position, c));
                if (spread > 15f) { Say(FormattableString.Invariant($"deaths: the bodies lie {spread * 2f:0} m apart, no wide shot")); yield break; }
                Vector3 toMe = Vector3.ProjectOnPlane(s.Motor.transform.position - c, Vector3.up);
                toMe = toMe.sqrMagnitude > 1e-4f ? toMe.normalized : Vector3.back;
                float back = Mathf.Max(6f, spread * 1.6f);
                Say(FormattableString.Invariant($"deaths: {deathsBodies.Count} bodies within {spread:0.0} m of their middle"));
                yield return WorldShot("deaths-all", c + toMe * back + Vector3.up * (4f + spread * 0.6f), c, 55f);
            }
        }
    }
}
