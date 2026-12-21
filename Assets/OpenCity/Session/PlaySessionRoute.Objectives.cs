using System;
using System.Collections;
using GameSystems.Missions;
using OpenCity.Crowd;
using OpenCity.Look;
using OpenCity.Missions;
using OpenCity.Player;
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
            /// Lane mission-objectives (BACKLOG 23, mission group, key "objectives"): the objectives with people in them, as the player
            /// meets them. Glass Invoice: J at its ring, the guard at the Vireo (a red marker over him, a red blip; a shot), a gun aimed
            /// at him sends him running, the rifle takes him down and the objective moves on to the break-in (a shot). Last Address:
            /// J, Neri walks to the pickup corner inside the yellow "stay close" ring (a shot); the player leaves her 60 m behind and
            /// loses her (a shot of the fail line), J retries and he follows her in; into the Halden, the alarm's two stars and the
            /// survive timer (a shot); the rival car comes for him (the red reach ring round it, a shot); the SUV is put at the escape
            /// point (the rival far behind: escaped); the lose-the-police line with the stars (a shot), the stars cleared (the police
            /// are not part of this leg) and the objective passes. Both missions are left after that (Abandon). Hard fails: a mission
            /// that does not start, a guard or contact the crowd never places, an objective that does not pass or fail as its rules say.
            /// </summary>
            IEnumerator Objectives()
            {
                meter.Begin("objectives");
                var director = s.Missions.Director;
                var content = s.Missions.Content;
                var cast = s.Cast;
                if (cast == null) { Fail("objectives: the session has no mission cast"); yield break; }
                var p = s.Police;
                if (p != null) { p.StandDown(); p.enabled = false; }
                s.Crime.Level.Clear();
                if (director.Mission != null) director.Abandon();
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                KeepAliveAll();
                float begun = Time.time;

                // ---- Glass Invoice: the guard ----
                yield return StartAt("glass-invoice");
                if (Failed) yield break;
                var guardPost = content.Place("glass-invoice/0");
                yield return StandAt(guardPost.X + 6, guardPost.Z - 4, guardPost);
                for (float until = Time.time + 4f; director.ObjectiveIndex == 0 && Time.time < until;) yield return null;
                if (director.Objective?.Type != ObjectiveTypes.Eliminate) { Fail($"objectives: at the Vireo the objective is {director.Objective?.Type}, not eliminate"); yield break; }
                yield return Placed("the guard");
                if (Failed) yield break;
                var guard = director.Facts.Actor;
                Say(FormattableString.Invariant($"objectives: the guard placed at JS ({guard.Position.X:0.0}, {guard.Position.Z:0.0}), {JsPoint.Distance(MeJs, guard.Position):0.0} m off; HUD \"{Line(s.Missions.Model.MissionText)}\""));
                if (director.Target(out bool enemy, out _) == null || !enemy) Fail("objectives: no enemy marker on the guard");
                yield return LookAtJs(guard.Position, 1.2f);
                yield return Shot("35-eliminate-guard");
                yield return TakeDown();
                if (Failed) yield break;
                for (float until = Time.time + 3f; director.ObjectiveIndex == 1 && !director.Failed && Time.time < until;) yield return null;
                if (director.Failed) Say("objectives: the eliminate failed: " + director.FailureReason);
                else if (director.Objective?.Type != ObjectiveTypes.Enter) Fail($"objectives: the guard down did not move the mission on ({director.Objective?.Type})");
                else Say($"objectives: the guard taken down; next \"{Line(s.Missions.Model.MissionText)}\" (the Vireo locked: {s.Leg.Cars.MissionCar?.Locked})");
                yield return rig.Seconds(0.6f);
                yield return Shot("36-eliminate-done");
                Holster();
                director.Abandon();
                if (s.Crime.Stars > 0) { Say(Wanted("objectives") + ": cleared after the guard"); s.Crime.Level.Clear(); }
                if (Failed) yield break;

                // ---- Last Address: follow Neri ----
                yield return StartAt("last-address");
                if (Failed) yield break;
                for (float until = Time.time + 3f; director.ObjectiveIndex == 0 && Time.time < until;) yield return null;
                if (director.Objective?.Type != ObjectiveTypes.Follow) { Fail($"objectives: Last Address is at {director.Objective?.Type}, not follow"); yield break; }
                yield return Placed("Neri");
                if (Failed) yield break;
                var corner = content.Place("last-address/1");
                yield return rig.Seconds(2f);
                yield return LookAtJs(director.Facts.Actor.Position, 1.4f);
                yield return Shot("37-follow");
                Say(FormattableString.Invariant($"objectives: following Neri, {Line2(s.Missions.Model.MissionText)}; ring {s.Missions.Model.MissionRing} {s.Missions.Model.MissionRingRadius:0} m, minimap ring {s.Missions.Panel.View.Minimap.RingShown}"));
                if (!s.Missions.Model.MissionRing) Fail("objectives: no stay-close ring while following");
                // left behind: 60 m away until she is lost
                var neri = director.Facts.Actor.Position;
                yield return StandAt(neri.X - 60, neri.Z, neri);
                for (float until = Time.time + 14f; !director.Failed && Time.time < until;) yield return null;
                if (!director.Failed) { Fail("objectives: Neri 60 m behind was not lost in 14 s"); yield break; }
                Say("objectives: " + s.Missions.Model.MissionText);
                yield return Shot("38-follow-lost");
                Crumb("J to retry the follow");
                yield return rig.Tap(Key.J);
                Crumb("retried");
                if (director.Failed || director.Objective?.Type != ObjectiveTypes.Follow) { Fail("objectives: J did not retry the follow"); yield break; }
                Crumb("back at the meeting");
                yield return StandAt(content.Place("last-address/0").X + 3, content.Place("last-address/0").Z, corner);
                Crumb("waiting for Neri again");
                yield return Placed("Neri");
                Crumb("walking with Neri");
                if (Failed) yield break;
                // walk with her to the corner
                for (float until = Time.time + 40f; director.ObjectiveIndex == 1 && !director.Failed && Time.time < until;)
                {
                    var her = director.Facts.Actor.Position;
                    // a frame every pass: WalkTo can return without one (already there and still), and PlaySession.Flat runs
                    // nested enumerators in place, so a pass without a frame spun this loop forever (a frozen HIGH smoke)
                    if (JsPoint.Distance(MeJs, new JsPoint(her.X + 2.5, 0, her.Z + 1.5)) > 1.2) yield return rig.WalkTo(() => s.City.Engine(her.X + 2.5, 0, her.Z + 1.5), 1.2f, 1f);
                    yield return rig.Seconds(0.2f);
                }
                if (director.ObjectiveIndex == 1) { Fail($"objectives: the follow did not pass in 40 s ({director.FailureReason ?? Line(s.Missions.Model.MissionText)}; Neri {(director.Facts.Actor.Arrived ? "at" : "not at")} the corner)"); yield break; }
                Say(FormattableString.Invariant($"objectives: followed Neri to the corner in {Time.time - begun:0} s of the leg"));

                // ---- into the Halden: survive with two stars ----
                var suv = s.Leg.Cars.MissionCar;
                if (suv == null) { Fail("objectives: Last Address has no Halden"); yield break; }
                yield return GetIn(suv, "39-halden");
                if (Failed) yield break;
                for (float until = Time.time + 3f; director.Objective?.Type != ObjectiveTypes.Survive && Time.time < until;) yield return null;
                if (director.Objective?.Type != ObjectiveTypes.Survive) { Fail($"objectives: in the Halden the objective is {director.Objective?.Type}, not survive"); yield break; }
                yield return rig.Seconds(2f);
                Say($"objectives: survive with {s.Crime.Stars} star(s): \"{Line2(s.Missions.Model.MissionText)}\"");
                if (s.Crime.Stars < MissionDirector.AlarmStars) Fail($"objectives: the survive's alarm brought {s.Crime.Stars} stars, not {MissionDirector.AlarmStars}");
                yield return Shot("45-survive");
                for (float until = Time.time + 30f; director.Objective?.Type == ObjectiveTypes.Survive && !director.Failed && Time.time < until;) yield return null;
                if (director.Objective?.Type != ObjectiveTypes.Escape) { Fail($"objectives: after the survive the objective is {director.Objective?.Type} ({director.FailureReason})"); yield break; }

                // ---- escape the rival ----
                for (float until = Time.time + 15f; !(director.Facts.Car.Spawned && director.Facts.Car.Present) && Time.time < until;) yield return null;
                if (!director.Facts.Car.Present) Say("objectives: no rival car in 15 s (no lane qualified)");
                else
                {
                    for (float until = Time.time + 12f; JsPoint.Distance(MeJs, director.Facts.Car.Position) > 70 && Time.time < until;) yield return null;
                    var rival = director.Facts.Car.Position;
                    Say(FormattableString.Invariant($"objectives: the rival {cast.Rival.Id} {JsPoint.Distance(MeJs, rival):0} m off ({(cast.Rival.Closing ? "closing" : "on its lane")}, {cast.Rival.Respawns} respawns): \"{Line2(s.Missions.Model.MissionText)}\", minimap ring {s.Missions.Panel.View.Minimap.RingShown}"));
                    yield return Shot("46-escape-rival");
                }
                // The smoke's police stay home, so the survive's stars cool off during the escape (the mission's alarm puts the heat just
                // over two stars); with none left the lose-the-police passes the moment it starts (stars seen, now 0: right for the player).
                // For its HUD shot the alarm goes again, fresh (Clear, then the alarm: the heat at two stars, the quiet time new; the stars
                // are the heat's, so the director never sees 0 in between), before the put car and again after it, as the put car lands far
                // outside the police's search area, where the stars would cool as soon as the quiet time is up.
                int before = s.Crime.Stars;
                s.Crime.Level.Clear();
                cast.Alarm(MissionDirector.AlarmStars);
                if (before < MissionDirector.AlarmStars) Say($"objectives: the stars cooled to {before} during the escape; the alarm again: {s.Crime.Stars} star(s)");
                // the SUV put at the escape point, the rival left where it is
                var point = content.Place("last-address/4");
                yield return PutCar(suv, point.X, point.Z + 6);
                s.Crime.Level.Clear();
                cast.Alarm(MissionDirector.AlarmStars);
                for (float until = Time.time + 5f; director.Objective?.Type == ObjectiveTypes.Escape && !director.Failed && Time.time < until;) yield return null;
                if (director.Objective?.Type == ObjectiveTypes.Deliver && s.Crime.Stars == 0)
                    Say("objectives: escaped; the lose-the-police passed at once (no stars left)");
                else if (director.Objective?.Type != ObjectiveTypes.LoseWanted) { Fail($"objectives: at the escape point the objective is {director.Objective?.Type} ({director.FailureReason}; rival {JsPoint.Distance(MeJs, director.Facts.Car.Position):0} m off)"); yield break; }

                // ---- lose the police ----
                yield return rig.Seconds(1f);
                Say($"objectives: lose the police with {s.Crime.Stars} star(s): \"{Line2(s.Missions.Model.MissionText)}\" (wanted seen {director.WantedSeen})");
                yield return Shot("47-lose-wanted");
                s.Crime.Level.Clear(); // the police are not part of this leg: the stars lost for them
                for (float until = Time.time + 3f; director.Objective?.Type == ObjectiveTypes.LoseWanted && Time.time < until;) yield return null;
                if (director.Objective?.Type != ObjectiveTypes.Deliver) Fail($"objectives: the stars gone did not pass the lose-the-police ({director.Objective?.Type})");
                else Say($"objectives: the police lost; next \"{Line(s.Missions.Model.MissionText)}\"");
                director.Abandon();
                yield return GetOut();
                s.Crime.Level.Clear();
                Say(FormattableString.Invariant($"objectives: done in {Time.time - begun:0} s"));
            }

            JsPoint MeJs { get { var v = s.City.Js(s.Motor.transform.position); return new JsPoint(v.x, 0, v.y); } }

            /// <summary>Where the leg is, for the stall watch (a frozen player logs it).</summary>
            static void Crumb(string where) => OpenCity.Smoke.StallWatch.Main = "route objectives: " + where;

            static string Line(string text) { int n = text.IndexOf('\n'); return n < 0 ? text : text.Substring(0, n); }
            static string Line2(string text) => text.Replace('\n', '|');

            /// <summary>Onto <paramref name="id"/>'s start ring and J.</summary>
            IEnumerator StartAt(string id)
            {
                var director = s.Missions.Director;
                var ring = s.Missions.Content.Place(s.Missions.Content.Catalog.Find(id).Start);
                yield return StandAt(ring.X, ring.Z, null);
                for (float until = Time.time + 3f; director.NearStart()?.Id != id && Time.time < until;) yield return null;
                if (director.NearStart()?.Id != id) { Fail($"objectives: not at the start ring of {id} ({director.NearStart()?.Id ?? "none"}; {director.Refusal(s.Missions.Content.Catalog.Find(id)) ?? "playable"})"); yield break; }
                yield return rig.Tap(Key.J);
                if (director.Mission?.Id != id) { Fail($"objectives: J at the ring did not start {id} (\"{s.Missions.Model.MissionText}\")"); yield break; }
                Say($"objectives: {id} started: \"{Line(s.Missions.Model.MissionText)}\"");
            }

            /// <summary>The player set down at (x, z) on foot, facing <paramref name="face"/>, and the street given a moment to stream.</summary>
            IEnumerator StandAt(double x, double z, JsPoint? face)
            {
                float yaw = face is JsPoint f ? CitySetup.UnityYaw(Math.Atan2(f.X - x, f.Z - z)).eulerAngles.y : s.Motor.transform.eulerAngles.y;
                s.Motor.Teleport(s.City.Ground(x, z) + Vector3.up * 0.05f, yaw);
                yield return rig.Seconds(1.5f);
            }

            /// <summary>Waits for the cast's actor to be placed by the crowd (fails after 12 s).</summary>
            IEnumerator Placed(string who)
            {
                var director = s.Missions.Director;
                for (float until = Time.time + 12f; !(director.Facts.Actor.Spawned && director.Facts.Actor.Present) && !director.Failed && Time.time < until;) yield return null;
                if (!director.Facts.Actor.Present) Fail($"objectives: the crowd did not place {who} in 12 s ({director.FailureReason ?? "no failure"}, crowd {(s.Crowd != null && s.Crowd.Running ? "running" : "not running")})");
            }

            /// <summary>The camera turned at a JS point, the given height above its ground.</summary>
            IEnumerator LookAtJs(JsPoint at, float height)
            {
                Vector3 target = s.City.Ground(at.X, at.Z) + Vector3.up * height;
                for (int i = 0; i < 20; i++)
                {
                    Vector3 d = target - s.City.Cam.transform.position;
                    if (d.sqrMagnitude > 1e-4f)
                    {
                        d.Normalize();
                        s.Motor.cameraYaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                        s.Motor.cameraPitch = Mathf.Clamp(-Mathf.Asin(d.y), s.Motor.pitchMin, PlayerMotor.PitchMax);
                    }
                    yield return null;
                }
            }

            /// <summary>A gun in the hand (the rifle, else the pistol or the second), aimed at the guard (he runs) and fired in bursts
            /// until he is down; a guard that gets away fails the objective, which is said.</summary>
            IEnumerator TakeDown()
            {
                var director = s.Missions.Director;
                var w = s.Weapons;
                if (w == null) { Say("objectives: no weapons in the session; the guard left standing"); yield break; }
                foreach (var key in new[] { Key.Digit3, Key.Digit1, Key.Digit2 })
                {
                    if (w.Shown && w.Current != null && w.Current.Firearm) break;
                    yield return rig.Tap(key);
                    yield return rig.Seconds(0.8f);
                }
                if (!w.Shown || w.Current == null || !w.Current.Firearm) { Say($"objectives: no gun came to hand (slot {w.Slots.Current}); the guard left standing"); yield break; }
                Vector3 last = Vector3.zero;
                Vector3 Chest()
                {
                    var a = director.Facts.Actor;
                    if (a.Present && CrowdVictims.Parse(cast().Walkers.State(cast().Actor, out var st) ? st.Id : null, out int slot, out int generation)
                        && s.Crowd.Rigs != null && s.Crowd.Rigs.TryBound(slot, out var body) && body != null && body.Generation == generation)
                    {
                        var anim = body.GetComponentInChildren<Animator>();
                        var spine = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Chest) : null;
                        return last = spine != null ? spine.position : body.transform.position + Vector3.up * 1.2f;
                    }
                    return last = a.Present ? s.City.Ground(a.Position.X, a.Position.Z) + Vector3.up * 1.2f : last;
                }
                SessionCast cast() => s.Cast;
                yield return AimAt(Chest, 30);
                bool ran = director.Facts.Actor.Fleeing;
                int kills0 = s.Harm.Kills, shots0 = w.Shots;
                for (int i = 0; i < 14 && director.ObjectiveIndex == 1 && !director.Failed && !Failed; i++)
                {
                    var ammo = w.CurrentAmmo;
                    if (ammo != null && ammo.Rounds == 0 && !ammo.Reloading)
                    {
                        yield return rig.Tap(Key.R);
                        for (float until = Time.time + 3f; ammo.Reloading && Time.time < until;) yield return null;
                    }
                    ran |= director.Facts.Actor.Fleeing;
                    yield return AimAt(Chest, 6);
                    yield return HoldButtons(0.2f, right: true, left: true, frames: 10);
                    Buttons(right: true);
                    yield return rig.Seconds(0.3f);
                }
                Buttons();
                var g = director.Facts.Actor;
                Say(FormattableString.Invariant($"objectives: {w.Shots - shots0} shots at the guard ({(ran ? "he ran" : "he never ran")}), {s.Harm.Kills - kills0} killed, guard {(g.Alive ? "alive" : "down")} {JsPoint.Distance(MeJs, g.Position):0} m off"));
                if (!ran) Say("objectives: WARNING the guard did not run from the gun");
            }

            static void Holster() => Buttons();

            /// <summary>The car put down at (x, z) with the player in it (nose to JS -Z), still.</summary>
            IEnumerator PutCar(PlayerCar car, double x, double z)
            {
                car.Place(s.City.Ground(x, z) + Vector3.up * 0.15f, CitySetup.UnityYaw(Math.PI));
                yield return rig.Seconds(1.2f);
            }
        }
    }
}
