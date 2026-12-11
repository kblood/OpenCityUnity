using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using GameSystems.Crowd;
using OpenCity.City;
using OpenCity.CityData;
using OpenCity.CrowdData;
using OpenCity.Player;
using OpenCity.Tiers;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace OpenCity.Crowd
{
    /// <summary>
    /// The city's pedestrians (lane U7b): the GameSystems crowd simulation (a port of the browser's life.js people: walk lines,
    /// crossings at the actuated walk signals, stalls and step-backs, district densities, pairs and talks) on the export's
    /// sidewalk graph, drawn in three bands by distance rank (docs/SLICE_PLAN.md 3.1): near rigs with foot IK, mid figures
    /// (baked poses of each cast's body, finer and with more walk frames than the far ones) and far figures, both instanced.
    /// --crowd-mid=rigs draws the mid band with rigs without IK instead (an A/B: on HIGH they cost 6.5 ms of main thread).
    /// The simulation runs on a worker thread: each frame the main thread takes the last tick's snapshot (who is drawn, their
    /// two samples and band), starts the next tick at the focus and draws from the snapshot while the worker ticks. The main
    /// thread never touches the simulation's objects. Streets come from Resources/CrowdGraph and CrowdStreet (baked into the
    /// build by CrowdStreetBuilder; the editor falls back to the export).
    /// Frames: the simulation works in the browser's frame (x mirrored); an engine position is the floating origin's
    /// ToEngine(-x, y, z), a heading CityPlacement.YawDegrees(yaw).
    /// </summary>
    [DefaultExecutionOrder(200)]
    public sealed class CrowdDirector : MonoBehaviour
    {
        public const string GraphResource = "CrowdGraph", StreetResource = "CrowdStreet";
        public const string EditorExportDir = "Assets/OpenCity/Imported/CityExport~";
        public static CrowdDirector Active { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Active = null;

        [Tooltip("Whom the crowd is around: the player (the main camera when empty).")]
        public Transform focus;
        [Tooltip("Crowd tier (MINIMAL, LOW, MEDIUM, HIGH); empty follows the quality tier.")]
        public string tier = "";
        [Tooltip("Check every drawn walker after each tick: on a carriageway outside a crossing, inside a solid (smoke routes).")]
        public bool audit;
        [Tooltip("Keep every frame's crowd timings (smoke routes).")]
        public bool record;
        public double seed = 1704;

        struct Walker
        {
            public int Slot, Generation, Band, Rank, Cast;
            public double X, Y, Z, SX, SY, SZ, SampleStart, SampleDuration;
            public bool HasSample, Moving, OnCrossing;
            public float Yaw, GroundSpeed;
            public string Mode;
            public Look Look;
        }

        public CrowdCity City { get; private set; }
        public CrowdSim Sim { get; private set; }
        public CrowdTier Tier { get; private set; }
        public CrowdRigs Rigs { get; private set; }
        public CrowdFar Far { get; private set; }
        /// <summary>The mid band's figures (null with --crowd-mid=rigs or when they did not bake: then the mid band is rigs).</summary>
        public CrowdFar Mid { get; private set; }
        public string Problem { get; private set; }
        public bool Running => Sim != null;
        /// <summary>Paused: nothing drawn, no rig bound or animated, no tick started (a smoke's crowd-off frame-time window).</summary>
        public bool Paused { get; private set; }

        public void Pause(bool on)
        {
            if (Paused == on) return;
            Paused = on;
            if (!on) return;
            Rigs?.ReleaseAll();
            Visible = NearShown = MidShown = FarShown = Unrigged = 0;
        }

        Task<CrowdCity> loading;
        Task ticking;
        Walker[] front = new Walker[0], back = new Walker[0];
        int frontCount, backCount;
        int[] lastBand, lastGeneration;
        double nextSignals = double.NegativeInfinity;
        double startTime;
        double[] phase;
        int[] tintGeneration;
        Vector4[][] tints;
        readonly Vector4[] scratchTint = new Vector4[CrowdFar.Parts];
        double workerMs;
        bool shiftHooked;

        // Stats (the last frame, and totals for the smoke).
        public int Visible { get; private set; }
        public int NearShown { get; private set; }
        /// <summary>Near walkers whose rig was off screen this frame (not posed, no foot IK; <see cref="CrowdBody.NearCull"/>).</summary>
        public int NearCulled { get; private set; }
        public int MidShown { get; private set; }
        public int FarShown { get; private set; }
        /// <summary>Near or mid walkers drawn as far figures this frame (no rig free yet).</summary>
        public int Unrigged { get; private set; }
        public int PeopleCap { get; private set; }
        public double SimMs { get; private set; }
        public double MainMs { get; private set; }
        public int Ticks { get; private set; }
        public readonly List<float> SimSamples = new List<float>(), MainSamples = new List<float>();
        /// <summary>Recorded frames' main-thread split (ms summed): the walker loop (rigs bound and driven, figures placed), the
        /// figure draws' submission, and every FootIK (the near rigs' and the player's).</summary>
        public double LoopMsSum, SubmitMsSum, FootIkMsSum, FootIkPassMsSum, NearCulledSum;
        public int SplitFrames;
        double loopMs, submitMs;
        long footIkMark = -1, footIkPassMark = -1;
        /// <summary>Near walkers' foot IK: the tier's quality for the <see cref="IkFull"/> nearest, Minimal (one ray a foot, no
        /// ground tilt; the feet stay pinned) for the rest of the near band.</summary>
        public FootIK.Quality IkQuality { get; private set; }
        public int IkFull { get; private set; }
        /// <summary>Near rigs keep FootIK's drift logs (a smoke's measure; --crowd-measure=on|off, on when recording; the crowd
        /// route turns them off for its cost windows). A rig takes a change when the director next binds it.</summary>
        public bool MeasureFeet { get; set; }
        /// <summary>The mid and far figures are submitted (--crowd-figures=off for an A/B smoke of their engine cost).</summary>
        public bool SubmitFigures { get; private set; } = true;
        public long AuditChecks { get; private set; }
        public long AuditRoad { get; private set; }
        public long AuditSolid { get; private set; }
        /// <summary>The first 20 audit failures (lock it to read: the worker adds to it).</summary>
        public readonly List<string> AuditFailures = new List<string>();

        void OnEnable() => Active = this;

        void OnDisable()
        {
            if (Active == this) Active = null;
        }

        void Start()
        {
            startTime = Time.timeAsDouble;
            var graph = Resources.Load<TextAsset>(GraphResource);
            var street = Resources.Load<TextAsset>(StreetResource);
            if (graph != null && street != null)
            {
                string g = graph.text, s = street.text;
                loading = Task.Run(() => CrowdCity.FromTexts(g, s));
                return;
            }
#if UNITY_EDITOR
            string dir = System.IO.Path.GetFullPath(EditorExportDir);
            loading = Task.Run(() => CrowdCity.Load(CityExport.Open(dir, verify: false)));
#else
            Problem = $"no Resources/{GraphResource} and {StreetResource} in the build (Ci.BuildWindows bakes them)";
            Debug.LogWarning("[crowd] " + Problem);
#endif
        }

        void Init()
        {
            string name = string.IsNullOrEmpty(tier) ? QualityTiers.Current : tier;
            Tier = CrowdTier.For(name);
            Observer(out double ox, out _, out double oz);
            Sim = City.CreateSim(Tier, ox, oz, seed);
            int slots = Sim.Actors.Count;
            lastBand = new int[slots];
            lastGeneration = new int[slots];
            for (int i = 0; i < slots; i++) lastGeneration[i] = -1;
            phase = new double[slots];
            tintGeneration = new int[slots];
            tints = new Vector4[slots][];
            for (int i = 0; i < slots; i++) { tintGeneration[i] = -1; tints[i] = new Vector4[CrowdFar.Parts]; }
            int margin = Margin(Tier.Near) + Margin(Tier.Near + Tier.Mid);
            bool midShadows = Switch("--crowd-mid-shadows", Tier.Name == "HIGH");
            bool midRigs = Text("--crowd-mid", "figures") == "rigs";
            float poseHz = Number("--crowd-pose-hz", 0f);
            Rigs = new CrowdRigs(transform, Tier.Name, Tier.Near + Tier.Mid + margin, midShadows, Switch("--crowd-merge", true))
                { MidPoseHz = poseHz, NearShadows = Switch("--crowd-near-shadows", true), NearCull = Switch("--crowd-near-cull", true) };
            IkQuality = Enum.TryParse(Text("--crowd-ik", ""), true, out FootIK.Quality q) ? q : FootIK.QualityForTier(Tier.Name);
            IkFull = (int)Number("--crowd-ik-full", Tier.Near + Margin(Tier.Near));
            MeasureFeet = Switch("--crowd-measure", record);
            SubmitFigures = Switch("--crowd-figures", true);
            if (Rigs.Problem != null) Debug.LogWarning("[crowd] rigs: " + Rigs.Problem);
            Far = new CrowdFar(Rigs, Tier.Name == "HIGH" || Tier.Name == "MEDIUM" ? 8 : 6);
            if (Far.Problem != null) Debug.LogWarning("[crowd] far figures: " + Far.Problem);
            if (!midRigs)
            {
                MidFigure(Tier.Name, out int frames, out float detail);
                Mid = new CrowdFar(Rigs, frames, detail, "mid") { CastShadows = midShadows };
                if (Mid.Problem != null) { Debug.LogWarning("[crowd] mid figures: " + Mid.Problem + "; the mid band is rigs"); Mid.Dispose(); Mid = null; }
            }
            // Rigs for the near band only (its edge margin, and a rig per cast to spare for cast changes) when the mid band is figures.
            if (Mid != null) Rigs.Capacity = Tier.Near + Margin(Tier.Near) + CrowdRigs.Casts;
            Debug.Log($"[crowd] {Tier.Name}: {Tier.Near}/{Tier.Mid}/{Tier.Far} near/mid/far, sim {Tier.SimRadius} m, draw {Tier.DrawRadius} m, {Tier.Hz} Hz; " +
                (Mid != null ? $"mid band figures, {Rigs.Capacity} rigs at most" : $"mid band rigs posed at {(poseHz > 0 ? poseHz + " Hz" : "every frame")}") +
                $", foot IK {IkQuality} for the {IkFull} nearest (Minimal beyond), drift logs {(MeasureFeet ? "on" : "off")}, near rigs off screen {(Rigs.NearCull ? "culled" : "animated")}" +
                $", mid shadows {(midShadows ? "on" : "off")}; " +
                $"{City.Graph.Nodes.Count} walk nodes, {City.Solids.Count} solids, {City.Signals.Signalled.Count} signals; cast rigs {Rigs.CastTemplates}/{CrowdRigs.Casts} (stride {Rigs.StrideReport()}), rig meshes with LODs {Rigs.MeshesSwapped}, {Rigs.MergeReport()}; {Far.Report}" +
                (Mid != null ? "; " + Mid.Report : ""));
        }

        /// <summary>The mid figures per tier: walk frames per cycle and triangle detail (times the far figure's ~2k).</summary>
        public static void MidFigure(string tier, out int frames, out float detail)
        {
            frames = tier == "HIGH" ? 16 : tier == "MEDIUM" ? 12 : 10;
            detail = tier == "HIGH" ? 4f : tier == "MEDIUM" ? 3f : 2f;
        }

        static int Margin(int boundary) => Math.Max(2, (int)(boundary * 0.05));

        /// <summary>
        /// The browser's pose rate for a rig on its first mesh level (combat/quality.js poseHz), for --crowd-pose-hz with mid rigs.
        /// Not the default: switching 300 Animators off and on between poses cost about 1 ms of main thread on HIGH and saved
        /// nothing measurable (the Animator evaluates in jobs).
        /// </summary>
        public static float MidPoseHz(string tier) => tier == "HIGH" ? 45f : tier == "MEDIUM" ? 30f : tier == "LOW" ? 24f : 15f;

        /// <summary>A command-line word (name=value), for A/B smokes.</summary>
        static string Text(string name, string fallback)
        {
            foreach (var a in Environment.GetCommandLineArgs())
                if (a.StartsWith(name + "=", StringComparison.Ordinal)) return a.Substring(name.Length + 1);
            return fallback;
        }

        /// <summary>A command-line override (name=on|off), for A/B smokes.</summary>
        static bool Switch(string name, bool fallback)
        {
            foreach (var a in Environment.GetCommandLineArgs())
                if (a.StartsWith(name + "=", StringComparison.Ordinal)) return a.Substring(name.Length + 1) is "on" or "1" or "true";
            return fallback;
        }

        /// <summary>A command-line number (name=value), for A/B smokes.</summary>
        static float Number(string name, float fallback)
        {
            foreach (var a in Environment.GetCommandLineArgs())
                if (a.StartsWith(name + "=", StringComparison.Ordinal) &&
                    float.TryParse(a.Substring(name.Length + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v)) return v;
            return fallback;
        }

        void Observer(out double x, out double y, out double z)
        {
            var t = focus != null ? focus : Camera.main != null ? Camera.main.transform : transform;
            var p = t.position;
            double wx = p.x, wy = p.y, wz = p.z;
            if (FloatingOrigin.Active != null) FloatingOrigin.Active.ToWorld(p, out wx, out wy, out wz);
            x = -wx; y = wy; z = wz; // the browser's frame
        }

        Vector3 Engine(double x, double y, double z)
        {
            return FloatingOrigin.Active != null ? FloatingOrigin.Active.ToEngine(-x, y, z) : new Vector3((float)-x, (float)y, (float)z);
        }

        void Update()
        {
            if (Problem != null) return;
            if (Sim == null)
            {
                if (loading == null || !loading.IsCompleted) return;
                if (loading.IsFaulted)
                {
                    Problem = "crowd street failed to load: " + loading.Exception?.GetBaseException().Message;
                    Debug.LogError("[crowd] " + Problem);
                    return;
                }
                City = loading.Result;
                Init();
            }
            if (Paused) { footIkMark = FootIK.MainTicks; footIkPassMark = FootIK.IkTicks; return; }
            if (!shiftHooked && FloatingOrigin.Active != null)
            {
                FloatingOrigin.Active.Shifted += OnShifted;
                shiftHooked = true;
            }
            var clock = Stopwatch.StartNew();
            if (ticking != null && ticking.IsCompleted)
            {
                if (ticking.IsFaulted)
                {
                    Problem = "crowd tick failed: " + ticking.Exception?.GetBaseException();
                    Debug.LogError("[crowd] " + Problem);
                    return;
                }
                (front, back) = (back, front);
                frontCount = backCount;
                SimMs = workerMs;
                Ticks++;
                if (record) SimSamples.Add((float)workerMs);
                ticking = null;
            }
            double now = Time.timeAsDouble - startTime;
            Draw(now, Time.deltaTime);
            if (ticking == null)
            {
                Observer(out double x, out double y, out double z);
                ticking = Task.Run(() => Step(now, x, y, z));
            }
            MainMs = clock.Elapsed.TotalMilliseconds;
            long ik = FootIK.MainTicks, ikPass = FootIK.IkTicks;
            double footIkMs = footIkMark < 0 ? 0 : (ik - footIkMark) * 1000.0 / Stopwatch.Frequency;
            double footIkPassMs = footIkPassMark < 0 ? 0 : (ikPass - footIkPassMark) * 1000.0 / Stopwatch.Frequency;
            footIkMark = ik;
            footIkPassMark = ikPass;
            if (record)
            {
                MainSamples.Add((float)MainMs);
                LoopMsSum += loopMs;
                SubmitMsSum += submitMs;
                FootIkMsSum += footIkMs;
                FootIkPassMsSum += footIkPassMs;
                NearCulledSum += NearCulled;
                SplitFrames++;
                LogPace(footIkMs, footIkPassMs);
            }
        }

        // A smoke's running record (every 5 s of real time): a run that times out still says where its frames went.
        float paceStart = -1f, paceFrameMs, paceMainMs, paceLoopMs, paceSubmitMs, paceIkMs, paceIkPassMs, paceCulled;
        int paceFrames;

        void LogPace(double footIkMs, double footIkPassMs)
        {
            float now = Time.realtimeSinceStartup;
            if (paceStart < 0f) paceStart = now;
            paceFrames++;
            paceFrameMs += Time.unscaledDeltaTime * 1000f;
            paceMainMs += (float)MainMs;
            paceLoopMs += (float)loopMs;
            paceSubmitMs += (float)submitMs;
            paceIkMs += (float)footIkMs;
            paceIkPassMs += (float)footIkPassMs;
            paceCulled += NearCulled;
            if (now - paceStart < 5f) return;
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[crowd] pace: {0} frames, frame {1:0.0} ms, director {2:0.00} ms (loop {11:0.00}, figure draws {12:0.00}), foot IK {13:0.00} ms (IK pass {16:0.00}), worker {3:0.00} ms; " +
                "drawn {4} (near {5}, {17:0.0} of them off screen, mid {6}, far {7}, unrigged {8}), rigs {9} ({10} bound), figure draws {14} far + {15} mid",
                paceFrames, paceFrameMs / paceFrames, paceMainMs / paceFrames, SimMs, Visible, NearShown, MidShown, FarShown, Unrigged,
                Rigs?.All.Count ?? 0, Rigs?.Bound ?? 0, paceLoopMs / paceFrames, paceSubmitMs / paceFrames, paceIkMs / paceFrames,
                Far?.Draws ?? 0, Mid?.Draws ?? 0, paceIkPassMs / paceFrames, paceCulled / paceFrames));
            paceStart = now;
            paceFrames = 0;
            paceFrameMs = paceMainMs = paceLoopMs = paceSubmitMs = paceIkMs = paceIkPassMs = paceCulled = 0f;
        }

        // ---- worker -----------------------------------------------------------------------------------------------------------------

        void Step(double now, double x, double y, double z)
        {
            var clock = Stopwatch.StartNew();
            if (now >= nextSignals)
            {
                City.Signals.Update(now, x, z, Tier.DrawRadius + 60);
                nextSignals = now + 0.1;
            }
            Sim.Tick(now, x, y, z, true);
            var visible = Sim.Visible;
            if (back.Length < visible.Count) back = new Walker[Math.Max(visible.Count, back.Length * 2)];
            for (int rank = 0; rank < visible.Count; rank++)
            {
                var a = visible[rank];
                back[rank] = new Walker
                {
                    Slot = a.Index, Generation = a.Generation, Band = BandOf(a, rank), Rank = rank, Cast = a.CastIndex,
                    X = a.X, Y = a.Y, Z = a.Z, SX = a.SampleX, SY = a.SampleY, SZ = a.SampleZ, SampleStart = a.SampleStart,
                    SampleDuration = a.SampleDuration, HasSample = a.HasSample, Yaw = (float)a.Yaw, GroundSpeed = (float)a.GroundSpeed,
                    Moving = a.IntentMoving, OnCrossing = a.Edge != null && a.Edge.IsCrossing, Mode = a.Mode, Look = a.Look,
                };
            }
            backCount = visible.Count;
            PeopleCap = Sim.PeopleCap;
            if (audit) Audit(now, visible);
            workerMs = clock.Elapsed.TotalMilliseconds;
        }

        /// <summary>The band of rank <paramref name="rank"/>, kept across a band edge while the walker is within 5 % of it.</summary>
        int BandOf(CrowdActor a, int rank)
        {
            int want = Tier.Band(rank);
            int slot = a.Index;
            if (slot < 0 || slot >= lastBand.Length) return want;
            if (lastGeneration[slot] == a.Generation && lastBand[slot] != want && Math.Abs(lastBand[slot] - want) == 1)
            {
                int edge = Math.Max(lastBand[slot], want) == 1 ? Tier.Near : Math.Max(lastBand[slot], want) == 2 ? Tier.Near + Tier.Mid : Tier.Total;
                if (Math.Abs(rank - edge) < Margin(edge)) want = lastBand[slot];
            }
            lastBand[slot] = want;
            lastGeneration[slot] = a.Generation;
            return want;
        }

        void Audit(double now, List<CrowdActor> visible)
        {
            foreach (var a in visible)
            {
                AuditChecks++;
                var e = a.Edge;
                if (City.OnRoad(a.X, a.Z) && !(e != null && e.IsCrossing))
                {
                    AuditRoad++;
                    lock (AuditFailures) if (AuditFailures.Count < 20) AuditFailures.Add($"{now:F1}s {a} on a carriageway on {e} ({e?.Kind})");
                }
                if (City.InSolid(a.X, a.Y, a.Z, 0))
                {
                    AuditSolid++;
                    City.Solids.Inside(a.X, a.Y + CrowdCity.KneeHeight, a.Z, 0, out string tag);
                    lock (AuditFailures) if (AuditFailures.Count < 20) AuditFailures.Add($"{now:F1}s {a} inside a {tag}");
                }
            }
        }

        // ---- main thread --------------------------------------------------------------------------------------------------------------

        void Draw(double now, float dt)
        {
            long t0 = Stopwatch.GetTimestamp();
            int near = 0, mid = 0, farCount = 0, unrigged = 0, culled = 0;
            bool farReady = Far != null && Far.Ready, midFigures = Mid != null && Mid.Ready;
            if (farReady) Far.Begin();
            if (midFigures) Mid.Begin();
            for (int i = 0; i < frontCount; i++)
            {
                ref var w = ref front[i];
                double rx = w.X, ry = w.Y, rz = w.Z;
                if (w.HasSample)
                {
                    double t = w.SampleDuration > 0 ? (now - w.SampleStart) / w.SampleDuration : 1;
                    if (double.IsNaN(t)) t = 1;
                    t = t < 0 ? 0 : t > 1 ? 1 : t;
                    rx = w.SX + (w.X - w.SX) * t;
                    ry = w.SY + (w.Y - w.SY) * t;
                    rz = w.SZ + (w.Z - w.SZ) * t;
                }
                var position = Engine(rx, ry, rz);
                float yaw = CityPlacement.YawDegrees(w.Yaw);
                if ((w.Band == CrowdBody.NearBand || w.Band == CrowdBody.MidBand && !midFigures) && Rigs != null && Rigs.Ready)
                {
                    var rig = Rigs.For(w.Slot, w.Cast);
                    if (rig != null)
                    {
                        rig.Bind(w.Slot, w.Generation, w.Band, w.Look, position, yaw, w.GroundSpeed);
                        if (rig.Feet != null)
                        {
                            rig.Feet.quality = w.Rank < IkFull ? IkQuality : FootIK.Quality.Minimal;
                            if (rig.Feet.measure != MeasureFeet) { rig.Feet.FlushStances(); rig.Feet.measure = MeasureFeet; }
                        }
                        rig.Drive(position, yaw, w.GroundSpeed, dt);
                        if (w.Band == CrowdBody.NearBand) { near++; if (rig.Culled) culled++; } else mid++;
                        continue;
                    }
                    unrigged++;
                }
                // Near walkers without a rig yet and the mid band: mid figures; the far band (and everyone without mid figures): far.
                var figures = w.Band <= CrowdBody.MidBand && midFigures ? Mid : Far;
                if (w.Band > 2 || figures == null || !figures.Ready) continue;
                int slot = w.Slot;
                if (tintGeneration[slot] != w.Generation)
                {
                    tintGeneration[slot] = w.Generation;
                    phase[slot] = (slot * 0.618034) % 1.0;
                    if (w.Look != null) CrowdFar.Tints(LookColors.Of(w.Look), tints[slot]);
                    else for (int k = 0; k < CrowdFar.Parts; k++) tints[slot][k] = new Vector4(0.3f, 0.3f, 0.3f, 0.2f);
                }
                bool moving = w.GroundSpeed > 0.15f;
                if (moving) phase[slot] += w.GroundSpeed * dt / figures.CycleMetres(w.Cast);
                figures.Add(position, yaw, w.Cast, figures.PoseFor(phase[slot], moving), tints[slot]);
                if (w.Band == 2) farCount++; else if (w.Band == CrowdBody.MidBand) mid++;
            }
            Rigs?.ReleaseUndriven();
            long t1 = Stopwatch.GetTimestamp();
            if (farReady && SubmitFigures) Far.Draw(gameObject.layer);
            if (midFigures && SubmitFigures) Mid.Draw(gameObject.layer);
            loopMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
            submitMs = (Stopwatch.GetTimestamp() - t1) * 1000.0 / Stopwatch.Frequency;
            Visible = frontCount;
            NearShown = near;
            NearCulled = culled;
            MidShown = mid;
            FarShown = farCount;
            Unrigged = unrigged;
        }

        void OnShifted(Vector3 delta) => Rigs?.Shift(delta);

        void OnDestroy()
        {
            if (shiftHooked && FloatingOrigin.Active != null) FloatingOrigin.Active.Shifted -= OnShifted;
            try { ticking?.Wait(2000); } catch (Exception) { /* the tick's own failure was reported */ }
            Far?.Dispose();
            Mid?.Dispose();
        }

        /// <summary>The rigs drawing near walkers now (their foot IK's drift logs are the smoke's foot-slide measure).</summary>
        public IEnumerable<CrowdBody> NearRigs()
        {
            if (Rigs == null) yield break;
            foreach (var r in Rigs.BoundRigs) if (r.Band == CrowdBody.NearBand) yield return r;
        }
    }
}
