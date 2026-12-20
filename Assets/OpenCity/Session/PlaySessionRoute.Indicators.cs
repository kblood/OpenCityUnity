using System;
using System.Collections;
using System.Linq;
using GameSystems.Traffic;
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
            /// <summary>
            /// Lane pad-indicators (BACKLOG 82; --skip=indicators leaves it out), on foot: a traffic car blinking before its junction turn
            /// (a chase shot lit, one dark); a traffic car stopped for good (halted past TurnSignals.HazardHold) with its
            /// hazards on (two shots, lit); a parked car pulling out from the kerb, blinking towards the road (a shot); the player's own car
            /// on a kerb spot: Z / X its indicators and B its hazards through the keys (two shots), each off again. Only a car that
            /// cannot be found is left out (said); the blink rules are GameSystems' and tested in its suites.
            /// </summary>
            IEnumerator IndicatorsLeg()
            {
                meter.Begin("indicators");
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                var runner = s.Runner;
                var traffic = runner != null ? runner.Traffic : null;
                if (traffic == null) { Say("indicators: no traffic; leg left out"); yield break; }
                Vector3 me = s.Motor.transform.position;
                // a traffic car's blink early in its lit half, or early in its dark half (the shot lands a frame or two later)
                bool Lit(TrafficCar c) { double p = OpenCity.Traffic.TrafficRunner.BlinkPhase(c); return p > 0.04 && p < 0.25; }
                bool Dark(TrafficCar c) { double p = OpenCity.Traffic.TrafficRunner.BlinkPhase(c); return p > 0.54 && p < 0.75; }
                IEnumerator Until(Func<bool> ready) { for (float until = Time.time + 1.5f; !ready() && Time.time < until;) yield return null; }
                float Gap(TrafficCar c) { runner.EnginePose(c, out Vector3 p, out _); return Flat(p, me); }

                // a car blinking before the junction it turns at (not one pulling out, nor one passing)
                bool Turning(TrafficCar c)
                {
                    var shown = runner.Showing(c.Id);
                    if ((shown != TurnSignal.Left && shown != TurnSignal.Right) || c.Speed < 2 || c.HaltUntil > traffic.Now) return false;
                    if (Math.Abs(TurnSignals.LaneOffset(traffic, c)) > TurnSignals.PullOutOffset) return false;
                    return TurnSignals.NextTurn(traffic, c, TurnSignals.Reach(c.Speed), out double m) == shown && m < 40 && Gap(c) < 50f;
                }
                TrafficCar turning = null;
                for (float until = Time.time + 60f; turning == null && Time.time < until;)
                {
                    turning = traffic.Cars.Where(Turning).OrderBy(Gap).FirstOrDefault();
                    if (turning == null) yield return rig.Seconds(0.25f);
                }
                if (turning == null) Say("indicators: no traffic car blinking at a junction within 60 s; shot left out");
                else
                {
                    var turn = runner.Showing(turning.Id);
                    TurnSignals.NextTurn(traffic, turning, TurnSignals.Reach(turning.Speed), out double ahead);
                    Say(FormattableString.Invariant($"indicators: {turning.Id} blinks {turn} {ahead:0} m before its turn at {turning.Speed:0.0} m/s"));
                    yield return ChaseShot(turning, "70-ai-indicator-junction", () => Lit(turning));
                    if (traffic.Get(turning.Id) != null) yield return ChaseShot(turning, "70b-ai-indicator-junction-dark", () => Dark(turning));
                }

                // a car broken down in its lane: halted past the hazard hold, its hazards blink
                me = s.Motor.transform.position;
                var stopped = traffic.Cars.Where(c => c.Role == "civilian" && c.Speed > 2 && Gap(c) > 12f && Gap(c) < 45f && runner.Showing(c.Id) == TurnSignal.None).OrderBy(Gap).FirstOrDefault();
                if (stopped == null) Say("indicators: no traffic car near enough to break down; hazard shot left out");
                else
                {
                    traffic.Halt(stopped.Id, TurnSignals.HazardHold + 30);
                    for (float until = Time.time + 6f; stopped.Speed > 0.2 && Time.time < until;) yield return null;
                    yield return rig.Seconds(0.4f);
                    var shown = runner.Showing(stopped.Id);
                    // Showing is None while the car's view is not drawn this frame (past the tier's draw radius, gone): the sim's
                    // signal is what the view shows once drawn, so it is the one judged (vehicles on MINIMAL, lane tree-colliders)
                    bool still = traffic.Get(stopped.Id) != null;
                    var meant = still ? TurnSignals.Of(traffic, stopped) : TurnSignal.None;
                    Say(FormattableString.Invariant($"indicators: {stopped.Id} halted for good shows {shown} (its signal {meant}; {(still ? $"{Gap(stopped):0} m off" : "gone from the traffic")})"));
                    if (still && meant != TurnSignal.Hazard) Fail($"a traffic car stopped for good shows {meant}, not its hazards");
                    if (still)
                    {
                        runner.EnginePose(stopped, out Vector3 at, out Quaternion rot);
                        Vector3 side = rot * Vector3.right, fwd = rot * Vector3.forward;
                        yield return Until(() => Lit(stopped));
                        yield return WorldShot("71-ai-hazards", at - fwd * 7f + side * 3f + Vector3.up * 2.4f, at + Vector3.up * 0.8f, 50f);
                        yield return Until(() => Lit(stopped));
                        yield return WorldShot("71b-ai-hazards", at + fwd * 7f - side * 3f + Vector3.up * 2.4f, at + Vector3.up * 0.8f, 50f);
                        traffic.Halt(stopped.Id, 0);
                    }
                }

                // a parked car pulls out from the kerb, blinking towards the road (only where the tier lets parked cars join; the
                // session does it by itself on HIGH and MEDIUM)
                var parked = s.Parked;
                if (parked != null && parked.Ready)
                {
                    int before = runner.PullOuts;
                    bool joined = parked.PullOut(runner);
                    var car = joined ? traffic.Cars.Where(c => c.HoldOffset && c.HaltUntil > traffic.Now).OrderBy(Gap).FirstOrDefault() : null;
                    if (car == null) Say("indicators: no parked car 25-90 m off could pull out; shot left out");
                    else
                    {
                        yield return rig.Seconds(0.6f);
                        var shown = runner.Showing(car.Id);
                        Say(FormattableString.Invariant($"indicators: parked car {car.Id} joins the traffic, {TurnSignals.LaneOffset(traffic, car):0.0} m off its lane, shows {shown} ({runner.PullOuts - before} pull-out)"));
                        if (shown != TurnSignal.Left && shown != TurnSignal.Right) Fail($"a car pulling out from the kerb shows {shown}");
                        yield return ChaseShot(car, "72-kerb-pull-out", () => Lit(car));
                    }
                }

                // the player's car: Z / X / B through the keys
                PlayerCar own = null;
                foreach (double z in WreckSpotsZ)
                {
                    Vector3 at = s.City.Ground(WreckKerbX, z);
                    Quaternion yaw = CitySetup.UnityYaw(0);
                    if (Physics.CheckBox(at + Vector3.up * 1.1f, new Vector3(1.3f, 0.8f, 3f), yaw, Physics.DefaultRaycastLayers & ~(1 << 2), QueryTriggerInteraction.Ignore)) continue;
                    own = PlayerCar.Spawn("vireo_coupe", at + Vector3.up * 0.1f, yaw);
                    CarVehicleLeg.Park(own);
                    CarEntry.Register(own);
                    s.Cars.Add(own);
                    break;
                }
                if (own == null) { Say("indicators: no free kerb spot for the player's car; left out"); yield break; }
                yield return rig.Seconds(1.2f);
                Vector3 c0 = own.Model.position;
                Vector2 js = s.City.Js(c0);
                Vector3 stand = s.City.Ground(FarKerbX, js.y - 6.5) + Vector3.up * 0.05f;
                Vector3 look = c0 - stand;
                s.Motor.Teleport(stand, Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg);
                own.Running = true;
                own.AcceptInput = true; // its keys, as from the driver's seat (the leg stays on foot)
                yield return rig.Seconds(0.3f);
                yield return rig.Tap(Key.Z);
                var ind = own.Indicators;
                if (ind.Side != IndicatorSide.Left) Fail($"Z did not set the left indicator ({ind.Side})");
                Vector3 back = -own.Model.forward, right = own.Model.right;
                // a shot at the start of a lit half of the blink (the phase is the car's own, 0.67 s a blink)
                IEnumerator Blink() { for (float until = Time.time + 1.5f; !(ind.On && ind.Phase < 0.06f) && Time.time < until;) yield return null; }
                yield return Blink();
                // the car's left is Unity -x: from behind and to its left, both left lamps in view
                yield return WorldShot("73-player-indicator-left", c0 + back * 6.5f - right * 2.6f + Vector3.up * 1.9f, c0 + Vector3.up * 0.7f, 50f);
                yield return rig.Tap(Key.X);
                if (ind.Side != IndicatorSide.Right) Fail($"X did not move the indicator to the right ({ind.Side})");
                yield return rig.Tap(Key.X);
                if (ind.Active) Fail("X again did not switch the indicator off");
                yield return rig.Tap(Key.B);
                if (!ind.Hazards) Fail("B did not switch the hazards on");
                own.AcceptInput = false;
                own.Running = false; // parked with the engine off, the hazards still blink
                yield return Blink();
                yield return WorldShot("73b-player-hazards", c0 + back * 7f + Vector3.up * 1.9f, c0 + Vector3.up * 0.7f, 50f);
                Say($"indicators: the player's car: Z left, X right, X off, B hazards (left {ind.LeftLit}, right {ind.RightLit}, engine off)");
                CarEntry.Unregister(own);
                s.Cars.Remove(own);
                UnityEngine.Object.Destroy(own.gameObject);
                yield return rig.Seconds(0.3f);
            }
        }
    }
}
