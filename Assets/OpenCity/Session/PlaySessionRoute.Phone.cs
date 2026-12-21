using System;
using System.Collections;
using OpenCity.Look;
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
            /// Lane phone (BACKLOG 71; --skip=phone leaves it out), on the pavement across the street, before Corner Courier, by the player's keys:
            /// <list type="bullet">
            /// <item>T brings the phone up (phone-home, and the hand holding it from the front: phone-hand); W still walks with it up.</item>
            /// <item>Down, Right: Quick-save saves; Jobs, Corner Courier (phone-job), Take the job: the GPS leads to its ring (phone-gps).</item>
            /// <item>The walk into the ring starts it without another key; the phone's Abandon mission asks (phone-abandon) and gives it up; Esc
            /// shuts the phone and opens no menu. A message shows beside the shut phone (phone-message).</item>
            /// </list>
            /// </summary>
            IEnumerator PhoneLeg()
            {
                meter.Begin("phone");
                var p = s.Phone;
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                if (s.Crime != null && s.Crime.Stars > 0) s.Crime.Level.Clear();
                s.Motor.Teleport(s.City.Ground(InnerWalkX, 292) + Vector3.up * 0.05f, CitySetup.UnityYaw(Math.PI).eulerAngles.y);
                if (s.Follow != null) s.Follow.Snap();
                yield return rig.Seconds(1f);

                yield return rig.Tap(Key.T);
                yield return rig.Seconds(0.6f);
                if (!p.Open) { Fail($"T did not bring the phone up (last shut by '{p.ClosedBy}')"); yield break; }
                yield return Shot("phone-home");
                Vector3 f = s.Motor.transform.forward, r = s.Motor.transform.right, head = s.Motor.transform.position + Vector3.up * 1.45f;
                yield return WorldShot("phone-hand", head + f * 1.25f - r * 0.75f + Vector3.up * 0.1f, head + f * 0.15f, 45f);
                yield return WorldShot("phone-hand-behind", head - f * 0.55f - r * 0.45f + Vector3.up * 0.35f, head + f * 0.4f - Vector3.up * 0.1f, 50f);
                Vector2 from = Me;
                rig.Keys(Key.W);
                yield return rig.Seconds(0.8f);
                rig.Keys();
                if (!p.Open || (Me - from).magnitude < 0.5f) { Fail(FormattableString.Invariant($"walking with the phone up: open {p.Open} ('{p.ClosedBy}'), moved {(Me - from).magnitude:0.00} m")); yield break; }

                int saves = s.Saves.Saves;
                yield return PhoneTo(PhoneHost.Save);
                yield return rig.Tap(Key.RightArrow);
                yield return null;
                if (Failed) yield break;
                if (s.Saves.Saves != saves + 1) { Fail($"the phone's quick-save did not save (\"{s.Saves.LastRefusal}\", \"{p.Menu.Message}\")"); yield break; }

                var director = s.Missions.Director;
                const string job = "corner-courier";
                yield return PhoneTo(PhoneHost.Jobs);
                yield return rig.Tap(Key.RightArrow);
                yield return PhoneTo(job);
                if (Failed) yield break;
                yield return Shot("phone-jobs");
                yield return rig.Tap(Key.RightArrow);
                yield return rig.Seconds(0.3f);
                yield return Shot("phone-job");
                yield return rig.Tap(Key.RightArrow);
                yield return rig.Seconds(0.8f);
                if (p.Open || p.Trip.Taken != job || director.Mission != null) { Fail($"Take the job: phone open {p.Open}, on the way to '{p.Trip.Taken}', mission '{director.Mission?.Id}', \"{p.Menu.Message}\""); yield break; }
                Say("phone: " + s.Map.Gps.Describe());
                yield return Shot("phone-gps");
                var ring = s.Missions.Content.Place(s.Missions.Content.Catalog.Find(job).Start);
                yield return rig.WalkTo(Js(InnerWalkX, ring.Z + 1.5), 0.6f, 30f);
                yield return rig.WalkTo(Js(ring.X, ring.Z), 0.5f, 12f, () => director.Mission != null);
                rig.Keys();
                for (float until = Time.time + 2f; director.Mission == null && Time.time < until;) yield return null;
                if (director.Mission?.Id != job) { Fail("Corner Courier did not start in its ring after it was taken by phone"); yield break; }

                yield return rig.Tap(Key.T);
                yield return rig.Seconds(0.4f);
                yield return PhoneTo(PhoneHost.Abandon);
                yield return rig.Tap(Key.RightArrow);
                yield return rig.Seconds(0.3f);
                if (Failed) yield break;
                yield return Shot("phone-abandon");
                yield return rig.Tap(Key.RightArrow);
                yield return null;
                if (director.Mission != null || !p.Open) { Fail($"the phone did not abandon the mission (mission '{director.Mission?.Id}', phone open {p.Open})"); yield break; }
                yield return rig.Tap(Key.Escape);
                yield return null;
                if (p.Open || s.Menu.Open) { Fail($"Esc with the phone up: phone open {p.Open}, menu open {s.Menu.Open}"); yield break; }
                p.Message(s.Missions.Content.Catalog.Find(job), "There is another parcel when you are ready.");
                yield return rig.Seconds(0.6f);
                yield return Shot("phone-message");
                Say(FormattableString.Invariant($"phone: opened {p.Opened} times, job taken, started in its ring and abandoned"));
            }

            /// <summary>Down until row <paramref name="id"/> is selected.</summary>
            IEnumerator PhoneTo(string id)
            {
                var menu = s.Phone.Menu;
                for (int i = 0; i < 12 && menu.Selected?.Id != id; i++) yield return rig.Tap(Key.DownArrow);
                if (!s.Phone.Open || menu.Selected?.Id != id) Fail($"the phone (page {menu.PageId}, open {s.Phone.Open}, shut by '{s.Phone.ClosedBy}') has no row {id} to select; on '{menu.Selected?.Id}'");
            }

            int wheelPhone;
            float wheelPhoneAt;

            /// <summary>On the drive: T up, Down twice, a shot (05-phone-driving), T again, while W, A, S, D go on driving. Called once a frame; a fault is only logged, the drive is not the phone's to fail.</summary>
            IEnumerator WheelPhone(float at)
            {
                if (wheelPhone >= 9 || at < 45f || Time.time < wheelPhoneAt) return null;
                var p = s.Phone;
                switch (wheelPhone)
                {
                    case 0: case 7: rig.Set(Key.T, true); break;
                    case 1: case 8: rig.Set(Key.T, false); break;
                    case 2: case 4: rig.Set(Key.DownArrow, true); break;
                    case 3: case 5: rig.Set(Key.DownArrow, false); break;
                    case 6:
                        if (!p.Open || p.Menu.Index != 2) Say($"WARNING: the phone at the wheel: open {p.Open} ('{p.ClosedBy}'), row {p.Menu.Index} after two presses of Down (want 2)");
                        break;
                }
                bool shot = wheelPhone == 6;
                wheelPhone++;
                wheelPhoneAt = Time.time + 0.15f;
                if (wheelPhone == 9 && p.Open) Say("phone: still up right after T at the wheel");
                return shot ? Shot("05-phone-driving") : null;
            }
        }
    }
}
