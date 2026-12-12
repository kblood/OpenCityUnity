using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenCity.CityData;
using OpenCity.Crowd;
using OpenCity.Smoke;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Player
{
    /// <summary>
    /// Smoke route player-crowd (lane U7b): player-city's player and city with the crowd (<see cref="CrowdDirector"/>) around
    /// the player, driven by real Input System key events. On the downtown street (the browser's walking spot) the player waits
    /// for the crowd to fill, looks around (the mouse turns the chase camera), walks south over the zebra and stops; a fixed
    /// side camera then films the nearest walking near walker for 30 frames (feet against the pavement). Then on the plaza
    /// (anchor plaza-centre) the same: fill, look, walk, stop, film. The crowd audits every drawn walker after each tick (on a
    /// carriageway outside a crossing, inside a solid) and keeps its timings; the near walkers' foot IK logs the drift of every
    /// contact window. Fails (exit 10) when a walker is on a carriageway outside a crossing or inside a solid, when a near
    /// walker's planted foot slides more than <see cref="CrowdDriftLimit"/>, when the drawn crowd at a settled anchor falls
    /// short of the tier's count (the district density's share of it) or a band is empty, or when the crowd's main-thread
    /// cost on HIGH is over 3 ms.
    /// Bodies and gait (lane U7b follow-up): the crowd also audits every walker's capsule after each tick (walker-walker,
    /// walker-player, walker-solid) and every drawn near rig's each frame; the near rigs' pose before IK (the clip's planted
    /// foot over the ground) and the hips' drop and height under IK are kept per frame. Fails on any capsule overlap, a pre-IK
    /// slide p95 of 5 cm or more, or a hips' drop p95 over <see cref="CrowdPelvisDropLimitCm"/>. The cost windows also time
    /// every engine subsystem (<see cref="LoopTimer"/>): the crowd's cost split by where it goes.
    /// </summary>
    public sealed partial class PlayerRoute
    {
        public const float CrowdDriftLimit = 0.05f;
        /// <summary>The near rigs' pose before IK: its planted foot's slide over a contact window, p95 under this (m).</summary>
        public const float CrowdPreIkLimit = 0.05f;
        /// <summary>The hips' drop under IK (cm), p95 at most this: a walker on a level street stands tall.</summary>
        public const double CrowdPelvisDropLimitCm = 5.0;
        /// <summary>Frames of a near-walker sequence (at <see cref="SequenceFps"/>).</summary>
        public const int CrowdSequenceFrames = 45;
        /// <summary>The cast in a trenchcoat (PEDESTRIAN_CAST 7): filmed on its own when one walks near.</summary>
        const int CoatCast = 7;
        public const double CrowdMainBudgetMs = 3.0;
        /// <summary>Each cost window's length (s): 4, or --crowd-window=S (2 to 30) on a box whose frames are slow or uneven.</summary>
        static readonly float CrowdWindowSeconds = WindowSeconds();

        /// <summary>--crowd-trace-windows=M: contact windows whose pose before IK slid at least M metres are traced frame by frame
        /// (FootIK.WindowTraces, "preIkTraces" in the results). Off by default: the trace costs main-thread time.</summary>
        static float TraceWindowsOver()
        {
            const string name = "--crowd-trace-windows=";
            foreach (var a in Environment.GetCommandLineArgs())
                if (a.StartsWith(name, StringComparison.Ordinal) &&
                    float.TryParse(a.Substring(name.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) return Mathf.Max(0f, v);
            return 0f;
        }

        static float WindowSeconds()
        {
            const string name = "--crowd-window=";
            foreach (var a in Environment.GetCommandLineArgs())
                if (a.StartsWith(name, StringComparison.Ordinal) &&
                    float.TryParse(a.Substring(name.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) return Mathf.Clamp(v, 2f, 30f);
            return 4f;
        }
        bool CrowdRoute => route == "player-crowd";

        CrowdDirector crowd;
        readonly List<string> crowdSettled = new List<string>();
        /// <summary>A settled window's frame times: wall frame, main-thread work (FrameTimingManager's main-thread frame time less
        /// its wait for present), render thread and GPU (ms).</summary>
        sealed class CrowdTimes
        {
            public readonly List<float> Frame = new List<float>(), Main = new List<float>(), Render = new List<float>(), Gpu = new List<float>();
            /// <summary>Frame timings with no main-thread work left after the present wait (a frame the timing manager did not
            /// fill, or its present wait counted against another frame): left out, so they do not pull a window's mean to 0.</summary>
            public int Invalid;
        }
        readonly Dictionary<string, CrowdTimes> crowdFrames = new Dictionary<string, CrowdTimes>();
        readonly FrameTiming[] crowdTiming = new FrameTiming[1];
        ulong crowdTimingStamp;
        string crowdWindow;
        int crowdSequenceCount;
        LoopTimer.Totals crowdLoopMark;
        readonly Dictionary<string, Dictionary<string, double>> crowdLoops = new Dictionary<string, Dictionary<string, double>>();

        // ---- the frame gate over the whole route and each view (U7b follow-up 3) ---------------------------------------------
        /// <summary>The frame budget the harness gates on (ms, p95; 0 off), set before <see cref="BeginMeasure"/>.</summary>
        public float FrameP95BudgetMs { get; set; }
        /// <summary>The route gated its own frames (<see cref="Gate"/>): the harness's first-frames gate stands down.</summary>
        public bool GatesFrames => CrowdRoute && gate != null;
        public const int FrameBudgetCode = 11;
        /// <summary>How long the route stands at each stop, filmed by the chase camera, before the sequences: the stop view.</summary>
        public const float StopHoldSeconds = 3f;
        FrameGate gate;
        string view = "start";
        int instrumentDepth, instrumentTail = -1;
        readonly FrameTiming[] gateTiming = new FrameTiming[1];
        ulong gateTimingStamp;
        public FrameGate Gate => gate;

        /// <summary>From this frame on, the route's frames are view <paramref name="name"/>'s.</summary>
        void View(string name) => view = name;

        /// <summary>The smoke's own work starts (a shot, a sequence): its frames, and the one after, are not the game's.</summary>
        void BeginInstrument() => instrumentDepth++;
        void EndInstrument()
        {
            instrumentDepth = Math.Max(0, instrumentDepth - 1);
            instrumentTail = Time.frameCount + 1;
        }

        /// <summary>Per frame on the crowd route: the frame into the gate (its view and the whole route), or counted apart.</summary>
        void TrackGate()
        {
            if (gate == null) gate = new FrameGate(FrameP95BudgetMs);
            FrameTimingManager.CaptureFrameTimings();
            double main = double.NaN, wait = double.NaN, render = double.NaN, gpuMs = double.NaN;
            if (FrameTimingManager.GetLatestTimings(1, gateTiming) > 0 && gateTiming[0].frameStartTimestamp != gateTimingStamp)
            {
                var f = gateTiming[0];
                gateTimingStamp = f.frameStartTimestamp;
                if (f.cpuMainThreadFrameTime > 0 && f.cpuMainThreadFrameTime - f.cpuMainThreadPresentWaitTime > 0.01)
                {
                    main = f.cpuMainThreadFrameTime - f.cpuMainThreadPresentWaitTime;
                    wait = f.cpuMainThreadPresentWaitTime;
                    if (f.cpuRenderThreadFrameTime > 0) render = f.cpuRenderThreadFrameTime;
                    if (f.gpuFrameTime > 0) gpuMs = f.gpuFrameTime;
                }
            }
            if (instrumentDepth > 0 || Time.frameCount <= instrumentTail) { gate.Exclude(); return; }
            gate.Add(view, Time.unscaledDeltaTime * 1000.0, main, wait, render, gpuMs);
        }

        void PrepareCrowd()
        {
            var go = new GameObject("Crowd");
            crowd = go.AddComponent<CrowdDirector>();
            crowd.focus = motor.transform;
            crowd.audit = true;
            crowd.record = true;
            LoopTimer.Install();
        }

        bool CrowdFull => crowd.Running && crowd.PeopleCap > 0 && crowd.Visible >= crowd.PeopleCap * 0.95 && crowd.Unrigged == 0;

        /// <summary>
        /// Waits for the crowd to fill around the player (its drawn count at 95 % of its cap), at most <paramref name="seconds"/>;
        /// then a settled window with the crowd (counts, bands, frame times) and the same window with the crowd paused (nothing
        /// drawn, animated or ticked): the difference is what the crowd costs the frame at this anchor. Then the crowd again.
        /// Both windows run the game as it ships: the near rigs' drift logs (this smoke's foot-slide measure, about 2 ms of main
        /// thread on HIGH, off outside a smoke) are off in them, and on again for the walks and sequences after.
        /// </summary>
        IEnumerator UntilCrowd(float seconds, string where)
        {
            // The drawn crowd is the last tick's: after a teleport it still shows the old street until the crowd has ticked and
            // ranked its people round the new spot (CrowdSim reseeds on the jump; its rank runs at the tier's rate).
            View(where + "-fill");
            int ticks = crowd.Ticks;
            float ranked = Time.time + (crowd.Tier != null ? 2.5f / (float)crowd.Tier.Hz : 0.5f);
            while ((crowd.Ticks < ticks + 3 || Time.time < ranked) && Time.time < ranked + seconds) yield return null;
            float end = Time.time + seconds;
            while (Time.time < end && !CrowdFull) yield return null;
            if (!crowd.Running) { Fail(FailCode, $"the crowd did not start ({crowd.Problem ?? "still loading"})"); yield break; }
            int min = int.MaxValue, near = int.MaxValue, mid = int.MaxValue, far = int.MaxValue;
            double sum = 0;
            int n = 0;
            bool driftLogs = crowd.MeasureFeet;
            crowd.MeasureFeet = false;
            crowd.DrawnAudit = false; // the drawn audit is a smoke's, as the drift logs are: not in the crowd's cost
            yield return null; // the rigs take the switch as the director binds them
            View(where);
            BeginCrowdWindow(where);
            float until = Time.time + CrowdWindowSeconds;
            while (Time.time < until)
            {
                yield return null;
                min = Math.Min(min, crowd.Visible);
                near = Math.Min(near, crowd.NearShown);
                mid = Math.Min(mid, crowd.MidShown);
                far = Math.Min(far, crowd.FarShown);
                sum += crowd.Visible;
                n++;
            }
            EndCrowdWindow();
            crowd.DrawnAudit = true;
            // The same view without the crowd.
            View(where + "-crowd-off");
            crowd.Pause(true);
            yield return Wait(0.5f);
            BeginCrowdWindow(where + "-off");
            yield return Wait(CrowdWindowSeconds);
            EndCrowdWindow();
            crowd.Pause(false);
            crowd.MeasureFeet = driftLogs;
            View(where + "-refill");
            float back = Time.time + 10f;
            while (Time.time < back && !CrowdFull) yield return null;
            var t = crowd.Tier;
            double mean = sum / Math.Max(1, n);
            crowdSettled.Add(string.Format(CultureInfo.InvariantCulture,
                "\"{0}\":{{\"cap\":{1},\"tierTotal\":{2},\"visibleMin\":{3},\"visibleMean\":{4:0.0},\"nearMin\":{5},\"midMin\":{6},\"farMin\":{7},\"frames\":{8}}}",
                where, crowd.PeopleCap, t.Total, min, mean, near, mid, far, n));
            if (mean < crowd.PeopleCap * 0.95 || min < crowd.PeopleCap * 0.9)
                Fail(FailCode, FormattableString.Invariant($"{where}: {mean:0} walkers drawn on average (fewest {min}) of the cap {crowd.PeopleCap}"));
            if (near < Math.Min(t.Near, crowd.PeopleCap) * 0.9 || mid == 0 || far == 0)
                Fail(FailCode, $"{where}: bands near {near} (tier {t.Near}), mid {mid}, far {far}");
        }

        /// <summary>In a development player: the engine's animation, skinning and IK markers in each cost window
        /// (OpenCity.Smoke.MarkerTimer), all threads summed, for the results' "markerCostMs" (crowd on less off).</summary>
        static readonly string[] CrowdMarkerPatterns = { "Anim", "Skin", "IK", "Director", "Avatar", "Humanoid", "Retarget", "Bone", "Transform" };
        readonly Dictionary<string, Dictionary<string, double>> crowdMarkers = new Dictionary<string, Dictionary<string, double>>();
        OpenCity.Smoke.MarkerTimer crowdMarkerTimer;
        int crowdMarkerCount;

        void BeginCrowdWindow(string name)
        {
            crowdFrames[name] = new CrowdTimes();
            crowdWindow = name;
            crowdLoopMark = LoopTimer.Mark();
            if (Debug.isDebugBuild) { crowdMarkerTimer?.Dispose(); crowdMarkerTimer = OpenCity.Smoke.MarkerTimer.Begin(CrowdMarkerPatterns); crowdMarkerCount = crowdMarkerTimer.Count; }
        }

        void EndCrowdWindow()
        {
            if (crowdWindow == null) return;
            var ms = LoopTimer.Between(crowdLoopMark, LoopTimer.Mark());
            crowdLoops[crowdWindow] = ms;
            if (crowdMarkerTimer != null) { crowdMarkers[crowdWindow] = crowdMarkerTimer.Means(); crowdMarkerTimer.Dispose(); crowdMarkerTimer = null; }
            if (crowdWindow.EndsWith("-off") && crowdLoops.TryGetValue(crowdWindow.Substring(0, crowdWindow.Length - 4), out var on))
                Debug.Log($"[player] crowd cost by subsystem at {crowdWindow.Substring(0, crowdWindow.Length - 4)} (ms a frame, crowd on less off): " +
                    LoopTimer.Json(LoopTimer.Difference(on, ms), 0.02));
            crowdWindow = null;
        }

        readonly List<string> censuses = new List<string>();

        /// <summary>The walkers round the player at a shot (CrowdDirector.TakeCensus), for the results' "census".</summary>
        IEnumerator TakeCensus(string shot)
        {
            crowd.Census = null;
            crowd.CensusWanted = true;
            float until = Time.realtimeSinceStartup + 2f;
            while (crowd.Census == null && Time.realtimeSinceStartup < until) yield return null;
            censuses.Add($"\"{shot}\":{crowd.Census ?? "null"}");
        }

        IEnumerator CrowdScript()
        {
            FootIK.TraceWindowsOverM = TraceWindowsOver();
            Segment("downtown");
            yield return UntilCrowd(40f, "downtown");
            View("downtown-look");
            yield return Shot("crowd-downtown");
            yield return MouseLook(420f, 0.8f);
            yield return Shot("crowd-downtown-side");
            yield return MouseLook(-420f, 0.8f);

            Segment("downtown-walk");
            View("downtown-walk");
            Keys(Key.W);
            yield return Wait(2.0f);
            yield return Shot("crowd-downtown-walk");
            yield return WalkThroughCrowd(() => JsZ() <= CityCrossing, 15f, "reach the crossing");
            View("downtown-crossing");
            yield return Shot("crowd-crossing");
            yield return WalkThroughCrowd(() => JsZ() <= CityKerbSouth - 4.0, 12f, "cross the street");
            Release();
            View("downtown-stop");
            yield return UntilStopped(s => stopSeconds = s);
            yield return Shot("crowd-downtown-stop");
            yield return TakeCensus("downtown-stop");
            yield return Wait(StopHoldSeconds);
            View("downtown-film");
            yield return CrowdSequence("downtown-near-walker");
            yield return CrowdSequence("downtown-coat-walker", CrowdSequenceFrames, CoatCast);
            if (CrowdDirector.FilmEvents)
            {
                View("downtown-events");
                yield return EventSequence("downtown-starting", "start");
                yield return EventSequence("downtown-stopping", "stop");
                yield return EventSequence("downtown-turning", "turn");
            }

            feet.FlushStances();
            Segment("plaza");
            instrumentTail = Time.frameCount + 1; // the teleport's own frame and the next
            motor.Teleport(Engine(PlazaX, PlazaY + 0.02, PlazaZ), CityPlacement.YawDegrees(0));
            feet.ResetFeet();
            follow.Snap();
            Physics.SyncTransforms();
            yield return UntilCrowd(40f, "plaza");
            View("plaza-look");
            yield return Shot("crowd-plaza");
            yield return MouseLook(420f, 0.8f);
            yield return Shot("crowd-plaza-side");
            yield return MouseLook(-420f, 0.8f);
            Segment("plaza-walk");
            View("plaza-walk");
            Keys(Key.W);
            yield return Wait(2.5f);
            yield return Shot("crowd-plaza-walk");
            Release();
            View("plaza-stop");
            yield return UntilStopped(s => plazaStopSeconds = s);
            yield return Shot("crowd-plaza-stop");
            yield return TakeCensus("plaza-stop");
            yield return Wait(StopHoldSeconds);
            View("plaza-film");
            yield return CrowdSequence("plaza-near-walker");
            yield return CrowdSequence("plaza-coat-walker", CrowdSequenceFrames, CoatCast);
            if (CrowdDirector.FilmEvents)
            {
                View("plaza-events");
                yield return EventSequence("plaza-starting", "start");
                yield return EventSequence("plaza-stopping", "stop");
                yield return EventSequence("plaza-turning", "turn");
            }

            Segment("end");
            View("end");
            yield return Wait(0.5f);
            feet.FlushStances();
            foreach (var rig in crowd.Rigs?.All ?? new List<CrowdBody>()) if (rig.Feet != null) rig.Feet.FlushStances();
            measuring = false;
            Done = true;
        }

        /// <summary>Per frame on the crowd route: the frame time inside a settled window.</summary>
        void TrackCrowd()
        {
            if (crowdWindow == null || !crowdFrames.TryGetValue(crowdWindow, out var w)) return;
            crowdMarkerTimer?.Sample();
            w.Frame.Add(Time.unscaledDeltaTime * 1000f);
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, crowdTiming) > 0 && crowdTiming[0].frameStartTimestamp != crowdTimingStamp)
            {
                var f = crowdTiming[0];
                crowdTimingStamp = f.frameStartTimestamp;
                // On the 3080 Ti box's private desktop over half of a window's timings had a present wait as long as the whole
                // main-thread frame (main work 0): those are dropped, not averaged in as 0 ms (U7b follow-up).
                double main = f.cpuMainThreadFrameTime - f.cpuMainThreadPresentWaitTime;
                if (f.cpuMainThreadFrameTime > 0 && main > 0.01)
                {
                    w.Main.Add((float)main);
                    if (f.cpuRenderThreadFrameTime > 0) w.Render.Add((float)f.cpuRenderThreadFrameTime);
                    if (f.gpuFrameTime > 0) w.Gpu.Add((float)f.gpuFrameTime);
                }
                else w.Invalid++;
            }
        }

        /// <summary>
        /// A fixed side view of the nearest near walker that is walking, for <paramref name="frames"/> frames at a fixed 1/30 s
        /// of game time (SHOT-seq-NAME-NN.png): a sliding foot shows against the pavement.
        /// </summary>
        /// <summary>Sidesteps the player took walking through the crowd (blocked by walkers ahead).</summary>
        int crowdSidesteps;

        /// <summary>
        /// Walks on (W held) until <paramref name="done"/>, as a player does through a crowd: the drawn walkers stop the player
        /// (DrawnSpacing.ClipPlayer), and a file of crossers walking at it can hold it on a crossing, so after 0.8 s of
        /// under 0.3 m it steps aside (W with D, then A the next time) for 0.6 s and walks on.
        /// </summary>
        IEnumerator WalkThroughCrowd(Func<bool> done, float seconds, string what)
        {
            float end = Time.time + seconds, since = Time.time;
            Vector3 from = motor.transform.position;
            bool right = true;
            string heldCensus = null;
            Keys(Key.W);
            while (!done() && Time.time < end)
            {
                yield return null;
                // Who held the player (the census of the walkers round it, taken on the crowd's next tick after a hold):
                // recorded as held-1, held-2 ... (the first three).
                if (heldCensus != null && crowd.Census != null) { censuses.Add($"\"{heldCensus}\":{crowd.Census}"); heldCensus = null; }
                Vector3 moved = motor.transform.position - from;
                moved.y = 0f;
                if (moved.magnitude >= 0.3f) { from = motor.transform.position; since = Time.time; continue; }
                if (Time.time - since < 0.8f) continue;
                crowdSidesteps++;
                if (crowdSidesteps <= 3 && heldCensus == null) { heldCensus = $"held-{crowdSidesteps}"; crowd.Census = null; crowd.CensusWanted = true; }
                Keys(Key.W, right ? Key.D : Key.A);
                right = !right;
                float back = Time.time + 0.6f;
                while (!done() && Time.time < back) yield return null;
                Keys(Key.W);
                from = motor.transform.position;
                since = Time.time;
            }
            if (!done()) Fail(FailCode, $"the player did not {what} within {seconds:0.#} s (sidesteps {crowdSidesteps})");
        }

        IEnumerator CrowdSequence(string name, int frames = CrowdSequenceFrames, int cast = -1)
        {
            BeginInstrument();
            try { yield return FilmSequence(name, frames, cast); }
            finally { EndInstrument(); }
        }

        IEnumerator FilmSequence(string name, int frames, int cast)
        {
            // Walking near walkers, watched for 0.4 s: the nearest one that kept its heading (not at a corner or turning onto a
            // crossing), so it crosses the side camera's view instead of walking at it.
            // A moment when every near walker stands (the crowd at a stop) is tried again, up to four times a second apart.
            CrowdBody walker = null;
            for (int attempt = 0; attempt < 4 && walker == null; attempt++)
            {
                if (attempt > 0) yield return new WaitForSeconds(1f);
                var watched = new List<(CrowdBody Rig, int Slot, int Generation, Vector3 Heading, Vector3 From)>();
                // The heading is the rig's (smoothed) facing and the speed the simulation's: one frame's step can be zero for every
                // walker (a frame that outran the simulation's samples holds them all where they were).
                foreach (var rig in crowd.NearRigs())
                    if (rig.PlanarSpeed >= 0.8f && (cast < 0 || rig.Cast == cast))
                        watched.Add((rig, rig.Slot, rig.Generation, rig.transform.forward, rig.transform.position));
                yield return new WaitForSeconds(0.4f);
                CrowdBody anyWalker = null;
                float best = float.MaxValue, bestAny = float.MaxValue;
                foreach (var w in watched)
                {
                    var rig = w.Rig;
                    if (rig == null || rig.Slot != w.Slot || rig.Generation != w.Generation || rig.PlanarSpeed < 0.8f) continue;
                    float d = (rig.transform.position - motor.transform.position).sqrMagnitude;
                    if (d < bestAny) { bestAny = d; anyWalker = rig; }
                    // Straight: it went the way it was heading (within ~18 degrees) and still heads that way (within ~25 degrees).
                    Vector3 went = rig.transform.position - w.From;
                    went.y = 0f;
                    if (went.sqrMagnitude < 0.2f * 0.2f || Vector3.Dot(went.normalized, w.Heading) < 0.95f || Vector3.Dot(rig.transform.forward, w.Heading) < 0.9f) continue;
                    if (d < best) { best = d; walker = rig; }
                }
                if (walker == null && anyWalker != null) Debug.LogWarning($"[player] {name}: no near walker went straight for 0.4 s; filming the nearest walking one");
                if (walker == null) walker = anyWalker;
            }
            if (walker == null) { Debug.LogWarning($"[player] {name}: no walking near walker to film"); yield break; }
            yield return Film(walker, name, frames, walker.transform.forward * walker.PlanarSpeed, null);
        }

        /// <summary>Event films (LOW sheets of starts, stops and turns, U7b follow-up 3): seconds a near walker is waited for.</summary>
        const float EventWaitSeconds = 8f;

        /// <summary>
        /// Films a near walker through a start, a stop or a turn (<paramref name="kind"/>): the route watches the near walkers
        /// for up to <see cref="EventWaitSeconds"/> for one about to do it (start: the drawn walker stands while its simulated
        /// one walks; stop: it walks while the simulated one stands; turn: it walks and turns over 60 degrees a second) within
        /// 9 m of the player, and films it from the side. The JSON records whether the event came in the filmed frames.
        /// </summary>
        IEnumerator EventSequence(string name, string kind, int frames = 60)
        {
            // The watch is gated like any crowd view (the events view); only the filming is instrumented (excluded).
            {
                CrowdBody pick = null;
                float until = Time.time + EventWaitSeconds;
                while (pick == null && Time.time < until)
                {
                    yield return null;
                    float best = 9f * 9f;
                    foreach (var rig in crowd.NearRigs())
                    {
                        var g = rig.Gait;
                        if (g == null || rig.Culled) continue;
                        bool at = kind == "start" ? !g.Walking && !rig.SimStill && g.Error > 0.12
                            : kind == "stop" ? g.Walking && !g.Stopping && rig.SimStill
                            : g.Walking && Mathf.Abs(rig.YawRate) > 60f;
                        if (!at) continue;
                        float d = (rig.transform.position - motor.transform.position).sqrMagnitude;
                        if (d < best) { best = d; pick = rig; }
                    }
                }
                if (pick == null) { Debug.LogWarning($"[player] {name}: no near walker about to {kind} within {EventWaitSeconds:0} s"); yield break; }
                Vector3 way = pick.SimTarget - pick.transform.position;
                way.y = 0f;
                Vector3 velocity = kind == "start" ? (way.sqrMagnitude > 1e-4f ? way.normalized * 0.6f : pick.transform.forward * 0.6f)
                    : kind == "stop" ? pick.transform.forward * (pick.PlanarSpeed * 0.4f) : pick.transform.forward * pick.PlanarSpeed;
                bool sawStart = false, sawStop = false;
                float turned = 0f, yaw0 = pick.transform.eulerAngles.y;
                int slot = pick.Slot, generation = pick.Generation;
                BeginInstrument();
                try { yield return Film(pick, name, frames, velocity, () =>
                {
                    if (pick.Slot != slot || pick.Generation != generation || pick.Gait == null) return;
                    if (pick.Gait.Started) sawStart = true;
                    if (pick.StoppedNow) sawStop = true;
                    turned = Mathf.Max(turned, Mathf.Abs(Mathf.DeltaAngle(yaw0, pick.transform.eulerAngles.y)));
                }, () => string.Format(CultureInfo.InvariantCulture, ",\"event\":\"{0}\",\"started\":{1},\"stopped\":{2},\"turnedDeg\":{3:0}",
                    kind, sawStart ? "true" : "false", sawStop ? "true" : "false", turned), pan: true); }
                finally { EndInstrument(); }
            }
        }

        /// <param name="pan">The events' films: the camera stays where it is placed (4.5 m out) and turns with the walker, so a
        /// start, a stop or a turn whose pace the route cannot foresee stays in the frame; the pavement still holds still under
        /// a planted foot.</param>
        IEnumerator Film(CrowdBody walker, string name, int frames, Vector3 velocity, Action perFrame, Func<string> extra = null, bool pan = false)
        {
            float reach = pan ? 4.5f : 3.4f;
            var rt = new RenderTexture(480, 600, 24, RenderTextureFormat.ARGB32) { name = "CrowdSequenceView", antiAliasing = 1 };
            rt.Create();
            var go = new GameObject("CrowdSequenceCamera");
            var side = go.AddComponent<Camera>();
            side.enabled = false;
            side.targetTexture = rt;
            side.clearFlags = cam.clearFlags;
            side.backgroundColor = cam.backgroundColor;
            var mainData = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (mainData != null) UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(side).renderPostProcessing = mainData.renderPostProcessing;
            side.fieldOfView = 42f;
            side.nearClipPlane = 0.05f;
            side.farClipPlane = 300f;
            Transform t = walker.transform;
            Vector3 way = velocity * (frames / (float)SequenceFps * 0.5f);
            Vector3 focus = t.position + way + Vector3.up * 0.85f;
            // The side (right or left of the walk) with a clear line to the walker and the fewest other walkers (or the player)
            // in between, at the start, middle and end of the filmed walk.
            Vector3 across = Vector3.Cross(Vector3.up, velocity.sqrMagnitude > 1e-4f ? velocity.normalized : walker.transform.forward);
            Vector3 eye = focus + across * reach;
            int fewest = int.MaxValue;
            var targets = new[] { focus - way, focus, focus + way };
            foreach (float sideSign in new[] { 1f, -1f })
            {
                Vector3 at = focus + across * (reach * sideSign) + Vector3.up * 0.15f;
                int crowded = 0;
                foreach (var target in targets)
                {
                    if (Physics.Linecast(target, at, ~0, QueryTriggerInteraction.Ignore)) crowded += 1000;
                    Vector3 seg = at - target;
                    bool Blocks(Vector3 p)
                    {
                        float u = Mathf.Clamp01(Vector3.Dot(p - target, seg) / seg.sqrMagnitude);
                        return (target + seg * u - p).sqrMagnitude < 0.8f * 0.8f;
                    }
                    if (Blocks(motor.transform.position + Vector3.up * 0.85f)) crowded += 100;
                    foreach (var other in crowd.NearRigs())
                    {
                        if (other == walker) continue;
                        foreach (float ahead in new[] { 0f, 0.5f })
                            if (Blocks(other.transform.position + other.transform.forward * (other.PlanarSpeed * ahead) + Vector3.up * 0.85f)) { crowded++; break; }
                    }
                }
                if (crowded < fewest) { fewest = crowded; eye = at; }
            }
            go.transform.position = eye;
            go.transform.LookAt(focus);
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            float before = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / SequenceFps;
            int slot = walker.Slot, generation = walker.Generation;
            var start = t.position;
            int kept = 0;
            walker.KeepAnimated = true;
            bool figureCull = crowd.FigureCull;
            crowd.FigureCull = false; // the side camera sees figures the main camera does not
            try
            {
                for (int i = 0; i < frames; i++)
                {
                    yield return new WaitForEndOfFrame();
                    if (pan) go.transform.LookAt(t.position + Vector3.up * 0.85f);
                    var request = new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = rt };
                    if (UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(side, request)) UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(side, request);
                    else side.Render();
                    var active = RenderTexture.active;
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
                    tex.Apply(false);
                    RenderTexture.active = active;
                    File.WriteAllBytes(Path.Combine(outDir, $"{shotBase}-seq-{name}-{i:00}.png"), tex.EncodeToPNG());
                    if (walker.Slot == slot && walker.Generation == generation) kept++;
                    yield return null;
                    perFrame?.Invoke();
                }
            }
            finally
            {
                Time.captureDeltaTime = before;
                walker.KeepAnimated = false;
                crowd.FigureCull = figureCull;
                Destroy(tex);
                Destroy(go);
                rt.Release();
                Destroy(rt);
            }
            crowdSequenceCount++;
            var end = t.position;
            sequences.Add(string.Format(CultureInfo.InvariantCulture,
                "{{\"name\":\"{0}\",\"files\":\"{1}-seq-{0}-NN.png\",\"frames\":{2},\"fps\":{3},\"segment\":\"{4}\",\"walker\":\"slot {5} gen {6}\",\"framesSameWalker\":{7},\"from\":[{8:0.000},{9:0.000},{10:0.000}],\"to\":[{11:0.000},{12:0.000},{13:0.000}],\"camera\":\"{15}\"{14}}}",
                name, shotBase, frames, SequenceFps, segment, slot, generation, kept, start.x, start.y, start.z, end.x, end.y, end.z, extra?.Invoke() ?? "",
                pan ? "fixed place 4.5 m to the side at hip height, turning with the walker" : "fixed, 3.4 m to the side of the walk at hip height"));
        }

        struct CrowdCost { public string Where; public double Frame, Main, Render, Gpu, MainP50; }

        /// <summary>Per anchor: the crowd window's mean less the crowd-off window's (frame, main-thread work, render thread, GPU).</summary>
        IEnumerable<CrowdCost> CrowdCosts()
        {
            double M(List<float> l) => l.Count == 0 ? 0 : l.Average();
            double Median(List<float> l) { if (l.Count == 0) return 0; var o = l.OrderBy(x => x).ToList(); return o[o.Count / 2]; }
            foreach (var kv in crowdFrames)
            {
                if (kv.Key.EndsWith("-off") || !crowdFrames.TryGetValue(kv.Key + "-off", out var off)) continue;
                var on = kv.Value;
                yield return new CrowdCost { Where = kv.Key, Frame = M(on.Frame) - M(off.Frame), Main = M(on.Main) - M(off.Main),
                    Render = M(on.Render) - M(off.Render), Gpu = M(on.Gpu) - M(off.Gpu), MainP50 = Median(on.Main) - Median(off.Main) };
            }
        }

        void AppendCrowd(StringBuilder sb)
        {
            var inv = CultureInfo.InvariantCulture;
            if (crowd == null || !crowd.Running) { Fail(FailCode, $"no crowd ran ({crowd?.Problem ?? "none"})"); sb.Append(",\"crowd\":null"); return; }
            var t = crowd.Tier;
            var sims = crowd.SimSamples.OrderBy(x => x).ToList();
            var mains = crowd.MainSamples.OrderBy(x => x).ToList();
            float P(List<float> l, double q) => l.Count == 0 ? 0f : l[Math.Min(l.Count - 1, (int)(l.Count * q))];
            // Near walkers' feet: every contact window of every rig's foot IK.
            var stances = (crowd.Rigs?.All ?? new List<CrowdBody>()).Where(r => r.Feet != null).SelectMany(r => r.Feet.ContactDrift.Stances).ToList();
            var drift = DriftLog.Summarize(stances.Select(s => s.FinalM));
            var anim = DriftLog.Summarize(stances.Select(s => s.RawM));
            int sliding = stances.Count(s => s.FinalM > CrowdDriftLimit);
            List<string> failures;
            lock (crowd.AuditFailures) failures = crowd.AuditFailures.ToList();
            var sim = crowd.Sim.Stats;
            sb.Append(string.Format(inv,
                ",\"crowd\":{{\"tier\":\"{0}\",\"bands\":[{1},{2},{3}],\"simRadius\":{4},\"drawRadius\":{5},\"hz\":{6},\"settled\":{{{7}}}" +
                ",\"cpu\":{{\"workerSimMs\":{{\"mean\":{8:0.000},\"p50\":{9:0.000},\"p99\":{10:0.000},\"max\":{11:0.000}}},\"mainThreadMs\":{{\"mean\":{12:0.000},\"p50\":{13:0.000},\"p99\":{14:0.000},\"max\":{15:0.000}}},\"ticks\":{16},\"mainSplitMs\":{44}}}" +
                ",\"frameMs\":{{{17}}}" +
                ",\"audit\":{{\"checks\":{18},\"onCarriageway\":{19},\"inSolid\":{20},\"failures\":[{21}]}}" +
                ",\"nearFeet\":{{\"limitM\":{22},\"contactWindows\":{23},\"over\":{24},\"finalM\":{{\"p50\":{25:0.0000},\"p95\":{26:0.0000},\"max\":{27:0.0000}}},\"animationOnlyM\":{{\"p50\":{28:0.0000},\"p95\":{29:0.0000},\"max\":{30:0.0000}}}}}" +
                ",\"rigs\":{31},\"rigMeshesWithLods\":{32},\"rigMerge\":\"{45}\",\"far\":{{\"report\":\"{33}\",\"triangles\":{34},\"draws\":{35}}},\"mid\":{43}" +
                ",\"sim\":{{\"recycled\":{36},\"crossings\":{37},\"jaywalks\":{38},\"stalls\":{39},\"signalCalls\":{40},\"reseeds\":{42}}},\"sequences\":{41}",
                t.Name, t.Near, t.Mid, t.Far, t.SimRadius, t.DrawRadius, t.Hz, string.Join(",", crowdSettled),
                sims.Count == 0 ? 0 : sims.Average(), P(sims, 0.5), P(sims, 0.99), sims.Count == 0 ? 0 : sims[sims.Count - 1],
                mains.Count == 0 ? 0 : mains.Average(), P(mains, 0.5), P(mains, 0.99), mains.Count == 0 ? 0 : mains[mains.Count - 1], crowd.Ticks,
                string.Join(",", crowdFrames.Select(kv =>
                {
                    string Stat(List<float> raw)
                    {
                        var l = raw.OrderBy(x => x).ToList();
                        return string.Format(inv, "{{\"n\":{0},\"mean\":{1:0.000},\"p50\":{2:0.000},\"p95\":{3:0.000},\"p99\":{4:0.000},\"max\":{5:0.000}}}", l.Count,
                            l.Count == 0 ? 0 : l.Average(), P(l, 0.5), P(l, 0.95), P(l, 0.99), l.Count == 0 ? 0 : l[l.Count - 1]);
                    }
                    var w = kv.Value;
                    return string.Format(inv, "\"{0}\":{{\"frame\":{1},\"mainWork\":{2},\"renderThread\":{3},\"gpu\":{4},\"invalidTimings\":{5}}}", kv.Key, Stat(w.Frame), Stat(w.Main), Stat(w.Render), Stat(w.Gpu), w.Invalid);
                })) + "},\"cost\":{" + string.Join(",", CrowdCosts().Select(c => string.Format(inv,
                    "\"{0}\":{{\"frameMs\":{1:0.000},\"mainWorkMs\":{2:0.000},\"renderThreadMs\":{3:0.000},\"gpuMs\":{4:0.000},\"mainWorkP50Ms\":{5:0.000}}}", c.Where, c.Frame, c.Main, c.Render, c.Gpu, c.MainP50))),
                crowd.AuditChecks, crowd.AuditRoad, crowd.AuditSolid, string.Join(",", failures.Select(f => "\"" + f.Replace("\"", "'") + "\"")),
                CrowdDriftLimit, stances.Count, sliding, drift.P50, drift.P95, drift.Max, anim.P50, anim.P95, anim.Max,
                crowd.Rigs?.All.Count ?? 0, crowd.Rigs?.MeshesSwapped ?? 0, crowd.Far?.Report.Replace("\"", "'") ?? "", crowd.Far?.TrianglesPerFigure ?? 0, crowd.Far?.Draws ?? 0,
                sim.Recycled, sim.Crossings, sim.Jaywalks, sim.StallEvents, crowd.City.Signals.Calls, crowdSequenceCount, sim.Reseeds,
                crowd.Mid == null ? "\"rigs\"" : string.Format(inv, "{{\"report\":\"{0}\",\"triangles\":{1},\"draws\":{2}}}", crowd.Mid.Report.Replace("\"", "'"), crowd.Mid.TrianglesPerFigure, crowd.Mid.Draws),
                string.Format(inv, "{{\"loop\":{0:0.000},\"figureDraws\":{1:0.000},\"footIk\":{10:0.000},\"footIkMeasure\":{11:0.000},\"footIkWithMeasure\":{2:0.000},\"footIkPass\":{4:0.000},\"drawnSpacing\":{12:0.000},\"frames\":{3},\"ikQuality\":\"{5}\",\"ikFull\":{6},\"driftLogs\":{7},\"costWindowDriftLogs\":false,\"costWindowDrawnAudit\":false,\"nearCull\":{8},\"nearCulledMean\":{9:0.0}}}",
                    crowd.LoopMsSum / Math.Max(1, crowd.SplitFrames), crowd.SubmitMsSum / Math.Max(1, crowd.SplitFrames), crowd.FootIkMsSum / Math.Max(1, crowd.SplitFrames), crowd.SplitFrames,
                    crowd.FootIkPassMsSum / Math.Max(1, crowd.SplitFrames), crowd.IkQuality, crowd.IkFull, crowd.MeasureFeet ? "true" : "false",
                    crowd.Rigs != null && crowd.Rigs.NearCull ? "true" : "false", crowd.NearCulledSum / Math.Max(1, crowd.SplitFrames),
                    (crowd.FootIkMsSum - crowd.FootIkMeasureMsSum) / Math.Max(1, crowd.SplitFrames), crowd.FootIkMeasureMsSum / Math.Max(1, crowd.SplitFrames),
                    crowd.SpacingMsSum / Math.Max(1, crowd.SplitFrames)),
                crowd.Rigs?.MergeReport().Replace("\"", "'") ?? ""));
            AppendBodies(sb, stances);
            sb.Append('}');
            if (gate != null)
            {
                sb.Append(",\"frameGate\":").Append(gate.Json());
                if (!gate.Passes(out string slow)) Fail(FrameBudgetCode, slow + $" (tier {t.Name})");
            }
            if (crowd.AuditRoad > 0) Fail(FailCode, $"{crowd.AuditRoad} walker checks on a carriageway outside a crossing: {failures.FirstOrDefault()}");
            if (crowd.AuditSolid > 0) Fail(FailCode, $"{crowd.AuditSolid} walker checks inside a solid: {failures.FirstOrDefault()}");
            if (stances.Count == 0) Fail(FailCode, "no near walker's contact window was measured");
            else if (sliding > 0)
            {
                var worst = stances.OrderByDescending(s => s.FinalM).First();
                Fail(FailCode, string.Format(inv, "{0} near-walker contact windows slid over {1:0} cm (worst {2:0.0} cm, {3} foot)", sliding, CrowdDriftLimit * 100, worst.FinalM * 100, worst.Foot));
            }
            if (t.Name == "HIGH")
            {
                if (mains.Count > 0 && mains.Average() > CrowdMainBudgetMs) Fail(FailCode, FormattableString.Invariant($"crowd director main-thread cost {mains.Average():0.00} ms on HIGH (budget {CrowdMainBudgetMs} ms)"));
                foreach (var c in CrowdCosts())
                    if (c.Main > CrowdMainBudgetMs) Fail(FailCode, string.Format(inv, "{0}: the crowd adds {1:0.00} ms of main-thread work on HIGH (budget {2} ms)", c.Where, c.Main, CrowdMainBudgetMs));
            }
            if (crowdSequenceCount == 0) Fail(FailCode, "no near walker was filmed");
        }

        static string Num(double v, string format = "0.000") =>
            double.IsNaN(v) || double.IsInfinity(v) ? "null" : v.ToString(format, CultureInfo.InvariantCulture);

        /// <summary>The crowd's bodies and the near rigs' gait (lane U7b follow-up), and the cost windows by engine subsystem; fails
        /// on a capsule overlap, a pre-IK slide or a crouch.</summary>
        void AppendBodies(StringBuilder sb, List<DriftLog.Stance> stances)
        {
            var inv = CultureInfo.InvariantCulture;
            var raw = stances.Select(s => (double)s.RawM).OrderBy(v => v).ToList();
            double Q(List<double> l, double q) => l.Count == 0 ? 0 : l[Math.Min(l.Count - 1, (int)(l.Count * q))];
            var s = crowd.SimBodies;
            List<string> failures;
            lock (crowd.BodyFailures) failures = crowd.BodyFailures.ToList();
            sb.Append(",\"gait\":{");
            sb.Append(string.Format(inv, "\"mode\":\"{0}\",\"spacing\":{1},\"frames\":{2},\"starts\":{3},\"stops\":{4}",
                crowd.FollowGait ? "follow" : "glide", crowd.Spacing ? "true" : "false", crowd.GaitFrames, crowd.GaitStarts, crowd.GaitStops));
            // Roots that jumped to the simulation (the feet start over), and catch-up steps that would have started out of reach.
            sb.Append(string.Format(inv, ",\"snaps\":{0},\"farSteps\":{1}", CrowdBody.Snaps,
                (crowd.Rigs?.All ?? new List<CrowdBody>()).Sum(r => r.Feet != null ? r.Feet.FarSteps : 0)));
            sb.Append(string.Format(inv, ",\"playerSidesteps\":{0}", crowdSidesteps));
            sb.Append(string.Format(inv, ",\"preIkSlideCm\":{{\"n\":{0},\"p50\":{1:0.00},\"p95\":{2:0.00},\"p99\":{3:0.00},\"max\":{4:0.00},\"limit\":{5:0.0}}}",
                raw.Count, Q(raw, 0.5) * 100, Q(raw, 0.95) * 100, Q(raw, 0.99) * 100, raw.Count == 0 ? 0 : raw[raw.Count - 1] * 100, CrowdPreIkLimit * 100));
            // The windows by what happened in them (CrowdBody.Tag*, FootIK.TagHeldLifted): how many, p50 / p95 (cm), how many over
            // the limit; and the worst windows with their tags.
            sb.Append(",\"preIkByTag\":{");
            bool firstTag = true;
            void TagStat(string name, Func<int, bool> has)
            {
                var l = stances.Where(st => has(st.Tags)).Select(st => (double)st.RawM).OrderBy(v => v).ToList();
                sb.Append(firstTag ? "" : ",").Append(string.Format(inv, "\"{0}\":{{\"n\":{1},\"p50\":{2:0.00},\"p95\":{3:0.00},\"over\":{4}}}",
                    name, l.Count, Q(l, 0.5) * 100, Q(l, 0.95) * 100, l.Count(v => v >= CrowdPreIkLimit)));
                firstTag = false;
            }
            for (int b = 0; b < CrowdBody.TagNames.Length; b++) { int bit = 1 << b; TagStat(CrowdBody.TagNames[b], t => (t & bit) != 0); }
            TagStat("heldLifted", t => (t & FootIK.TagHeldLifted) != 0);
            const int Plain = CrowdBody.TagWalking | CrowdBody.TagWarped | CrowdBody.TagBlend;
            TagStat("walkingOnly", t => t != 0 && (t & ~Plain) == 0);
            TagStat("standingOnly", t => t == CrowdBody.TagStanding);
            TagStat("untagged", t => t == 0);
            sb.Append('}');
            string TagList(int t)
            {
                var names = new List<string>();
                for (int b = 0; b < CrowdBody.TagNames.Length; b++) if ((t & (1 << b)) != 0) names.Add(CrowdBody.TagNames[b]);
                if ((t & FootIK.TagHeldLifted) != 0) names.Add("heldLifted");
                return string.Join("|", names);
            }
            sb.Append(",\"preIkWorst\":[").Append(string.Join(",", stances.OrderByDescending(st => st.RawM).Take(12).Select(st =>
                string.Format(inv, "{{\"cm\":{0:0.0},\"frames\":{1},\"foot\":\"{2}\",\"letGo\":{3},\"tags\":\"{4}\"}}", st.RawM * 100, st.Frames, st.Foot,
                    st.LetGo ? "true" : "false", TagList(st.Tags))))).Append(']');
            // What slid the pose (FootIK.CauseNames, each window's frame-to-frame slide summed per cause): over all windows and
            // over the windows past the limit, with how many of those each cause led.
            sb.Append(",\"preIkCauses\":{");
            var over = stances.Where(st => st.RawM >= CrowdPreIkLimit && st.Cause != null).ToList();
            for (int c = 0; c < FootIK.CauseNames.Length; c++)
            {
                int ci = c;
                double all = stances.Where(st => st.Cause != null).Sum(st => (double)st.Cause[ci]) * 100;
                double inOver = over.Sum(st => (double)st.Cause[ci]) * 100;
                int led = over.Count(st => Array.IndexOf(st.Cause, st.Cause.Max()) == ci);
                sb.Append(c == 0 ? "" : ",").Append(string.Format(inv, "\"{0}\":{{\"cm\":{1:0.0},\"overCm\":{2:0.0},\"overLed\":{3}}}", FootIK.CauseNames[c], all, inOver, led));
            }
            sb.Append(string.Format(inv, ",\"overWindows\":{0}}}", over.Count));
            lock (FootIK.WindowTraces)
                if (FootIK.WindowTraces.Count > 0)
                    sb.Append(",\"preIkTraces\":{\"columns\":\"frame,t,rootX,rootZ,yaw,rawX,rawZ,pinX,pinZ,contact,state,idleBlend,phase,speed,rate,tags,anim,otherFoot,note\",\"pre\":\"frame,t,anim,rootX,rootZ,yaw,L state+contact rawX rawZ pinX pinZ lockId,R ...,tags,rate,note\",\"windows\":[")
                      .Append(string.Join(",", FootIK.WindowTraces.Select(w => "\"" + w.Replace("\"", "'") + "\""))).Append("]}");
            sb.Append(",\"pelvisDropCm\":").Append(crowd.PelvisDropCm.Json());
            sb.Append(",\"hipHeightPctOfLeg\":").Append(crowd.HipHeightPct.Json())
              .Append(string.Format(inv, ",\"hipHeightUnder90Pct\":{0:0.000}", crowd.HipHeightPct.ShareBelow(90) * 100));
            sb.Append(",\"stanceKneeDeg\":").Append(crowd.StanceKneeDeg.Json());
            sb.Append(",\"uprightLiftCm\":").Append(crowd.UprightLiftCm.Json());
            sb.Append(",\"anchorShiftCm\":").Append(crowd.AnchorShiftCm.Json());
            sb.Append(",\"pushCm\":").Append(crowd.PushCm.Json());
            sb.Append(",\"pullCm\":").Append(crowd.PullCm.Json());
            sb.Append(",\"fromSimulationCm\":").Append(crowd.GaitErrorCm.Json());
            sb.Append('}');
            sb.Append(string.Format(inv,
                ",\"bodies\":{{\"auditRadiusM\":{{\"simulation\":{0:0.00},\"drawn\":{1:0.00}}}" +
                ",\"simulation\":{{\"walkerChecks\":{2},\"pairs\":{3},\"walkerOverlaps\":{4},\"brushesUnder50cm\":{5},\"playerOverlaps\":{6},\"solidOverlaps\":{7},\"minWalkerGapM\":{8},\"minPlayerGapM\":{9},\"minSolidClearanceM\":{10}}}" +
                ",\"drawn\":{{\"frames\":{11},\"rigChecks\":{12},\"walkerOverlaps\":{13},\"brushesUnder50cm\":{14},\"playerOverlaps\":{15},\"solidOverlaps\":{16},\"minWalkerGapM\":{17},\"minPlayerGapM\":{18},\"minSolidClearanceM\":{19},\"onCarriageway\":{21},\"onCarriagewayByPlayer\":{22},\"keptOffCarriageway\":{23},\"onCarriagewayJustOffCrossing\":{24}}}" +
                ",\"failures\":[{20}]}}",
                CrowdDirector.SimAuditRadius, CrowdDirector.DrawnAuditRadius,
                s.Walkers, s.Pairs, s.WalkerOverlaps, s.WalkerBrushes, s.PlayerOverlaps, s.SolidOverlaps, Num(s.MinWalkerGap), Num(s.MinPlayerGap), Num(s.MinSolidClearance),
                crowd.DrawnFrames, crowd.DrawnRigs, crowd.DrawnOverlaps, crowd.DrawnBrushes, crowd.DrawnPlayerOverlaps, crowd.DrawnSolidOverlaps,
                Num(crowd.DrawnMinGap), Num(crowd.DrawnMinPlayerGap), Num(crowd.DrawnMinSolid),
                string.Join(",", failures.Select(f => "\"" + f.Replace("\"", "'") + "\"")),
                crowd.DrawnOnRoad, crowd.DrawnOnRoadByPlayer, crowd.DrawnKeptOff, crowd.DrawnOnRoadAfterCrossing));
            List<string> standing;
            lock (crowd.StandingNotes) standing = crowd.StandingNotes.ToList();
            sb.Append(string.Format(inv, ",\"standingOnCarriageway\":{{\"checks\":{0},\"first\":[{1}]}}", crowd.AuditStandingOnRoad,
                string.Join(",", standing.Select(f => "\"" + f.Replace("\"", "'") + "\""))));
            sb.Append(",\"census\":{").Append(string.Join(",", censuses)).Append('}');
            sb.Append(string.Format(inv, ",\"figureCull\":{{\"on\":{0},\"culledMean\":{1:0.0},\"jobs\":{2}}}", crowd.FigureCull ? "true" : "false",
                crowd.FiguresCulledSum / Math.Max(1, crowd.SplitFrames), crowd.FigureJobs ? "true" : "false"));
            sb.Append(string.Format(inv, ",\"skeletons\":{{\"optimize\":{0},\"optimizedRigs\":{1},\"rigs\":{2}}}",
                crowd.Rigs.OptimizeSkeletons ? "true" : "false", crowd.Rigs.Optimized, crowd.Rigs.All.Count));
            sb.Append(",\"loopMs\":{").Append(string.Join(",", crowdLoops.Select(kv => "\"" + kv.Key + "\":" + LoopTimer.Json(kv.Value, 0.01)))).Append('}');
            if (crowdMarkers.Count > 0)
                sb.Append(",\"markerRecorders\":").Append(crowdMarkerCount).Append(",\"markerCostMs\":{").Append(string.Join(",", crowdMarkers.Where(kv => !kv.Key.EndsWith("-off") && crowdMarkers.ContainsKey(kv.Key + "-off"))
                    .Select(kv => "\"" + kv.Key + "\":" + OpenCity.Smoke.MarkerTimer.Json(OpenCity.Smoke.MarkerTimer.Difference(kv.Value, crowdMarkers[kv.Key + "-off"]), 0.005)))).Append('}')
                  .Append(",\"markersMs\":{").Append(string.Join(",", crowdMarkers.Select(kv => "\"" + kv.Key + "\":" + OpenCity.Smoke.MarkerTimer.Json(kv.Value, 0.005)))).Append('}');
            sb.Append(",\"loopCostMs\":{").Append(string.Join(",", crowdLoops.Where(kv => !kv.Key.EndsWith("-off") && crowdLoops.ContainsKey(kv.Key + "-off"))
                .Select(kv => "\"" + kv.Key + "\":" + LoopTimer.Json(LoopTimer.Difference(kv.Value, crowdLoops[kv.Key + "-off"]), 0.01)))).Append('}');

            if (s.WalkerOverlaps + s.PlayerOverlaps + s.SolidOverlaps > 0)
                Fail(FailCode, $"simulation capsules overlap: {s}; {failures.FirstOrDefault(f => f.Contains("simulation"))}");
            if (crowd.DrawnOverlaps + crowd.DrawnPlayerOverlaps + crowd.DrawnSolidOverlaps > 0)
                Fail(FailCode, FormattableString.Invariant($"drawn capsules overlap: {crowd.DrawnOverlaps} walker pairs (closest {crowd.DrawnMinGap:0.00} m), {crowd.DrawnPlayerOverlaps} with the player (closest {crowd.DrawnMinPlayerGap:0.00} m), {crowd.DrawnSolidOverlaps} with a solid; {failures.FirstOrDefault(f => f.Contains("drawn"))}"));
            if (crowd.DrawnOnRoad > 0)
                Fail(FailCode, $"near walkers drawn on a carriageway their simulation is not on: {crowd.DrawnOnRoad} rig frames; {failures.FirstOrDefault(f => f.Contains("carriageway"))}");
            if (crowd.FollowGait && raw.Count > 0 && Q(raw, 0.95) >= CrowdPreIkLimit)
                Fail(FailCode, string.Format(inv, "near walkers' pose before IK slides {0:0.0} cm at p95 over a contact window (limit {1:0} cm)", Q(raw, 0.95) * 100, CrowdPreIkLimit * 100));
            if (crowd.FollowGait && crowd.PelvisDropCm.Count > 0 && crowd.PelvisDropCm.Percentile(0.95) > CrowdPelvisDropLimitCm)
                Fail(FailCode, string.Format(inv, "near walkers' hips drop {0:0.0} cm at p95 under IK (limit {1:0} cm)", crowd.PelvisDropCm.Percentile(0.95), CrowdPelvisDropLimitCm));
        }
    }
}
