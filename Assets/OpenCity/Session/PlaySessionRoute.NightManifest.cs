using System;
using System.Collections;
using GameSystems.Missions;
using OpenCity.Missions;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    public static partial class PlaySessionRoute
    {
        sealed partial class Play
        {
            const string TruckOut = "lane:downtown.u3.0#3:b0", TruckNorth = "lane:arterial.ns#11:b1", TruckBack = "lane:arterial.ns#11:f1", TruckDrop = "lane:arterial.ns#18:f0";

            /// <summary>
            /// Lane night-manifest (BACKLOG 25, mission group, key "night-manifest"): Night Manifest as the player plays it. J at the ring
            /// (a shot of the HUD), the last steps to the locked Tolvan, F breaks its window and he climbs in, the drive to the transfer
            /// street against the clock (a shot), round in the crossroads and back down the arterial, stopped at the drop: the mission
            /// passes and pays $1050 (a shot). A time limit missed at red lights is retried with J, as Corner Courier's is, up to twice.
            /// </summary>
            IEnumerator NightManifest()
            {
                meter.Begin("night-manifest");
                var director = s.Missions.Director;
                var mission = s.Missions.Content.Catalog.Find("night-manifest");
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = false; }
                s.Crime.Level.Clear();
                if (director.Mission != null) director.Abandon();
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                KeepAliveAll();
                Tow("night-manifest");
                float begun = Time.time;
                yield return StartAt(mission.Id);
                if (Failed) yield break;
                yield return Shot("48-night-manifest-start");

                // the truck, locked at the kerb
                var truck = s.Leg.Cars.MissionCar;
                if (truck == null) { Fail("night-manifest: no truck stands at its place"); yield break; }
                var at = s.Missions.Content.Place(mission.Objectives[0].Anchor);
                yield return StandAt(at.X - 1.5, at.Z + 12, at);
                for (float until = Time.time + 3f; !CarEntry.Stopped(truck) && Time.time < until;) yield return null;
                Vector2 stands = s.City.Js(truck.Model.position);
                Say(FormattableString.Invariant($"night-manifest: the {truck.Data.Id} stands at JS ({stands.x:0.0}, {stands.y:0.0}), locked {truck.Locked}, up {truck.Model.up.y:0.000}"));
                if (!truck.Locked || truck.Data.Id != "tolvan_box") { Fail($"night-manifest: the car is a {truck.Data.Id}, locked {truck.Locked}"); yield break; }
                Vector3 Door() => CarBreakIn.DoorOf(truck, out Vector3 d, out _) ? d : truck.Model.position;
                yield return rig.WalkTo(Door, 0.5f, 25f);
                yield return rig.Seconds(0.4f);
                if (director.Objective?.Type != ObjectiveTypes.Enter) { Fail($"night-manifest: at the truck the objective is {director.Objective?.Type}, not enter"); yield break; }
                string prompt = s.Leg.Hud().Prompt ?? "";
                if (!prompt.StartsWith(CarBreakIn.BreakPrompt, StringComparison.Ordinal)) { Fail($"night-manifest: the prompt at the truck's door is '{prompt}' ({InTheWayAt(truck, Door())})"); yield break; }
                yield return Shot("49-night-manifest-truck");
                yield return rig.Tap(EnterKey());
                for (float until = Time.time + 20f; s.CarEntry.State != CarEntry.Phase.Seated && Time.time < until;) yield return null;
                if (s.CarEntry.State != CarEntry.Phase.Seated || s.CarEntry.Car != truck) { Fail($"night-manifest: F did not get the player into the truck ({s.CarEntry.State}, {s.CarEntry.Message}, break-ins {s.BreakIn.BreakIns})"); yield break; }
                for (float until = Time.time + 2f; director.ObjectiveIndex < 2 && Time.time < until;) yield return null;
                if (director.ObjectiveIndex != 2) { Fail($"night-manifest: in the truck the objective is {director.ObjectiveIndex} ({director.Objective?.Type}), not the drive"); yield break; }
                if (s.Crime.Stars > 0) { Say(Wanted("night-manifest") + ": cleared after the break-in"); s.Crime.Level.Clear(); }

                // off the kerb on the wrong side of the street and left at the corner, a clear road for the turn-out
                TreeClearTraffic(truck.Model.position, "smoke-truck");
                Vector2 pos = s.City.Js(truck.Model.position);
                var pilot = PilotFor(s, truck);
                pilot.CruiseMps = 13f;
                pilot.Point(pos.x, pos.y).Point(pos.x + 0.2, pos.y - 5).Point(593.2, 387.5).Point(590.6, 382).Point(585.5, 378.9).Point(579, 377.9);
                double joined = ArcS(TruckOut, 572, 377.9);
                if (!pilot.Lanes(TruckOut, joined, TruckNorth, s.Roads.ById.Get(TruckNorth).Length)) { Fail("night-manifest: no lane route to the transfer street"); yield break; }
                // round in the crossroads (the truck turns in 16 m) into the lanes back south, then down to the junction of the drop
                float round = pilot.Length;
                pilot.Point(7.6, 4).Point(7.2, -1).Point(5, -5.6).Point(1, -7.9).Point(-3.4, -7).Point(-6.4, -3.4).Point(-7.6, 2).Point(-7.5, 9);
                var drop = s.Roads.ById.Get(TruckDrop);
                if (!pilot.Lanes(TruckBack, 0, TruckDrop, drop.Length)) { Fail("night-manifest: no lane route to the drop"); yield break; }
                pilot.Point(-4.1, 502.5);
                float whole = pilot.Length, started = Time.time, reached = -1f, passedAt = -1f, stoppedS = 0f, left = -1f;
                int shots = 0, tries = 0;
                bool cleared = false;
                yield return DriveAlong(pilot, m =>
                {
                    if (Mathf.Abs((float)truck.Rig.SignedSpeed) < 0.5f) stoppedS += Time.deltaTime;
                    if (director.Failed)
                    {
                        Say(FormattableString.Invariant($"night-manifest: {director.FailureReason} at {m:0} of {whole:0} m, {pilot.Reds} reds, stood {stoppedS:0} s"));
                        if (++tries <= 2 && director.FailureReason == "Time ran out.") return rig.Tap(Key.J);
                        Fail("night-manifest: failed on the road: " + director.FailureReason);
                        return null;
                    }
                    if (reached < 0f && director.ObjectiveIndex == 3)
                    {
                        reached = Time.time - started;
                        Say(FormattableString.Invariant($"night-manifest: the transfer street reached in {reached:0} s ({stoppedS:0} s of it standing, {pilot.Reds} reds)"));
                        left = Time.time;
                    }
                    if (!cleared && m > round - 25f) { cleared = true; TreeClearTraffic(s.City.Engine(0, 0, 0), "smoke-truck"); } // the turn round in the open crossroads
                    if (passedAt < 0f && director.Mission == null) { passedAt = Time.time - left; return Shot("51-night-manifest-passed"); }
                    if (shots == 0 && m > 180f) { shots++; return Shot("50-night-manifest-drive"); }
                    if (shots == 1 && m > round + 90f) { shots++; return Shot("50-night-manifest-back"); }
                    return null;
                });
                if (Failed) yield break;
                for (float until = Time.time + 3f; director.Mission != null && !director.Failed && Time.time < until;) yield return null;
                if (director.Mission != null) { Fail($"night-manifest: stopped at the drop, but at objective {director.ObjectiveIndex} ({director.FailureReason ?? Line(s.Missions.Model.MissionText)}, {JsPoint.Distance(MeJs, s.Missions.Content.Place(mission.Objectives[3].Anchor)):0.0} m off)"); yield break; }
                if (passedAt < 0f) { passedAt = Time.time - left; yield return Shot("51-night-manifest-passed"); }
                director.Completed.TryGetValue(mission.Id, out int runs);
                Say(FormattableString.Invariant($"night-manifest: passed ({runs}), paid {s.Missions.Model.CashDelta}, wallet ${director.Wallet}; {reached:0} s to the transfer street (limit {mission.Objectives[2].Limit}), {passedAt:0} s back (limit {mission.Objectives[3].Limit}), {pilot.Reds} reds, stood {stoppedS:0} s, {tries} retries; the truck's health {truck.Rig.Damage.Health:0.00}"));
                if (runs != 1) { Fail($"night-manifest: ended with {runs} passes"); yield break; }
                if (!CarEntry.Cars.Contains(truck)) Fail("night-manifest: the truck is gone from under the player after the pass");
                yield return GetOut();
                if (Failed) yield break;
                yield return Shot("52-night-manifest-out");
                s.Crime.Level.Clear();
                Say(FormattableString.Invariant($"night-manifest: done in {Time.time - begun:0} s"));
            }
        }
    }
}
