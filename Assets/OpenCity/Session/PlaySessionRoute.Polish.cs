using System;
using System.Collections;
using System.Linq;
using GameSystems.Traffic;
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
            /// <summary>
            /// Lane polish-3, on foot at the kerb with no stars (after the harm, before the drive; --skip=polish leaves it out):
            /// <list type="bullet">
            /// <item>At the hatch's door "F  Enter" shows; Esc: the HUD hides it under the pause menu (polish-paused-no-prompt).</item>
            /// <item>M at 0 stars: no wanted circle on the pause map or the minimap (polish-map-no-circle). Fails if one is drawn.</item>
            /// <item>A crime reported 34 m off: a red diamond blinks on the minimap (polish-crime-blip-minimap) and on the pause map
            /// (polish-crime-blip). Fails only when the report went through (a star) and no blip came.</item>
            /// <item>A spike burst on the parked SUV's road-side front tyre: a low shot from the road of the flat tyre
            /// (polish-flat-tyre; the bulge on HIGH, none on MINIMAL), then four new tyres.</item>
            /// </list>
            /// The wanted level and the crime blips are cleared after it.
            /// </summary>
            IEnumerator Polish()
            {
                meter.Begin("polish");
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { Say("polish: not on foot, skipped"); yield break; }
                yield return PolishPrompt();
                if (Failed) yield break;
                yield return PolishMap();
                if (Failed) yield break;
                yield return PolishCrimeBlip();
                if (Failed) yield break;
                yield return PolishFlatTyre();
                if (s.Crime != null && s.Crime.Stars > 0) s.Crime.Level.Clear();
                s.SearchHud?.Reports.Clear();
                meter.Skip();
            }

            /// <summary>At the hatch's door the "F  Enter" prompt shows; under the pause menu the HUD hides it, and it comes back after.</summary>
            IEnumerator PolishPrompt()
            {
                var car = s.Cars.FirstOrDefault(c => c != null && c.Data.Id == "mote_hatch");
                if (car == null) { Say("polish: no hatch at the kerb, the prompt check skipped"); yield break; }
                var data = CarEntryData.Car(car.Data.Id);
                Vector3 Door()
                {
                    Vector3 me = s.Motor.transform.position;
                    return new[] { CarEntry.Driver, CarEntry.Passenger }.Select(id => car.Model.TransformPoint(CarFrame.Point(data.Seat(id).entry))).OrderBy(p => (p - me).sqrMagnitude).First();
                }
                yield return rig.WalkTo(Door, 0.7f, 25f);
                yield return rig.Seconds(0.3f);
                var m = s.Missions.Model;
                var box = UnityEngine.UIElements.UQueryExtensions.Q(s.Missions.Panel.View.Root, "vehicle-prompt");
                if (string.IsNullOrEmpty(m.VehiclePrompt) || box == null || box.resolvedStyle.display == UnityEngine.UIElements.DisplayStyle.None)
                { Say($"polish: no prompt shown at the hatch's door (entry '{s.CarEntry.Prompt}', hud '{m.VehiclePrompt}'), the page check skipped"); yield break; }
                string shown = m.VehiclePrompt;
                yield return rig.Tap(Key.Escape);
                if (!s.Menu.Open) { Fail("polish: Esc did not open the pause menu"); yield break; }
                for (int i = 0; i < 3; i++) yield return null;
                var display = box.resolvedStyle.display;
                Say($"polish: prompt '{shown}' at the door; paused: page open {m.PageOpen}, shown '{m.ShownPrompt}', box {display}");
                yield return Shot("polish-paused-no-prompt");
                bool hidden = m.PageOpen && m.ShownPrompt.Length == 0 && display == UnityEngine.UIElements.DisplayStyle.None;
                yield return rig.Tap(Key.Escape);
                if (s.Menu.Open) Fail("polish: Esc did not close the pause menu");
                if (!hidden) Fail($"polish: the world prompt '{shown}' shows under the pause menu (page open {m.PageOpen}, shown '{m.ShownPrompt}', box {display})");
                for (int i = 0; i < 3; i++) yield return null;
                if (!Failed && box.resolvedStyle.display == UnityEngine.UIElements.DisplayStyle.None && !string.IsNullOrEmpty(m.VehiclePrompt))
                    Fail($"polish: the prompt '{m.VehiclePrompt}' did not come back once the pause menu shut");
            }

            /// <summary>M at 0 stars: neither the pause map nor the minimap draws a wanted circle.</summary>
            IEnumerator PolishMap()
            {
                var map = s.Map;
                if (map == null || s.Crime == null) { Say("polish: no pause map or no wanted level, the 0-star map skipped"); yield break; }
                // a call from the harm's witnesses may have gone through since: 0 stars for this one (the map pauses, so none comes in)
                if (s.Crime.Stars > 0) { Say(Wanted("harm") + ": cleared for the 0-star map"); s.Crime.Level.Clear(); }
                yield return rig.Seconds(0.3f);
                yield return rig.Tap(Key.M);
                if (!map.Open) { Fail($"polish: M did not open the map on foot (timeScale {Time.timeScale})"); yield break; }
                for (int i = 0; i < 4; i++) yield return null; // laid out and centred on the player
                var m = s.Missions.Model;
                var mini = s.Missions.Panel.View.Minimap;
                bool mapCircle = OpenCity.Hud.MapStyle.AreaShown(m), miniCircle = mini.AreaShown;
                Say(FormattableString.Invariant($"polish: map at {s.Crime.Stars} stars ({m.WantedStars} on the HUD): model area {m.WantedArea} r {m.WantedAreaRadius:0} m, pursuit {m.WantedAreaPursuit}; pause map circle {(mapCircle ? "drawn" : "none")}, minimap circle {(miniCircle ? "drawn" : "none")}"));
                yield return Shot("polish-map-no-circle");
                yield return rig.Tap(Key.M);
                if (map.Open) { Fail("polish: M did not shut the map"); yield break; }
                if (s.Crime.Stars == 0 && (mapCircle || miniCircle))
                    Fail($"polish: a wanted circle is drawn at 0 stars (pause map {mapCircle}, minimap {miniCircle}; model area {m.WantedArea}, stars on the HUD {m.WantedStars})");
            }

            bool CrimeBlipLit()
            {
                foreach (var b in s.Missions.Model.Blips) if (b.Kind == OpenCity.Hud.BlipKind.Crime) return true;
                return false;
            }

            /// <summary>A crime reported 34 m off (an official caller, as the evade leg's): the red diamond on the minimap and the pause map.</summary>
            IEnumerator PolishCrimeBlip()
            {
                if (s.Crime == null || s.SearchHud == null || s.Map == null) { Say("polish: no wanted level, search HUD or map, the crime blip skipped"); yield break; }
                s.Crime.Level.Clear();
                s.SearchHud.Reports.Clear();
                var js = OpenCity.Wanted.CrimeReporter.Js(s.Motor.transform.position);
                var at = new GameSystems.Wanted.WantedPoint(js.X + 24, js.Y, js.Z + 24); // off the player's arrow, inside the minimap
                s.Crime.Level.Crime(GameSystems.Wanted.Crimes.Carjack, at, new[] { new GameSystems.Wanted.Witness("smoke-caller", 0.3, official: true) }, Time.time,
                    null, null, s.Outfit != null ? s.Outfit.Id : null, true);
                for (float until = Time.time + 6f; s.SearchHud.Reports.Count == 0 && Time.time < until;) yield return null;
                if (s.SearchHud.Reports.Count == 0)
                {
                    if (s.Crime.Stars > 0) Fail($"polish: the report went through ({s.Crime.Stars} star(s), {s.Crime.State}) and no crime blip came");
                    else Say("polish: the report did not go through in 6 s, the crime blip skipped");
                    yield break;
                }
                // it blinks (lit 60% of each half second): the shots wait for a lit frame
                for (int f = 0; f < 90 && !CrimeBlipLit(); f++) yield return null;
                bool lit = CrimeBlipLit();
                Say(FormattableString.Invariant($"polish: crime reported at ({at.X:0.0}, {at.Z:0.0}): {s.SearchHud.Reports.Count} blip(s), lit {lit}; {s.Crime.Stars} star(s), {s.Crime.State}, area {s.Crime.Level.AreaRadius:0} m"));
                if (lit) yield return Shot("polish-crime-blip-minimap");
                yield return rig.Tap(Key.M);
                if (!s.Map.Open) { Say("polish: M did not open the map for the crime blip"); yield break; }
                for (int i = 0; i < 4; i++) yield return null;
                // paused: the blip waits (game time) and blinks on (real time)
                for (int f = 0; f < 90 && !CrimeBlipLit(); f++) yield return null;
                if (CrimeBlipLit()) yield return Shot("polish-crime-blip");
                else Fail("polish: no crime blip lit on the paused map in 90 frames");
                yield return rig.Tap(Key.M);
                if (s.Map.Open) Fail("polish: M did not shut the map");
                s.Crime.Level.Clear();
                s.SearchHud.Reports.Clear();
            }

            /// <summary>The parked SUV's road-side front tyre burst by spikes: a low shot from the road of the flat (the rim low, the tyre
            /// squashed, the bulge at the road on HIGH), then four new tyres.</summary>
            IEnumerator PolishFlatTyre()
            {
                var car = s.Cars.FirstOrDefault(c => c != null && c.Data.Id == "halden_suv") ?? s.Cars.FirstOrDefault(c => c != null && c.Data.Id != "mote_hatch");
                if (car == null || car.Tyres == null) { Say("polish: no parked SUV with tyres, the flat tyre skipped"); yield break; }
                var model = car.Model;
                // the road side: toward the nearest lane (the kerb side's camera would look over the kerb at the tyre)
                Vector3 right = model.right;
                var js = OpenCity.Wanted.CrimeReporter.Js(model.position);
                var lane = s.Runner.Traffic.NearestLane(js.X, js.Z);
                if (lane != null)
                {
                    var on = TrafficGraph.SampleArc(lane, TrafficGraph.ProjectArc(lane, js.X, js.Z).S);
                    if (Vector3.Dot(s.City.Ground(on.X, on.Z) - model.position, right) < 0f) right = -right;
                }
                int wheel = Vector3.Dot(car.Tyres.Hub(0) - model.position, right) >= Vector3.Dot(car.Tyres.Hub(1) - model.position, right) ? 0 : 1;
                float hub0 = car.Tyres.Hub(wheel).y, body0 = model.position.y;
                car.Tyres.Spiked(wheel);
                yield return rig.Seconds(1.2f); // the wheel down on the flat, the body settled
                var state = car.Tyres.Condition(wheel);
                if (state != GameSystems.Vehicles.TireCondition.Flat && state != GameSystems.Vehicles.TireCondition.Rim)
                { Fail($"polish: spikes under the {car.Data.Id}'s front tyre {wheel} left it {state} (rig {(car.Rig != null ? "on" : "none")})"); car.Tyres.Repair(); yield break; }
                Vector3 hub = car.Tyres.Hub(wheel), contact = car.Tyres.Contact(wheel), fwd = model.forward;
                Vector3 eye = contact + right * 2.3f + fwd * 0.8f + Vector3.up * 0.45f;
                // a car passing in the lane would stand between: wait (up to 4 s) for the lane by the camera to be clear
                bool LaneClear()
                {
                    foreach (var c in s.Runner.Traffic.Cars)
                    {
                        s.Runner.EnginePose(c, out Vector3 p, out _);
                        if ((p - eye).sqrMagnitude < 6f * 6f) return false;
                    }
                    return true;
                }
                for (float until = Time.time + 4f; !LaneClear() && Time.time < until;) yield return null;
                bool squash = model.GetComponentsInChildren<Transform>(false).Any(t => t.name.StartsWith("Tyre squash", StringComparison.Ordinal));
                bool bulge = model.GetComponentsInChildren<Transform>(false).Any(t => t.name.StartsWith("Tyre bulge", StringComparison.Ordinal));
                Say(FormattableString.Invariant($"polish: {car.Data.Id} wheel {wheel} {state}, radius x{car.Tyres.RadiusScale(wheel):0.00}; hub {(hub0 - hub.y) * 100f:0.0} cm lower, body {(body0 - model.position.y) * 100f:0.0} cm; squash frame {squash}, bulge {bulge} ({QualityTiers.Current})"));
                if (!squash) Say("polish: WARNING the flat tyre has no squash frame (drawn the old way)");
                yield return WorldShot("polish-flat-tyre", eye, hub - Vector3.up * 0.12f, 40f);
                car.Tyres.Repair();
                yield return rig.Seconds(0.3f);
            }

            /// <summary>Lane polish-3, in the escalate leg once the helicopter is overhead: close, from above and beside, so the main
            /// rotor's four blades can be counted. Fails when the main rotor does not have four blades.</summary>
            IEnumerator PolishHelicopter(PoliceHelicopter heli)
            {
                if (heli == null || !heli.Flying || heli.Model == null) { Say("polish: no helicopter flying, its close shot skipped"); yield break; }
                var model = heli.Model;
                var rotor = model.Find("Main rotor");
                int blades = rotor != null ? rotor.childCount : 0;
                if (blades != HeliRotor.Blades) { Fail($"polish: the helicopter's main rotor has {blades} blades, not {HeliRotor.Blades}"); yield break; }
                Vector3 hub = rotor.position;
                // beside the beam (not along it, where the cone of light would stand in front) and above, looking down on the disc
                Vector3 away = heli.BeamPoint - heli.At;
                away.y = 0f;
                Vector3 side = away.sqrMagnitude > 1f ? Vector3.Cross(Vector3.up, away.normalized) : model.right;
                side.y = 0f;
                side = side.sqrMagnitude > 1e-4f ? side.normalized : Vector3.right;
                Say(FormattableString.Invariant($"polish: helicopter {heli.Pilot?.Phase}, {blades} blades, rotor {hub.y - s.Motor.transform.position.y:0} m over the player"));
                yield return WorldShot("polish-helicopter", hub + side * 7.5f + Vector3.up * 6.5f, hub - Vector3.up * 0.6f, 60f);
            }

            /// <summary>Lane polish-3, in the harm leg: the dead walker's ragdoll once it has settled, close and from the side along the
            /// body, so the bent knees, hips and elbows show (MINIMAL above all). The bends are logged.</summary>
            IEnumerator PolishRagdoll(Transform body, bool killed)
            {
                if (!killed || body == null) { Say("polish: no dead walker lying, the ragdoll close-up skipped"); yield break; }
                yield return rig.Seconds(1f); // the soft pull to the death pose is gone by 1.4 s
                if (body == null) { Say("polish: the body went before its close-up"); yield break; }
                var anim = body.GetComponentInChildren<Animator>();
                Transform Bone(HumanBodyBones b) => anim != null && anim.isHuman ? anim.GetBoneTransform(b) : null;
                var hipsT = Bone(HumanBodyBones.Hips);
                var headT = Bone(HumanBodyBones.Head);
                var lf = Bone(HumanBodyBones.LeftFoot);
                var rf = Bone(HumanBodyBones.RightFoot);
                Vector3 hips = hipsT != null ? hipsT.position : body.position;
                Vector3 head = headT != null ? headT.position : hips + body.forward * 0.8f;
                Vector3 feet = lf != null && rf != null ? (lf.position + rf.position) * 0.5f : hips - (head - hips);
                Vector3 axis = head - feet;
                axis.y = 0f;
                if (axis.sqrMagnitude < 0.04f) axis = Vector3.ProjectOnPlane(body.forward, Vector3.up);
                axis = axis.sqrMagnitude > 1e-4f ? axis.normalized : Vector3.forward;
                Vector3 mid = (head + feet) * 0.5f;
                mid.y = hips.y;
                // across the body, on the player's side (the player behind the camera, not in the frame)
                Vector3 side = Vector3.Cross(Vector3.up, axis);
                if (Vector3.Dot(side, s.Motor.transform.position - mid) < 0f) side = -side;
                float Bend(HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones end)
                {
                    Transform u = Bone(upper), l = Bone(lower), e = Bone(end);
                    return u != null && l != null && e != null ? Vector3.Angle(l.position - u.position, e.position - l.position) : -1f;
                }
                Say(FormattableString.Invariant($"polish: ragdoll ({QualityTiers.Current}) knees {Bend(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot):0}/{Bend(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot):0} deg, elbows {Bend(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand):0}/{Bend(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand):0} deg, hips {hips.y - body.position.y:0.00} m over the body's root, {OpenCity.Combat.Ragdoll.Live} simulating"));
                yield return WorldShot("polish-ragdoll", mid + side * 2.2f + Vector3.up * 1.0f, mid + Vector3.up * 0.1f, 50f);
            }
        }
    }
}
