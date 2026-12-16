using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using GameSystems.Traffic;
using OpenCity.Smoke;
using OpenCity.Tiers;
using OpenCity.TwoWheel.Ride;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Smoke route junction-walk: the signalled junction by the start, watched from its corners for --watch seconds (150) of the
    /// game's own session. The walkers cross beside the parallel car green (WALK, the flashing clearance, DON'T WALK), never in an
    /// all-way scramble; the pedestrian heads at the ends of its crossings show what the controller shows. Shots of a head across its
    /// crossing on WALK and on DON'T WALK and of the whole junction, by day or with --night=1.
    /// Fails (exit 10) when the session does not start, the junction has no pedestrian heads, a head shows another lamp than its
    /// junction's phase, the junction scrambles, or no walker steps out on WALK; exit 1 on any exception or error in the log.
    /// </summary>
    public static class JunctionWalkRoute
    {
        public const string Name = "junction-walk";
        const int FailCode = 10;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => SmokeRoutes.Register(Name, ctx => PlaySession.Flat(Run(ctx)));

        static IEnumerator Run(SmokeRouteContext ctx)
        {
            var rig = new BikeRouteRig(ctx) { Tag = "junction" };
            rig.LiveInput();
            bool night = rig.Float("night", 0f) > 0.5f;
            float watch = rig.Float("watch", 150f);
            var s = PlaySession.Begin(new PlaySession.Options { Unattended = true, Night = night ? 1f : 0f, Hour = rig.Float("hour", -1f) });
            for (float until = Time.realtimeSinceStartup + 180f; !s.Ready && s.Problem == null && Time.realtimeSinceStartup < until;) yield return null;
            if (!s.Ready) { ctx.Fail(s.Code != 0 ? s.Code : FailCode, s.Problem ?? "the session was not ready in 180 s"); yield break; }
            rig.Cam = s.City.Cam;
            var meter = SessionMeter.Create(s);
            meter.Begin("junction");
            string tag = QualityTiers.Current.ToLowerInvariant() + (night ? "-night" : "");

            // the signalled junction nearest the player
            Vector2 me = s.City.Js(s.Motor.transform.position);
            LaneIntersection junction = null;
            double best = double.MaxValue;
            foreach (var j in s.Runner.Graph.Intersections)
            {
                if (j.Mode != "signal") continue;
                double d = (j.X - me.x) * (j.X - me.x) + (j.Z - me.y) * (j.Z - me.y);
                if (d < best) { best = d; junction = j; }
            }
            if (junction == null) { ctx.Fail(FailCode, "no signalled junction"); yield break; }
            for (float until = Time.time + 10f; s.Street.Heads == null && Time.time < until;) yield return null;
            var heads = s.Street.Heads;
            var mine = heads?.HeadsOf(junction.Id) ?? new List<(string axis, MeshRenderer renderer)>();
            if (mine.Count == 0) { ctx.Fail(FailCode, $"no pedestrian heads at {junction.Id}"); yield break; }
            int xs = 0;
            foreach (var h in mine) if (h.axis == "x") xs++;

            // the camera is the route's from here: the player stands where he started
            if (s.Follow != null) s.Follow.enabled = false;
            var cam = s.City.Cam;
            cam.fieldOfView = 50f;
            Transform head = mine[0].renderer.transform;
            string axis = mine[0].axis;
            // across the crossing from the head, where the people who read it wait: eye height, looking at the figures
            Vector3 eye = head.position + head.forward * 13f + Vector3.up * 1.7f - head.right * 1.2f, aim = head.position + Vector3.up * 2.2f;
            Vector3 centre = s.City.Engine(junction.X, 0, junction.Z);
            Vector3 high = centre + (eye - centre).normalized * 26f + Vector3.up * 9f;
            void Across() => cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(aim - eye, Vector3.up));
            Across();

            int scrambles = 0, wrong = 0, walkSeen = 0, clearSeen = 0;
            string lastInterval = null, firstWrong = null;
            int stepOuts0 = s.Crowd.City.Signals.WalkStepOuts, other0 = s.Crowd.City.Signals.OtherStepOuts;
            bool shotWalk = false, shotDont = false, shotWide = false;
            var stillSince = new Dictionary<int, float>();
            float longestStill = 0f, lampSince = 0f;
            var lastLamp = WalkLamp.DontWalk;
            float end = Time.time + watch;
            while (Time.time < end && !(shotWalk && shotDont && shotWide && Time.time > end - watch + 90f))
            {
                yield return null;
                if (!(s.Runner.Traffic.Phase(junction.Id) is SignalState phase)) continue;
                if (phase.Interval == "ped" && lastInterval != "ped") scrambles++;
                lastInterval = phase.Interval;
                var lamp = SignalFaces.Walker(phase, axis);
                if (lamp != lastLamp) { lastLamp = lamp; lampSince = Time.time; }
                // the heads follow the street's look at the junctions (every 0.1 s of game time): a shot a second into the lamp
                bool settled = Time.time - lampSince > 1f && heads.Shown(junction.Id, axis) == lamp;
                if (lamp == WalkLamp.Walk) walkSeen++;
                if (lamp == WalkLamp.Clear) clearSeen++;
                foreach (var w in s.Crowd.OnStreet)
                {
                    if (w.Crossing != junction.Id) { stillSince.Remove(w.Slot); continue; }
                    if (w.Speed >= 0.3f) { stillSince.Remove(w.Slot); continue; }
                    if (!stillSince.TryGetValue(w.Slot, out float since)) stillSince[w.Slot] = since = Time.time;
                    longestStill = Mathf.Max(longestStill, Time.time - since);
                }
                if (!shotWalk && lamp == WalkLamp.Walk && settled && Time.time > end - watch + 2f) { Across(); yield return rig.Shot($"junction-{tag}-walk"); shotWalk = true; }
                else if (shotWalk && !shotDont && lamp == WalkLamp.DontWalk && settled) { Across(); yield return rig.Shot($"junction-{tag}-dontwalk"); shotDont = true; }
                else if (shotDont && !shotWide)
                {
                    cam.transform.SetPositionAndRotation(high, Quaternion.LookRotation(centre - high, Vector3.up));
                    yield return rig.Shot($"junction-{tag}-wide");
                    shotWide = true;
                    Across();
                }
            }
            // the heads against the controller, settled: two street passes after a frame where nothing changed
            // (a sample right after a lamp change is skipped: the controller's lamp must match the one 0.25 s before)
            yield return rig.Seconds(0.3f);
            var before = new Dictionary<string, WalkLamp>();
            for (int i = 0; i < 20; i++)
            {
                yield return null;
                if (!(s.Runner.Traffic.Phase(junction.Id) is SignalState now)) continue;
                foreach (string a in new[] { "x", "z" })
                {
                    var want = SignalFaces.Walker(now, a);
                    bool held = before.TryGetValue(a, out var was) && was == want;
                    before[a] = want;
                    if (!held || heads.Shown(junction.Id, a) == want) continue;
                    wrong++;
                    firstWrong ??= $"{a} shows {heads.Shown(junction.Id, a)}, the controller {want} ({now.Interval} {now.Green})";
                }
                yield return rig.Seconds(0.25f);
            }
            int walkOuts = s.Crowd.City.Signals.WalkStepOuts - stepOuts0, otherOuts = s.Crowd.City.Signals.OtherStepOuts - other0;
            ctx.Note("junction", junction.Id);
            ctx.Note("pedestrianHeads", $"{mine.Count} ({xs} x, {mine.Count - xs} z) of {heads.Heads} at {heads.Junctions} junctions");
            ctx.Note("lamps", heads.Describe(junction.Id));
            ctx.Note("scrambles", scrambles.ToString(Inv));
            ctx.Note("walkStepOuts", walkOuts.ToString(Inv));
            ctx.Note("otherStepOuts", otherOuts.ToString(Inv));
            ctx.Note("longestStillOnCrossingS", longestStill.ToString("0.0", Inv));
            ctx.Note("framesWalk", walkSeen.ToString(Inv));
            ctx.Note("framesClear", clearSeen.ToString(Inv));
            if (meter.ExceptionCount + meter.ErrorCount > 0) ctx.Fail(1, $"{meter.ExceptionCount} exceptions and {meter.ErrorCount} errors in the log: " + string.Join("; ", meter.Errors));
            if (scrambles > 0) ctx.Fail(FailCode, $"{junction.Id} scrambled {scrambles} times");
            if (wrong > 0) ctx.Fail(FailCode, $"{wrong} settled samples with a pedestrian head off its junction's walk: {firstWrong}");
            if (!shotWalk) ctx.Fail(FailCode, $"no walk along {axis} at {junction.Id} in {watch:0} s");
            if (walkOuts == 0) ctx.Fail(FailCode, "no walker stepped out on WALK");
            ctx.Json = string.Format(Inv, "{{\"tier\":\"{0}\",\"night\":{1},\"junction\":\"{2}\",\"heads\":{3},\"scrambles\":{4},\"walkStepOuts\":{5},\"longestStillS\":{6:0.0},\"meter\":{7}}}",
                QualityTiers.Current, night ? "true" : "false", junction.Id, mine.Count, scrambles, walkOuts, longestStill, meter.Json());
            Debug.Log("[junction] " + ctx.Json);
        }
    }
}
