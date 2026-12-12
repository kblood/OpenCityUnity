using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using OpenCity.City;
using OpenCity.Hud;
using OpenCity.Player;
using OpenCity.Smoke;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace OpenCity.Missions
{
    /// <summary>
    /// Smoke route mission-city (<c>--smoke mission-city</c>): Corner Courier played end to end through real Input System device
    /// events. The player of player-city (U7a) stands on the browser's downtown walking spot with the imported, dressed city; the
    /// route walks the committed on-foot route (tools/mission-routes.mjs, from the export's pedestrian graph) to the mission's
    /// start ring with W and mouse-look deltas, presses J there, then sprints (Shift) the 413 m to the drop. Nothing moves the
    /// player but the keyboard and mouse. The mission completes by the runner's own rules (within 9 m of the objective's anchor, inside
    /// the 160 s limit); the route fails (exit 11) when the player gets stuck, the mission is not passed, the payout is not $115,
    /// or when two HUD elements overlap (exit 12). Shots go through the harness (HUD included): idle, prompt, objective, on the way
    /// with the minimap turning, the goal ring, the result banner, and one staged all-HUD state with the speedometer.
    /// </summary>
    public static class MissionRoute
    {
        public const string Name = "mission-city";
        public const int FailCode = 11, HudFailCode = 12;
        const float SprintSpeed = 4.55f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => SmokeRoutes.Register(Name, Run);

        sealed class Driver
        {
            public Keyboard Keyboard; public Mouse Mouse; public PlayerMotor Motor; public MissionHost Host;
            readonly HashSet<Key> held = new HashSet<Key>();

            public void Keys(params Key[] keys)
            {
                held.Clear();
                foreach (var k in keys) held.Add(k);
                var array = new Key[held.Count];
                held.CopyTo(array);
                InputSystem.QueueStateEvent(Keyboard, new KeyboardState(array));
            }

            public void Turn(float pixels) => InputSystem.QueueStateEvent(Mouse, new MouseState { delta = new Vector2(pixels, 0f) });

            /// <summary>Yaw (degrees, Unity frame) from the player to a JS-frame (x, z) point.</summary>
            public float Bearing(double jsX, double jsZ)
            {
                var me = Host.PlayerJs();
                return Mathf.Atan2((float)-(jsX - me.X), (float)(jsZ - me.Z)) * Mathf.Rad2Deg;
            }

            public double Distance(double jsX, double jsZ)
            {
                var me = Host.PlayerJs();
                return Math.Sqrt((jsX - me.X) * (jsX - me.X) + (jsZ - me.Z) * (jsZ - me.Z));
            }
        }

        static IEnumerator Run(SmokeRouteContext ctx)
        {
            var routeHost = new GameObject("MissionRoutePlayer");
            var pr = routeHost.AddComponent<PlayerRoute>();
            yield return pr.Prepare("player-city", ctx.OutDir, "mission");
            if (pr.Code != 0) { ctx.Fail(pr.Code, pr.Problem); yield break; }
            var motor = UnityEngine.Object.FindAnyObjectByType<PlayerMotor>();
            var origin = UnityEngine.Object.FindAnyObjectByType<FloatingOrigin>();
            if (motor == null || origin == null) { ctx.Fail(9, "no player or floating origin after player-city"); yield break; }
            MissionHost host;
            try { host = MissionHost.Create(motor, origin); }
            catch (Exception e) { ctx.Fail(9, $"mission layer: {e.Message}"); yield break; }
            var d = new Driver
            {
                Keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>(), Mouse = Mouse.current ?? InputSystem.AddDevice<Mouse>(), Motor = motor, Host = host,
            };
            d.Keys();
            var content = host.Content;
            var mission = content.Catalog.Find("corner-courier");
            var director = host.Director;
            var notes = new StringBuilder();
            float t0 = Time.time;

            IEnumerator Shot(string name) { yield return new WaitForEndOfFrame(); ctx.Shot(name); yield return null; }
            IEnumerator Wait(float s) { float end = Time.time + s; while (Time.time < end) yield return null; }

            yield return Wait(1.0f);
            yield return Shot("hud-01-idle");

            // 1. To the start ring, on foot, along the pedestrian graph.
            var toStart = content.Route("spawn", mission.Start);
            if (toStart == null) { ctx.Fail(FailCode, $"no on-foot route spawn > {mission.Start}"); yield break; }
            bool arrived = false;
            yield return Walk(d, toStart, director, () => director.NearStart() != null, false, ctx, ok => arrived = ok);
            d.Keys();
            if (!arrived) yield break;
            // The route ends as soon as the player is inside the 2.5 m start radius; the browser's reference shot stands at the ring's
            // centre, so step on to it (the ring is 1.15 m, the nearest streetlight is 4.3 m from it).
            var centre = content.Place(mission.Start);
            for (float until = Time.time + 4f; d.Distance(centre.X, centre.Z) > 0.5 && Time.time < until;)
            {
                d.Turn(Mathf.DeltaAngle(motor.cameraYaw, d.Bearing(centre.X, centre.Z)) * Mathf.Deg2Rad / PlayerMotor.LookGain * 0.3f);
                d.Keys(Key.W);
                yield return null;
            }
            d.Keys();
            yield return Wait(0.8f);
            if (director.NearStart() == null) { ctx.Fail(FailCode, "at the end of the route to the start the player is not inside the start ring"); yield break; }
            yield return Shot("hud-02-prompt");
            if (host.Model.District != "Ledger Heights") { ctx.Fail(HudFailCode, $"the district label reads \"{host.Model.District}\" at the start ring in downtown (the browser prints Ledger Heights)"); yield break; }
            var promptOverflow = host.Panel.View.TextOverflows();
            if (promptOverflow.Count > 0) { ctx.Fail(HudFailCode, "HUD text overflows its box at the start prompt: " + string.Join("; ", promptOverflow)); yield break; }

            // 2. J starts the mission; objective 0 (pick up the envelope) is where the player stands.
            yield return Tap(d, Key.J);
            yield return null;
            if (director.Mission == null || director.Mission.Id != mission.Id) { ctx.Fail(FailCode, "J at the start ring did not start Corner Courier"); yield break; }
            yield return Shot("hud-03-objective-pickup");
            float tStart = Time.time;
            int guard = 0;
            while (director.ObjectiveIndex < 1 && director.Mission != null && guard++ < 120) yield return null;
            if (director.ObjectiveIndex != 1) { ctx.Fail(FailCode, $"objective 0 did not clear at its own anchor (index {director.ObjectiveIndex})"); yield break; }
            yield return Wait(0.5f);
            yield return Shot("hud-04-objective-drop");

            // 3. Sprint the route to the drop, shots on the way.
            var toDrop = content.Route(mission.Objectives[0].Anchor, mission.Objectives[1].Anchor);
            if (toDrop == null) { ctx.Fail(FailCode, "no on-foot route to the drop"); yield break; }
            var marks = new[] { 0.25, 0.5, 0.8 };
            int nextMark = 0;
            string[] markNames = { "hud-05-underway", "hud-06-halfway", "hud-07-near-drop" };
            bool done = false;
            yield return Walk(d, toDrop, director, () => director.Mission == null, true, ctx, ok => done = ok,
                progress =>
                {
                    return nextMark < marks.Length && progress >= marks[nextMark] ? markNames[nextMark++] : null;
                });
            d.Keys();
            if (!done) yield break;
            float elapsed = Time.time - tStart;
            yield return Wait(0.3f);
            yield return Shot("hud-08-passed");

            // 4. The result, by the runner's own books.
            var rules = content.Catalog.Rules;
            int payout = director.LastPayout;
            director.Completed.TryGetValue(mission.Id, out int runs);
            notes.Append(string.Format(CultureInfo.InvariantCulture,
                "{{\"mission\":\"{0}\",\"passed\":{1},\"payout\":{2},\"wallet\":{3},\"objectivesEntered\":{4},\"secondsFromStart\":{5:0.0},\"limitSeconds\":{6},\"routeMetres\":[{7:0.0},{8:0.0}]",
                mission.Id, runs == 1 ? "true" : "false", payout, director.Wallet, director.ObjectivesEntered, elapsed, mission.Objectives[1].Limit, toStart.Length, toDrop.Length));
            if (runs != 1 || payout != 115 || director.Wallet != 115) { ctx.Fail(FailCode, $"Corner Courier ended with {runs} runs, payout {payout}, wallet {director.Wallet} (want 1, 115, 115)"); yield break; }
            if (elapsed > mission.Objectives[1].Limit) { ctx.Fail(FailCode, $"the drop took {elapsed:0.0} s, over the {mission.Objectives[1].Limit} s limit"); yield break; }

            // 5. A staged state with everything on, for the speedometer (on foot it is hidden) and the overlap check.
            host.ModelHook = m =>
            {
                m.Driving = true; m.SpeedKmh = 54; m.Gear = "3";
                m.MissionText = "Take the envelope to the courier drop. · 118s";
                m.Dialogue = "Pax: Three blocks. I’ll pay more each time you make it.";
                m.Report = "Mission passed · Corner Courier · $115";
                m.MapSpeed = 15;
            };
            yield return Wait(0.5f);
            yield return Shot("hud-09-all");
            var overlaps = Overlaps(host.Panel.View);
            var overflows = host.Panel.View.TextOverflows();
            notes.Append(",\"hud\":{\"staged\":\"hud-09-all\",\"overlaps\":[").Append(string.Join(",", overlaps.ConvertAll(o => "\"" + o + "\""))).Append("],\"textOverflows\":[").Append(string.Join(",", overflows.ConvertAll(o => "\"" + o.Replace("\"", "'") + "\"")))
                .Append("],\"district\":\"").Append(host.Model.District).Append("\",\"elements\":").Append(host.Panel.View.LayoutElements.Count).Append('}');
            host.ModelHook = null;
            notes.Append(string.Format(CultureInfo.InvariantCulture, ",\"hudRedraws\":{0},\"originShifts\":{1},\"seconds\":{2:0.0}}}", host.Redraws, origin.ShiftCount, Time.time - t0));
            ctx.Note("mission", notes.ToString());
            if (overlaps.Count > 0) ctx.Fail(HudFailCode, "HUD elements overlap: " + string.Join("; ", overlaps));
            else if (overflows.Count > 0) ctx.Fail(HudFailCode, "HUD text overflows its box: " + string.Join("; ", overflows));
        }

        /// <summary>Pairs of laid-out HUD elements whose rectangles share area.</summary>
        public static List<string> Overlaps(HudView view)
        {
            var found = new List<string>();
            var list = view.LayoutElements;
            for (int i = 0; i < list.Count; i++)
            {
                var a = list[i].element;
                if (a.resolvedStyle.display == DisplayStyle.None) continue;
                for (int j = i + 1; j < list.Count; j++)
                {
                    var b = list[j].element;
                    if (b.resolvedStyle.display == DisplayStyle.None) continue;
                    if (Intersect(a.worldBound, b.worldBound) > 0.5f) found.Add($"{list[i].name} x {list[j].name}");
                }
            }
            return found;
        }

        public static float Intersect(Rect a, Rect b)
        {
            float w = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin), h = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
            return w > 0f && h > 0f ? w * h : 0f;
        }

        static IEnumerator Tap(Driver d, Key key)
        {
            d.Keys(key);
            for (int i = 0; i < 3; i++) yield return null;
            d.Keys();
            yield return null;
        }

        /// <summary>
        /// Steers along <paramref name="route"/> with W (and Shift when <paramref name="sprint"/>) and mouse deltas until
        /// <paramref name="finished"/>; a player that stops making progress jumps, and after 8 s without progress the route fails.
        /// </summary>
        static IEnumerator Walk(Driver d, WalkRoute route, MissionDirector director, Func<bool> finished, bool sprint, SmokeRouteContext ctx, Action<bool> result,
            Func<double, string> mark = null)
        {
            int index = 1;
            double total = Math.Max(1.0, route.Length);
            double travelled = 0;
            var lastPos = d.Host.PlayerJs();
            float lastProgress = Time.time;
            Vector2 anchor = new Vector2((float)lastPos.X, (float)lastPos.Z);
            while (!finished())
            {
                var pts = route.Points;
                while (index < pts.Length - 1 && d.Distance(pts[index][0], pts[index][1]) < 2.0) index++;
                var target = pts[Math.Min(index, pts.Length - 1)];
                var me = d.Host.PlayerJs();
                travelled += Math.Sqrt((me.X - lastPos.X) * (me.X - lastPos.X) + (me.Z - lastPos.Z) * (me.Z - lastPos.Z));
                lastPos = me;
                float want = d.Bearing(target[0], target[1]);
                float err = Mathf.DeltaAngle(d.Motor.cameraYaw, want);
                d.Turn(err * Mathf.Deg2Rad / PlayerMotor.LookGain * 0.3f);
                bool go = Mathf.Abs(err) < 40f;
                if (go) d.Keys(sprint ? new[] { Key.W, Key.LeftShift } : new[] { Key.W });
                else d.Keys();
                var markName = mark?.Invoke(travelled / total);
                if (markName != null) { yield return new WaitForEndOfFrame(); ctx.Shot(markName); }
                if (Vector2.Distance(anchor, new Vector2((float)me.X, (float)me.Z)) > 1.0f) { anchor = new Vector2((float)me.X, (float)me.Z); lastProgress = Time.time; }
                if (Time.time - lastProgress > 3f && go) d.Keys(sprint ? new[] { Key.W, Key.LeftShift, Key.Space } : new[] { Key.W, Key.Space });
                if (Time.time - lastProgress > 8f)
                {
                    ctx.Fail(FailCode, string.Format(CultureInfo.InvariantCulture, "stuck on the route {0} > {1} at JS ({2:0.0}, {3:0.0}) before point {4} of {5} ({6:0.0}, {7:0.0})",
                        route.From, route.To, me.X, me.Z, index, route.Points.Length, target[0], target[1]));
                    result(false);
                    yield break;
                }
                yield return null;
            }
            result(true);
        }
    }
}
