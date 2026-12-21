using System;
using System.Collections.Concurrent;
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
    /// Bodies (lane U7b follow-up): the simulation knows where the player stands and how it moves (its walkers steer round
    /// the player and never step into it); the near rigs walk by their own feet (<see cref="CrowdBody.Steer"/>), and where
    /// they are drawn <see cref="DrawnSpacing"/> keeps every capsule out of every other, the player's and the solids'; the
    /// player's step is cut against the drawn walkers (<see cref="PlayerMotor.Blockers"/>).
    /// </summary>
    [DefaultExecutionOrder(200)]
    public sealed class CrowdDirector : MonoBehaviour, PlayerMotor.IBlockers
    {
        public const string GraphResource = "CrowdGraph", StreetResource = "CrowdStreet";
        public const string EditorExportDir = "Assets/OpenCity/Imported/CityExport~";
        public static CrowdDirector Active { get; private set; }
        /// <summary>The crowd route films a start, a stop and a turn of near walkers after each stop's sequences (on by default;
        /// --crowd-film-events=off).</summary>
        public static bool FilmEvents = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Active = null;

        [Tooltip("Whom the crowd is around: the player (the main camera when empty).")]
        public Transform focus;
        [Tooltip("Crowd tier (MINIMAL, LOW, MEDIUM, HIGH); empty follows the quality tier.")]
        public string tier = "";
        [Tooltip("Check every drawn walker after each tick: on a carriageway outside a crossing, inside a solid (smoke routes).")]
        public bool audit;
        /// <summary>With <see cref="audit"/>: the drawn capsule audit each frame on the main thread (a smoke's cost windows turn it
        /// off, as they do the drift logs: it is not shipped).</summary>
        public bool DrawnAudit = true;
        [Tooltip("Keep every frame's crowd timings (smoke routes).")]
        public bool record;
        public double seed = 1704;

        /// <summary>A walker as drawn at the last tick (browser frame; Slot and Generation say who it is).</summary>
        public struct Walker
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
        /// <summary>Mid and far figures left out this frame because the camera cannot see them (nor their shadow).</summary>
        public int FiguresCulled { get; private set; }
        public double FiguresCulledSum;
        /// <summary>
        /// Mid and far figures outside the main camera's view are not submitted (--crowd-figure-cull=on, the default): a
        /// figure's sphere (feet to head, 1.2 m) against the view's side and near planes, widened by <see cref="ShadowReach"/>
        /// for figures that cast shadows. Off while another camera films the street (the crowd route's side camera).
        /// </summary>
        public bool FigureCull { get; set; } = true;
        /// <summary>The mid and far figures placed and sorted by Burst jobs while the main thread places the near rigs
        /// (--crowd-figure-jobs=on, the default; off runs the managed loop).</summary>
        public bool FigureJobs { get; private set; }
        CrowdFigureJobs jobs;
        /// <summary>How far outside the view a shadow-casting figure is still drawn (m): its shadow can fall into the view.</summary>
        public float ShadowReach = 6f;
        readonly Plane[] viewPlanes = new Plane[6];
        public int PeopleCap { get; private set; }
        public double SimMs { get; private set; }
        public double MainMs { get; private set; }
        public int Ticks { get; private set; }
        public readonly List<float> SimSamples = new List<float>(), MainSamples = new List<float>();
        /// <summary>Recorded frames' main-thread split (ms summed): the walker loop (rigs bound and driven, figures placed), the
        /// figure draws' submission, and every FootIK (the near rigs' and the player's).</summary>
        public double LoopMsSum, SubmitMsSum, FootIkMsSum, FootIkPassMsSum, FootIkMeasureMsSum, SpacingMsSum, NearCulledSum;
        long footIkMeasureMark = -1, spacingTicks;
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
        /// <summary>Walker checks standing (under 0.1 m/s) on a carriageway, a crossing's included (waiting on the asphalt for a
        /// signal, held up mid-crossing), and the first ten of them.</summary>
        public long AuditStandingOnRoad { get; private set; }
        public readonly List<string> StandingNotes = new List<string>();

        /// <summary>Near rigs walk by their feet (--crowd-gait=follow, the default) or glide (--crowd-gait=glide).</summary>
        public bool FollowGait { get; private set; } = true;
        /// <summary>The drawn bodies are kept apart (--crowd-spacing=on, the default) and the player's step is cut against them.</summary>
        public bool Spacing { get; private set; } = true;
        /// <summary>
        /// How near (m) to touching drawn walkers start to aim apart (DrawnSpacing.Steer, --crowd-steer; 0 off). The hard
        /// spacing moves a drawn root under its planted feet and slides them before IK; steered, the walkers' feet walk round
        /// each other and the player, and few are still pushed (the harness: pre-IK slide p95 4.8 to 3.0 cm at HIGH downtown,
        /// pushes halved).
        /// </summary>
        public double SteerReach { get; private set; } = 0.4;
        /// <summary>The capsule radius the audits allow a walker (the bodies keep <see cref="CrowdCity.BodyRadius"/>): pairs
        /// closer than two of these overlap.</summary>
        public const double SimAuditRadius = CrowdCity.BodyRadius - 0.03, DrawnAuditRadius = CrowdCity.BodyRadius - 0.01;
        /// <summary>The simulation's capsule audit after each tick (every drawn walker, the player, the solids), summed.</summary>
        public BodyAudit SimBodies;
        /// <summary>The drawn capsule audit each frame (pairs with a near rig in them, the near rigs and the player, the near
        /// rigs and the solids), summed.</summary>
        public long DrawnFrames, DrawnRigs, DrawnOverlaps, DrawnBrushes, DrawnPlayerOverlaps, DrawnSolidOverlaps;
        /// <summary>Near rigs drawn on a carriageway their simulation is not on (beside the player: pressed between it and the
        /// kerb), and rig frames the spacing moved back off one.</summary>
        public long DrawnOnRoad, DrawnOnRoadByPlayer, DrawnKeptOff;
        /// <summary>Rig frames drawn on a carriageway within <see cref="CrossingGrace"/> of their simulation leaving it (walking off
        /// a crossing a little behind it; not kept off, not a failure).</summary>
        public long DrawnOnRoadAfterCrossing;
        readonly List<bool> justCrossed = new List<bool>();
        public double DrawnMinGap = double.PositiveInfinity, DrawnMinPlayerGap = double.PositiveInfinity, DrawnMinSolid = double.PositiveInfinity;
        /// <summary>The first 20 body audit failures (lock it to read: the worker adds to it).</summary>
        public readonly List<string> BodyFailures = new List<string>();
        /// <summary>Near rigs' gait, per rig and frame (cm): the root's shift by its planted foot, pushes, pulls back to the
        /// simulation, the distance from it, and the hips' drop under the pose (FootIK's pelvis offset; negative: lower).</summary>
        public readonly CrowdHistogram AnchorShiftCm = new CrowdHistogram(0, 30, 0.1), PushCm = new CrowdHistogram(0, 30, 0.1),
            PullCm = new CrowdHistogram(0, 60, 0.1), GaitErrorCm = new CrowdHistogram(0, 120, 0.5), PelvisDropCm = new CrowdHistogram(0, 45, 0.25);
        /// <summary>The hips' height above the ground after IK in leg lengths (hip to ankle) per near rig and frame, x100: a
        /// walker upright reads about 100-110, a crouch or a lunge well under 90.</summary>
        public readonly CrowdHistogram HipHeightPct = new CrowdHistogram(0, 150, 0.5);
        /// <summary>Walking near rigs: the stance knee's bend (FootIK.StanceKneeFlex, degrees) and the upright lift (cm).</summary>
        public readonly CrowdHistogram StanceKneeDeg = new CrowdHistogram(0, 90, 0.5), UprightLiftCm = new CrowdHistogram(0, 20, 0.1);
        public long GaitStarts, GaitStops, GaitFrames;
        readonly DrawnSpacing spacing = new DrawnSpacing();
        /// <summary>
        /// The simulation's nearest walkers at their latest tick (fixed): the player's step is cut against these too. A near rig
        /// is drawn up to GaitFollower.MaxError from its walker, and the simulation keeps its own capsules off the player (a
        /// walker never steps toward the player, so a player kept off the last tick's capsules stays off the next tick's).
        /// </summary>
        readonly DrawnSpacing simBodies = new DrawnSpacing();
        readonly List<CrowdBody> steering = new List<CrowdBody>();
        readonly List<(double x, double z, double y)> fixedNear = new List<(double, double, double)>();
        PlayerMotor playerMotor;
        bool playerSearched;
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
            // HIGH draws its nearest 40 as near rigs (the tier's 60 before U7b follow-up 3): the 3080 Ti's HIGH crowd views
            // were over 16.6 ms p95 with 60 Animators, and the 20 handed to the mid band are 15 m and more away (--crowd-near=60
            // for the tier's count).
            int nearOverride = (int)Number("--crowd-near", Tier.Name == "HIGH" ? 40f : 0f);
            if (nearOverride > 0 && nearOverride < Tier.Near)
            {
                // Fewer near rigs, the rest handed to the mid band earlier (the same walkers in all): an A/B of the rigs' cost.
                var t = Tier;
                Tier = new CrowdTier { Name = t.Name, Near = nearOverride, Mid = t.Mid + t.Near - nearOverride, Far = t.Far, SimRadius = t.SimRadius,
                                       DrawRadius = t.DrawRadius, Hz = t.Hz, Refill = t.Refill };
            }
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
            // A standing walker shuffles: a foot the idle pose (a turn, a push, the stop's blend into the idle) has left 4.5 cm or
            // 12 degrees steps there, one foot at a time, rather than its pose sliding under the pin (--crowd-stand-step=0: the
            // player's 11 cm and 35 degrees).
            float standStep = Number("--crowd-stand-step", 0.045f);
            CrowdRigs.StandStepTrigger = standStep > 0f ? standStep : 0f;
            CrowdRigs.StandStepYaw = standStep > 0f ? 12f * standStep / 0.045f : 0f;
            // Walking, the hips rise until each leg is this much of its length (FootIK.uprightReach): the slow walk's
            // shortened stride otherwise bent the knees the whole cycle (--crowd-upright=0: the clip's hip height).
            CrowdRigs.UprightReach = Mathf.Clamp(Number("--crowd-upright", 0.995f), 0f, 0.995f);
            Rigs = new CrowdRigs(transform, Tier.Name, Tier.Near + Tier.Mid + margin, midShadows, Switch("--crowd-merge", true))
                { MidPoseHz = poseHz, NearShadows = Switch("--crowd-near-shadows", true), NearCull = Switch("--crowd-near-cull", true) };
            IkQuality = Enum.TryParse(Text("--crowd-ik", ""), true, out FootIK.Quality q) ? q : FootIK.QualityForTier(Tier.Name);
            // The tier's IK quality for the nearest few only (HIGH 16, MEDIUM 12, LOW 10, MINIMAL 8), Minimal (one ray a foot,
            // no heel or uphill work) for the rest of the near band: past them a walker is 8 to 15 m off, where the two-ray
            // ground fit is not seen (U7b follow-up 2; before, every near rig, 63 on HIGH).
            IkFull = (int)Number("--crowd-ik-full", Math.Min(Tier.Near + Margin(Tier.Near), FullIkFor(Tier.Name)));
            MeasureFeet = Switch("--crowd-measure", record);
            SubmitFigures = Switch("--crowd-figures", true);
            FigureCull = Switch("--crowd-figure-cull", true);
            FollowGait = Text("--crowd-gait", "follow") != "glide";
            CrowdBody.MinStrideWarp = Mathf.Clamp(Number("--crowd-stride-warp", 0.6f), 0.3f, 1f);
            CrowdBody.Snaps = 0;
            CrowdBody.BlendAnchor = Switch("--crowd-anchor-blend", true);
            CrowdBody.StartOnAnchor = Text("--crowd-start", "anchor") != "plain";
            CrowdBody.ReplayWalk = Switch("--crowd-replay-walk", true);
            CrowdBody.AnchorNow = Switch("--crowd-anchor-now", true);
            CrowdBody.PullPins = Switch("--crowd-pull-pins", true);
            CrowdBody.SnapPose = Switch("--crowd-snap-pose", true);
            // HIGH and MEDIUM: a near rig off screen stops its Animator (CullCompletely; its feet start over from the animation when
            // it is seen again), not only its transform writes (U7b follow-up 3, the 3080 Ti HIGH plaza; off: --crowd-cull-complete=off).
            CrowdBody.CullCompletely = Switch("--crowd-cull-complete", Tier.Name == "HIGH" || Tier.Name == "MEDIUM");
            FilmEvents = Switch("--crowd-film-events", true);
            Spacing = Switch("--crowd-spacing", true);
            SteerReach = Spacing ? Mathf.Clamp(Number("--crowd-steer", 0.4f), 0f, 1f) : 0;
            spacing.SteerReach = SteerReach;
            // A hard push is carried into the walker's steer offset (DrawnSpacing.PushCarry): its feet walk the line it was pushed
            // onto instead of being pushed off the pole, the kerb or a walker again each frame (U7b follow-up 3; 0 off).
            spacing.PushCarry = Spacing ? Mathf.Clamp01(Number("--crowd-push-carry", 1f)) : 0;
            spacing.Solids = City.Street;
            // Off the carriageway the simulation keeps them off, with a little room past the kerb (the soak's own test is the
            // body's centre, HomeOff): a near rig a little behind its simulated place or shouldered aside never stands on it.
            spacing.Off = (x, z) => City.OnRoad(x, z, -0.05);
            spacing.HomeOff = (x, z) => City.OnRoad(x, z);
            if (Spacing) PlayerMotor.Blockers = this;
            CrowdBody.GroundAt = GroundAt;
            Rigs.LightProbes = Switch("--crowd-probes", true);
            Rigs.SkinnedMotionVectors = Switch("--crowd-skin-mv", true);
            Rigs.OptimizeSkeletons = Switch("--crowd-optimize-bones", false);
            if (Rigs.Problem != null) Debug.LogWarning("[crowd] rigs: " + Rigs.Problem);
            Far = new CrowdFar(Rigs, Tier.Name == "HIGH" || Tier.Name == "MEDIUM" ? 8 : 6);
            if (Far.Problem != null) Debug.LogWarning("[crowd] far figures: " + Far.Problem);
            if (!midRigs)
            {
                MidFigure(Tier.Name, out int frames, out float detail);
                Mid = new CrowdFar(Rigs, frames, detail, "mid") { CastShadows = midShadows };
                if (Mid.Problem != null) { Debug.LogWarning("[crowd] mid figures: " + Mid.Problem + "; the mid band is rigs"); Mid.Dispose(); Mid = null; }
            }
            FigureJobs = Switch("--crowd-figure-jobs", true) && Mid != null && Mid.Ready && Far.Ready;
            if (FigureJobs) { jobs = new CrowdFigureJobs(slots); jobs.Configure(Mid, Far); }
            // Rigs for the near band only (its edge margin, and a rig per cast to spare for cast changes) when the mid band is figures.
            if (Mid != null) Rigs.Capacity = Tier.Near + Margin(Tier.Near) + CrowdRigs.Casts;
            if (GetComponent<OpenCity.Combat.CrowdDamage>() == null) gameObject.AddComponent<OpenCity.Combat.CrowdDamage>();
            Debug.Log($"[crowd] {Tier.Name}: {Tier.Near}/{Tier.Mid}/{Tier.Far} near/mid/far, sim {Tier.SimRadius} m, draw {Tier.DrawRadius} m, {Tier.Hz} Hz; " +
                (Mid != null ? $"mid band figures, {Rigs.Capacity} rigs at most" : $"mid band rigs posed at {(poseHz > 0 ? poseHz + " Hz" : "every frame")}") +
                $", foot IK {IkQuality} for the {IkFull} nearest (Minimal beyond), drift logs {(MeasureFeet ? "on" : "off")}, near rigs off screen {(Rigs.NearCull ? "culled" : "animated")}" +
                $", mid shadows {(midShadows ? "on" : "off")}, near gait {(FollowGait ? "by the feet" : "glide")}" +
                (FollowGait ? $" (stride warped down to {CrowdBody.MinStrideWarp:0.00} when slow, starts {(CrowdBody.StartOnAnchor ? "on the standing foot" : "plain")}, anchor {(CrowdBody.AnchorNow ? "in the IK pass" : "next step")}, pulls {(CrowdBody.PullPins ? "kept on the pins" : "taken back")}, snap pose {(CrowdBody.SnapPose ? "on" : "off")})" : "") +
                (CrowdBody.CullCompletely ? ", near rigs off screen stop their Animator" : "") +
                $", drawn spacing {(Spacing ? $"on (steer {SteerReach:0.00} m)" : "off")}" +
                $", rig probes {(Rigs.LightProbes ? "on" : "off")}, skinned motion vectors {(Rigs.SkinnedMotionVectors ? "on" : "off")}" +
                $", figures placed by {(FigureJobs ? "Burst jobs" : "the main thread")}, rig skeletons {(Rigs.OptimizeSkeletons ? "optimized (leg bones exposed)" : "as GameObjects")}; " +
                $"{City.Graph.Nodes.Count} walk nodes, {City.Solids.Count} solids, {City.Signals.Signalled.Count} signals; cast rigs {Rigs.CastTemplates}/{CrowdRigs.Casts} (stride {Rigs.StrideReport()}), rig meshes with LODs {Rigs.MeshesSwapped}, {Rigs.MergeReport()}, {Rigs.ClothReport()}; {Far.Report}" +
                (Mid != null ? "; " + Mid.Report : ""));
        }

        /// <summary>The mid figures per tier: walk frames per cycle and triangle detail (times the far figure's ~2k).</summary>
        public static void MidFigure(string tier, out int frames, out float detail)
        {
            frames = tier == "HIGH" ? 16 : tier == "MEDIUM" ? 12 : 10;
            detail = tier == "HIGH" ? 4f : tier == "MEDIUM" ? 3f : 2f;
        }

        static int Margin(int boundary) => Math.Max(2, (int)(boundary * 0.05));

        /// <summary>How many of the nearest walkers get the tier's foot IK quality (the rest Minimal).</summary>
        static int FullIkFor(string tier) => tier == "HIGH" ? 16 : tier == "MEDIUM" ? 12 : tier == "LOW" ? 10 : 8;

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

        /// <summary>The player on foot (the focus's PlayerMotor, enabled) in the browser's frame: where and how fast.</summary>
        bool PlayerState(out double x, out double z, out double vx, out double vz)
        {
            if (!playerSearched && focus != null) { playerMotor = focus.GetComponentInParent<PlayerMotor>(); playerSearched = true; }
            x = z = vx = vz = 0;
            if (playerMotor == null || !playerMotor.isActiveAndEnabled) return false;
            Browser(playerMotor.transform.position, out x, out z);
            var v = playerMotor.Velocity;
            vx = -v.x;
            vz = v.z;
            return true;
        }

        /// <summary>An engine position's flat browser-frame coordinates.</summary>
        void Browser(Vector3 p, out double x, out double z)
        {
            double wx = p.x, wz = p.z;
            if (FloatingOrigin.Active != null) FloatingOrigin.Active.ToWorld(p, out wx, out _, out wz);
            x = -wx;
            z = wz;
        }

        /// <summary>The street's ground at an engine (x, z) for a walker the simulation has at height <paramref name="y"/>.</summary>
        float GroundAt(float x, float y, float z)
        {
            if (City == null) return y;
            Browser(new Vector3(x, y, z), out double bx, out double bz);
            return (float)City.GroundAt(bx, y, bz);
        }

        /// <summary>The player's step cut against the walkers as last drawn (PlayerMotor, before it moves).</summary>
        void PlayerMotor.IBlockers.Clip(Vector3 from, ref Vector3 step)
        {
            if (!Spacing || Paused || spacing.Count + simBodies.Count == 0) return;
            Browser(from, out double x, out double z);
            double dx = -step.x, dz = step.z;
            spacing.ClipPlayer(x, z, ref dx, ref dz);
            if (simBodies.Count > 0) simBodies.ClipPlayer(x, z, ref dx, ref dz, 0.03);
            step.x = (float)-dx;
            step.z = (float)dz;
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
                jobs?.Swap();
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
                bool onFoot = PlayerState(out double px, out double pz, out double pvx, out double pvz);
                var vehicle = Vehicle;
                double share = Share, hurry = Hurry;
                var sight = Sight.Of(this, Eyes);
                ticking = Task.Run(() => Step(now, x, y, z, onFoot, px, pz, pvx, pvz, vehicle, share, hurry, sight));
            }
            MainMs = clock.Elapsed.TotalMilliseconds;
            long ik = FootIK.MainTicks, ikPass = FootIK.IkTicks, ikMeasure = FootIK.MeasureTicks;
            double footIkMs = footIkMark < 0 ? 0 : (ik - footIkMark) * 1000.0 / Stopwatch.Frequency;
            double footIkPassMs = footIkPassMark < 0 ? 0 : (ikPass - footIkPassMark) * 1000.0 / Stopwatch.Frequency;
            double footIkMeasureMs = footIkMeasureMark < 0 ? 0 : (ikMeasure - footIkMeasureMark) * 1000.0 / Stopwatch.Frequency;
            double spacingMs = spacingTicks * 1000.0 / Stopwatch.Frequency;
            spacingTicks = 0;
            footIkMark = ik;
            footIkPassMark = ikPass;
            footIkMeasureMark = ikMeasure;
            if (record)
            {
                MainSamples.Add((float)MainMs);
                LoopMsSum += loopMs;
                SubmitMsSum += submitMs;
                FootIkMsSum += footIkMs;
                FootIkPassMsSum += footIkPassMs;
                FootIkMeasureMsSum += footIkMeasureMs;
                SpacingMsSum += spacingMs;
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

        /// <summary>The vehicle the player drives or rides, in the browser's frame, for the walkers: they get out of its way.</summary>
        public struct StreetVehicle
        {
            public bool Active;
            public double X, Z, Yaw, VX, VZ, HalfLength, HalfWidth;
        }

        /// <summary>A walker on a carriageway (a crossing's included), for the traffic.</summary>
        public struct StreetWalker
        {
            public int Slot, Generation;
            public double X, Z, Yaw, Speed;
            /// <summary>The crossing it walks (the junction's id), null off one.</summary>
            public string Crossing;
            /// <summary>The way along its crossing link (To - From; 0 off one).</summary>
            public double DirX, DirZ;
        }

        /// <summary>Set each frame while the player drives or rides; default (not active) on foot.</summary>
        public StreetVehicle Vehicle;
        /// <summary>The walkers on the carriageways at the last tick (replaced whole by the worker).</summary>
        public volatile StreetWalker[] OnStreet = new StreetWalker[0];
        /// <summary>Walkers the player's vehicle reached, shoved out of its way to its side, and walkers it sent running.</summary>
        public int Shoved { get; private set; }
        public int Fled { get; private set; }
        readonly List<StreetWalker> onStreet = new List<StreetWalker>();
        double footRadius, footAhead, footSpeed, footHorizon;

        /// <summary>The player to the bodies: himself on foot, or the leading end of his vehicle, which they clear further ahead.</summary>
        void SetPlayer(StreetVehicle v, bool onFoot, double px, double pz, double pvx, double pvz)
        {
            if (Sim.Body == null) return;
            var o = Sim.Body.Options;
            if (footRadius == 0) { footRadius = o.PlayerRadius; footAhead = o.YieldAhead; footSpeed = o.YieldSpeed; footHorizon = o.YieldHorizon; }
            if (!v.Active)
            {
                o.PlayerRadius = footRadius; o.YieldAhead = footAhead; o.YieldSpeed = footSpeed; o.YieldHorizon = footHorizon;
                Sim.SetPlayer(onFoot, px, pz, pvx, pvz);
                return;
            }
            double fx = Math.Sin(v.Yaw), fz = Math.Cos(v.Yaw), along = v.VX * fx + v.VZ * fz, speed = Math.Abs(along);
            o.PlayerRadius = v.HalfWidth + 0.15;
            o.YieldAhead = Math.Min(16, 2.5 + speed * 1.2);
            o.YieldHorizon = 1.6;
            o.YieldSpeed = 2.6;
            double lead = Math.Max(0, v.HalfLength - v.HalfWidth) * (along < -0.1 ? -1 : 1);
            Sim.SetPlayer(true, v.X + fx * lead, v.Z + fz * lead, v.VX, v.VZ);
        }

        /// <summary>Someone who joins the crowd where they stand, browser frame: a driver the player pulled out of his car, who runs
        /// from (<see cref="FromX"/>, <see cref="FromZ"/>) in the look of cast <see cref="Cast"/> where the crowd has one.</summary>
        public struct Joiner
        {
            public double X, Y, Z, FromX, FromZ;
            public int Cast;
            /// <summary>Their look (null: the crowd gives them one).</summary>
            public Look Look;
            /// <summary>Who they are for the caller (a carjack victim "jack:&lt;car id&gt;"), found again by <see cref="JoinedAs"/>; null: nobody asks.</summary>
            public string Id;
        }

        readonly ConcurrentQueue<Joiner> joiners = new ConcurrentQueue<Joiner>();
        int joined, lastJoined = -1;
        /// <summary>People who joined so far, and the slot of the last one (-1: none yet).</summary>
        public int Joined => System.Threading.Volatile.Read(ref joined);
        public int LastJoinedSlot => System.Threading.Volatile.Read(ref lastJoined);
        /// <summary>Joiners with an id: the slot and generation they became (the last 32).</summary>
        readonly ConcurrentDictionary<string, (int slot, int generation)> joinedIds = new ConcurrentDictionary<string, (int, int)>();

        /// <summary>The slot and generation the joiner with <paramref name="id"/> became (lane polish-1: the carjack victim is that
        /// person, not whoever joined last); false until they joined, or for an id nobody joined with.</summary>
        public bool JoinedAs(string id, out int slot, out int generation)
        {
            slot = generation = -1;
            if (id == null || !joinedIds.TryGetValue(id, out var at)) return false;
            (slot, generation) = at;
            return true;
        }

        struct Danger { public double X, Z, Radius; }
        readonly ConcurrentQueue<Danger> dangers = new ConcurrentQueue<Danger>();
        /// <summary>Lane shooting: gunshots heard (<see cref="Alarm"/>), applied on the worker; the walkers sent running and cowering.</summary>
        public readonly CrowdAlarm Alarms = new CrowdAlarm();
        int alarmsHeard;
        public int AlarmsHeard => System.Threading.Volatile.Read(ref alarmsHeard);

        /// <summary>
        /// A gunshot (or another danger) at engine point <paramref name="at"/>, heard within <paramref name="radius"/> metres (any
        /// thread): at the next tick the walkers there run from it, some cower (<see cref="CrowdAlarm"/>).
        /// </summary>
        public void Alarm(Vector3 at, float radius)
        {
            Browser(at, out double x, out double z);
            dangers.Enqueue(new Danger { X = x, Z = z, Radius = radius });
        }

        /// <summary>Puts someone into the crowd at the next tick (any thread): the walker of their cast farthest from them (a free
        /// slot first) becomes them, standing there, and runs along the sidewalks from the danger.</summary>
        public void Join(Joiner who) => joiners.Enqueue(who);

        /// <summary>The worker's half of <see cref="Join"/>.</summary>
        void Place(Joiner who, double now)
        {
            CrowdActor pick = null;
            for (int pass = 0; pass < 2 && pick == null; pass++)
            {
                double far = -1;
                foreach (var a in Sim.Ambient)
                {
                    if (pass == 0 && a.CastIndex != who.Cast) continue;
                    if (a.Expired) { pick = a; break; }
                    if (a.FleeUntil > now || a.Fixture != null || a.Conversation != null) continue;
                    double d = WalkGraph.Flat(a.X, a.Z, who.X, who.Z);
                    if (d > far) { far = d; pick = a; }
                }
            }
            var line = City.Graph.Nearest(who.X, who.Z);
            if (pick == null || line.Edge == null) return;
            Sim.Recycle(pick, who.X, who.Y, who.Z, line.Edge, true, line.X, line.Y, line.Z);
            if (who.Look != null) pick.Look = who.Look;
            Sim.Flee(pick, who.FromX, who.FromZ, now);
            if (who.Id != null)
            {
                if (joinedIds.Count >= 32) joinedIds.Clear();
                joinedIds[who.Id] = (pick.Index, pick.Generation);
            }
            System.Threading.Volatile.Write(ref lastJoined, pick.Index);
            System.Threading.Interlocked.Increment(ref joined);
        }

        /// <summary>
        /// A rig of cast <paramref name="cast"/> (the stand-in when the build lacks it) in <paramref name="look"/>, drawn as a near
        /// walker but driven by nobody here (no foot IK, no slot): someone the crowd does not walk yet, a driver being pulled out of
        /// his car. The caller owns it. Null before the crowd's rigs are made.
        /// </summary>
        public CrowdBody Extra(string name, int cast, Look look)
        {
            if (Rigs == null || !Rigs.Ready) return null;
            var body = Rigs.Make(name, cast);
            body.Init(true, cast, Rigs.HasCast(cast) ? CrowdBody.CastColors : CrowdBody.StandInColors, Rigs.StrideOf(cast));
            body.Bind(-1, 0, CrowdBody.NearBand, look, body.transform.position, 0f, 0f);
            if (body.Feet != null) body.Feet.enabled = false;
            body.enabled = false;
            return body;
        }

        /// <summary>The walkers drawn at the last tick within <paramref name="radius"/> metres of engine point <paramref name="at"/>, and
        /// how many of them run from a danger ("flee") or cower.</summary>
        public int Near(Vector3 at, float radius, out int fleeing, out int cowering)
        {
            Browser(at, out double x, out double z);
            int n = 0;
            fleeing = cowering = 0;
            for (int i = 0; i < frontCount; i++)
            {
                double dx = front[i].X - x, dz = front[i].Z - z;
                if (dx * dx + dz * dz > (double)radius * radius) continue;
                n++;
                if (front[i].Mode == "flee") fleeing++;
                else if (front[i].Mode == "cower") cowering++;
            }
            return n;
        }

        /// <summary>Where the walker in <paramref name="slot"/> was drawn at the last tick (browser frame), and whether it is.</summary>
        public bool WalkerOf(int slot, out double x, out double z, out string mode)
        {
            x = z = 0;
            mode = null;
            for (int i = 0; i < frontCount; i++)
            {
                if (front[i].Slot != slot) continue;
                x = front[i].X;
                z = front[i].Z;
                mode = front[i].Mode;
                return true;
            }
            return false;
        }

        // ---- harm (lane npc-damage) ---------------------------------------------------------------------------------------------

        readonly ConcurrentQueue<Action<CrowdSim, double>> work = new ConcurrentQueue<Action<CrowdSim, double>>();
        /// <summary>Main thread: walkers drawn by <see cref="OpenCity.Combat.CrowdDamage"/> (down or dead), slot to generation.</summary>
        readonly Dictionary<int, int> taken = new Dictionary<int, int>();

        /// <summary>Runs <paramref name="act"/> on the worker at the start of the next tick (the simulation and its clock).</summary>
        public void OnWorker(Action<CrowdSim, double> act) => work.Enqueue(act);

        /// <summary>The simulation's clock on the main thread (s): what the worker's <c>now</c> was for the frame's tick.</summary>
        public double Now => Time.timeAsDouble - startTime;

        /// <summary>Walkers in the last tick's snapshot, nearest the focus first (<see cref="DrawnAt"/>).</summary>
        public int DrawnCount => frontCount;
        public ref readonly Walker DrawnAt(int i) => ref front[i];

        /// <summary>Where walker <paramref name="w"/> is shown at sim time <paramref name="now"/> (its glide between samples), engine frame.</summary>
        public Vector3 Presented(in Walker w, double now)
        {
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
            return Engine(rx, ry, rz);
        }

        /// <summary>Engine position of a browser-frame point, and back (flat).</summary>
        public Vector3 ToEngine(double x, double y, double z) => Engine(x, y, z);
        public void ToBrowser(Vector3 p, out double x, out double z) => Browser(p, out x, out z);

        bool Taken(int slot, int generation) => taken.TryGetValue(slot, out int g) && g == generation;

        CrowdActor ActorOf(int slot, int generation)
        {
            var actors = Sim.Actors;
            if (slot >= 0 && slot < actors.Count && actors[slot].Index == slot) return actors[slot].Generation == generation ? actors[slot] : null;
            foreach (var a in actors) if (a.Index == slot) return a.Generation == generation ? a : null;
            return null;
        }

        /// <summary>
        /// The walker in <paramref name="slot"/> goes down (main thread): no longer drawn here at once, and from the next tick held where it
        /// is, out of the simulation (the sim's Dead: not walked, not recycled, nobody steps round it).
        /// </summary>
        public void Take(int slot, int generation)
        {
            taken[slot] = generation;
            work.Enqueue((sim, now) => { var a = ActorOf(slot, generation); if (a != null && !a.Expired) a.Dead = true; });
        }

        /// <summary>
        /// A walker taken down gets up at engine point <paramref name="at"/> and runs from <paramref name="from"/>; drawn by the crowd again
        /// once <see cref="Untake"/> hands it back (when <see cref="Present"/> says the snapshot has it again).
        /// </summary>
        public void GetUp(int slot, int generation, Vector3 at, Vector3 from)
        {
            Browser(at, out double x, out double z);
            Browser(from, out double fx, out double fz);
            bool placed = !double.IsNaN(x + z) && !double.IsInfinity(x + z);
            if (double.IsNaN(fx + fz) || double.IsInfinity(fx + fz) || fx == x && fz == z) { fx = x + 1; fz = z; }
            work.Enqueue((sim, now) =>
            {
                var a = ActorOf(slot, generation);
                if (a == null || a.Expired) return;
                a.Dead = false;
                if (placed)
                {
                    a.X = x;
                    a.Z = z;
                    double y = City.GroundAt(x, a.Y, z);
                    if (!double.IsNaN(y)) a.Y = y;
                }
                a.RootX = a.X; a.RootY = a.Y; a.RootZ = a.Z;
                a.VelX = a.VelZ = 0;
                a.GroundSpeed = 0;
                a.HasSample = false;
                sim.Flee(a, fx, fz, now);
            });
        }

        /// <summary>The walker taken down died: its slot is free for someone else from the next tick (the body is CrowdDamage's).</summary>
        public void Kill(int slot, int generation)
        {
            work.Enqueue((sim, now) => { var a = ActorOf(slot, generation); if (a != null && !a.Expired) { a.Dead = false; sim.Expire(a); } });
        }

        /// <summary>Hands a walker taken down back to the crowd's drawing (or forgets a dead one).</summary>
        public void Untake(int slot, int generation) { if (Taken(slot, generation)) taken.Remove(slot); }

        /// <summary>Whether the last snapshot has the walker in <paramref name="slot"/> as that person (index into it, or -1).</summary>
        public int Present(int slot, int generation)
        {
            for (int i = 0; i < frontCount; i++) if (front[i].Slot == slot) return front[i].Generation == generation ? i : -1;
            return -1;
        }

        /// <summary>
        /// A death or a hurt among them (any thread): the walkers within <paramref name="radius"/> m hear it as a gunshot
        /// (<see cref="CrowdAlarm"/>), and those who run keep running for <paramref name="seconds"/>.
        /// </summary>
        public void Panic(Vector3 at, float radius, double seconds)
        {
            Browser(at, out double x, out double z);
            work.Enqueue((sim, now) =>
            {
                Alarms.Hear(sim, x, z, radius, now);
                double r2 = (double)radius * radius;
                foreach (var a in sim.Ambient)
                {
                    if (a.Dead || a.Expired || Alarms.IsCowering(a, now)) continue;
                    double dx = a.X - x, dz = a.Z - z;
                    if (dx * dx + dz * dz <= r2 && a.FleeUntil > now && a.FleeUntil < now + seconds) a.FleeUntil = now + seconds;
                }
                System.Threading.Interlocked.Increment(ref alarmsHeard);
            });
        }

        /// <summary>A walker steps away from a car coming at it (from engine point <paramref name="from"/>, on its line): runs off sideways.</summary>
        public void Dodge(int slot, int generation, Vector3 from)
        {
            Browser(from, out double fx, out double fz);
            work.Enqueue((sim, now) =>
            {
                var a = ActorOf(slot, generation);
                if (a == null || a.Dead || a.Expired || a.FleeUntil > now || a.Fixture != null) return;
                sim.Flee(a, fx, fz, now);
                System.Threading.Interlocked.Increment(ref dodged);
            });
        }

        int dodged;
        /// <summary>Walkers who stepped out of a car's way.</summary>
        public int Dodged => System.Threading.Volatile.Read(ref dodged);

        // ---- witnesses (lane wanted) ------------------------------------------------------------------------------------------

        /// <summary>A walker who saw a crime: stops, faces it and calls it in (<see cref="Witness"/>).</summary>
        struct Caller { public int Slot, Generation; public double Seconds, FaceX, FaceZ; }
        readonly ConcurrentQueue<Caller> callers = new ConcurrentQueue<Caller>();
        int calls;
        /// <summary>Witnesses held to make their call so far.</summary>
        public int Calls => System.Threading.Volatile.Read(ref calls);

        /// <summary>The walkers drawn at the last tick within <paramref name="radius"/> m (flat) of engine point <paramref name="at"/>, nearest first.</summary>
        public void WalkersNear(Vector3 at, float radius, List<Walker> into)
        {
            Browser(at, out double x, out double z);
            int first = into.Count;
            double r2 = (double)radius * radius;
            for (int i = 0; i < frontCount; i++)
            {
                double dx = front[i].X - x, dz = front[i].Z - z;
                if (dx * dx + dz * dz <= r2) into.Add(front[i]);
            }
            into.Sort(first, into.Count - first, Comparer<Walker>.Create((a, b) =>
                ((a.X - x) * (a.X - x) + (a.Z - z) * (a.Z - z)).CompareTo((b.X - x) * (b.X - x) + (b.Z - z) * (b.Z - z))));
        }

        /// <summary>A walker's feet as an engine position.</summary>
        public Vector3 EngineOf(in Walker w) => Engine(w.X, w.Y, w.Z);

        /// <summary>False once the person in <paramref name="slot"/> is someone else (the slot was recycled); a walker not drawn
        /// now still counts as there.</summary>
        public bool Still(int slot, int generation)
        {
            for (int i = 0; i < frontCount; i++) if (front[i].Slot == slot) return front[i].Generation == generation;
            return true;
        }

        /// <summary>
        /// Holds the walker in <paramref name="slot"/> (if still that person and not running from something) for
        /// <paramref name="seconds"/>, facing engine point <paramref name="face"/>, in mode "report" (any thread; applied at the next tick):
        /// a witness on the phone. The drawn pose is the caller's (<see cref="OpenCity.Wanted.WitnessGestures"/>).
        /// </summary>
        public void Witness(int slot, int generation, double seconds, Vector3 face)
        {
            Browser(face, out double x, out double z);
            callers.Enqueue(new Caller { Slot = slot, Generation = generation, Seconds = seconds, FaceX = x, FaceZ = z });
        }

        void Call(Caller c, double now)
        {
            foreach (var a in Sim.Actors)
            {
                if (a.Index != c.Slot) continue;
                if (a.Generation == c.Generation && Sim.Hold(a, c.Seconds, now, true, c.FaceX, c.FaceZ, "report")) System.Threading.Interlocked.Increment(ref calls);
                return;
            }
        }

        // ---- staged calls (lane witness-stop) -------------------------------------------------------------------------------------

        /// <summary>A witness's reaction before the phone comes out, or the end of their call (<see cref="ReactThenCall"/>, <see cref="StopCall"/>).</summary>
        struct Reaction { public int Slot, Generation; public double React, Hold, FaceX, FaceZ; public bool Cower, Stop; public StopMode Then; }
        /// <summary>What a caller does once their call is stopped: walk on (they lost the player), run, or stay down.</summary>
        public enum StopMode { WalkOn, Run, Cower }
        sealed class Reacting { public int Generation; public double Until, Hold, FaceX, FaceZ; public bool Cower; }
        readonly ConcurrentQueue<Reaction> reactions = new ConcurrentQueue<Reaction>();
        /// <summary>Worker only: the walkers reacting now (startled, or down after a stopped call), by slot.</summary>
        readonly Dictionary<CrowdActor, Reacting> reacting = new Dictionary<CrowdActor, Reacting>();
        /// <summary>How long one whose call was stopped stays down when a gun is out (s); without one they run (the sim's 5.2 s flee).</summary>
        public const double StoppedCowerSeconds = 3.5;
        /// <summary>The sim crouches a fleeing walker in place in the last 1.4 s of the flee (CrowdSim.Move): kept under that to cower.</summary>
        const double CowerLeft = 1.3;
        int reactionsStarted, callsStopped;
        public int ReactionsStarted => System.Threading.Volatile.Read(ref reactionsStarted);
        public int CallsStopped => System.Threading.Volatile.Read(ref callsStopped);

        /// <summary>
        /// A witness who saw a crime at engine point <paramref name="crime"/> (any thread; applied at the next tick): for
        /// <paramref name="react"/> s they run a few steps from it, or with <paramref name="cower"/> (a gun is out) duck where they
        /// are; then they stand facing it for <paramref name="hold"/> s on the phone (mode "report").
        /// </summary>
        public void ReactThenCall(int slot, int generation, Vector3 crime, double react, double hold, bool cower)
        {
            Browser(crime, out double x, out double z);
            reactions.Enqueue(new Reaction { Slot = slot, Generation = generation, React = react, Hold = hold, FaceX = x, FaceZ = z, Cower = cower });
        }

        /// <summary>A caller's call was stopped (any thread): they drop the call and walk on, run from engine point <paramref name="from"/>,
        /// or stay down for <see cref="StoppedCowerSeconds"/>.</summary>
        public void StopCall(int slot, int generation, Vector3 from, StopMode then)
        {
            Browser(from, out double x, out double z);
            reactions.Enqueue(new Reaction { Slot = slot, Generation = generation, FaceX = x, FaceZ = z, Stop = true, Then = then });
        }

        /// <summary>Worker: the queued reactions, then the reacting walkers' step (before the sim's).</summary>
        void React(double now)
        {
            while (reactions.TryDequeue(out var r))
            {
                CrowdActor a = null;
                foreach (var x in Sim.Actors) if (x.Index == r.Slot) { a = x; break; }
                if (a == null || a.Generation != r.Generation || a.Dead || a.Expired) continue;
                a.ActivityUntil = 0;
                if (r.Stop)
                {
                    reacting.Remove(a);
                    System.Threading.Interlocked.Increment(ref callsStopped);
                    if (r.Then == StopMode.WalkOn) continue;
                    Sim.Flee(a, r.FaceX, r.FaceZ, now);
                    if (r.Then == StopMode.Run) continue; // the sim's 5.2 s flee
                    a.FleeUntil = now + CowerLeft;
                    reacting[a] = new Reacting { Generation = a.Generation, Until = now + StoppedCowerSeconds, Cower = true };
                    continue;
                }
                Sim.Flee(a, r.FaceX, r.FaceZ, now);
                a.FleeUntil = now + (r.Cower ? CowerLeft : Math.Max(0.6, r.React));
                reacting[a] = new Reacting { Generation = a.Generation, Until = now + r.React, Hold = r.Hold, FaceX = r.FaceX, FaceZ = r.FaceZ, Cower = r.Cower };
                System.Threading.Interlocked.Increment(ref reactionsStarted);
            }
            if (reacting.Count == 0) return;
            reactedOut.Clear();
            foreach (var kv in reacting)
            {
                var a = kv.Key;
                var r = kv.Value;
                if (a.Dead || a.Expired || a.Generation != r.Generation) { reactedOut.Add(a); continue; }
                if (now < r.Until)
                {
                    if (r.Cower) a.FleeUntil = now + CowerLeft;
                    continue;
                }
                reactedOut.Add(a);
                if (r.Hold <= 0) continue;
                // the phone comes out: they stop where they are and face the crime
                a.FleeUntil = now;
                Sim.Hold(a, r.Hold, now, true, r.FaceX, r.FaceZ, "report");
            }
            foreach (var a in reactedOut) reacting.Remove(a);
        }

        readonly List<CrowdActor> reactedOut = new List<CrowdActor>();

        /// <summary>The walker in <paramref name="slot"/> as drawn at the last tick (whoever they are now).</summary>
        public bool Drawn(int slot, out Walker walker)
        {
            for (int i = 0; i < frontCount; i++)
                if (front[i].Slot == slot) { walker = front[i]; return true; }
            walker = default;
            return false;
        }

        /// <summary>The walker in <paramref name="slot"/> as drawn at the last tick, if it is still the person of <paramref name="generation"/>.</summary>
        public bool Drawn(int slot, int generation, out Walker walker) => Drawn(slot, out walker) && walker.Generation == generation;

        /// <summary>
        /// Walkers in a fast vehicle's way run; one a slow vehicle (under <see cref="GameSystems.HitReact.CarImpact.KnockSpeed"/>) has
        /// reached is shoved to its nearer side. Faster, the main thread knocks them down (<see cref="OpenCity.Combat.CrowdDamage"/>).
        /// </summary>
        void ClearTheWay(StreetVehicle v, double now)
        {
            double fx = Math.Sin(v.Yaw), fz = Math.Cos(v.Yaw), along = v.VX * fx + v.VZ * fz, speed = Math.Abs(along);
            if (speed < 0.3) return;
            double way = along < 0 ? -1 : 1, reach = speed * 1.4 + 3;
            foreach (var a in Sim.Visible)
            {
                if (a.Dead) continue;
                double dx = a.X - v.X, dz = a.Z - v.Z, ahead = (dx * fx + dz * fz) * way, side = dx * fz - dz * fx;
                if (Math.Abs(side) > v.HalfWidth + 1.2 || ahead < -v.HalfLength - 0.3 || ahead > v.HalfLength + reach) continue;
                if (speed > 3.5 && ahead > 0 && a.FleeUntil <= now && a.Fixture == null) { Sim.Flee(a, v.X, v.Z, now); Fled++; }
                double clear = v.HalfWidth + CrowdCity.BodyRadius + 0.05;
                if (speed >= GameSystems.HitReact.CarImpact.KnockSpeed) continue;
                if (Math.Abs(side) >= clear || ahead > v.HalfLength + CrowdCity.BodyRadius + speed * 0.12) continue;
                for (int k = 0; k < 2; k++)
                {
                    double to = (side >= 0 == (k == 0) ? 1 : -1) * clear, nx = a.X + (to - side) * fz, nz = a.Z - (to - side) * fx;
                    if (City.InSolid(nx, a.Y, nz, 0.1)) continue;
                    a.X = nx;
                    a.Z = nz;
                    a.Y = City.GroundAt(nx, a.Y, nz);
                    Sim.Neighbours.Moved(a);
                    Shoved++;
                    break;
                }
            }
        }

        // ---- the city's rhythm (lane day-cycle) ----

        /// <summary>The share of the tier's crowd that is out (0..1; by the hour and the weather, the session's clock).</summary>
        public double Share = 1;
        /// <summary>How the rain hurries the walkers (0 dry .. 1 rain: 18 % faster).</summary>
        public double Hurry;
        /// <summary>The camera people are watched with: walkers come and go only outside its sight (null: anywhere the kit's own distances allow).</summary>
        public Camera Eyes;

        Sight sight; // the worker's own copy
        Func<double, double, double, bool> inSight;

        /// <summary>What the camera sees of the street, flat, in the browser's frame: a wedge a little wider than the screen, and a ring round the camera.</summary>
        readonly struct Sight
        {
            const double Near = 8, Margin = 0.23; // m; rad past the screen's edge (a figure is wider than its feet, and a turn begins)
            public readonly bool Valid;
            readonly double x, z, dx, dz, cos;

            Sight(double x, double z, double dx, double dz, double cos) { Valid = true; this.x = x; this.z = z; this.dx = dx; this.dz = dz; this.cos = cos; }

            public static Sight Of(CrowdDirector crowd, Camera eyes)
            {
                if (eyes == null) return default;
                crowd.Browser(eyes.transform.position, out double x, out double z);
                Vector3 f = eyes.transform.forward;
                double length = Math.Sqrt(f.x * f.x + f.z * f.z);
                if (length < 0.2) return new Sight(x, z, 0, 1, -1); // straight down or up: all round
                double half = Math.Atan(Math.Tan(eyes.fieldOfView * Mathf.Deg2Rad / 2) * eyes.aspect) + Margin;
                return new Sight(x, z, -f.x / length, f.z / length, Math.Cos(Math.Min(Math.PI, half)));
            }

            public bool Sees(double px, double pz)
            {
                double ox = px - x, oz = pz - z, d2 = ox * ox + oz * oz;
                return d2 < Near * Near || ox * dx + oz * dz >= cos * Math.Sqrt(d2);
            }
        }

        void Step(double now, double x, double y, double z, bool onFoot, double px, double pz, double pvx, double pvz, StreetVehicle vehicle, double share, double hurry, Sight sight)
        {
            var clock = Stopwatch.StartNew();
            while (callers.TryDequeue(out var caller)) Call(caller, now);
            while (work.TryDequeue(out var act)) act(Sim, now);
            var figureJobs = jobs;
            SetPlayer(vehicle, onFoot, px, pz, pvx, pvz);
            while (joiners.TryDequeue(out var joiner)) Place(joiner, now);
            while (dangers.TryDequeue(out var danger))
            {
                Alarms.Hear(Sim, danger.X, danger.Z, danger.Radius, now);
                System.Threading.Interlocked.Increment(ref alarmsHeard);
            }
            Alarms.Hold(now);
            React(now);
            if (now >= nextSignals)
            {
                City.Signals.Update(now, x, z, Tier.DrawRadius + 60);
                nextSignals = now + 0.1;
            }
            this.sight = sight;
            Sim.Options.InView = sight.Valid ? inSight ??= (ax, ay, az) => this.sight.Sees(ax, az) : null;
            Sim.Tick(now, x, y, z, true, share, hurry);
            City.TurnBackJams(Sim);
            if (vehicle.Active) ClearTheWay(vehicle, now);
            var visible = Sim.Visible;
            onStreet.Clear();
            foreach (var a in visible)
            {
                bool crossing = a.Edge != null && a.Edge.IsCrossing;
                if (double.IsNaN(a.X + a.Z) || double.IsInfinity(a.X + a.Z)) continue; // never hand the traffic a lost walker
                if (!a.Dead && (crossing || City.OnRoad(a.X, a.Z)))
                    onStreet.Add(new StreetWalker
                    {
                        Slot = a.Index, Generation = a.Generation, X = a.X, Z = a.Z, Yaw = a.Yaw, Speed = a.GroundSpeed, Crossing = City.CrossingOf(a),
                        DirX = crossing ? a.Edge.To.X - a.Edge.From.X : 0, DirZ = crossing ? a.Edge.To.Z - a.Edge.From.Z : 0,
                    });
            }
            if (onStreet.Count > 0 || OnStreet.Length > 0) OnStreet = onStreet.ToArray();
            if (back.Length < visible.Count) back = new Walker[Math.Max(visible.Count, back.Length * 2)];
            int drawn = 0;
            for (int v = 0; v < visible.Count; v++)
            {
                var a = visible[v];
                if (a.Dead) continue; // down or dead: drawn by CrowdDamage, not walked
                int rank = drawn++;
                back[rank] = new Walker
                {
                    Slot = a.Index, Generation = a.Generation, Band = BandOf(a, rank), Rank = rank, Cast = a.CastIndex,
                    X = a.X, Y = a.Y, Z = a.Z, SX = a.SampleX, SY = a.SampleY, SZ = a.SampleZ, SampleStart = a.SampleStart,
                    SampleDuration = a.SampleDuration, HasSample = a.HasSample, Yaw = (float)a.Yaw, GroundSpeed = (float)a.GroundSpeed,
                    Moving = a.IntentMoving, OnCrossing = a.Edge != null && a.Edge.IsCrossing, Mode = a.Mode, Look = a.Look,
                };
                if (figureJobs != null && rank < figureJobs.Capacity)
                {
                    var b = figureJobs.Back;
                    b[rank] = new CrowdFigureJobs.FigureWalker
                    {
                        X = a.X, Y = a.Y, Z = a.Z, SX = a.SampleX, SY = a.SampleY, SZ = a.SampleZ, SampleStart = a.SampleStart,
                        SampleDuration = a.SampleDuration, HasSample = a.HasSample ? 1 : 0, Yaw = CityPlacement.YawDegrees(a.Yaw) * Mathf.Deg2Rad,
                        Speed = (float)a.GroundSpeed, Slot = a.Index, Band = back[rank].Band, Cast = a.CastIndex,
                    };
                }
            }
            backCount = drawn;
            PeopleCap = Sim.PeopleCap;
            if (audit) Audit(now, visible);
            if (CensusWanted) TakeCensus(visible, px, pz);
            workerMs = clock.Elapsed.TotalMilliseconds;
            if (audit && Sim.Body != null)
            {
                List<string> notes;
                lock (BodyFailures) notes = BodyFailures.Count < 20 ? new List<string>() : null;
                var b = Bodies.Audit(visible, Sim.Neighbours, City.Solids, SimAuditRadius, 0.5, onFoot, px, pz, Sim.Body.Options.PlayerRadius, notes, 20);
                lock (BodyFailures)
                {
                    SimBodies.Add(b);
                    if (notes != null) foreach (var n in notes) if (BodyFailures.Count < 20) BodyFailures.Add($"{now:F1}s simulation: {n}");
                }
            }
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

        /// <summary>A smoke's shot asks for the walkers round the player (<see cref="Census"/>, JSON objects) on the next tick.</summary>
        public volatile bool CensusWanted;
        public volatile string Census;

        /// <summary>The walkers within 9 m of the player: where (simulation frame, ground height), on the carriageway or not and on
        /// what edge (a crossing?), walking or held, and why (crossing wait, spot, a body in the way).</summary>
        void TakeCensus(List<CrowdActor> visible, double px, double pz)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var parts = new List<string>();
            foreach (var a in visible)
            {
                double dx = a.X - px, dz = a.Z - pz, d = Math.Sqrt(dx * dx + dz * dz);
                if (d > 9) continue;
                var e = a.Edge;
                parts.Add(string.Format(inv, "{{\"id\":\"{0}#{1}\",\"mode\":\"{2}\",\"x\":{3:0.00},\"y\":{4:0.00},\"z\":{5:0.00},\"fromPlayerM\":{6:0.00},\"speed\":{7:0.00}," +
                    "\"onRoad\":{8},\"edge\":\"{9}\",\"crossing\":\"{10}\",\"crossingWait\":{11},\"spot\":{12},\"held\":{13:0.0},\"fixture\":{14},\"activity\":\"{15}\"}}",
                    a.Id, a.Generation, a.Mode, a.X, a.Y, a.Z, d, a.GroundSpeed, City.OnRoad(a.X, a.Z) ? "true" : "false",
                    e != null ? e.Kind : "", e != null && e.IsCrossing ? e.Crossing : "", a.CrossingWait.HasValue ? a.CrossingWait.Value.ToString("0.0", inv) : "null",
                    a.HasSpot ? a.SpotKind : -1, a.BodyBlocked, a.Fixture != null ? "true" : "false", a.Activity));
            }
            Census = "[" + string.Join(",", parts) + "]";
            CensusWanted = false;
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
                if (a.GroundSpeed < 0.1 && City.OnRoad(a.X, a.Z))
                {
                    AuditStandingOnRoad++;
                    lock (StandingNotes)
                        if (StandingNotes.Count < 10)
                            StandingNotes.Add($"{now:F1}s {a} on {e} ({(e != null && e.IsCrossing ? "crossing" : e?.Kind)}), spot {(a.HasSpot ? a.SpotKind.ToString() : "none")}, held {a.BodyBlocked:F1}");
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
            if (jobs != null) { DrawWithJobs(now, dt); return; }
            long t0 = Stopwatch.GetTimestamp();
            int near = 0, mid = 0, farCount = 0, unrigged = 0, culled = 0;
            bool farReady = Far != null && Far.Ready, midFigures = Mid != null && Mid.Ready;
            if (farReady) Far.Begin();
            if (midFigures) Mid.Begin();
            steering.Clear();
            CollectSimBodies(Math.Min(frontCount, Tier.Near + 2 * Margin(Tier.Near)));
            fixedNear.Clear();
            int nearEdge = Tier.Near + 2 * Margin(Tier.Near), figuresCulled = 0;
            var view = FigureCull ? Camera.main : null;
            if (view != null) GeometryUtility.CalculateFrustumPlanes(view, viewPlanes);
            float midReach = Mid != null && Mid.CastShadows ? ShadowReach : 0f, farReach = Far != null && Far.CastShadows ? ShadowReach : 0f;
            for (int i = 0; i < frontCount; i++)
            {
                ref var w = ref front[i];
                if (taken.Count > 0 && Taken(w.Slot, w.Generation)) continue;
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
                        if (w.Band == CrowdBody.NearBand && FollowGait)
                        {
                            // Walked by its feet: steered now, placed once the bodies are kept apart (below).
                            Vector3 velocity = Vector3.zero;
                            if (w.HasSample && w.SampleDuration > 0 && now - w.SampleStart < w.SampleDuration + SampleHold)
                                velocity = new Vector3((float)(-(w.X - w.SX) / w.SampleDuration), 0f, (float)((w.Z - w.SZ) / w.SampleDuration));
                            rig.Steer(position, velocity, yaw, w.GroundSpeed, dt);
                            steering.Add(rig);
                            near++;
                            continue;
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
                if (w.Rank < nearEdge) fixedNear.Add((rx, rz, ry)); // a figure among the near rigs: they keep off it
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
                if (w.Band == 2) farCount++; else if (w.Band == CrowdBody.MidBand) mid++;
                if (view != null && !InView(position, figures == Mid ? midReach : farReach)) { figuresCulled++; continue; }
                figures.Add(position, yaw, w.Cast, figures.PoseFor(phase[slot], moving), tints[slot]);
            }
            if (steering.Count > 0) culled += PlaceNear(dt);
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
            FiguresCulled = figuresCulled;
            if (record) FiguresCulledSum += figuresCulled;
        }

        /// <summary>
        /// <see cref="Draw"/> with the figures on Burst jobs: the near ranks (every near walker and its band margin) here as
        /// before, each figure's tints and phase start when its slot changes hands, then the jobs place and sort the figures
        /// while this thread keeps the near rigs apart and places them.
        /// </summary>
        void DrawWithJobs(double now, float dt)
        {
            long t0 = Stopwatch.GetTimestamp();
            int near = 0, mid = 0, farCount = 0, unrigged = 0, culled = 0, candidates = 0;
            steering.Clear();
            fixedNear.Clear();
            int nearEdge = Tier.Near + 2 * Margin(Tier.Near), managedEnd = Math.Min(frontCount, Math.Min(nearEdge, jobs.Capacity));
            var view = FigureCull ? Camera.main : null;
            if (view != null) GeometryUtility.CalculateFrustumPlanes(view, viewPlanes);
            float midReach = Mid.CastShadows ? ShadowReach : 0f, farReach = Far.CastShadows ? ShadowReach : 0f;
            bool rigsReady = Rigs != null && Rigs.Ready;
            var asRig = jobs.AsRig;
            var slotTints = jobs.SlotTints;
            var jobPhase = jobs.Phase;
            for (int i = 0; i < frontCount; i++)
            {
                ref var w = ref front[i];
                if (w.Band > 2) continue;
                int slot = w.Slot;
                if (tintGeneration[slot] != w.Generation)
                {
                    tintGeneration[slot] = w.Generation;
                    jobPhase[slot] = (slot * 0.618034) % 1.0;
                    var t = tints[slot];
                    if (w.Look != null) CrowdFar.Tints(LookColors.Of(w.Look), t);
                    else for (int k = 0; k < CrowdFar.Parts; k++) t[k] = new Vector4(0.3f, 0.3f, 0.3f, 0.2f);
                    for (int k = 0; k < CrowdFar.Parts; k++) slotTints[slot * CrowdFar.Parts + k] = t[k];
                }
                if (i >= managedEnd)
                {
                    candidates++;
                    if (w.Band == 2) farCount++; else if (w.Band == CrowdBody.MidBand) mid++;
                    continue;
                }
                asRig[i] = 0;
                if (taken.Count > 0 && Taken(w.Slot, w.Generation)) { asRig[i] = 1; continue; } // drawn by CrowdDamage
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
                if (w.Band == CrowdBody.NearBand && rigsReady)
                {
                    var position = Engine(rx, ry, rz);
                    float yaw = CityPlacement.YawDegrees(w.Yaw);
                    var rig = Rigs.For(w.Slot, w.Cast);
                    if (rig != null)
                    {
                        asRig[i] = 1;
                        rig.Bind(w.Slot, w.Generation, w.Band, w.Look, position, yaw, w.GroundSpeed);
                        if (rig.Feet != null)
                        {
                            rig.Feet.quality = w.Rank < IkFull ? IkQuality : FootIK.Quality.Minimal;
                            if (rig.Feet.measure != MeasureFeet) { rig.Feet.FlushStances(); rig.Feet.measure = MeasureFeet; }
                        }
                        near++;
                        if (FollowGait)
                        {
                            Vector3 velocity = Vector3.zero;
                            if (w.HasSample && w.SampleDuration > 0 && now - w.SampleStart < w.SampleDuration + SampleHold)
                                velocity = new Vector3((float)(-(w.X - w.SX) / w.SampleDuration), 0f, (float)((w.Z - w.SZ) / w.SampleDuration));
                            rig.Steer(position, velocity, yaw, w.GroundSpeed, dt);
                            steering.Add(rig);
                            continue;
                        }
                        rig.Drive(position, yaw, w.GroundSpeed, dt);
                        if (rig.Culled) culled++;
                        continue;
                    }
                    unrigged++;
                }
                // A figure among the near ranks (a near walker without a rig yet, or the mid band's first): the rigs keep off it.
                candidates++;
                if (w.Rank < nearEdge) fixedNear.Add((rx, rz, ry));
                if (w.Band == 2) farCount++; else if (w.Band == CrowdBody.MidBand) mid++;
            }
            CollectSimBodies(managedEnd);
            var origin = FloatingOrigin.Active;
            jobs.Schedule(frontCount, managedEnd, now, dt, origin != null ? origin.OriginX : 0, origin != null ? origin.OriginZ : 0,
                view != null ? viewPlanes : null, midReach, farReach);
            if (steering.Count > 0) culled += PlaceNear(dt);
            Rigs?.ReleaseUndriven();
            jobs.Complete();
            long t1 = Stopwatch.GetTimestamp();
            if (SubmitFigures) jobs.Draw(Mid, Far, gameObject.layer);
            loopMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
            submitMs = (Stopwatch.GetTimestamp() - t1) * 1000.0 / Stopwatch.Frequency;
            int figuresCulled = Math.Max(0, candidates - jobs.MidCount - jobs.FarCount);
            Visible = frontCount;
            NearShown = near;
            NearCulled = culled;
            MidShown = mid;
            FarShown = farCount;
            Unrigged = unrigged;
            FiguresCulled = figuresCulled;
            if (record) FiguresCulledSum += figuresCulled;
        }

        /// <summary>A figure standing at <paramref name="feet"/> can show in the main camera's view (side and near planes;
        /// <paramref name="reach"/> m wider for its shadow).</summary>
        bool InView(Vector3 feet, float reach)
        {
            var c = new Vector3(feet.x, feet.y + 0.9f, feet.z);
            float r = -(1.2f + reach);
            for (int k = 0; k < 5; k++) if (viewPlanes[k].GetDistanceToPoint(c) < r) return false;
            return true;
        }

        /// <summary>The first <paramref name="end"/> walkers (the nearest ranks) at their latest tick, for the player's step.</summary>
        void CollectSimBodies(int end)
        {
            simBodies.Clear();
            if (Sim == null) return;
            simBodies.Radius = CrowdCity.BodyRadius;
            simBodies.PlayerRadius = Sim.Body != null ? Sim.Body.Options.PlayerRadius : simBodies.PlayerRadius;
            for (int i = 0; i < end; i++)
            {
                ref var w = ref front[i];
                if (w.Band <= 2) simBodies.Add(w.X, w.Z, true, w.Y);
            }
        }

        /// <summary>Seconds after its simulation leaves the carriageway that a near walker may still be drawn on it (see PlaceNear).</summary>
        public const float CrossingGrace = 2f;

        /// <summary>
        /// How long (s) past the end of a walker's glide its feet still follow it at the glide's speed: the next move comes in a
        /// frame or two later (the simulation ticks once a frame, on a worker that can run late), and a near walker that saw its
        /// walker stand still for those frames slowed, and fell behind when the next glide came in.
        /// </summary>
        public const double SampleHold = 0.1;

        /// <summary>
        /// The near rigs steered this frame: kept apart where they are drawn (each other, the figures among them, the player and
        /// the solids; browser frame), then placed. The audits and the gait record when recording. The rigs off screen.
        /// </summary>
        int PlaceNear(float dt)
        {
            spacing.Clear();
            justCrossed.Clear();
            foreach (var rig in steering)
            {
                var p = new Vector3((float)rig.Gait.X, rig.transform.position.y, (float)rig.Gait.Z);
                double wx = p.x, wy = p.y, wz = p.z, hx = rig.SimTarget.x, hy = rig.SimTarget.y, hz = rig.SimTarget.z;
                if (FloatingOrigin.Active != null)
                {
                    FloatingOrigin.Active.ToWorld(p, out wx, out wy, out wz);
                    FloatingOrigin.Active.ToWorld(rig.SimTarget, out hx, out hy, out hz);
                }
                // Kept off the carriageway only once its simulation has been off it for a while: just off a crossing, the drawn
                // walker (a little behind its simulated place) walks off by its feet, as a push under its planted feet slid them.
                if (City.OnRoad(-hx, hz)) rig.CrossedAt = Time.time;
                bool crossing = Time.time - rig.CrossedAt < CrossingGrace;
                justCrossed.Add(crossing);
                spacing.Add(-wx, wz, false, wy, crossing ? double.NaN : -hx, hz, rig.SimStill);
            }
            foreach (var (x, z, y) in fixedNear) spacing.Add(x, z, true, y);
            bool player = PlayerState(out double px, out double pz, out _, out _);
            if (Spacing)
            {
                long s0 = Stopwatch.GetTimestamp();
                spacing.Steer(dt, player, px, pz);
                spacing.Separate(player, px, pz);
                spacingTicks += Stopwatch.GetTimestamp() - s0;
            }
            int culled = 0;
            for (int i = 0; i < steering.Count; i++)
            {
                var rig = steering[i];
                if (record)
                {
                    var g = rig.Gait;
                    GaitFrames++;
                    if (g.Started) GaitStarts++;
                    if (rig.Anchored) AnchorShiftCm.Add(rig.AnchorShift * 100);
                    if (g.Pulled > 0) PullCm.Add(g.Pulled * 100);
                    GaitErrorCm.Add(g.Error * 100);
                    // The hips' drop under the pose from the last IK pass (a crouch or a lunge shows here).
                    var feet = rig.Feet;
                    if (feet != null && feet.enabled && !rig.Culled && feet.IkFrame == Time.frameCount - 1)
                    {
                        PelvisDropCm.Add(Mathf.Max(0f, -feet.PelvisOffset) * 100);
                        if (feet.LegSpan > 0.1f) HipHeightPct.Add(feet.HipsAboveGround / feet.LegSpan * 100);
                        if (g.Walking)
                        {
                            float knee = feet.StanceKneeFlex();
                            if (knee >= 0f) StanceKneeDeg.Add(knee);
                            UprightLiftCm.Add(feet.UprightLift * 100);
                        }
                    }
                }
                if (Spacing)
                {
                    double ox = -rig.SteerOffset.x, oz = rig.SteerOffset.z; // browser frame
                    spacing.Carry(i, ref ox, ref oz, dt);
                    rig.SteerOffset = new Vector3((float)-ox, 0f, (float)oz);
                }
                rig.Push(new Vector3((float)-spacing.DX[i], 0f, (float)spacing.DZ[i]));
                if ((record || FootIK.TraceWindowsOverM > 0f) && rig.PushedNow > 0.0005f)
                {
                    // What pushed it, for the pre-IK slide's causes (and the window traces from 1 mm).
                    string cause = PushCause(i, player, px, pz);
                    rig.TagPush(cause);
                    if (FootIK.TraceWindowsOverM > 0f && rig.PushedNow > 0.001f)
                        rig.Note("by" + cause + (rig.PushedNow * 100f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                }
                if (record && rig.PushedNow > 0) PushCm.Add(rig.PushedNow * 100);
                rig.Place(dt);
                if (record && rig.StoppedNow) GaitStops++;
                if (rig.Culled) culled++;
            }
            if (audit && DrawnAudit) AuditDrawn(player, px, pz);
            return culled;
        }

        /// <summary>Debug (the window traces): what pushed drawn walker <paramref name="i"/> this frame, from where it was before
        /// <see cref="DrawnSpacing.Separate"/>: P the player, W another rig, F a figure, R the carriageway, S a solid.</summary>
        string PushCause(int i, bool player, double px, double pz)
        {
            double x = spacing.X[i] - spacing.DX[i], z = spacing.Z[i] - spacing.DZ[i];
            var sb = new System.Text.StringBuilder();
            if (player && Math.Sqrt((x - px) * (x - px) + (z - pz) * (z - pz)) < spacing.Radius + spacing.PlayerRadius + spacing.Margin) sb.Append('P');
            double need = 2 * spacing.Radius + spacing.Margin;
            for (int j = 0; j < spacing.Count; j++)
            {
                if (j == i) continue;
                double xj = spacing.X[j] - spacing.DX[j], zj = spacing.Z[j] - spacing.DZ[j];
                if ((xj - x) * (xj - x) + (zj - z) * (zj - z) < need * need) sb.Append(spacing.Fixed[j] ? 'F' : 'W');
            }
            if (spacing.Off != null && spacing.Off(x, z)) sb.Append('R');
            if (City.Solids != null && City.Solids.Clearance(x, z, spacing.Y[i] + spacing.Bottom, spacing.Y[i] + spacing.Top, spacing.Radius + 0.06, out _, out _) < spacing.Radius + spacing.Margin) sb.Append('S');
            return sb.Length > 0 ? sb.ToString() : "?";
        }

        void AuditDrawn(bool player, double px, double pz)
        {
            int overlaps = 0, brushes = 0, playerOverlaps = 0;
            double minGap = double.PositiveInfinity, minPlayer = double.PositiveInfinity;
            spacing.Audit(DrawnAuditRadius, 0.5, player, px, pz, true, ref overlaps, ref brushes, ref playerOverlaps, ref minGap, ref minPlayer);
            DrawnFrames++;
            DrawnOverlaps += overlaps;
            DrawnBrushes += brushes;
            DrawnPlayerOverlaps += playerOverlaps;
            DrawnMinGap = Math.Min(DrawnMinGap, minGap);
            DrawnMinPlayerGap = Math.Min(DrawnMinPlayerGap, minPlayer);
            DrawnKeptOff += spacing.FrameKeptOff;
            double byPlayer = spacing.Radius + spacing.PlayerRadius + 0.1;
            for (int i = 0; i < spacing.Count; i++)
            {
                if (spacing.Fixed[i]) continue;
                DrawnRigs++;
                if (i < justCrossed.Count && justCrossed[i] && City.OnRoad(spacing.X[i], spacing.Z[i])) DrawnOnRoadAfterCrossing++;
                if (spacing.HasHome[i] && City.OnRoad(spacing.X[i], spacing.Z[i]) && !City.OnRoad(spacing.HX[i], spacing.HZ[i]))
                {
                    double ex = spacing.X[i] - px, ez = spacing.Z[i] - pz;
                    if (player && ex * ex + ez * ez < byPlayer * byPlayer) DrawnOnRoadByPlayer++;
                    else
                    {
                        DrawnOnRoad++;
                        lock (BodyFailures) if (BodyFailures.Count < 20) BodyFailures.Add(FormattableString.Invariant($"{Time.timeAsDouble - startTime:F1}s drawn: near rig on the carriageway at ({spacing.X[i]:F2}, {spacing.Z[i]:F2}), simulated at ({spacing.HX[i]:F2}, {spacing.HZ[i]:F2})"));
                    }
                }
                double c = City.Solids.Clearance(spacing.X[i], spacing.Z[i], spacing.Y[i] + 0.1, spacing.Y[i] + 1.75, 1.0, out _, out _);
                DrawnMinSolid = Math.Min(DrawnMinSolid, c);
                if (c < DrawnAuditRadius)
                {
                    DrawnSolidOverlaps++;
                    lock (BodyFailures) if (BodyFailures.Count < 20) BodyFailures.Add(FormattableString.Invariant($"{Time.timeAsDouble - startTime:F1}s drawn: near rig at ({spacing.X[i]:F2}, {spacing.Z[i]:F2}) capsule {c:F2} m from a solid"));
                }
            }
            if (overlaps + playerOverlaps > 0)
                lock (BodyFailures)
                    if (BodyFailures.Count < 20)
                        BodyFailures.Add(FormattableString.Invariant($"{Time.timeAsDouble - startTime:F1}s drawn: {overlaps} overlapping pairs (closest {minGap:F2} m), {playerOverlaps} rigs inside the player (closest {minPlayer:F2} m)"));
        }

        void OnShifted(Vector3 delta) => Rigs?.Shift(delta);

        void OnDestroy()
        {
            if (ReferenceEquals(PlayerMotor.Blockers, this)) PlayerMotor.Blockers = null;
            if (CrowdBody.GroundAt == (System.Func<float, float, float, float>)GroundAt) CrowdBody.GroundAt = null;
            if (shiftHooked && FloatingOrigin.Active != null) FloatingOrigin.Active.Shifted -= OnShifted;
            try { ticking?.Wait(2000); } catch (Exception) { /* the tick's own failure was reported */ }
            if (ticking == null || ticking.IsCompleted) jobs?.Dispose(); // a worker still writing its walkers keeps them
            jobs = null;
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
