using System;
using System.Collections;
using System.Linq;
using GameSystems.Smashables;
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
            /// Lane polish-4 (--skip=lampwalk leaves it out), in the vehicles group after the smash leg: the player on foot walks (W, real
            /// input) straight at a street lamp at least 30 m from any car, from 3 m away, for 2.5 s. The lamp is solid to him there too
            /// (before, only beside a car): he stops at the post or slides round it, the chase camera keeps its distance (no post pulls it
            /// in). Said, not failed: no such lamp with a clear, level approach near by, or the player passing through the post.
            /// </summary>
            IEnumerator LampWalkLeg()
            {
                meter.Begin("lampwalk");
                var smash = s.Smash;
                if (smash == null) { Say("lampwalk: no street smash in the session"); yield break; }
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                Vector3 me = s.Motor.transform.position;
                int mask = Physics.DefaultRaycastLayers & ~(1 << 2);
                StreetSmash.Prop lamp = null;
                Vector3 start = default, foot = default;
                int tried = 0;
                foreach (var p in smash.Props.Where(p => p.Kind == SmashKind.Lamp && p.State == StreetSmash.PropState.Intact)
                             .OrderBy(p => Flat(p.World, me)).Take(40))
                {
                    foot = smash.WorldOf(p);
                    if (PlayerCar.Active.Any(c => c != null && c.Model != null && Flat(c.Model.position, foot) < 30f)) continue;
                    // an approach 3 m off along the pavement, either way along the kerb (the lamp's arm points over the road)
                    Vector3 along = Vector3.Cross(Vector3.up, p.Facing).normalized;
                    foreach (var side in new[] { along, -along })
                    {
                        tried++;
                        Vector3 from = foot + side * 3f;
                        if (!Physics.Raycast(from + Vector3.up * 2f, Vector3.down, out var ground, 4f, mask, QueryTriggerInteraction.Ignore)) continue;
                        if (Mathf.Abs(ground.point.y - foot.y) > 0.25f) continue;
                        // nothing solid between him and the post (a building, a tree, a car)
                        if (Physics.CapsuleCast(ground.point + Vector3.up * 0.5f, ground.point + Vector3.up * 1.4f, 0.3f, -side, 2.6f, mask, QueryTriggerInteraction.Ignore)) continue;
                        lamp = p;
                        start = ground.point;
                        break;
                    }
                    if (lamp != null) break;
                }
                if (lamp == null) { Say($"lampwalk: no lamp 30 m from any car with a clear, level approach near by ({tried} tried); skipped"); yield break; }
                Vector3 to = foot - start;
                to.y = 0f;
                float yaw = Quaternion.LookRotation(to.normalized, Vector3.up).eulerAngles.y;
                s.Motor.Teleport(start + Vector3.up * 0.05f, yaw);
                yield return rig.Seconds(0.8f);
                int armed = smash.ArmedNow;
                float post = (float)SmashKinds.Of(SmashKind.Lamp).Radius, closest = float.MaxValue;
                Camera cam = Camera.main;
                float boom = cam != null ? Vector3.Distance(cam.transform.position, s.Motor.transform.position) : -1f, boomLeast = boom;
                rig.Keys(Key.W);
                for (float until = Time.time + 2.5f; Time.time < until && !Failed;)
                {
                    foot = smash.WorldOf(lamp);
                    closest = Mathf.Min(closest, Flat(s.Motor.transform.position, foot));
                    if (cam != null) boomLeast = Mathf.Min(boomLeast, Vector3.Distance(cam.transform.position, s.Motor.transform.position));
                    yield return null;
                }
                yield return Shot("90-lamp-walk");
                rig.Keys();
                bool through = closest < PlayerMotor.Radius + post - 0.08f;
                Say(FormattableString.Invariant(
                    $"lampwalk: lamp at {lamp.World.x:0.0},{lamp.World.z:0.0}, {armed} prop(s) armed round him on foot; closest {closest:0.00} m from the post's axis (solid at {PlayerMotor.Radius + post:0.00}){(through ? " -- WALKED THROUGH IT" : "")}; lamp {lamp.State}; camera {boom:0.00} m behind, least {boomLeast:0.00} m"));
            }
        }
    }
}
