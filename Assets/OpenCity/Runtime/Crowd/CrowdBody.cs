using System.Collections.Generic;
using GameSystems.Crowd;
using OpenCity.CrowdData;
using OpenCity.Player;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Crowd
{
    /// <summary>
    /// A crowd walker drawn as a rig (the near and mid bands): the CharacterCreator body with the player's locomotion controller,
    /// put where the crowd simulation presents the walker each frame. Near rigs plant their feet with the player's
    /// <see cref="FootIK"/> (which reads this body as its <see cref="ILocomotionBody"/>); mid rigs drop the IK, the face and mouth
    /// meshes, animate only while on screen and draw a coarser mesh level. The Animator plays the gait at the walker's ground
    /// speed through the gait table's rate, so the stride covers the ground walked (as the player's does).
    /// A look recolours the rig's own material instances (skin, hair and brows, top, bottom, shoes), as the browser's
    /// dress.js sets material colours: no property blocks, so the rigs stay on the SRP Batcher.
    /// A near rig walks where its own feet carry it (lane U7b, <see cref="Steer"/>, <see cref="Place"/>): a
    /// <see cref="GaitFollower"/> follows the simulation's glide along its facing at the speed the planted feet travel (the
    /// blend parameter for the stride, the playback rate for the cadence), turns only on one planted foot and about it,
    /// starts and stops with the feet together, and its root moves by the drift of the foot FootIK holds (the pose before IK
    /// put back on the pin): the animation's planted foot stays where it was put down, so the IK has nothing to hide.
    /// </summary>
    public sealed class CrowdBody : MonoBehaviour, ILocomotionBody
    {
        static readonly int SpeedId = Animator.StringToHash("Speed"), RateId = Animator.StringToHash("LocoRate"), GroundedId = Animator.StringToHash("Grounded");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int LocomotionId = Animator.StringToHash("Locomotion"), IdleId = Animator.StringToHash("Idle"),
            FootLId = Animator.StringToHash("FootL"), FootRId = Animator.StringToHash("FootR");
        /// <summary>A planted foot's drift this far (m) or more is not taken back by the root (the pin lets go and steps).</summary>
        public const float MaxAnchorShift = 0.25f;
        public const int NearBand = 0, MidBand = 1;
        /// <summary>The Mesh LOD level mid rigs draw (each level about half the triangles of the one before).</summary>
        public const int MidMeshLod = 2;

        public GaitTable gaits = new GaitTable();
        public Animator Animator { get; private set; }
        public FootIK Feet { get; private set; }
        public int Slot { get; private set; } = -1;
        public int Generation { get; private set; } = -1;
        /// <summary>0 near (IK), 1 mid (no IK, coarser), -1 unbound.</summary>
        public int Band { get; private set; } = -1;
        public bool Bound => Slot >= 0;
        /// <summary>Frame the rig was last driven (the director frees rigs it did not drive).</summary>
        public int DrivenFrame { get; private set; } = -1;

        public bool Grounded => true;
        public float PlanarSpeed { get; private set; }
        public bool TurningInPlace => false;
        public float Yaw { get; private set; }
        public Vector3 WalkVelocity { get; private set; }
        public float AnimSpeed { get; private set; }
        public float LocoRate { get; private set; } = 1f;
        public GaitTable Gaits => gaits;
        public StairSense Stairs { get; } = new StairSense();
        public float StairWeight => 0f;
        /// <summary>A near walker's stride over the clip's (GaitFollower.StrideWarp: shorter steps below the slowest walk's
        /// speed; FootIK warps the feet by it); 1 for mid rigs and the glide.</summary>
        public float StrideScale => Band == NearBand && Gait != null && Gait.Walking ? (float)Gait.StrideWarp : 1f;
        /// <summary>The shortest stride (share of the clip's) a slow near walker takes (GaitFollower.MinStrideWarp; 1 off).</summary>
        public static double MinStrideWarp = 0.6;
        /// <summary>Near walkers' roots that jumped to the simulation (over a metre in one step) since the start.</summary>
        public static int Snaps;
        /// <summary>A start begins the walk with the foot the walker stands on (its anchor) in stance, and the foot the walk
        /// lifts lets go of its standing pin (FootIK.BeginWalk); off (--crowd-start=plain) starts at the left foot's
        /// mid-stance with the pins left to the IK, as before.</summary>
        public static bool StartOnAnchor = true;

        // What happened to the walker this frame (FootIK.WindowTags): the pre-IK slide's windows filed by cause.
        public const int TagStanding = 1, TagWalking = 2, TagStarted = 4, TagStopping = 8, TagPulled = 16, TagAnchorRefused = 32,
            TagPushed = 64, TagStandTurn = 128, TagNoAnchor = 256, TagWarped = 512, TagBlend = 1024, TagSnapped = 2048, TagReplayed = 4096,
            TagPushRoad = 8192, TagPushSolid = 16384, TagPushBody = 32768;
        public static readonly string[] TagNames =
            { "standing", "walking", "started", "stopping", "pulled", "anchorRefused", "pushed", "standTurn", "noAnchor", "warped", "blend", "snapped",
              "replayed", "pushRoad", "pushSolid", "pushBody" };
        /// <summary>
        /// The root's anchor is taken in the IK pass of the frame itself (FootIK.AnchorNow): the body moves back onto the pins
        /// before the legs are solved and the root takes the same move at the next step. Off (--crowd-anchor-now=off): the
        /// next step's anchor, one frame late, as before follow-up 3.
        /// </summary>
        public static bool AnchorNow = true;
        /// <summary>
        /// A root pulled toward its simulation (GaitFollower.MaxError) keeps the pull, as a push: the anchor stands on the
        /// pins plus the pull, so the next step does not take it back only for the follower to pull again (--crowd-pull-pins=off).
        /// </summary>
        public static bool PullPins = true;
        /// <summary>
        /// A rig that takes a new person or comes into the near band starts its Animator in the state its root is in (the walk
        /// at a mid-stance, or the idle) at once, with no blend left over from the last person or band: the blend slid the
        /// feet just planted from the pose (--crowd-snap-pose=off).
        /// </summary>
        public static bool SnapPose = true;
        /// <summary>Off screen a rig's Animator stops altogether (its state machine too), not only its pose (an A/B of the near
        /// rigs' cost, --crowd-cull-complete).</summary>
        public static bool CullCompletely;
        bool snapPose;
        float yawRate;
        /// <summary>How fast the drawn walker turned at the last <see cref="Steer"/> (degrees a second, signed).</summary>
        public float YawRate => yawRate;
        /// <summary>
        /// A near rig whose Animator stands (its Idle state) while the root walks plays the walk at once, as a start does
        /// (<see cref="Steer"/>), rather than fading into it from the clip's start through the controller's Idle to Locomotion
        /// transition: the idle pose slid into the stride under feet the IK had just pinned (U7b build 7: 27 to 30 cm, the
        /// worst pre-IK windows on LOW). Off: --crowd-replay-walk=off.
        /// </summary>
        public static bool ReplayWalk = true;
        int replayedFrame = -100;
        int tags;
        public float Grade => 0f;
        public bool StairStepTo => false;

        Renderer[] renderers;
        SkinnedMeshRenderer[] skins;
        readonly List<Renderer> faceParts = new List<Renderer>();
        readonly List<(Material material, string part, string garment, float gain, float alpha)> tinted = new List<(Material, string, string, float, float)>();
        float strideScale = 1f;
        float poseClock;

        /// <summary>
        /// Animation LOD (the browser's poseHz, pedestrians.js poseDue): a mid rig is posed this many times a second, its Animator
        /// off in between and advanced by the time since its last pose when it runs; 0 poses it every frame. Near rigs always
        /// pose every frame.
        /// </summary>
        public float MidPoseHz { get; set; }

        /// <summary>
        /// The colours the stand-in body (the player prefab, OpenCity PLAYER_PRESETS.default) was exported in, per look part. The
        /// export puts a gain on some material colours (CharacterCreator's tint gain: its tinted textures are darker), so a look
        /// colour goes on as colour x (exported factor / export colour), linear, as dress.js does with userData.tint.gain.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string> StandInColors = new Dictionary<string, string>
        {
            ["skin"] = "#9e7059", ["hair"] = "#302622", ["top"] = "#b3733e", ["bottom"] = "#303b47", ["shoes"] = "#33312d",
        };

        /// <summary>The cast rigs' export colours (tools/character/crowd-casts.mjs REFERENCE): every garment one light grey.</summary>
        public static readonly IReadOnlyDictionary<string, string> CastColors = new Dictionary<string, string>
        {
            ["skin"] = "#c99a80", ["hair"] = "#4a3223", ["top"] = "#b4b4b4", ["bottom"] = "#b4b4b4", ["shoes"] = "#b4b4b4",
        };

        /// <summary>The browser cast this rig is (PEDESTRIAN_CAST index), -1 for the stand-in body.</summary>
        public int Cast { get; private set; } = -1;
        Vector3 lastPosition;

        /// <summary>The near walker's root (null until it first walks near).</summary>
        public GaitFollower Gait { get; private set; }
        /// <summary>The ground's height at an engine (x, z) for a walker the simulation has at height y (the director's street;
        /// null keeps the simulation's height).</summary>
        public static System.Func<float, float, float, float> GroundAt;
        /// <summary>This frame: how far the planted foot's drift moved the root back (m), how far a body pushed it (m).</summary>
        public float AnchorShift { get; private set; }
        public float PushedNow { get; private set; }
        /// <summary>The root has a planted foot to move by this frame.</summary>
        public bool Anchored { get; private set; }
        static readonly Dictionary<GaitTable, GaitCurve> curves = new Dictionary<GaitTable, GaitCurve>();
        bool gaitReset = true, gaitFromSim = true;
        Vector3 pushed;
        int anchorFoot = -1, anchorLock = -1;
        // Blended anchor (BlendAnchor): each foot's push since it was pinned, and its pin's id.
        readonly Vector3[] footPushed = new Vector3[2];
        readonly int[] footLock = { -1, -1 };
        readonly FootIK.AnchorFoot[] anchorFeet = new FootIK.AnchorFoot[2];
        /// <summary>The root follows both pinned feet of a double support, weighted by their contact (FootIK.AnchorFeet);
        /// false: the foot pinned first only (before U7b follow-up 2). Switch --crowd-anchor-blend=0.</summary>
        public static bool BlendAnchor = true;
        float simY;
        bool midShadows;
        /// <summary>Near rigs cast shadows (on by default; off only for an A/B smoke, --crowd-near-shadows=off).</summary>
        public bool NearShadows { get; set; } = true;
        /// <summary>
        /// A near rig that no camera drew last frame (neither the body nor its shadow) skips the Animator's retarget, IK and
        /// transform write and its foot IK, as mid rigs do; its feet re-plant when it comes back into view (on by default;
        /// --crowd-near-cull=off keeps every near rig animated).
        /// </summary>
        public bool NearCull { get; set; } = true;
        /// <summary>The near rig was off screen this frame: not posed, its foot IK off.</summary>
        public bool Culled { get; private set; }
        /// <summary>Posed and its feet planted on or off screen (a smoke's side camera filming it).</summary>
        public bool KeepAnimated { get; set; }
        int animateUntilFrame = -1;

        /// <summary>Takes the rig's parts and its own material instances. Call once, after the rig is made.</summary>
        /// <param name="exportColors">The colours the body was exported in, per look part (<see cref="StandInColors"/>, <see cref="CastColors"/>).</param>
        /// <param name="stride">The body's stride over the player's (its Humanoid scale over the player's): the player's clips
        /// cover that much ground per cycle on this body, so the gait is picked and paced for speed / stride.</param>
        public void Init(bool midCastsShadows, int cast, IReadOnlyDictionary<string, string> exportColors, float stride)
        {
            midShadows = midCastsShadows;
            Cast = cast;
            strideScale = stride > 0.5f && stride < 1.5f ? stride : 1f;
            Animator = GetComponentInChildren<Animator>(true);
            // The animation LOD turns the Animator off between poses: it keeps its state machine and pose meanwhile.
            Animator.keepAnimatorStateOnDisable = true;
            Animator.writeDefaultValuesOnDisable = false;
            Feet = GetComponentInChildren<FootIK>(true);
            renderers = GetComponentsInChildren<Renderer>(true);
            skins = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var r in renderers)
            {
                var mats = r.materials; // this rig's own instances
                foreach (var m in mats)
                {
                    string part = PartOf(m != null ? m.name : "");
                    if (part == null || !m.HasProperty(BaseColorId)) continue;
                    Color exported = m.GetColor(BaseColorId);
                    tinted.Add((m, part, GarmentOf(m.name), Gain(exported.linear, LookColors.Hex(exportColors[part], "#808080").linear), exported.a));
                }
                if (IsFacePart(r.name, mats)) faceParts.Add(r);
                if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = false;
            }
            Unbind();
        }

        /// <summary>
        /// Drops the rig's bone GameObjects (AnimatorUtility.OptimizeTransformHierarchy): the Animator poses its own skeleton and
        /// the skinned meshes read it there, so a frame writes no bone transforms and sends no transform changes, except for the
        /// eight leg bones the foot IK reads, which stay exposed. Call before <see cref="Init"/>. False (left as it was) for a
        /// rig that is not Humanoid or lacks a leg bone.
        /// </summary>
        public bool OptimizeSkeleton()
        {
            var anim = GetComponentInChildren<Animator>(true);
            if (anim == null || !anim.isHuman) return false;
            var bones = FootIK.LegBones;
            var names = new string[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                var t = anim.GetBoneTransform(bones[i]);
                if (t == null) return false;
                names[i] = t.name;
            }
            AnimatorUtility.OptimizeTransformHierarchy(anim.gameObject, names);
            var feet = GetComponentInChildren<FootIK>(true);
            if (feet != null)
                feet.RebindBones(b =>
                {
                    int i = System.Array.IndexOf(bones, b);
                    return i >= 0 ? anim.transform.Find(names[i]) : null;
                });
            SkeletonOptimized = true;
            return true;
        }

        /// <summary>The rig's bone GameObjects were dropped (<see cref="OptimizeSkeleton"/>).</summary>
        public bool SkeletonOptimized { get; private set; }

        /// <summary>
        /// The rig's renderers sample light probes and reflection probes (<paramref name="probes"/>) and write skinned motion
        /// vectors (<paramref name="motionVectors"/>): both on by default; off only for an A/B smoke of their cost
        /// (--crowd-probes, --crowd-skin-mv).
        /// </summary>
        public void RenderOptions(bool probes, bool motionVectors)
        {
            foreach (var r in renderers)
            {
                if (!probes)
                {
                    r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                    r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                }
                if (r is SkinnedMeshRenderer smr) smr.skinnedMotionVectors = motionVectors;
            }
        }

        static float Gain(Color exported, Color preset)
        {
            float p = Mathf.Max(preset.r, Mathf.Max(preset.g, preset.b)), e = Mathf.Max(exported.r, Mathf.Max(exported.g, exported.b));
            return p > 1e-4f && e > 1e-4f ? Mathf.Clamp(e / p, 0.25f, 4f) : 1f;
        }

        /// <summary>The garment id of a CharacterCreator clothing material ("Cloth_tshirt" -> "tshirt"), else null.</summary>
        public static string GarmentOf(string material)
        {
            string m = material.Replace(" (Instance)", "");
            return m.StartsWith("Cloth_", System.StringComparison.OrdinalIgnoreCase) ? m.Substring(6).ToLowerInvariant() : null;
        }

        /// <summary>The look part a material of the body shows: skin, hair, top, bottom, shoes (null: left as it is).</summary>
        public static string PartOf(string material)
        {
            string m = material.Replace(" (Instance)", "").ToLowerInvariant();
            if (m.StartsWith("skin")) return "skin";
            if (m.StartsWith("hair") || m.StartsWith("eyebrow")) return "hair";
            if (m.Contains("jacket") || m.Contains("shirt") || m.Contains("hoodie") || m.Contains("dress") || m.Contains("coat")) return "top";
            if (m.Contains("jeans") || m.Contains("skirt") || m.Contains("shorts") || m.Contains("trousers")) return "bottom";
            if (m.Contains("boots") || m.Contains("shoes")) return "shoes";
            return null;
        }

        /// <summary>Eyes, brows, lashes, teeth and tongue: a few pixels past the near band (the browser's rig-lod.js NEAR_ONLY).</summary>
        internal static bool IsFacePart(string rendererName, Material[] mats)
        {
            string n = rendererName.ToLowerInvariant();
            if (n.StartsWith("eye") || n.StartsWith("teeth") || n.StartsWith("tongue")) return true;
            foreach (var m in mats)
            {
                string mn = m != null ? m.name.ToLowerInvariant() : "";
                if (mn.StartsWith("eye") || mn.StartsWith("iris") || mn.StartsWith("cornea") || mn.StartsWith("teeth") || mn.StartsWith("tongue")) return true;
            }
            return false;
        }

        /// <summary>Takes the walker of a slot. A new person (another slot or generation) starts with their feet where they stand.</summary>
        public void Bind(int slot, int generation, int band, Look look, Vector3 position, float yaw, float groundSpeed)
        {
            bool person = slot != Slot || generation != Generation;
            bool bandChanged = band != Band;
            Slot = slot;
            Generation = generation;
            if (person)
            {
                gaitReset = gaitFromSim = true;
                transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
                lastPosition = position;
                Yaw = yaw;
                PlanarSpeed = groundSpeed;
                WalkVelocity = Vector3.zero;
                CrossedAt = float.NegativeInfinity;
                ApplyLook(look);
            }
            if (person) Note("person");
            if (bandChanged || person) SetBand(band, person);
        }

        void SetBand(int band, bool person)
        {
            int was = Band;
            Band = band;
            bool near = band == NearBand;
            Note("band" + was + ">" + band);
            // Into the near band: the root starts walking from where the rig was drawn (a new person: the simulation's place).
            if (near && was != NearBand) gaitReset = true;
            foreach (var r in renderers) r.forceRenderingOff = false;
            foreach (var r in faceParts) r.forceRenderingOff = !near;
            var shadows = (near ? NearShadows : midShadows) ? ShadowCastingMode.On : ShadowCastingMode.Off;
            foreach (var r in renderers) r.shadowCastingMode = shadows;
            foreach (var s in skins)
            {
                s.quality = near ? SkinQuality.Auto : SkinQuality.Bone2;
                // Mid rigs draw a coarser Mesh LOD level (CrowdRigBuilder's levels; none on a mesh without them).
                if (s.sharedMesh != null && s.sharedMesh.lodCount > MidMeshLod) s.forceMeshLod = (short)(near ? -1 : MidMeshLod);
            }
            Animator.enabled = true;
            Animator.speed = 1f;
            poseClock = 0f;
            // A rig just bound was hidden last frame, so a culling Animator would not pose it: it would draw one frame in the
            // last person's pose (or the bind pose). It animates regardless on its first frame in a band.
            animateUntilFrame = Time.frameCount;
            Animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            Culled = false;
            if (Feet != null)
            {
                // Leaving the near band ends the open contact windows where the last IK frame left them (logged, not dropped).
                if (!near && was == NearBand && Feet.enabled) Feet.FlushStances();
                Feet.enabled = near;
                if (near && (person || was != NearBand)) Feet.ResetFeet();
            }
        }

        /// <summary>Forgets whom the rig drew, keeping it shown (lane npc-damage: a body handed back to the crowd is bound afresh, as a
        /// new person where the simulation has them).</summary>
        public void Forget() => Slot = Generation = Band = -1;

        /// <summary>Frees the rig: hidden, not animated, its feet forgotten.</summary>
        public void Unbind()
        {
            if (Feet != null && Feet.enabled && Band == NearBand) Feet.FlushStances();
            Slot = Generation = Band = -1;
            if (renderers != null) foreach (var r in renderers) r.forceRenderingOff = true;
            if (Animator != null) Animator.enabled = false;
            if (Feet != null) Feet.enabled = false;
        }

        /// <summary>The player's clips as a <see cref="GaitCurve"/> (one per gait table).</summary>
        public static GaitCurve CurveOf(GaitTable t)
        {
            if (t == null || !t.Valid) return GaitCurve.Player();
            if (curves.TryGetValue(t, out var c)) return c;
            int n = t.gaits.Length;
            var speed = new double[n];
            var stride = new double[n];
            var duration = new double[n];
            for (int i = 0; i < n; i++) { speed[i] = t.gaits[i].speed; stride[i] = t.gaits[i].stride; duration[i] = t.gaits[i].duration; }
            c = new GaitCurve(speed, stride, duration) { MinRate = t.minRate, MaxRate = t.maxRate };
            curves[t] = c;
            return c;
        }

        /// <summary>Where the simulation had this walker at the last <see cref="Steer"/> (engine frame): its home for the drawn spacing.</summary>
        public Vector3 SimTarget { get; private set; }

        /// <summary>When (Time.time) the simulation last had this walker on the carriageway (a crossing): the drawn walker, a
        /// little behind it, walks off the crossing by its own feet for a while after (CrowdDirector.CrossingGrace).</summary>
        public float CrossedAt = float.NegativeInfinity;

        /// <summary>Where the director's soft spacing aims this walker's feet off its simulated place (engine frame, m; see
        /// CrowdDirector.SteerReach): added to the target <see cref="Steer"/> walks to.</summary>
        public Vector3 SteerOffset;

        /// <summary>The simulation had this walker standing at the last <see cref="Steer"/> (no glide): the soft spacing leaves
        /// it be and keeps its offset (DrawnSpacing.Still), so standing walkers do not shuffle.</summary>
        public bool SimStill { get; private set; }

        /// <summary>
        /// A near walker's step, first of two (<see cref="Place"/> draws it, after the director has kept the bodies apart): the
        /// root moves back by the drift of the foot FootIK held last frame (its pose before IK put back on its pin, plus any
        /// push since that foot was planted), then walks toward the simulation's <paramref name="target"/> gliding at
        /// <paramref name="velocity"/> (engine frame), turning about that foot. A walk that starts this frame starts the
        /// clip at a mid-stance.
        /// </summary>
        public void Steer(Vector3 target, Vector3 velocity, float faceYaw, float groundSpeed, float dt)
        {
            DrivenFrame = Time.frameCount;
            SimTarget = target;
            SimStill = velocity.x * velocity.x + velocity.z * velocity.z < 0.01f;
            simY = target.y;
            if (Gait == null) Gait = new GaitFollower(CurveOf(gaits));
            Gait.BodyStride = strideScale;
            Gait.MinStrideWarp = MinStrideWarp;
            if (Feet != null) Feet.AnchorOnPlanted = StartOnAnchor;
            AnchorShift = PushedNow = 0f;
            Anchored = false;
            tags = 0;
            double yaw0 = Gait.Yaw, param0 = Gait.Param;
            if (gaitReset) tags |= TagSnapped;
            if (gaitReset)
            {
                Note(gaitFromSim ? "resetSim" : "reset");
                Vector3 at = gaitFromSim ? target : transform.position;
                Gait.Reset(at.x, at.z, gaitFromSim ? faceYaw : transform.eulerAngles.y, groundSpeed);
                gaitReset = gaitFromSim = false;
                SteerOffset = Vector3.zero;
                Gait.HasPivot = false;
                pushed = Vector3.zero;
                anchorFoot = anchorLock = -1;
                footPushed[0] = footPushed[1] = Vector3.zero;
                footLock[0] = footLock[1] = -1;
                snapPose = SnapPose;
            }
            else if (BlendAnchor && Feet != null && Feet.isActiveAndEnabled && !Culled && Feet.IkFrame == Time.frameCount - 1 &&
                     Feet.AnchorFeet(anchorFeet) is int count && count > 0)
            {
                Vector3 c = Vector3.zero, pivot = Vector3.zero;
                float sum = 0f;
                for (int k = 0; k < count; k++)
                {
                    var a = anchorFeet[k];
                    // A new pin starts its foot's push over (a foot left out a while keeps its pin and its pushes).
                    if (a.LockId != footLock[a.Foot]) { footPushed[a.Foot] = Vector3.zero; footLock[a.Foot] = a.LockId; }
                    Vector3 at = a.Pin + footPushed[a.Foot];
                    c += (at - a.Raw) * a.Weight;
                    pivot += at * a.Weight;
                    sum += a.Weight;
                }
                c /= sum; pivot /= sum;
                c.y = 0f;
                if (AnchorNow && Feet.NowShiftFrame == Time.frameCount - 1)
                {
                    // The body already moved back onto the pins in the last IK pass (FootIK.AnchorNow): the root follows it.
                    c = Feet.NowShift;
                    if (Feet.NowRefused) tags |= TagAnchorRefused;
                }
                float m = c.magnitude;
                if (m < MaxAnchorShift) { Gait.Shift(c.x, c.z); AnchorShift = m; }
                else tags |= TagAnchorRefused;
                Gait.HasPivot = true;
                Gait.PivotX = pivot.x;
                Gait.PivotZ = pivot.z;
                Anchored = true;
                anchorFoot = anchorFeet[0].Foot; // the foot pinned first (a start's stance foot)
                anchorLock = anchorFeet[0].LockId;
                pushed = footPushed[anchorFoot];
            }
            else if (!BlendAnchor && Feet != null && Feet.isActiveAndEnabled && !Culled && Feet.IkFrame == Time.frameCount - 1 &&
                     Feet.Anchor(out Vector3 pin, out Vector3 raw, out int foot, out int lockId))
            {
                if (foot != anchorFoot || lockId != anchorLock) { pushed = Vector3.zero; anchorFoot = foot; anchorLock = lockId; }
                Vector3 c = pin + pushed - raw;
                c.y = 0f;
                float m = c.magnitude;
                if (m < MaxAnchorShift) { Gait.Shift(c.x, c.z); AnchorShift = m; }
                else tags |= TagAnchorRefused;
                Gait.HasPivot = true;
                Gait.PivotX = pin.x + pushed.x;
                Gait.PivotZ = pin.z + pushed.z;
                Anchored = true;
            }
            else
            {
                Gait.HasPivot = false;
                pushed = Vector3.zero;
                anchorFoot = anchorLock = -1; // a pin's pushes are kept: the pins' ids say when they are stale
            }
            bool both = Animator.isActiveAndEnabled && Animator.GetFloat(FootLId) > 0.5f && Animator.GetFloat(FootRId) > 0.5f;
            bool wasWalking = Gait.Walking;
            double x0 = Gait.X, z0 = Gait.Z;
            Gait.Step(target.x + SteerOffset.x, target.z + SteerOffset.z, velocity.x, velocity.z, faceYaw, dt, LocoPhase(out bool animIdle), both);
            if (PullPins && Gait.Pulled > 1e-4)
            {
                // The follower pulled the root toward the simulation (settle, MaxError): the pins keep the pull as they keep a push.
                var pull = new Vector3((float)Gait.PullX, 0f, (float)Gait.PullZ);
                pushed += pull;
                footPushed[0] += pull; footPushed[1] += pull;
            }
            yawRate = dt > 1e-5f ? (float)GaitFollower.Delta(yaw0, Gait.Yaw) / dt : 0f;
            StoppedNow = wasWalking && !Gait.Walking;
            if (StoppedNow) Note("stop");
            if (Gait.Started && Animator.isActiveAndEnabled)
            {
                // The foot the walker stands on (pinned first) stays down: the walk starts at its mid-stance, the other foot
                // swinging; that foot's standing pin lets go into the swing.
                int stance = StartOnAnchor && Anchored && anchorFoot == 1 ? 1 : 0;
                Animator.Play(LocomotionId, 0, (float)GaitFollower.MidStance[stance]);
                if (StartOnAnchor && Feet != null && Feet.isActiveAndEnabled) Feet.BeginWalk();
                Note("start" + stance);
            }
            else if (ReplayWalk && Gait.Walking && animIdle && Time.frameCount - replayedFrame > 10)
            {
                // Walking with the Animator still standing (a new person or a root reset that walks on, a start the Animator
                // missed): the walk starts here as at a start, not by the controller's fade from the clip's start.
                replayedFrame = Time.frameCount;
                int stance = StartOnAnchor && Anchored && anchorFoot == 1 ? 1 : 0;
                Animator.Play(LocomotionId, 0, (float)GaitFollower.MidStance[stance]);
                if (StartOnAnchor && Feet != null && Feet.isActiveAndEnabled) Feet.BeginWalk();
                tags |= TagReplayed;
                Note("replay" + stance);
            }
            if (snapPose)
            {
                // A new person or the near band's first step: the Animator starts in the root's state at once (the walk at a
                // mid-stance, the idle), with no blend left from before; the feet start over from that pose.
                snapPose = false;
                if (Animator.isActiveAndEnabled && !Gait.Started)
                {
                    var st = Animator.GetCurrentAnimatorStateInfo(0);
                    bool blending = Animator.IsInTransition(0);
                    if (Gait.Walking && (blending || st.shortNameHash != LocomotionId))
                    {
                        Animator.Play(LocomotionId, 0, (float)GaitFollower.MidStance[0]);
                        Note("snapWalk");
                    }
                    else if (!Gait.Walking && (blending || st.shortNameHash != IdleId))
                    {
                        Animator.Play(IdleId, 0, 0f);
                        Note("snapIdle");
                    }
                    if (Feet != null && Feet.isActiveAndEnabled) Feet.ResetFeet();
                }
            }
            if (!Gait.Walking) tags |= TagStanding;
            else tags |= TagWalking;
            if (Gait.Started) tags |= TagStarted;
            if (Gait.Stopping || StoppedNow) tags |= TagStopping;
            if (Gait.Pulled > 1e-4) tags |= TagPulled;
            if ((Gait.X - x0) * (Gait.X - x0) + (Gait.Z - z0) * (Gait.Z - z0) > 1.0)
            {
                // The root jumped to the simulation (GaitFollower.Snap): the feet start over from the pose, as after a cull. Their
                // pins were left where the body was, and a catch-up step from there reached for them with a straight leg (the
                // 'kick' in U7b's build 3 sequences).
                tags |= TagSnapped;
                Snaps++;
                Note("snap");
                if (Feet != null && Feet.isActiveAndEnabled) Feet.ResetFeet();
            }
            if (!Gait.Walking && System.Math.Abs(GaitFollower.Delta(yaw0, Gait.Yaw)) > 0.01) tags |= TagStandTurn;
            if (Gait.Walking && !Anchored) tags |= TagNoAnchor;
            if (Gait.Walking && Gait.StrideWarp < 0.99) tags |= TagWarped;
            if (Gait.Walking && System.Math.Abs(Gait.Param - param0) > 0.002) tags |= TagBlend;
        }

        /// <summary>This frame's step ended a walk (the feet came together).</summary>
        public bool StoppedNow { get; private set; }

        /// <summary>Debug: an event for the foot IK's window traces (FootIK.TraceNote), when they are on.</summary>
        public void Note(string what)
        {
            if (FootIK.TraceWindowsOverM <= 0f || Feet == null) return;
            Feet.TraceNote = Feet.TraceNote == null ? what : Feet.TraceNote + "|" + what;
        }

        /// <summary>The measure (the director, when it records): what pushed this walker this frame (DrawnSpacing causes: R the
        /// carriageway, S a solid, P W F a body), filed in the window tags.</summary>
        public void TagPush(string cause)
        {
            if (string.IsNullOrEmpty(cause)) return;
            foreach (char ch in cause)
                tags |= ch == 'R' ? TagPushRoad : ch == 'S' ? TagPushSolid : ch == 'P' || ch == 'W' || ch == 'F' ? TagPushBody : 0;
        }

        /// <summary>What moved the pose this frame for the pre-IK slide's causes (FootIK.CauseNames), from the frame's tags.</summary>
        static int CauseOf(int t, float yawRate)
        {
            if ((t & (TagSnapped | TagReplayed)) != 0) return 0;
            if ((t & TagStarted) != 0) return 1;
            if ((t & TagStopping) != 0) return 2;
            if ((t & TagPushRoad) != 0) return 3;
            if ((t & TagPushSolid) != 0) return 4;
            if ((t & TagPushBody) != 0) return 5;
            if ((t & TagPulled) != 0) return 6;
            if ((t & TagAnchorRefused) != 0) return 7;
            if ((t & TagNoAnchor) != 0) return 8;
            if ((t & TagStandTurn) != 0) return 9;
            if ((t & TagWalking) != 0 && Mathf.Abs(yawRate) > 90f) return 10;
            if ((t & TagStanding) != 0) return 11;
            if ((t & TagWalking) != 0) return 12;
            return 13;
        }

        /// <summary>The walk clip's phase (0..1), NaN when the Animator is not in the locomotion state; <paramref name="idle"/>:
        /// it is in its Idle state.</summary>
        double LocoPhase(out bool idle)
        {
            idle = false;
            if (!Animator.isActiveAndEnabled) return double.NaN;
            var st = Animator.GetCurrentAnimatorStateInfo(0);
            idle = st.shortNameHash == IdleId;
            if (st.shortNameHash != LocomotionId) return double.NaN;
            return st.normalizedTime - System.Math.Floor(st.normalizedTime);
        }

        /// <summary>Another body (a walker, the player, a solid) pushed this one's root by <paramref name="d"/> (engine frame):
        /// its feet stay on their pins, and the next stance is planted where it was pushed to.</summary>
        public void Push(Vector3 d)
        {
            d.y = 0f;
            if (d.sqrMagnitude < 1e-12f || Gait == null) return;
            Gait.Shift(d.x, d.z);
            pushed += d;
            footPushed[0] += d; footPushed[1] += d;
            PushedNow = d.magnitude;
            if (PushedNow > 0.01f) Note("push" + PushedNow.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture));
            if (PushedNow > 0.01f) tags |= TagPushed;
        }

        /// <summary>A near walker's step, second of two: the body where its feet carried it, on the street's ground there.</summary>
        public void Place(float dt)
        {
            float x = (float)Gait.X, z = (float)Gait.Z;
            float y = GroundAt != null ? GroundAt(x, simY, z) : simY;
            var position = new Vector3(x, y, z);
            Yaw = (float)Gait.Yaw;
            var rotation = Quaternion.Euler(0f, Yaw, 0f);
            PlanarSpeed = (float)Gait.Speed;
            WalkVelocity = rotation * Vector3.forward * PlanarSpeed;
            transform.SetPositionAndRotation(position, rotation);
            lastPosition = position;
            AnimSpeed = (float)Gait.Param;
            LocoRate = (float)Gait.Rate;
            if (Feet != null)
            {
                Feet.WindowTags = tags;
                Feet.WindowCause = CauseOf(tags, yawRate);
                Feet.AnchorNow = AnchorNow && BlendAnchor;
                Feet.AnchorNowMax = MaxAnchorShift;
                Feet.SetPinPush(footPushed, footLock);
            }
            Cull();
            if (!Pose(dt)) return;
            Animator.SetFloat(SpeedId, AnimSpeed);
            Animator.SetFloat(RateId, LocoRate);
            Animator.SetBool(GroundedId, true);
        }

        /// <summary>Puts the body at this frame's presented position and heading and sets the gait from the ground speed.</summary>
        public void Drive(Vector3 position, float yaw, float groundSpeed, float dt)
        {
            DrivenFrame = Time.frameCount;
            Vector3 step = position - lastPosition;
            step.y = 0f;
            // The presented root glides straight between the simulation's samples; the gait follows the simulation's own ground
            // speed (steady) and the glide only gives the direction.
            float k = 1f - Mathf.Exp(-12f * dt);
            float speed = Mathf.Lerp(PlanarSpeed, groundSpeed, k);
            PlanarSpeed = speed;
            WalkVelocity = step.sqrMagnitude > 1e-8f ? step.normalized * speed : Vector3.zero;
            Yaw = Mathf.LerpAngle(Yaw, yaw, 1f - Mathf.Exp(-10f * dt));
            transform.SetPositionAndRotation(position, Quaternion.Euler(0f, Yaw, 0f));
            lastPosition = position;
            // The player's clips on this body: a stride of strideScale times the player's, so the gait the player would use at
            // speed / strideScale, at its playback rate.
            AnimSpeed = speed / strideScale;
            LocoRate = gaits.Valid ? gaits.Rate(Mathf.Max(AnimSpeed, 0.05f)) : 1f;
            Cull();
            if (!Pose(dt)) return;
            Animator.SetFloat(SpeedId, AnimSpeed);
            Animator.SetFloat(RateId, LocoRate);
            Animator.SetBool(GroundedId, true);
        }

        /// <summary>
        /// This frame's Animator culling and, for a near rig, whether its foot IK runs: both follow the renderers' visibility from
        /// the last frame's culling, as the Animator's own cull does, so the IK runs exactly on the frames the Animator poses.
        /// </summary>
        void Cull()
        {
            bool always = Time.frameCount <= animateUntilFrame || KeepAnimated || (Band == NearBand && !NearCull);
            var mode = always ? AnimatorCullingMode.AlwaysAnimate : CullCompletely ? AnimatorCullingMode.CullCompletely : AnimatorCullingMode.CullUpdateTransforms;
            if (Animator.cullingMode != mode) Animator.cullingMode = mode;
            if (Band != NearBand || Feet == null) return;
            bool culled = !always && !Seen();
            if (culled == Culled) return;
            Culled = culled;
            // Off screen: the open contact windows end where the last posed frame left them. Back on: the feet start over from
            // the animation (a pin from before would be metres behind).
            if (culled) Feet.FlushStances(); else Feet.ResetFeet();
            Note(culled ? "cull" : "uncull");
            Feet.enabled = !culled;
        }

        bool Seen()
        {
            foreach (var s in skins)
                if (s != null && !s.forceRenderingOff && s.isVisible) return true;
            return false;
        }

        /// <summary>Whether the rig is posed this frame (its Animator on, covering the time since its last pose).</summary>
        bool Pose(float dt)
        {
            if (Band != MidBand || MidPoseHz <= 0f)
            {
                if (!Animator.enabled) Animator.enabled = true;
                Animator.speed = 1f;
                poseClock = 0f;
                return true;
            }
            poseClock += dt;
            if (poseClock < 1f / MidPoseHz - 1e-4f)
            {
                if (Animator.enabled) Animator.enabled = false;
                return false;
            }
            if (!Animator.enabled) Animator.enabled = true;
            // This frame's update advances the Animator by deltaTime x speed: the whole time since the last pose.
            Animator.speed = dt > 1e-5f ? Mathf.Min(poseClock / dt, 8f) : 1f;
            poseClock = 0f;
            return true;
        }

        /// <summary>The floating origin moved the world by <paramref name="delta"/>.</summary>
        public void Shift(Vector3 delta)
        {
            lastPosition += delta;
            Gait?.Shift(delta.x, delta.z);
            if (Feet != null && Feet.isActiveAndEnabled) Feet.Shift(delta);
        }

        void ApplyLook(Look look)
        {
            if (look == null) return;
            var c = LookColors.Of(look);
            foreach (var (material, part, garment, gain, alpha) in tinted)
            {
                // A cast rig wears the look's own garments: each takes its colour; the stand-in maps its garments to parts.
                Color colour = garment != null && Cast >= 0 && look.Colors != null && look.Colors.TryGetValue(garment, out var g) && g.primary != null
                    ? LookColors.Hex(g.primary, "#808080")
                    : part == "skin" ? c.Skin : part == "hair" ? c.Hair : part == "top" ? c.Top : part == "bottom" ? c.Bottom : c.Shoes;
                Color lin = colour.linear * gain;
                Color srgb = lin.gamma;
                srgb.a = alpha;
                material.SetColor(BaseColorId, srgb);
            }
        }
    }

    /// <summary>The colours a crowd body shows for a look (sRGB), as the browser's dress.js sets them on its materials.</summary>
    public readonly struct LookColors
    {
        /// <summary><see cref="Top"/> is the outermost upper garment (a jacket or coat over a shirt), <see cref="Inner"/> the
        /// one under it (the top itself when there is no outer garment).</summary>
        public readonly Color Skin, Hair, Top, Bottom, Shoes, Inner;

        LookColors(Color skin, Color hair, Color top, Color bottom, Color shoes, Color inner)
        {
            Skin = skin; Hair = hair; Top = top; Bottom = bottom; Shoes = shoes; Inner = inner;
        }

        /// <summary>The far figure's parts (CrowdFar): 0 skin, 1 hair, 2 top (under any outer garment), 3 bottom, 4 shoes, 5 outer garment.</summary>
        public Color Part(int part) => part == 0 ? Skin : part == 1 ? Hair : part == 2 ? Inner : part == 3 ? Bottom : part == 4 ? Shoes : Top;

        /// <summary>
        /// The stand-in body wears a jacket, jeans and boots: its jacket shows the look's outer garment (or its top), its jeans the
        /// look's bottom garment, its boots the look's shoes or boots.
        /// </summary>
        public static LookColors Of(Look look)
        {
            string top = null, bottom = null, shoes = null, outer = null;
            if (look.Outfit != null)
                foreach (var g in look.Outfit)
                {
                    switch (g)
                    {
                        case "jacket": case "trenchcoat": outer = g; break;
                        case "tshirt": case "shirt": case "hoodie": case "dress": top = g; break;
                        case "jeans": case "skirt": case "shorts": bottom = g; break;
                        case "shoes": case "boots": shoes = g; break;
                    }
                }
            return new LookColors(Hex(look.Skin, "#d2a083"), Hex(look.HairColor, "#2b1e16"),
                Hex(Primary(look, outer ?? top), "#5a4632"), Hex(Primary(look, bottom ?? (top == "dress" ? "dress" : null)), "#2c3f5c"),
                Hex(Primary(look, shoes), "#1c1b1b"), Hex(Primary(look, top ?? outer), "#5a4632"));
        }

        static string Primary(Look look, string garment)
        {
            if (garment == null || look.Colors == null) return null;
            return look.Colors.TryGetValue(garment, out var c) ? c.primary : null;
        }

        public static Color Hex(string hex, string fallback)
        {
            if (hex != null && ColorUtility.TryParseHtmlString(hex, out Color c)) return c;
            ColorUtility.TryParseHtmlString(fallback, out Color f);
            return f;
        }
    }
}
