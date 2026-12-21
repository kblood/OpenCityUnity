using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// Humanoid foot IK for the player (Mecanim's built-in IK pass, OnAnimatorIK):
    ///  - ground: a ray under each animated ankle puts the foot on the real ground (slopes, stairs), turned to its normal; on
    ///    MEDIUM and HIGH a second ray under the ball of the foot lifts the ankle when the toes would go into a riser;
    ///  - pelvis: the hips drop by the lowest planted foot's ground correction so a leg can reach a lower step or the downhill
    ///    side (on stairs this is mostly the capsule riding on the step nosings above the tread under the body), and at once
    ///    by whatever more a pinned foot needs to stay within reach; a pin that would need more than reachMaxDrop lets go;
    ///  - foot locking: while a foot's contact curve (FootL / FootR, the clip generator's own stance windows, see
    ///    Editor/Characters/PlayerImport.cs) says planted, the ball of the foot is pinned where it landed; the heel still
    ///    rolls with the animation (the ankle is placed from the pinned ball and the animated foot rotation);
    ///  - stepper: standing (idle, a turn in place, settling after a stop) the feet stay pinned and a foot steps to where the
    ///    idle pose wants it once it is more than 11 cm or 35 degrees off, one foot at a time, on a short arc;
    ///  - stairs: on a flight (<see cref="PlayerMotor.Stairs"/>, the motor slows to one tread per step) every step is planned:
    ///    the foot lifts when the clip's contact curve lifts it and lands when the clip lands it (its phase in the
    ///    Locomotion state), on the tread the body will be over then, with the toe clear of the riser ahead and the heel off
    ///    the nosing behind, on a path that keeps heel and toe above the treads under them. A stance foot is flat on its tread
    ///    and peels its heel up (about the ball) when the hips go on. Going down the hips follow the feet (StairDownPelvis),
    ///    going up too (StairUpHips: they rise over the leading foot as the trailing heel pushes off); otherwise they ride a
    ///    line through the middles of the treads and drop below it only as far as a stance leg needs to stay within stairReach
    ///    of its length. No pin lets go there;
    ///  - up a slope: the swing foot's sole is kept clear of the rising ground until just before the clip lands it, the foot
    ///    lands heel first and its pin settles onto the ground as the clip rolls it flat, and the rear heel may rise further
    ///    through the clip's toe-off, so the rear pin holds until the clip lifts it;
    ///  - reach: a foot not pinned is kept within swingReach of its leg from where the hips are this frame (KeepInReach).
    /// Measures planted-foot drift: per stance, the largest horizontal distance the final ball-of-foot bone moved from where
    /// it planted, and the same for the animation alone (no lock), by route segment; see <see cref="Drift"/>.
    /// Tiers: MINIMAL one ray per foot, no ground alignment; LOW one ray with alignment; MEDIUM and HIGH two rays per foot.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public sealed class FootIK : MonoBehaviour
    {
        public enum Quality { Minimal, Low, Medium, High }

        public Quality quality = Quality.High;
        public bool ik = true;
        public bool lockFeet = true;
        public LayerMask groundMask = ~(1 << 2) & ~Tiers.PhysicsLayers.StreetSolidMask; // everything but Ignore Raycast (the player's own layer)
        public float rayUp = 0.6f, rayDown = 1.0f;
        [Tooltip("A pinned foot lets go when the animation wants it farther than this from the pin (m).")]
        public float releaseDistance = 0.3f;
        public float releaseTime = 0.12f;
        [Tooltip("Stopping out of shortened steps (PlayerMotor.StrideScale), the feet go back to the clip's step length over this long (s), as the Animator fades to standing.")]
        public float strideRelease = 0.3f;
        public float stepTrigger = 0.11f, stepYawTrigger = 35f, stepDuration = 0.28f, stepHeight = 0.07f;
        [Tooltip("A pin the pose has left releaseDistance behind is lifted to the pose in a step this long (s), never slid.")]
        public float catchUpDuration = 0.16f;
        [Tooltip("A step starts at most this far (m, level) from where the pose wants the ball: a pin left metres away (a crowd walker's root snapped back to its simulation, a long frame) is not reached for with a straight leg (U7b: the 'kick').")]
        public float stepFromMax = 0.6f;
        public float pelvisSmoothTime = 0.07f, pelvisMaxDrop = 0.4f, swingYRate = 25f;
        [Tooltip("A foot in the air off the flights is kept within this fraction of the leg from its hip: up a ramp the rear foot lifting off below the clip's flat ground otherwise pulled the leg past straight.")]
        public float swingReach = 0.99f;
        [Tooltip("The pelvis drops at once when a foot goal is farther from its hip than this fraction of the leg length, so a pinned foot is never pulled off its pin by a straight leg.")]
        public float reachFraction = 0.97f;
        [Tooltip("How much lower than the ground correction the hips may go to keep a pinned foot in reach before it lets go (m).")]
        public float reachMaxDrop = 0.08f;
        [Tooltip("Walking, the hips rise (at most uprightMaxLift) until each leg is this fraction of its length from hip to ankle; 0 turns it off. A crowd walker's shortened slow stride (PlayerMotor.StrideScale) bent the knees through the whole cycle (U7b follow-up 2: the crouch).")]
        public float uprightReach = 0f;
        [Tooltip("Most the upright lift raises the hips (m).")]
        public float uprightMaxLift = 0.08f;

        [Header("Stairs")]
        [Tooltip("Plan each step onto a tread on a flight (needs PlayerMotor's stair sensing).")]
        public bool stairSteps = true;
        [Tooltip("Ball of the foot to the back of the heel and to the toe tip, along the foot (m): where a foot fits on a tread.")]
        public float heelBehindBall = 0.19f, toeBeyondBall = 0.07f;
        [Tooltip("Gap kept between a foot and a riser (m); how far a heel or toe may stick out over a nosing (m).")]
        public float riserClearance = 0.015f, nosingOverhang = 0.03f;
        [Tooltip("How far ahead of the hips (m) a foot lands on a stair.")]
        public float stairLead = 0.14f;
        public float stairArc = 0.06f, stairCrouch = 0.05f;
        [Tooltip("A stance leg on a stair is never longer than this fraction of the leg (hip to ankle).")]
        public float stairReach = 0.94f;
        [Tooltip("A planted foot on a flight that the hips could only reach by dropping more than this (m), one left behind turning round on the flight, is lifted in a catch-up step to beside the body (one foot at a time) instead of pulling the hips down to it.")]
        public float stairLetGoDrop = 0.3f;
        public float maxHeelRise = 40f, heelRiseRate = 240f;
        [Tooltip("Walking off the flights: how far (degrees) a pinned foot's heel may rise about the ball to keep the ankle in reach before the pin lets go (the rear foot up a ramp). While the clip's contact curve falls (its toe-off) the heel may rise up to maxHeelRise, so a straight rear leg waits for the clip's lift instead of letting go a few frames early.")]
        public float flatHeelRise = 25f;

        [Header("Up a slope")]
        [Tooltip("Up a slope the swing foot's sole (heel and ball) is kept this far (m) above the ground under it at a grade of uphillLeanGrade (scaled by the grade, from early in the swing until uphillLandTime before the clip lands it), and never in it. The clip's swing is made for flat ground: up a 15 degree ramp the landing foot skimmed the rising ground for its last 5 or 6 frames before the clip landed it, so both feet looked down for a third of the stride. With 4 cm the far foot (seen from the side) still hung 3 to 6 cm over the ramp for its last 5 frames at 30 fps and read as down.")]
        public float uphillSwingClear = 0.07f;
        public float uphillLandTime = 0.1f;
        [Tooltip("Up a slope a foot lands heel first: it is pinned where the swing left it and the ball comes down as the clip rolls the foot flat, the heel kept on the ground, until the ball is on the ground (it was pinned where the clip's ball was, in the air or in the ramp, and the heel went into the ramp).")]
        public bool uphillHeelLanding = true;

        [Header("Down a slope")]
        [Tooltip("Down a slope the knees stay soft: the hips are at least this far (m) below the walk's height at a grade of downhillGrade (scaled by the grade). Down the stub's 25 degree ramp the hips went from 3 cm to 26 cm below it at every footfall: the body straightened over the stance foot, then fell onto the next one.")]
        public float downhillCrouch = 0.12f;
        public float downhillGrade = 0.47f;
        [Tooltip("Down a slope the hips climb in the world at most this fast (m/s) at downhillGrade (they still drop at once to keep a foot in reach). Between footfalls down the 25 degree ramp they rose 6 cm while the body went down.")]
        public float downhillRiseRate = 0f;
        [Tooltip("Down a slope a pinned foot stays flat-ish on the ground: its heel is at most this far (degrees, about the ball) over the sole lying flat on the ground while it bears the weight, rising to downhillToeOffRise while the other foot is down too (the push-off), at heelRiseRate; scaled by the downhill weight. The clip's toe-off is made for a leg trailing far behind on the flat: down the 25 degree ramp the rear foot stood on its toes (the heel 47 degrees up, the ankle 8 cm over the flat foot's) and the leg folded to 0.64.")]
        public float downhillHeelRise = 6f, downhillToeOffRise = 12f;
        [Tooltip("Down a slope a foot pinned with its ball over the ground (the clip lands the right foot toe up, 6 cm higher than the left down the 25 degree ramp) is settled onto it as on the way up (uphillHeelLanding, SettlePin), and a ball pinned in the ramp rises onto it (settleRiseRate).")]
        public bool downhillSettle = true;
        [Tooltip("Down a slope a ball pinned in the ground (the left foot's, 3 cm in the 25 degree ramp) rises onto it this fast (m/s).")]
        public float settleRiseRate = 0.4f;

        [Header("Stairs down")]
        [Tooltip("Going down a flight the hips follow the feet, not the tread line: they sit as high as the lowest planted leg at this length allows (hip to ankle over the leg), so a stance leg straightens as the weight comes onto it.")]
        public bool stairDownFollowsFeet = true;
        public float stairDownStand = 0.955f;
        [Tooltip("Going down: the leg reaching down to its tread is at most this long, so the hips lower (the stance knee bends) as the swing foot reaches down, and the reaching leg is nearly straight as it lands.")]
        public float stairDownSwingReach = 0.985f;
        [Tooltip("Going down: no planted leg is longer than this.")]
        public float stairDownReach = 0.99f;
        [Tooltip("Going down, a foot lands on the ball with the heel this far up (degrees) and lowers it as the weight comes on.")]
        public float stairDownLandRise = 16f;
        [Tooltip("Going down: when (in the swing, 0..1) the foot starts down from the height it lifted to.")]
        public float stairDownReachStart = 0.15f;
        [Tooltip("Hips at most this far (m) above the walk's own height over the highest planted tread (never taller than on the flat).")]
        public float stairDownCeiling = 0.02f;
        [Tooltip("Going down, a heel that landed raised lowers at this rate (degrees per second): the weight acceptance.")]
        public float stairDownHeelRate = 120f;
        [Tooltip("Going down, the hips climb at most this fast (m/s): level while the body passes over the stance foot, never a bob up. Out of a crouch they climb at stairDownRecoverRate.")]
        public float stairDownRiseRate = 0.03f;
        [Tooltip("Going down, the hips climb at stairDownRecoverRate (m/s) while the leading planted leg is shorter than this (out of a crouch: the first step off a landing, step-to).")]
        public float stairDownCrouch = 0.9f, stairDownRecoverRate = 0.35f;

        [Header("Stairs up")]
        [Tooltip("Going up a flight the hips follow the feet, not the tread line: they rise (at most stairUpRiseRate, m/s) until the leading planted leg (the higher tread) is stairUpStand of its length, no higher than the walk's own height over that tread plus stairUpCeiling (m); the trailing foot's heel rises (up to maxHeelRise) to keep that leg within stairUpReach, and only past that do the hips wait for it. The leading knee is bent as the foot lands a tread up and straightens as the body rises over it; the trailing leg pushes off nearly straight, heel up (it was crouched at 0.93 of the leg with both knees bent through the double support).")]
        public bool stairUpFollowsFeet = true;
        public float stairUpStand = 0.965f, stairUpReach = 0.98f, stairUpCeiling = 0.02f, stairUpRiseRate = 0.6f;
        [Tooltip("Going up a flight (with stairUpFollowsFeet), the swing foot is carried stairUpArc (m) over its tread and put down onto it in the last stairUpPlace of the swing. With 6 cm and the last quarter it hung a few centimetres over the tread for 6 frames at 30 fps before the clip landed it, so it looked down early and both feet looked down for 10 to 12 frames per step.")]
        public float stairUpArc = 0.09f, stairUpPlace = 0.2f;

        [Header("Lean")]
        [Tooltip("Forward pitch of the body (degrees) walking down a flight, up a flight, and up a ramp of uphillLeanGrade (scaled by the grade).")]
        public float stairDownLean = 5f, stairUpLean = 7f, uphillLean = 5f;
        public float uphillLeanGrade = 0.27f, leanRate = 25f;
        [Tooltip("On a flight the head turns down toward the treads stairLookAhead (m) ahead: this much of the way going down, stairLookUp going up (Mecanim look-at weight; the eyes do the rest).")]
        public float stairLookDown = 0.45f, stairLookUp = 0.25f, stairLookAhead = 1.6f;
        [Tooltip("Measure how deep heel and toe go below the ground under them (2 rays per foot per frame; smoke routes).")]
        public bool measureClearance;
        [Tooltip("Keep the drift logs (stances, contact windows, let-go leads) in the late update. Off for a crowd rig outside a smoke: reading the posed bones each frame was most of a near rig's foot IK time.")]
        public bool measure = true;

        /// <summary>Steps are being planned onto treads (a flight under or just ahead).</summary>
        public bool StairMode { get; private set; }
        /// <summary>Planned steps (stairs, or a standing step there).</summary>
        public int PlannedSteps { get; private set; }
        /// <summary>Every planned landing: how far up and along it went, and where on its tread the ball landed.</summary>
        public readonly List<Landing> Landings = new List<Landing>();
        public struct Landing { public string Segment, Foot; public float Rise, Run, Offset, Tread; public bool Standing; }
        /// <summary>Deepest a sole point went below the ground under it, per segment: stance toe, stance heel, swing toe, swing heel (m).</summary>
        public readonly Dictionary<string, float[]> Clearance = new Dictionary<string, float[]>();

        /// <summary>Route segment the drift samples are filed under (walk, jog, stairs...).</summary>
        public string Segment = "";
        public readonly DriftLog Drift = new DriftLog();
        /// <summary>
        /// The acceptance measure: drift over each contact window, that is while the clip's contact curve says the foot is planted
        /// (or the foot is pinned while standing), whether or not the pin holds. A pin that lets go inside the window (a straight
        /// leg, the pose leaving it behind) does not end the window, so a foot that slides after letting go counts here, which
        /// <see cref="Drift"/> (pinned frames only) cannot see. A window ends when the contact ends, the foot steps, or it is
        /// pinned anew (a new plant). <see cref="DriftLog.Stance.LetGo"/> marks windows in which the pin let go.
        /// </summary>
        public readonly DriftLog ContactDrift = new DriftLog();
        /// <summary>
        /// Debug (the crowd smoke): contact windows whose pose before IK slid at least this far (m) are written to
        /// <see cref="WindowTraces"/> frame by frame (0: off): the time, the root, the clip's ball, the pin, the contact curve,
        /// the foot's state, the idle blend, the clip phase, the Animator's Speed and LocoRate and the window's tags so far.
        /// </summary>
        public static float TraceWindowsOverM;
        public static readonly List<string> WindowTraces = new List<string>();
        public const int MaxWindowTraces = 64;
        /// <summary>At most this many traced windows per set of tags, so the first walkers' windows do not fill the list.</summary>
        public const int MaxTracesPerTags = 4;
        static readonly Dictionary<int, int> tracesPerTags = new Dictionary<int, int>();
        /// <summary>
        /// Debug (with <see cref="TraceWindowsOverM"/>): what the walker's motor did this frame (a reset, a band change, a cull, a
        /// start), written into the next IK frame's trace rows and cleared there.
        /// </summary>
        public string TraceNote;
        // The last frames of this rig (both feet, the Animator's state), put before a traced window: what led up to it.
        readonly string[] traceRing = new string[24];
        int traceRingAt;
        string traceNoteNow, traceAnim;
        /// <summary>
        /// For each contact window whose pin let go: how long before the clip's own lift (its contact curve falling under 0.5)
        /// the pin let go (s), filed by the segment the window started in. Just before the lift is an early toe-off that the
        /// swing takes over; a long lead is a re-step inside the stance. Capped at <see cref="LetGoLeadCap"/> (standing).
        /// </summary>
        public readonly List<KeyValuePair<string, float>> LetGoLead = new List<KeyValuePair<string, float>>();
        public const float LetGoLeadCap = 1.5f;
        public int Releases { get; private set; }
        /// <summary>
        /// Lane U7b crowd: what happened to the walker this frame, as bits its motor sets (CrowdBody.Tag*), ORed into each open
        /// contact window with FootIK's own (<see cref="TagHeldLifted"/>), so <see cref="ContactDrift"/>'s pre-IK slide can be filed
        /// by cause (<see cref="DriftLog.Stance.Tags"/>).
        /// </summary>
        public int WindowTags;
        /// <summary>A window's foot stayed pinned while walking with the clip's contact curve under 0.5 (the clip lifted it).</summary>
        public const int TagHeldLifted = 1 << 16;
        /// <summary>
        /// Lane U7b follow-up 3: what moved the pose this frame, as an index into <see cref="CauseNames"/> the crowd motor sets
        /// (-1: nobody files it). Each contact window adds up its pose's frame-to-frame slide per cause
        /// (<see cref="DriftLog.Stance.Cause"/>), so a window over the limit says what slid it.
        /// </summary>
        public int WindowCause = -1;
        public static readonly string[] CauseNames =
            { "snap", "start", "stop", "pushRoad", "pushSolid", "pushBody", "pulled", "refused", "noAnchor", "standTurn", "walkTurn", "stand", "walk", "other" };

        /// <summary>
        /// Lane U7b follow-up 3 (crowd walkers): the root's anchor is taken in the IK pass of the frame itself, not the next
        /// frame's step. The pinned feet's pose (<see cref="AnchorFeet"/>, each pin plus the push its walker took since it was
        /// planted, <see cref="SetPinPush"/>) is put back on the pins by moving the body before the IK solves the legs, and the
        /// walker's root takes the same move at its next step (<see cref="NowShift"/>). The anchor one frame late let a pose jump
        /// (a start's or a stop's clip change, the blend parameter's step at a stop) slide the planted foot for that frame:
        /// the pre-IK slide's start, stop and blend tails.
        /// </summary>
        public bool AnchorNow;
        /// <summary>A move this far (m) or more is refused (the pin lets go and steps), as the walker's own anchor.</summary>
        public float AnchorNowMax = 0.25f;
        /// <summary>The body's move in the IK pass of frame <see cref="NowShiftFrame"/> (horizontal, world).</summary>
        public Vector3 NowShift { get; private set; }
        public int NowShiftFrame { get; private set; } = -1;
        /// <summary>The move of frame <see cref="NowShiftFrame"/> was refused (over <see cref="AnchorNowMax"/>).</summary>
        public bool NowRefused { get; private set; }
        readonly Vector3[] pinPush = new Vector3[2];
        readonly int[] pinPushLock = { -1, -1 };
        readonly AnchorFoot[] nowFeet = new AnchorFoot[2];

        /// <summary>Each foot's push since it was pinned (left, right) and the pin it belongs to (<see cref="Foot.LockId"/>).</summary>
        public void SetPinPush(Vector3[] push, int[] lockIds)
        {
            for (int i = 0; i < 2; i++) { pinPush[i] = push[i]; pinPushLock[i] = lockIds[i]; }
        }

        /// <summary>The same-frame anchor (<see cref="AnchorNow"/>): the body and both feet's poses moved by the pins' drift.</summary>
        void AnchorPoseNow()
        {
            int n = AnchorFeet(nowFeet);
            if (n == 0) return;
            Vector3 c = Vector3.zero;
            float sum = 0f;
            for (int k = 0; k < n; k++)
            {
                var a = nowFeet[k];
                Vector3 at = a.Pin + (a.LockId == pinPushLock[a.Foot] ? pinPush[a.Foot] : Vector3.zero);
                c += (at - a.Raw) * a.Weight;
                sum += a.Weight;
            }
            c /= sum;
            c.y = 0f;
            NowShiftFrame = Time.frameCount;
            NowRefused = c.magnitude >= AnchorNowMax;
            if (NowRefused) { NowShift = Vector3.zero; return; }
            NowShift = c;
            bodyPos += c;
            anim.bodyPosition = bodyPos;
            left.AnimPos += c;
            right.AnimPos += c;
        }
        /// <summary>
        /// <see cref="Anchor"/> stands only on a foot the clip has planted while walking (crowd walkers, whose root moves by
        /// it): a pin the clip has lifted out of (a standing pin as the walk starts) would carry the root back with the swing.
        /// </summary>
        public bool AnchorOnPlanted;
        bool walkStart;
        /// <summary>The most of a step one frame shows (s): the time of a frame at 20 frames a second.</summary>
        const float StepFrameMax = 0.05f;
        /// <summary>ResetFeet ran: the next IK pass starts the feet from the pose (their last output may be metres away).</summary>
        bool fresh;
        // the step length over the clip's (StrideNow): now, as walked last, how much of that is still held, its way in the root's frame
        float strideNow = 1f, strideWalked = 1f, strideHold;
        Vector3 strideWay = Vector3.forward;
        /// <summary>Steps that would have started farther than stepFromMax from the pose (started that far instead).</summary>
        public int FarSteps { get; private set; }
        /// <summary>
        /// The walker starts walking this frame at a mid-stance (CrowdBody: the walk clip played from there, no blend out of the
        /// idle pose): from this frame the feet are walking ones (no idle blend), and a standing pin the clip now has in the air
        /// lets go into its swing instead of holding until the pose leaves it <see cref="releaseDistance"/> behind.
        /// </summary>
        public void BeginWalk() => walkStart = true;
        /// <summary>Debug: when set, frames with a straight stance leg are described here.</summary>
        public List<string> ReachTrace;
        /// <summary>Debug: when set, every frame near a flight is described here (CSV, see StairTraceHeader).</summary>
        public List<string> StairTrace;
        public const string StairTraceHeader = "frame,t,rootZ,rootY,weight,mode,phase,speed,rate,animSpeed,pelvis,target,reach,L.state,L.z,L.y,L.rise,L.contact,L.stretch,L.u,R.state,R.z,R.y,R.rise,R.contact,R.stretch,R.u,descend,idle,turning,yaw";
        /// <summary>Debug: when set, every frame's final pose (world bone positions after IK) is described here (CSV, see
        /// <see cref="PoseTraceHeader"/>); tools/character/pose-sheet.py draws side-view stick figures from it. After the bones:
        /// the Locomotion phase, each foot's lift up a slope (m), its swing fade and uphill weight, how far KeepInReach pulled
        /// it in (m), PlayerMotor.StrideScale and the downhill weight.</summary>
        public List<string> PoseTrace;
        static readonly HumanBodyBones[] TraceBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
        };
        public static string PoseTraceHeader
        {
            get
            {
                var sb = new System.Text.StringBuilder("frame,t,segment,rootX,rootY,rootZ,yaw,pelvis,stairMode,lean,L.state,R.state,L.stretch,R.stretch,L.contact,R.contact");
                foreach (var b in TraceBones) sb.Append($",{b}.x,{b}.y,{b}.z");
                sb.Append(",phase,L.lift,R.lift,L.fade,R.fade,L.uphill,R.uphill,L.cut,R.cut,stride,downhill,L.heel,R.heel,L.ankle,R.ankle,L.heelCut,R.heelCut");
                return sb.ToString();
            }
        }
        float lastReach, lastDrop;
        public int Steps { get; private set; }
        /// <summary>Pins let go because the leg was straight (part of <see cref="Releases"/>).</summary>
        public int ReachReleases { get; private set; }
        public float PelvisOffset { get; private set; }
        /// <summary>Forward pitch added to the body this frame (degrees; stairs and uphill ramps).</summary>
        public float Lean { get; private set; }
        /// <summary>Height of the hips (Mecanim's body position) over the ground: the root's on the flat and on ramps, the line
        /// through the middles of the treads on a flight.</summary>
        public float HipsAboveGround { get; private set; }
        public bool Calibrated => calibrated >= CalibrationFrames;
        /// <summary>This frame, as the IK goal was set: whether the foot is pinned, its heel over the sole lying flat on the
        /// ground (degrees about the ball, + heel up; HeelOver), and a pinned foot's ankle over its pin's ground (m).</summary>
        public bool Pinned(bool leftFoot) => (leftFoot ? left : right).Locked;
        public float HeelOverGround(bool leftFoot) => (leftFoot ? left : right).HeelOverGround;
        public float AnkleOverGround(bool leftFoot) => (leftFoot ? left : right).AnkleOverGround;

        const int CalibrationFrames = 6;
        static readonly int FootLId = Animator.StringToHash("FootL"), FootRId = Animator.StringToHash("FootR");
        static readonly int LocomotionState = Animator.StringToHash("Locomotion");

        Animator anim;
        ILocomotionBody motor;
        Transform root;
        Foot left, right;
        Foot[] feet; // { left, right }, not a new array per loop (60 crowd rigs a frame)
        int calibrated;
        float pelvisVel, idleBlend;
        // The root's height and the ground's under it last frame (for RootStep).
        float lastRootY, lastGroundY;
        bool rootTracked;
        Vector3 bodyPos;
        Quaternion bodyRot = Quaternion.identity;
        // Stairs down: 1 walking down a flight, 0 up (eased); the hips' world height (smoothed there, not against the root,
        // which rides the nosings); the ground's normal under the root (for the lean up a ramp).
        float descend, hipWorldVel, hipWorldY, look;
        int hipWorldFrame = -1;
        // Stairs up: 1 walking up a flight with the hips following the feet (eased); this frame's locomotion phase.
        float ascend, phaseNow = -1f;
        Vector3 lookAt;
        Vector3 groundNormal = Vector3.up;

        sealed class Foot
        {
            public string Name;
            public AvatarIKGoal Goal;
            public Transform Toes, UpperLeg, LowerLeg, FootBone;
            public Vector3 HipLocal, HipSum;
            public float LegLength;
            public int ContactId;
            public Vector3 BallLocal, BallSum;
            // this frame
            public Vector3 AnimPos, TargetPos, OutPos;
            public Quaternion AnimRot, TargetRot, OutRot;
            public float Contact;
            // lock / step
            public bool Planted, Locked, Stepping;
            public Vector3 LockBall, StepFrom, ReleaseOffset;
            public Quaternion LockRot, StepFromRot;
            public float StepT, StepLength, ReleaseWeight, SwingY;
            public Vector3 GroundN = Vector3.up, SwingPrev; // the ground's normal under the animated foot; last frame's target
            public Vector3 GroundAt; // the ground point under the animated ankle (with GroundN, the plane the foot is on)
            // the sole under the ball and at the back of the heel, in the IK goal frame (from the idle pose)
            public Vector3 BallSole, HeelSole, BallSoleSum, HeelSoleSum;
            // up a slope: when the foot left the ground (s), and this frame's lift of the free foot off the ground; how far
            // KeepInReach pulled it in this frame (m, for the pose trace)
            public float FreeTime = -1f, Lift, ReachCut;
            // up a slope: a pin that landed above the ground settles onto it (the plane it landed on; the ball's height there)
            public bool Settle;
            public Vector3 PinAt, PinN = Vector3.up;
            public float PinBallY;
            public int StepFrame; // the frame a step began after this frame's output was set (straight leg), else -1
            public bool SwingYSet;
            // planned steps (stairs): from the lift to the landing the clip times, onto a tread
            public bool Swinging, SwingTimed, SwingStanding, SwingReplanned;
            public Vector3 PlanWay; // the walk velocity when the step was planned
            public Vector3 PlanFrom, PlanTo;
            public Quaternion PlanFromRot, PlanToRot, LockFlat = Quaternion.identity;
            public float PlanToRise, PlanU, PlanSpan, PlanAcc, PlanLastPhase, PlanTime, HeelRise, LandPhase;
            // flat mode: degrees the heel is raised about the ball on top of the pose (HeelUp)
            public float FlatRise;
            // down a slope: the heel limit of a pinned foot (degrees, DownhillHeel), how far it lowered the heel this frame,
            // and the lowering a foot just let go carries into its swing (faded with ReleaseWeight)
            public float HeelLimit, HeelCut, ReleaseHeel;
            // after IK, for tests and traces: the heel over the flat sole (degrees, HeelOver) and a pinned foot's ankle over
            // its pin's ground (m, AnkleOver; 0 when not pinned)
            public float HeelOverGround, AnkleOverGround;
            // the idle pose (calibration): the foot flat on the ground, relative to the root
            public Quaternion FlatRel = Quaternion.identity;
            public float BallAbove, AnkleAbove, BallSide;
            // drift
            public bool InStance;
            public int LockId, StanceLockId; // a new pin is a new stance, even when it comes within one frame (a 1-frame step)
            public int LockFrame; // the frame the foot was pinned
            public Vector3 StartFinal, StartRaw;
            public float MaxFinal, MaxRaw, MaxStretch;
            public int Frames;
            // drift over the contact window (the clip's own stance, pinned or not)
            public bool InContact, ContactLetGo;
            public float ContactLetGoTime, LetGoTime = -1f; // when the window's pin let go; a let-go waiting for the clip's lift
            public string ContactSegment, LetGoSegment;
            public int ContactLockId;
            public Vector3 ContactStartFinal, ContactStartRaw;
            public float ContactMaxFinal, ContactMaxRaw, ContactMaxStretch;
            public int ContactFrames, ContactTags;
            /// <summary>The window's pose slide frame by frame, summed per <see cref="CauseNames"/> (m), and last frame's pose.</summary>
            public readonly float[] ContactCause = new float[CauseNames.Length];
            public Vector3 ContactPrevRaw, TraceLastRaw;
            public float TraceLastYaw;
            public int TraceRows;
            /// <summary>The open window's frames, when <see cref="TraceWindowsOverM"/> is on.</summary>
            public System.Text.StringBuilder ContactTrace;
            /// <summary>The rig's frames before the window opened (<see cref="TraceWindowsOverM"/>).</summary>
            public string ContactPre;
        }

        void Awake()
        {
            anim = GetComponent<Animator>();
            motor = GetComponentInParent<ILocomotionBody>();
            root = motor != null ? motor.transform : transform;
            left = new Foot
            {
                Name = "left", Goal = AvatarIKGoal.LeftFoot, ContactId = FootLId, LandPhase = 0f, Toes = anim.GetBoneTransform(HumanBodyBones.LeftToes),
                UpperLeg = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg), LowerLeg = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg),
                FootBone = anim.GetBoneTransform(HumanBodyBones.LeftFoot),
            };
            right = new Foot
            {
                Name = "right", Goal = AvatarIKGoal.RightFoot, ContactId = FootRId, LandPhase = 0.5f, Toes = anim.GetBoneTransform(HumanBodyBones.RightToes),
                UpperLeg = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg), LowerLeg = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg),
                FootBone = anim.GetBoneTransform(HumanBodyBones.RightFoot),
            };
            feet = new[] { left, right };
        }

        /// <summary>The leg bones the feet read (hip, knee, ankle, ball), left then right: what a rig with an optimized skeleton
        /// (AnimatorUtility.OptimizeTransformHierarchy) has to expose.</summary>
        public static readonly HumanBodyBones[] LegBones =
        {
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes,
        };

        /// <summary>The rig's skeleton was optimized with <see cref="LegBones"/> exposed: the feet read the exposed transforms.</summary>
        public void RebindBones(System.Func<HumanBodyBones, Transform> bone)
        {
            left.UpperLeg = bone(HumanBodyBones.LeftUpperLeg); left.LowerLeg = bone(HumanBodyBones.LeftLowerLeg);
            left.FootBone = bone(HumanBodyBones.LeftFoot); left.Toes = bone(HumanBodyBones.LeftToes);
            right.UpperLeg = bone(HumanBodyBones.RightUpperLeg); right.LowerLeg = bone(HumanBodyBones.RightLowerLeg);
            right.FootBone = bone(HumanBodyBones.RightFoot); right.Toes = bone(HumanBodyBones.RightToes);
        }

        /// <summary>Forgets pins and steps (after a teleport).</summary>
        public void ResetFeet()
        {
            foreach (var f in feet)
            {
                f.Planted = f.Locked = f.Stepping = f.InStance = f.InContact = f.SwingYSet = f.Swinging = f.Settle = false;
                f.ReleaseWeight = f.HeelRise = f.FlatRise = f.Lift = f.HeelCut = f.ReleaseHeel = f.HeelOverGround = f.AnkleOverGround = 0f;
                f.LetGoTime = f.FreeTime = -1f;
            }
            PelvisOffset = pelvisVel = hipWorldVel = descend = ascend = Lean = look = 0f;
            hipWorldFrame = -1;
            StairMode = false;
            rootTracked = false;
            fresh = true;
            motor?.Stairs.Clear();
        }

        /// <summary>The floating origin moved the world by <paramref name="delta"/>: pins, steps and drift starts move with it.</summary>
        public void Shift(Vector3 delta)
        {
            foreach (var f in feet)
            {
                f.LockBall += delta; f.StepFrom += delta; f.PlanFrom += delta; f.PlanTo += delta;
                f.StartFinal += delta; f.StartRaw += delta; f.ContactStartFinal += delta; f.ContactStartRaw += delta;
                f.OutPos += delta; f.TargetPos += delta; f.AnimPos += delta; f.SwingPrev += delta; f.SwingY += delta.y;
                f.GroundAt += delta; f.PinAt += delta; f.PinBallY += delta.y;
            }
            bodyPos += delta;
            hipWorldY += delta.y;
            lookAt += delta;
            rootTracked = false;
            motor?.Stairs.Clear();
        }

        public static Quality QualityForTier(string tier)
        {
            switch (tier)
            {
                case "MINIMAL": return Quality.Minimal;
                case "LOW": return Quality.Low;
                case "MEDIUM": return Quality.Medium;
                default: return Quality.High;
            }
        }

        /// <summary>Main-thread time of every FootIK so far (Stopwatch ticks), for the crowd's pace log: <see cref="MainTicks"/>
        /// in all, <see cref="IkTicks"/> of it in the IK pass (the rest is the late update: the drift measures).</summary>
        public static long MainTicks, IkTicks;
        /// <summary>The part of <see cref="MainTicks"/> spent in the drift measures (<see cref="measure"/>: a smoke's logs, off
        /// in a game): the late update from the measure on.</summary>
        public static long MeasureTicks;

        void OnAnimatorIK(int layer)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            AnimatorIK(layer);
            long t = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            MainTicks += t;
            IkTicks += t;
        }

        /// <summary>The legs' mean length (hip to ankle, m) once calibrated, else 0: the hips' height above the ground in leg
        /// lengths (<see cref="HipsAboveGround"/> over it) says whether a walker stands tall or crouches.</summary>
        public float LegSpan => Calibrated && left != null && right != null ? (left.LegLength + right.LegLength) * 0.5f : 0f;

        /// <summary>The frame of the last IK pass (the one <see cref="Anchor"/> reads).</summary>
        public int IkFrame { get; private set; } = -1;

        /// <summary>
        /// The foot the body stands on after the last IK pass (lane U7b: a crowd walker's root moves by it, so its feet carry it):
        /// of the pinned feet (not stepping) the one pinned first, as a foot rolling off its ball still holds the body until it
        /// lets go. <paramref name="pin"/>: where the IK holds its ball; <paramref name="raw"/>: where the animation alone put the
        /// ball (the pose before IK); <paramref name="foot"/> 0 left, 1 right; <paramref name="lockId"/> changes with every new pin.
        /// False when no foot is pinned (or before calibration).
        /// </summary>
        public bool Anchor(out Vector3 pin, out Vector3 raw, out int foot, out int lockId)
        {
            Foot best = null;
            if (Calibrated && feet != null)
                foreach (var f in feet)
                    if (f.Locked && !f.Stepping && !f.Swinging && (!AnchorOnPlanted || idleBlend > 0.5f || f.Contact > 0.5f) &&
                        (best == null || f.LockFrame < best.LockFrame)) best = f;
            if (best == null) { pin = raw = default; foot = lockId = -1; return false; }
            pin = best.LockBall;
            raw = best.AnimPos + best.AnimRot * best.BallLocal;
            foot = best == left ? 0 : 1;
            lockId = best.LockId;
            return true;
        }

        /// <summary>A pinned foot the body stands on (<see cref="AnchorFeet"/>).</summary>
        public struct AnchorFoot
        {
            public Vector3 Pin, Raw;
            public int Foot, LockId;
            public float Weight;
        }

        /// <summary>
        /// The feet the body stands on after the last IK pass, into <paramref name="into"/> (length 2), the one pinned first
        /// first when it counts; how many. Walking, both pinned feet of a double support count, each weighted by how far its
        /// contact curve is past half (0 at 0.5, 1 at 1): the foot rolling off hands the body to the one landing over the
        /// double support. With <see cref="Anchor"/>'s single foot (the one pinned first until it let go) the landing foot's
        /// pose drifted off its pin until then, up to 7 cm at a brisk walk (U7b follow-up 2, the pre-IK slide's
        /// 'walking|blend' tail), and the root jumped back by as much when the anchor changed feet. Standing, the foot pinned
        /// first carries it all, as Anchor; between the two the weights follow the idle blend, so a stop or a start never
        /// switches the anchor in one frame. A foot of weight 0 is left out.
        /// </summary>
        public int AnchorFeet(AnchorFoot[] into)
        {
            if (!Calibrated || feet == null) return 0;
            Foot first = null;
            foreach (var f in feet)
                if (f.Locked && !f.Stepping && !f.Swinging && (first == null || f.LockFrame < first.LockFrame)) first = f;
            if (first == null) return 0;
            float stand = AnchorOnPlanted ? Mathf.Clamp01((idleBlend - 0.25f) * 2f) : 1f;
            int n = 0;
            for (int pass = 0; pass < 2; pass++)
                foreach (var f in feet)
                {
                    if ((pass == 0) != (f == first) || !f.Locked || f.Stepping || f.Swinging) continue;
                    float w = Mathf.Lerp(Mathf.Clamp01((f.Contact - 0.5f) * 2f), f == first ? 1f : 0f, stand);
                    if (w <= 1e-3f) continue;
                    into[n++] = new AnchorFoot
                    {
                        Pin = f.LockBall, Raw = f.AnimPos + f.AnimRot * f.BallLocal, Foot = f == left ? 0 : 1, LockId = f.LockId, Weight = w,
                    };
                }
            return n;
        }


        void AnimatorIK(int layer)
        {
            IkFrame = Time.frameCount;
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            bodyPos = anim.bodyPosition;
            bodyRot = anim.bodyRotation;
            left.AnimPos = anim.GetIKPosition(left.Goal); left.AnimRot = anim.GetIKRotation(left.Goal);
            right.AnimPos = anim.GetIKPosition(right.Goal); right.AnimRot = anim.GetIKRotation(right.Goal);
            if (Calibrated) { StrideNow(dt); WarpStride(left); WarpStride(right); }
            if (AnchorNow && Calibrated && ik && lockFeet && !fresh) AnchorPoseNow();
            if (!Calibrated || !ik || left.Toes == null || right.Toes == null || left.UpperLeg == null || right.UpperLeg == null)
            {
                foreach (var f in feet) { anim.SetIKPositionWeight(f.Goal, 0f); anim.SetIKRotationWeight(f.Goal, 0f); }
                anim.SetLookAtWeight(0f);
                return;
            }
            bool grounded = motor == null || motor.Grounded;
            float speed = motor != null ? motor.PlanarSpeed : 0f;
            bool standing = speed < PlayerMotor.IdleBelow || (motor != null && motor.TurningInPlace);
            idleBlend = Mathf.MoveTowards(idleBlend, standing ? 1f : 0f, dt / 0.18f);
            float rootY = root.position.y;
            float rootStep = RootStep(rootY, grounded);

            foreach (var f in feet)
            {
                f.Contact = anim.GetFloat(f.ContactId);
                Ground(f, rootY);
                // After a reset the feet start from the pose: a foot loose while standing steps from its last output, which
                // for a rig culled or snapped meanwhile is where it was metres ago.
                if (fresh) { f.OutPos = f.SwingPrev = f.TargetPos; f.OutRot = f.TargetRot; f.SwingYSet = false; }
            }
            fresh = false;
            if (walkStart)
            {
                walkStart = false;
                idleBlend = 0f;
                foreach (var f in feet)
                    if (f.Locked && !f.Stepping && f.Contact <= 0.5f) { Release(f, f.OutPos); f.Planted = false; }
            }

            bool wasStairs = StairMode;
            StairMode = stairSteps && lockFeet && grounded && motor != null && motor.Stairs.HasFlight && motor.StairWeight > (StairMode ? 0.35f : 0.5f);
            if (StairMode && !wasStairs)
                foreach (var f in feet) if (f.Locked) { f.LockFlat = FlatOf(f, f.OutRot); f.HeelRise = HeelRiseOf(f, f.OutRot, f.LockFlat); }
            float travel = StairTravel();
            // On a flight the hips follow the feet (down: StairDownPelvis, up: StairUpHips), smoothed in the world.
            float wasFollow = Mathf.Max(descend, ascend);
            descend = Mathf.MoveTowards(descend, StairMode && stairDownFollowsFeet && travel < 0f ? 1f : 0f, dt / 0.2f);
            ascend = Mathf.MoveTowards(ascend, StairMode && stairUpFollowsFeet && travel > 0f ? 1f : 0f, dt / 0.2f);
            // The hips' velocity carries over between the paths that smooth them (the world height on a flight, the offset
            // elsewhere), also when the flight ends before the blend has eased out.
            bool followNow = StairMode && Mathf.Max(descend, ascend) > 0f, followWas = wasStairs && wasFollow > 0f;
            if (followNow && !followWas) hipWorldVel = pelvisVel;
            else if (!followNow && followWas) pelvisVel = hipWorldVel;
            UpdateLean(grounded, standing, travel, dt);
            UpdateLook(travel, dt);
            float phase = LocoPhase();
            phaseNow = phase;

            if (lockFeet && grounded)
            {
                if (StairMode)
                {
                    foreach (var f in feet)
                    {
                        // Turned round on the flight: a step still on its way to a tread the other way is planned again from
                        // where it is, toward the way the body now goes, so it does not land behind the body out of reach.
                        // Once per step, so a target that still lies behind cannot keep it in the air.
                        if (f.Swinging && !f.SwingStanding && !f.SwingReplanned && SwingAgainstTravel(f))
                        {
                            StartSwing(f, phase, f.OutPos + f.OutRot * f.BallLocal, f.OutRot, false, default, 0f);
                            f.SwingReplanned = true;
                        }
                        if (f.Swinging) AdvanceSwing(f, phase, dt); else StairPin(f, phase);
                    }
                    if (idleBlend > 0.5f) StairStepIfNeeded();
                    foreach (var f in feet) Advance(f, dt);
                }
                else
                {
                    foreach (var f in feet) { if (f.Swinging) AdvanceSwing(f, phase, dt); else Pin(f, dt); }
                    if (idleBlend > 0.5f) StepIfNeeded();
                    foreach (var f in feet) Advance(f, dt);
                }
            }
            else
            {
                foreach (var f in feet)
                {
                    if (f.Locked || f.Stepping || f.Swinging) Release(f, f.OutPos);
                    f.Planted = f.Locked = f.Stepping = f.Swinging = false;
                }
            }

            if (StairMode)
            {
                left.FlatRise = right.FlatRise = left.Lift = right.Lift = 0f;
                left.Settle = right.Settle = false;
                StairPelvisAndFeet(rootY, dt);
                return;
            }
            foreach (var f in feet) { if (f.Swinging) StairOutput(f); else Output(f, dt, grounded); }

            // Pelvis: drop by the lowest ground correction under the animated planted feet (smoothed, weighted by the contact
            // curve), so a stance leg reaches the downhill side or a lower step; a swinging foot just stays higher. A pinned foot
            // that would need the hips more than reachMaxDrop lower still lets go (the leg is straight: the foot lifts, as on a
            // stair where the stride spans several treads); the others get the drop they need at once, so a straight leg never
            // pulls a planted foot along.
            float drop = grounded ? Mathf.Max(Mathf.Min(PlantedCorrection(left), PlantedCorrection(right)), -pelvisMaxDrop) : 0f;
            foreach (var f in feet) { HeelUp(f, drop, dt, grounded); UphillClear(f, grounded); }
            float reach = 0f;
            if (grounded)
                foreach (var f in feet)
                {
                    if (f.Swinging) continue; // in the air: it may fall short
                    float need = ReachDrop(f);
                    // So may a catch-up or standing step and a foot just let go, but the hips go down to it as it lands (or its
                    // release fades): left to the landing frame they fell in that one frame (3 to 6 cm, turning at a walk).
                    float share = f.Stepping ? Smooth(0.4f, 1f, f.StepT) : f.Locked ? 1f : 1f - f.ReleaseWeight;
                    if (share < 1f)
                    {
                        reach = Mathf.Min(reach, Mathf.Max(need, drop - reachMaxDrop) * share);
                        continue;
                    }
                    if (f.Locked && need < drop - reachMaxDrop)
                    {
                        // The leg would be straight: the foot is lifted to the pose in a short step (on a stair whose stride
                        // spans several treads, or a pin left behind), never slid along the ground.
                        StartStep(f, f.LockBall, f.OutRot, catchUpDuration);
                        f.StepFrame = Time.frameCount; // this frame's output is still the pin: the drift measure counts it
                        Releases++;
                        ReachReleases++;
                        // This frame the foot is still on its pin, so the hips still reach it (from the next frame the step
                        // lifts it and the pelvis eases back up). At a steady frame rate the drop is the one it already had;
                        // after a long frame (a screenshot's PNG encode on the stairs) it is what keeps the foot from being
                        // dragged off the pin before it lifts.
                        reach = Mathf.Min(reach, need);
                        continue;
                    }
                    reach = Mathf.Min(reach, need);
                }
            reach = Mathf.Max(reach, -pelvisMaxDrop);
            // The hips keep their height in the world while the capsule rides over a kerb edge (see RootStep), then ease
            // to what the feet ask for from there.
            PelvisOffset = Mathf.Clamp(PelvisOffset - rootStep, -pelvisMaxDrop, pelvisMaxDrop);
            // Down a slope the knees stay soft and the hips do not climb between footfalls (DownhillHips).
            float down = grounded ? Downhill() : 0f;
            float goal = Mathf.Min(drop, reach), cap = reach;
            float rise = grounded && down <= 0f ? UprightRise() : 0f;
            if (rise > 0f) { goal = rise; cap = rise; }
            UprightLift = rise;
            // Downhill the hips stay at least downhillCrouch low; on the flat the goal stands (the upright lift is above 0: before,
            // the minimum with -downhillCrouch * 0 held every goal at or below the clip's hip height, and the lift never applied).
            PelvisOffset = Mathf.SmoothDamp(PelvisOffset, down > 0f ? Mathf.Min(goal, -downhillCrouch * down) : goal, ref pelvisVel, pelvisSmoothTime, Mathf.Infinity, dt);
            DownhillHips(down, dt);
            PelvisOffset = Mathf.Min(PelvisOffset, cap);
            lastReach = reach; lastDrop = drop;
            HipsAboveGround = bodyPos.y + PelvisOffset - rootY;
            ApplyGoals(grounded ? 1f : 0f);
        }

        void ApplyGoals(float w)
        {
            if (w > 0f) KeepInReach();
            anim.bodyPosition += Vector3.up * PelvisOffset;
            anim.bodyRotation = bodyRot;
            hipWorldY = bodyPos.y + PelvisOffset;
            hipWorldFrame = Time.frameCount;
            anim.SetLookAtWeight(look, 0.1f, 0.9f, 0f, 0.6f);
            if (look > 0f) anim.SetLookAtPosition(lookAt);
            foreach (var f in feet)
            {
                f.HeelOverGround = HeelOver(f, f.OutRot, f.Locked ? f.PinN : f.GroundN);
                f.AnkleOverGround = f.Locked ? AnkleOver(f, f.OutRot) : 0f;
                anim.SetIKPositionWeight(f.Goal, w);
                anim.SetIKRotationWeight(f.Goal, w);
                anim.SetIKPosition(f.Goal, f.OutPos);
                anim.SetIKRotation(f.Goal, f.OutRot);
            }
        }

        /// <summary>
        /// A foot not pinned (in the air: a free swing, a planned stair step, a catch-up step, one just let go) is kept within
        /// swingReach of the leg from its hip where the hips are this frame, after the pelvis is set. Up a ramp the rear foot
        /// lifting off below the clip's flat ground was pulled past straight (1.01 to 1.03 of the leg) when the hips rose after
        /// the clamp, which used last frame's hips; on a flight a planned step starts where its pin was, and after a long frame
        /// (the body walked on 0.33 s) that pin was out of reach: the swing foot was at 1.04 of the leg for 50 to 80 ms.
        /// </summary>
        void KeepInReach()
        {
            foreach (var f in feet)
            {
                if (f.Locked || f.StepFrame == Time.frameCount) continue; // pinned (or still on its pin this frame)
                Vector3 hip = bodyPos + bodyRot * f.HipLocal + Vector3.up * PelvisOffset, d = f.OutPos - hip;
                float r = f.LegLength * swingReach;
                f.ReachCut = Mathf.Max(0f, d.magnitude - r);
                if (d.sqrMagnitude > r * r) f.OutPos = hip + d.normalized * r;
            }
        }

        // ---- stairs -------------------------------------------------------------------------------------------------------

        /// <summary>Normalized phase (0..1) of the Locomotion state (or the one being faded to), or -1 when it is not playing.</summary>
        float LocoPhase()
        {
            if (anim.IsInTransition(0))
            {
                var next = anim.GetNextAnimatorStateInfo(0);
                if (next.shortNameHash == LocomotionState) return Mathf.Repeat(next.normalizedTime, 1f);
            }
            var cur = anim.GetCurrentAnimatorStateInfo(0);
            return cur.shortNameHash == LocomotionState ? Mathf.Repeat(cur.normalizedTime, 1f) : -1f;
        }

        /// <summary>Seconds per locomotion cycle at the motor's blend speed and playback rate.</summary>
        float CycleSeconds() => motor.Gaits.Duration(motor.AnimSpeed) / Mathf.Max(0.2f, motor.LocoRate);

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        static float Smooth(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        /// <summary>The foot's idle (flat) rotation with the yaw of <paramref name="rot"/>.</summary>
        Quaternion FlatOf(Foot f, Quaternion rot)
        {
            Vector3 now = Flat(rot * f.BallLocal), idle = Flat(f.FlatRel * f.BallLocal);
            if (now.sqrMagnitude < 1e-8f || idle.sqrMagnitude < 1e-8f) return Quaternion.Euler(0f, root.eulerAngles.y, 0f) * f.FlatRel;
            return Quaternion.FromToRotation(idle.normalized, now.normalized) * f.FlatRel;
        }

        /// <summary>Heel rise (degrees, about the ball) of <paramref name="rot"/> over the flat <paramref name="flat"/>; 0 when the toe is up.</summary>
        float HeelRiseOf(Foot f, Quaternion rot, Quaternion flat)
        {
            Vector3 a = flat * f.BallLocal, b = rot * f.BallLocal;
            Vector3 axis = Vector3.Cross(Vector3.up, Flat(a)).normalized;
            return axis.sqrMagnitude < 0.5f ? 0f : Mathf.Clamp(Vector3.SignedAngle(a, b, axis), 0f, maxHeelRise);
        }

        /// <summary>The flat rotation with the heel raised <paramref name="degrees"/> about the ball.</summary>
        Quaternion HeelRot(Foot f, Quaternion flat, float degrees)
        {
            if (degrees <= 0f) return flat;
            Vector3 axis = Vector3.Cross(Vector3.up, Flat(flat * f.BallLocal)).normalized;
            return Quaternion.AngleAxis(degrees, axis) * flat;
        }

        /// <summary>+1 walking up the flight, -1 down it, 0 off a flight (standing: the way the body faces).</summary>
        float StairTravel()
        {
            if (motor == null || !motor.Stairs.HasFlight) return 0f;
            var st = motor.Stairs;
            Vector3 v = Flat(motor.WalkVelocity);
            Vector3 way = v.sqrMagnitude > 0.01f ? v : Flat(root.forward);
            float d = st.Rise * Vector3.Dot(way.normalized, st.Dir);
            return Mathf.Abs(d) < 1e-4f ? 0f : Mathf.Sign(d);
        }

        /// <summary>
        /// A forward pitch of the body (about its centre, so the legs are still solved to the planted feet): walking down a
        /// flight (the trunk over the lower foot, the eyes on the treads), up a flight, and up a ramp in proportion to its
        /// grade. None standing or in the air; eased at leanRate.
        /// </summary>
        void UpdateLean(bool grounded, bool standing, float travel, float dt)
        {
            float want = 0f;
            if (grounded && motor != null && !standing)
            {
                float w = Mathf.Clamp01(motor.StairWeight);
                if (w > 0f && travel != 0f) want = (travel < 0f ? stairDownLean : stairUpLean) * w;
                else
                {
                    Vector3 d = Flat(motor.WalkVelocity);
                    if (d.sqrMagnitude > 0.01f)
                    {
                        d.Normalize();
                        float grade = -(groundNormal.x * d.x + groundNormal.z * d.z) / groundNormal.y;
                        want = uphillLean * Mathf.Clamp01(grade / Mathf.Max(0.01f, uphillLeanGrade));
                    }
                }
                want *= Mathf.Clamp01(motor.PlanarSpeed / 0.4f); // the stair gait walks at about 0.55 m/s
            }
            Lean = Mathf.MoveTowards(Lean, want, leanRate * dt);
            if (Lean > 0.01f) bodyRot = Quaternion.AngleAxis(Lean, Flat(root.right).normalized) * bodyRot;
        }

        /// <summary>On a flight the head turns down toward the treads ahead (people watch the next two or three treads, more
        /// going down than up): a look-at stairLookAhead along the way, at the flight's height there. Eased in and out.</summary>
        void UpdateLook(float travel, float dt)
        {
            float want = 0f;
            if (StairMode && travel != 0f && motor.Stairs.HasFlight)
            {
                var st = motor.Stairs;
                Vector3 way = st.Dir * Mathf.Sign(Vector3.Dot(Flat(root.forward), st.Dir));
                Vector3 p = root.position + way * stairLookAhead;
                p.y = st.FlightHeight(st.S(p));
                lookAt = p;
                want = (travel < 0f ? stairLookDown : stairLookUp) * Mathf.Clamp01(motor.StairWeight);
            }
            look = Mathf.MoveTowards(look, want, dt * 1.5f);
        }

        /// <summary>The pelvis offset at which foot <paramref name="f"/>'s hip is <paramref name="r"/> leg lengths from an ankle at
        /// <paramref name="ankle"/> (-pelvisMaxDrop when the ankle is farther across than that).</summary>
        float OffsetFor(Foot f, Vector3 ankle, float r)
        {
            Vector3 hip = bodyPos + bodyRot * f.HipLocal;
            float R = f.LegLength * r, h = Horizontal(ankle - hip);
            if (h >= R) return -pelvisMaxDrop;
            return Mathf.Sqrt(R * R - h * h) - (hip.y - ankle.y);
        }

        /// <summary>Least heel rise (5 degree steps) that brings the ankle within stairReach of <paramref name="hip"/>.</summary>
        float HeelRiseFor(Foot f, Vector3 ball, Quaternion flat, Vector3 hip) => HeelRiseFor(f, ball, flat, hip, stairReach);

        float HeelRiseFor(Foot f, Vector3 ball, Quaternion flat, Vector3 hip, float reachFraction)
        {
            float r = f.LegLength * reachFraction;
            for (float a = 0f; a <= maxHeelRise; a += 5f)
                if ((ball - HeelRot(f, flat, a) * f.BallLocal - hip).sqrMagnitude <= r * r) return a;
            return maxHeelRise;
        }

        Vector3 BallOf(Foot f) => f.Swinging ? f.PlanTo : f.Locked ? f.LockBall : f.OutPos + f.OutRot * f.BallLocal;

        /// <summary>
        /// Where a ball of the foot wanted at <paramref name="want"/> goes on the flight: moved along the flight onto the
        /// nearest place on a tread where the foot fits (toe and heel clear of the risers, at most nosingOverhang over a
        /// nosing), at the tread's height. With <paramref name="travel"/> (+1 or -1 along the flight, 0 standing) it never
        /// lands on the inner tread the other foot is on: it goes one on. Off a flight, the ground under it.
        /// </summary>
        Vector3 Foothold(Foot f, Vector3 want, Vector3 toes, int travel, out float tread)
        {
            tread = float.NaN;
            var st = motor.Stairs;
            if (!st.HasFlight)
            {
                float y = Ray(want, root.position.y, out var hit) ? hit.point.y : root.position.y;
                return new Vector3(want.x, y + f.BallAbove, want.z);
            }
            float s = st.S(want);
            bool toesUp = Vector3.Dot(toes, st.Dir) >= 0f; // toes toward +s
            float behind = toesUp ? heelBehindBall : toeBeyondBall, ahead = toesUp ? toeBeyondBall : heelBehindBall;
            int n = st.Flight.Count, best = 0;
            float bestS = s, bestD = float.MaxValue;
            for (int k = 0; k <= n; k++)
            {
                TreadSpan(st, k, behind, ahead, out float lo, out float hi);
                float c = Mathf.Clamp(s, lo, hi);
                if (Mathf.Abs(c - s) < bestD - 1e-4f) { bestD = Mathf.Abs(c - s); best = k; bestS = c; }
            }
            if (travel != 0 && motor.StairStepTo)
            {
                // Step-to: onto the tread the other foot is on when it is the next one on, else one on from this foot's.
                int from = st.TreadAt(st.S(f.Swinging ? f.PlanFrom : BallOf(f))), other = st.TreadAt(st.S(BallOf(Other(f))));
                int k = Mathf.Clamp(other == from + travel ? other : from + travel, 0, n);
                if (Mathf.Abs(k - best) <= 1)
                {
                    best = k;
                    TreadSpan(st, best, behind, ahead, out float lo, out float hi);
                    bestS = Mathf.Clamp(s, lo, hi);
                }
            }
            else if (travel != 0 && best > 0 && best < n && st.TreadAt(st.S(BallOf(Other(f)))) == best)
            {
                best = Mathf.Clamp(best + travel, 0, n);
                TreadSpan(st, best, behind, ahead, out float lo, out float hi);
                bestS = Mathf.Clamp(s, lo, hi);
            }
            if (best > 0 && best < n) tread = bestS - st.EdgeS(best - 1);
            Vector3 p = want + st.Dir * (bestS - s);
            p.y = st.TreadHeight(best) + f.BallAbove;
            return p;
        }

        /// <summary>Where the ball may go on tread k (between edges k-1 and k): clear of a riser, over a nosing by at most nosingOverhang.</summary>
        void TreadSpan(StairSense st, int k, float behind, float ahead, out float lo, out float hi)
        {
            int n = st.Flight.Count;
            lo = float.NegativeInfinity;
            hi = float.PositiveInfinity;
            bool loWall = false, hiWall = false;
            if (k > 0)
            {
                loWall = st.TreadHeight(k - 1) > st.TreadHeight(k);
                lo = st.EdgeS(k - 1) + behind + (loWall ? riserClearance : -nosingOverhang);
            }
            if (k < n)
            {
                hiWall = st.TreadHeight(k + 1) > st.TreadHeight(k);
                hi = st.EdgeS(k) - ahead - (hiWall ? riserClearance : -nosingOverhang);
            }
            if (lo > hi)
            {
                // Too shallow for the whole foot: keep it off the riser and let it stick out over the nosing.
                if (hiWall && !loWall) lo = hi;
                else if (loWall && !hiWall) hi = lo;
                else lo = hi = (lo + hi) / 2f;
            }
        }

        /// <summary>Starts a planned step: from <paramref name="fromBall"/> to the tread the body will be over when the clip lands
        /// this foot (phase-timed), or to <paramref name="standTarget"/> in <paramref name="seconds"/> (a standing step).</summary>
        void StartSwing(Foot f, float phase, Vector3 fromBall, Quaternion fromRot, bool standing, Vector3 standTarget, float seconds)
        {
            f.Swinging = true;
            f.SwingStanding = standing;
            f.SwingReplanned = false;
            f.Locked = f.Stepping = false;
            f.ReleaseWeight = 0f;
            f.PlanFrom = fromBall;
            f.PlanFromRot = fromRot;
            f.PlanU = f.PlanAcc = 0f;
            f.PlanLastPhase = phase;
            Vector3 v = Flat(motor.WalkVelocity);
            f.PlanWay = v;
            int travel = v.magnitude > PlayerMotor.IdleBelow && motor.Stairs.HasFlight ? (Vector3.Dot(v, motor.Stairs.Dir) >= 0f ? 1 : -1) : 0;
            Quaternion yaw = Quaternion.Euler(0f, motor.Yaw, 0f);
            if (standing || phase < 0f)
            {
                f.SwingTimed = true;
                f.PlanTime = Mathf.Max(0.05f, seconds);
                f.PlanSpan = 1f;
                if (!standing) standTarget = root.position + yaw * new Vector3(f.BallSide, 0f, 0f) + v * f.PlanTime + Flat(root.forward) * stairLead;
            }
            else
            {
                f.SwingTimed = false;
                f.PlanSpan = Mathf.Max(0.1f, Mathf.Repeat(f.LandPhase - phase, 1f));
                f.PlanTime = f.PlanSpan * CycleSeconds();
                Vector3 fwd = v.sqrMagnitude > 1e-4f ? v.normalized : Flat(root.forward).normalized;
                standTarget = root.position + yaw * new Vector3(f.BallSide, 0f, 0f) + v * f.PlanTime + fwd * stairLead;
            }
            f.PlanToRot = standing ? FlatOf(f, f.TargetRot) : yaw * f.FlatRel;
            f.PlanTo = Foothold(f, standTarget, Flat(f.PlanToRot * f.BallLocal), standing ? 0 : travel, out _);
            // The heel rise the stance will start with: the hips' line over where the body will be at the landing.
            Vector3 hipAt = bodyPos + bodyRot * f.HipLocal + v * f.PlanTime;
            if (motor.Stairs.HasFlight) hipAt.y = motor.Stairs.LineHeight(motor.Stairs.S(hipAt)) + (bodyPos.y - root.position.y) - stairCrouch + (bodyRot * f.HipLocal).y;
            f.PlanToRise = HeelRiseFor(f, f.PlanTo, f.PlanToRot, hipAt);
            // Going down, the hips follow the feet: the foot reaches down and lands on the ball, the heel lowering after.
            if (stairDownFollowsFeet && !standing && f.PlanTo.y < f.PlanFrom.y - 0.03f) f.PlanToRise = stairDownLandRise;
            PlannedSteps++;
            Steps++;
        }

        void AdvanceSwing(Foot f, float phase, float dt)
        {
            if (f.SwingTimed || phase < 0f || f.PlanLastPhase < 0f) f.PlanU += dt / Mathf.Max(0.05f, f.PlanTime);
            else
            {
                float d = Mathf.Repeat(phase - f.PlanLastPhase + 0.5f, 1f) - 0.5f; // signed: a transition may step it back a little
                f.PlanAcc += Mathf.Max(0f, d);
                f.PlanU = Mathf.Max(f.PlanU, f.PlanAcc / f.PlanSpan);
            }
            if (phase >= 0f) f.PlanLastPhase = phase;
            f.Planted = f.Contact > 0.5f;
            if (f.PlanU < 1f) return;
            // Landed: pinned there, flat on the tread with the heel rise the swing ended with.
            f.Swinging = false;
            f.Locked = true;
            f.LockId++;
            f.LockBall = f.PlanTo;
            f.LockFlat = f.PlanToRot;
            f.HeelRise = f.PlanToRise;
            f.LockRot = HeelRot(f, f.LockFlat, f.HeelRise);
            f.ReleaseWeight = 0f;
            var st = motor.Stairs;
            float offset = float.NaN, run = Horizontal(f.PlanTo - f.PlanFrom);
            if (st.HasFlight)
            {
                run = Mathf.Abs(st.S(f.PlanTo) - st.S(f.PlanFrom));
                int k = st.TreadAt(st.S(f.PlanTo));
                if (k > 0 && k < st.Flight.Count) offset = st.S(f.PlanTo) - st.EdgeS(k - 1);
            }
            if (Landings.Count < 4000)
                Landings.Add(new Landing { Segment = Segment, Foot = f.Name, Rise = f.PlanTo.y - f.PlanFrom.y, Run = run, Offset = offset, Standing = f.SwingStanding });
        }

        /// <summary>Stair mode, a foot not in a planned step: lift it when the clip does; a loose foot steps onto a tread.</summary>
        void StairPin(Foot f, float phase)
        {
            bool plantNow = f.Contact > 0.5f;
            bool standing = idleBlend > 0.5f;
            if (f.Stepping) { f.Planted = plantNow; return; }
            if (f.Locked)
            {
                if (!plantNow && f.Planted && !standing) StartSwing(f, phase, f.LockBall, f.OutRot, false, default, 0f);
                // Left behind (turning round on the flight, the body walking away from the pin): a step onto a tread the way
                // the body goes. One foot at a time, the one farther behind first. Late in the clip's stance (its own lift
                // near) the step lands when the clip lands this foot; earlier it is a quick step and the clip's stance goes on.
                // (A quick step landing while the clip has the foot in the air would hold it down through a whole swing.)
                else if (!standing && LeftBehind(f))
                {
                    if (phase >= 0f && Mathf.Repeat(f.LandPhase - phase, 1f) < 0.55f) StartSwing(f, phase, f.LockBall, f.OutRot, false, default, 0f);
                    else StartSwing(f, -1f, f.LockBall, f.OutRot, false, default, catchUpDuration);
                    Releases++;
                }
            }
            else if (!Other(f).Swinging || !standing)
            {
                Vector3 ball = f.OutPos + f.OutRot * f.BallLocal;
                if (standing || plantNow)
                    StartSwing(f, phase, ball, f.OutRot, true, Foothold(f, TargetBall(f), Flat(f.TargetRot * f.BallLocal), 0, out _), standing ? stepDuration : catchUpDuration);
                else StartSwing(f, phase, ball, f.OutRot, false, default, 0f);
            }
            f.Planted = plantNow;
        }

        /// <summary>A pinned foot on a flight the hips could only reach by dropping more than stairLetGoDrop, while the other foot
        /// is down and not farther out of reach.</summary>
        bool LeftBehind(Foot f)
        {
            float need = OffsetFor(f, f.OutPos, stairReach);
            if (need >= -stairLetGoDrop) return false;
            var o = Other(f);
            return o.Locked && !o.Stepping && !(OffsetFor(o, o.OutPos, stairReach) < need);
        }

        /// <summary>A walking step on a flight that goes the other way along it from the way the body now walks, the body having
        /// turned round since the step was planned. (A step planned a little back, a loose foot ahead of its tread as the
        /// flight begins, is left alone.)</summary>
        bool SwingAgainstTravel(Foot f)
        {
            var st = motor.Stairs;
            Vector3 v = Flat(motor.WalkVelocity);
            if (!st.HasFlight || v.magnitude <= PlayerMotor.IdleBelow || Vector3.Dot(v, f.PlanWay) >= 0f) return false;
            float travel = Vector3.Dot(v, st.Dir) >= 0f ? 1f : -1f;
            return (st.S(f.PlanTo) - st.S(f.PlanFrom)) * travel < -0.05f;
        }

        /// <summary>Standing on a flight: the foot farthest from where the idle pose wants it (on a tread) steps there.</summary>
        void StairStepIfNeeded()
        {
            if (left.Swinging || right.Swinging || left.Stepping || right.Stepping) return;
            Foot worst = null;
            float worstE = 1f;
            Vector3 worstTarget = default;
            foreach (var f in feet)
            {
                if (!f.Locked) continue;
                Vector3 target = Foothold(f, TargetBall(f), Flat(f.TargetRot * f.BallLocal), 0, out _);
                Vector3 a = Flat(f.LockFlat * f.BallLocal), b = Flat(f.TargetRot * f.BallLocal);
                float yaw = a.sqrMagnitude > 1e-8f && b.sqrMagnitude > 1e-8f ? Vector3.Angle(a, b) : 0f;
                float e = Mathf.Max(Horizontal(target - f.LockBall) / stepTrigger, Mathf.Abs(target.y - f.LockBall.y) / 0.08f, yaw / stepYawTrigger);
                if (e >= worstE) { worstE = e; worst = f; worstTarget = target; }
            }
            if (worst != null) StartSwing(worst, -1f, worst.LockBall, worst.OutRot, true, worstTarget, stepDuration);
        }

        /// <summary>The ball on a planned step at progress u: rises early going up, drops late going down, clear of the treads.</summary>
        Vector3 SwingBall(Foot f, float u)
        {
            Vector3 a = f.PlanFrom, b = f.PlanTo;
            float dy = b.y - a.y, hs, vs, arc = Mathf.Sin(Mathf.PI * Mathf.Clamp01(u)), lift = f.SwingStanding ? stepHeight : stairArc;
            if (dy > 0.03f)
            {
                // Up: the foot lifts at once, is over its tread by 85% of the swing and is put down onto it from above (it
                // used to glide in a centimetre or two over the tread for the last quarter, so it looked down early).
                hs = Smooth(0.08f, 0.85f, u);
                vs = Smooth(0f, 0.6f, u);
                if (stairUpFollowsFeet && !f.SwingStanding)
                {
                    arc = Smooth(0f, 0.3f, u) * (1f - Smooth(1f - stairUpPlace, 1f, u));
                    lift = stairUpArc;
                }
            }
            else if (dy < -0.03f) { hs = Smooth(0f, 0.8f, u); vs = Smooth(stairDownFollowsFeet ? stairDownReachStart : 0.3f, 1f, u); }
            else hs = vs = Smooth(0f, 1f, u);
            Vector3 p = Vector3.Lerp(a, b, hs);
            p.y = Mathf.Lerp(a.y, b.y, vs) + lift * arc;
            var st = motor.Stairs;
            if (st.HasFlight && u > 0f && u < 1f)
            {
                float along = Vector3.Dot(Flat(f.PlanToRot * f.BallLocal).normalized, st.Dir);
                float sb = st.S(p);
                float ground = Mathf.Max(st.FlightHeight(sb), Mathf.Max(st.FlightHeight(sb + along * toeBeyondBall), st.FlightHeight(sb - along * heelBehindBall)));
                float margin = 0.02f * Mathf.Clamp01(u * 6f) * Mathf.Clamp01((1f - u) * 6f);
                p.y = Mathf.Max(p.y, ground + f.BallAbove + margin);
            }
            return p;
        }

        void StairOutput(Foot f)
        {
            float u = Mathf.Clamp01(f.PlanU);
            Vector3 ball = SwingBall(f, u);
            f.OutRot = Quaternion.Slerp(f.PlanFromRot, HeelRot(f, f.PlanToRot, f.PlanToRise), Smooth(0f, 1f, u));
            f.OutPos = ball - f.OutRot * f.BallLocal;
            f.SwingY = f.OutPos.y;
            f.SwingYSet = true;
        }

        /// <summary>
        /// Stair mode's pelvis and feet: the hips on a line through the middles of the treads (crouched a little), each stance
        /// heel raised as far as that needs (up to maxHeelRise), then the hips lowered as far as a stance leg still needs.
        /// </summary>
        void StairPelvisAndFeet(float rootY, float dt)
        {
            var st = motor.Stairs;
            float w = Mathf.Clamp01(motor.StairWeight);
            float line = st.LineHeight(st.S(bodyPos));
            float target = line - rootY - stairCrouch * w;
            bool up = ascend > descend;
            // Going up, where the hips go this frame (before the cap for the planted legs): the heels rise to keep up with them.
            float upHips = up ? StairUpHips(target, rootY, dt) : 0f;
            foreach (var f in feet)
            {
                if (!f.Locked || f.Stepping) continue;
                Vector3 hip = bodyPos + bodyRot * f.HipLocal + Vector3.up * target;
                float need = HeelRiseFor(f, f.LockBall, f.LockFlat, hip);
                // Going down the hips follow the feet: a heel rises only as far as keeps the ankle in reach of where the hips
                // are (a foot that landed on the ball lowers its heel as the weight comes on).
                float rate = heelRiseRate;
                if (descend > 0f && !up)
                {
                    need = Mathf.Lerp(need, HeelRiseFor(f, f.LockBall, f.LockFlat, bodyPos + bodyRot * f.HipLocal + Vector3.up * PelvisOffset, stairDownReach), descend);
                    if (need < f.HeelRise) rate = Mathf.Lerp(heelRiseRate, stairDownHeelRate, descend);
                }
                // Going up the trailing heel rises (push-off) to keep that leg within stairUpReach of the rising hips.
                else if (up) need = Mathf.Lerp(need, HeelRiseFor(f, f.LockBall, f.LockFlat, bodyPos + bodyRot * f.HipLocal + Vector3.up * upHips, stairUpReach), ascend);
                f.HeelRise = Mathf.MoveTowards(f.HeelRise, need, rate * dt);
            }
            foreach (var f in feet)
            {
                if (f.Swinging) StairOutput(f);
                else if (f.Locked && !f.Stepping)
                {
                    f.OutRot = HeelRot(f, f.LockFlat, f.HeelRise);
                    f.OutPos = f.LockBall - f.OutRot * f.BallLocal;
                    f.SwingY = f.OutPos.y;
                    f.SwingYSet = true;
                }
                else Output(f, dt, true);
            }
            if (up)
            {
                StairUpPelvis(upHips, line);
                return;
            }
            if (descend > 0f)
            {
                StairDownPelvis(line, rootY, target, dt);
                return;
            }
            float reach = float.PositiveInfinity;
            foreach (var f in feet)
            {
                if (!f.Locked || f.Stepping) continue;
                Vector3 hip = bodyPos + bodyRot * f.HipLocal;
                float r = f.LegLength * stairReach, h = Horizontal(f.OutPos - hip);
                reach = Mathf.Min(reach, h >= r ? -pelvisMaxDrop : Mathf.Sqrt(r * r - h * h) - (hip.y - f.OutPos.y));
            }
            reach = Mathf.Max(reach, -pelvisMaxDrop);
            PelvisOffset = Mathf.SmoothDamp(PelvisOffset, Mathf.Min(target, reach), ref pelvisVel, pelvisSmoothTime, Mathf.Infinity, dt);
            PelvisOffset = Mathf.Min(PelvisOffset, reach);
            lastReach = reach; lastDrop = target;
            HipsAboveGround = bodyPos.y + PelvisOffset - st.LineHeight(st.S(bodyPos));
            ApplyGoals(1f);
        }

        /// <summary>The ankle of a pinned stair foot (its ball on the pin, its heel raised HeelRise about the ball).</summary>
        Vector3 PinnedAnkle(Foot f) => f.LockBall - HeelRot(f, f.LockFlat, f.HeelRise) * f.BallLocal;

        /// <summary>
        /// Where the hips go walking up a flight (the pelvis offset, before the cap for the planted legs). Normal stair ascent:
        /// the foot lands a tread above the other with the knee bent (about 60 degrees); as the trailing foot pushes off, heel
        /// up, and swings past, the leading leg straightens and lifts the body over it (10 to 15 degrees at the end of its
        /// stance). So: the hips rise until the leading planted leg (the one on the higher tread) is stairUpStand of its
        /// length, no higher than the walk's own height over that tread (plus stairUpCeiling), climbing at most
        /// stairUpRiseRate; the trailing heel rises to keep up (StairPelvisAndFeet), and <see cref="StairUpPelvis"/> lowers
        /// the hips only as far as a planted leg still needs. Smoothed in the world, not against the root, which rides the
        /// nosings. Blended with the tread-line hips by <see cref="ascend"/>.
        /// </summary>
        float StairUpHips(float lineTarget, float rootY, float dt)
        {
            Foot lead = null;
            Vector3 way = Flat(motor.WalkVelocity);
            foreach (var f in feet)
            {
                if (!f.Locked || f.Stepping) continue;
                if (lead == null || f.LockBall.y > lead.LockBall.y + 0.03f
                    || (f.LockBall.y > lead.LockBall.y - 0.03f && Vector3.Dot(f.LockBall - lead.LockBall, way) > 0f)) lead = f;
            }
            float want = lineTarget;
            if (lead != null)
            {
                float des = OffsetFor(lead, PinnedAnkle(lead), stairUpStand);
                float ceiling = lead.LockBall.y - lead.BallAbove - rootY + stairUpCeiling;
                want = Mathf.Lerp(lineTarget, Mathf.Min(des, ceiling), ascend);
            }
            // The rate limit applies to the smoothed height (limiting the smoothing's target instead let the hips fall behind
            // the root's own climb: SmoothDamp covers only part of the way each frame).
            float climb = ascend >= 1f ? hipWorldY + stairUpRiseRate * dt : float.PositiveInfinity;
            float y = Mathf.SmoothDamp(hipWorldY, bodyPos.y + want, ref hipWorldVel, pelvisSmoothTime, Mathf.Infinity, dt);
            if (y > climb) { y = climb; hipWorldVel = Mathf.Min(hipWorldVel, stairUpRiseRate); }
            lastDrop = want;
            return Mathf.Clamp(y - bodyPos.y, -pelvisMaxDrop, pelvisMaxDrop);
        }

        /// <summary>Going up a flight: the hips from <see cref="StairUpHips"/>, lowered at once as far as a planted leg needs to
        /// stay within stairUpReach (the trailing heel at its highest).</summary>
        void StairUpPelvis(float hips, float line)
        {
            float cap = float.PositiveInfinity;
            foreach (var f in feet)
                if (f.Locked && !f.Stepping) cap = Mathf.Min(cap, OffsetFor(f, f.OutPos, Mathf.Lerp(stairReach, stairUpReach, ascend)));
            cap = Mathf.Max(cap, -pelvisMaxDrop);
            PelvisOffset = Mathf.Min(hips, cap);
            lastReach = cap;
            HipsAboveGround = bodyPos.y + PelvisOffset - line;
            ApplyGoals(1f);
        }

        /// <summary>
        /// The hips walking down a flight follow the feet instead of the tread line. Normal stair descent: the foot reaches
        /// down to the next tread with a nearly straight leg and lands on the ball; the heel lowers as the weight comes on
        /// and that leg stays nearly straight while the body passes over it; then its knee bends to lower the body while
        /// the other foot reaches down two treads to the next one. So: the hips go as high as the lowest planted leg at
        /// stairDownStand of its length allows (the stance leg straightens), no higher than the walk's own height over the
        /// highest planted tread (plus stairDownCeiling), and at once no higher than lets a swinging foot's ankle (where it is on its way
        /// down) be stairDownSwingReach away or a planted ankle stairDownReach away; and they climb no faster than
        /// stairDownRiseRate (level, not vaulting, while the body passes over the stance foot). The swing goes down from
        /// stairDownReachStart, so the hips drop through the swing, one tread per step. Smoothed in the world, not against
        /// the root, which rides the nosings. Blended with the tread-line hips by <see cref="descend"/>.
        /// </summary>
        void StairDownPelvis(float line, float rootY, float lineTarget, float dt)
        {
            float des = float.PositiveInfinity, cap = float.PositiveInfinity, top = float.NegativeInfinity, floor = float.PositiveInfinity;
            foreach (var f in feet)
            {
                if (f.Locked && !f.Stepping)
                {
                    des = Mathf.Min(des, OffsetFor(f, f.OutPos, stairDownStand));
                    floor = Mathf.Min(floor, OffsetFor(f, f.OutPos, stairDownCrouch));
                    cap = Mathf.Min(cap, OffsetFor(f, f.OutPos, stairDownReach));
                    top = Mathf.Max(top, f.LockBall.y - f.BallAbove);
                }
                else if ((f.Swinging || f.Stepping) && Horizontal(f.OutPos - (bodyPos + bodyRot * f.HipLocal)) < f.LegLength * stairDownSwingReach)
                    cap = Mathf.Min(cap, OffsetFor(f, f.OutPos, stairDownSwingReach)); // one out of reach across (a catch-up step from behind) falls short a moment
            }
            float ceiling = (top > float.NegativeInfinity ? top : line) - rootY + stairDownCeiling;
            float want = Mathf.Min(Mathf.Min(des, cap), ceiling);
            want = Mathf.Lerp(lineTarget, want, descend);
            cap = Mathf.Max(cap, -pelvisMaxDrop);
            // Out of a crouch (the leading leg shorter than stairDownCrouch) the hips climb at stairDownRecoverRate.
            float rate = floor < float.PositiveInfinity && hipWorldY < bodyPos.y + floor ? stairDownRecoverRate : stairDownRiseRate;
            float goal = bodyPos.y + want, climb = descend >= 1f ? hipWorldY + rate * dt : float.PositiveInfinity;
            float y = Mathf.SmoothDamp(hipWorldY, Mathf.Min(goal, climb), ref hipWorldVel, pelvisSmoothTime, Mathf.Infinity, dt);
            if (y > climb) { y = climb; hipWorldVel = Mathf.Min(hipWorldVel, rate); }
            PelvisOffset = Mathf.Clamp(y - bodyPos.y, -pelvisMaxDrop, pelvisMaxDrop);
            PelvisOffset = Mathf.Min(PelvisOffset, cap);
            lastReach = cap; lastDrop = want;
            HipsAboveGround = bodyPos.y + PelvisOffset - line;
            ApplyGoals(1f);
        }


        /// <summary>
        /// Walking, a pinned foot whose leg would go straight raises its heel about the ball, as a foot pushing off does, as
        /// far as keeps the ankle within reach of the hips at the drop the feet ask for (5 degree steps, up to flatHeelRise);
        /// once the foot is not pinned, or needs less, the rise eases off. Up a ramp the rear foot is planted lower than the clip's flat stride
        /// expects, and without this its leg went straight before the clip lifted it: the pin let go in a catch-up step, a
        /// quick re-step of the rear foot (4 of 11 stances on the 15 degree ramp), with the hips sinking for it first.
        /// </summary>
        void HeelUp(Foot f, float drop, float dt, bool grounded)
        {
            if (f.Stepping || f.Swinging) { f.FlatRise = 0f; return; }
            float want = 0f;
            if (f.Locked && grounded && idleBlend < 0.5f)
            {
                Vector3 hip = bodyPos + bodyRot * f.HipLocal + Vector3.up * drop;
                float r = f.LegLength * reachFraction;
                // Through the clip's toe-off (its contact curve falling) the heel may rise up to maxHeelRise.
                float limit = Mathf.Lerp(flatHeelRise, Mathf.Max(flatHeelRise, maxHeelRise), Mathf.Clamp01((0.97f - f.Contact) / 0.3f));
                for (want = 0f; want < limit; want += 5f)
                    if ((f.LockBall - RaiseHeel(f, f.OutRot, want) * f.BallLocal - hip).sqrMagnitude <= r * r) break;
                want = Mathf.Min(want, limit);
            }
            // Up at once (the leg straightens a little each frame, so this is smooth at a steady frame rate; a long frame
            // would otherwise let the pin go), down at heelRiseRate.
            f.FlatRise = Mathf.Max(want, Mathf.MoveTowards(f.FlatRise, want, heelRiseRate * dt));
            if (f.FlatRise <= 0f) return;
            f.OutRot = RaiseHeel(f, f.OutRot, f.FlatRise);
            if (f.Locked) f.OutPos = f.LockBall - f.OutRot * f.BallLocal;
        }

        /// <summary><paramref name="rot"/> with the heel raised <paramref name="degrees"/> more (about the ball when the ball is held).</summary>
        Quaternion RaiseHeel(Foot f, Quaternion rot, float degrees)
        {
            if (degrees <= 0f) return rot;
            Vector3 axis = Vector3.Cross(Vector3.up, Flat(rot * f.BallLocal)).normalized;
            return axis.sqrMagnitude < 0.5f ? rot : Quaternion.AngleAxis(degrees, axis) * rot;
        }

        /// <summary><paramref name="rot"/> with the heel raised (negative: lowered) <paramref name="degrees"/> about the axis
        /// across the foot on the plane with normal <paramref name="n"/>.</summary>
        Quaternion RaiseHeel(Foot f, Quaternion rot, float degrees, Vector3 n)
        {
            if (Mathf.Abs(degrees) < 1e-4f) return rot;
            Vector3 axis = HeelAxis(f, rot, n, out _);
            return axis.sqrMagnitude < 0.5f ? rot : Quaternion.AngleAxis(degrees, axis) * rot;
        }

        /// <summary>
        /// The axis across the foot on the plane with normal <paramref name="n"/> (a heel rise turns about it, + heel up), and
        /// <paramref name="flat"/>, the idle pose's ball direction with rot's heading tilted onto the plane. The heading comes
        /// from the axis across the foot, which a heel rise does not turn: taken from the toe (FlatOf), it flipped once the
        /// heel was far enough up a 25 degree slope that the toe pointed down past vertical, and the heel read 88 degrees.
        /// </summary>
        Vector3 HeelAxis(Foot f, Quaternion rot, Vector3 n, out Vector3 flat)
        {
            if (n.y <= 0.6f) n = Vector3.up;
            Vector3 idle = Flat(f.FlatRel * f.BallLocal);
            Quaternion heading = FlatOf(f, rot);
            if (idle.sqrMagnitude > 1e-8f)
            {
                Vector3 sideLocal = Quaternion.Inverse(f.FlatRel) * Vector3.Cross(Vector3.up, idle.normalized);
                Vector3 now = Flat(Vector3.Cross(rot * sideLocal, Vector3.up));
                if (now.sqrMagnitude > 1e-8f) heading = Quaternion.FromToRotation(idle.normalized, now.normalized) * f.FlatRel;
            }
            flat = Quaternion.FromToRotation(Vector3.up, n) * (heading * f.BallLocal);
            return Vector3.Cross(n, Vector3.ProjectOnPlane(flat, n)).normalized;
        }

        /// <summary>How far (m) a pinned foot's ankle, turned <paramref name="rot"/> about its pinned ball, is over the pin's ground.</summary>
        float AnkleOver(Foot f, Quaternion rot)
        {
            Vector3 n = f.PinN.y > 0.6f ? f.PinN : Vector3.up;
            return Vector3.Dot(f.LockBall - rot * f.BallLocal - f.PinAt, n);
        }

        /// <summary>
        /// How far (degrees, about the ball; + heel up) <paramref name="rot"/>'s heel is over the sole lying flat on the plane
        /// with normal <paramref name="n"/> (the idle pose's foot, which stands flat, tilted onto the plane; HeelAxis).
        /// </summary>
        float HeelOver(Foot f, Quaternion rot, Vector3 n)
        {
            Vector3 axis = HeelAxis(f, rot, n, out Vector3 a);
            return axis.sqrMagnitude < 0.5f ? 0f : Vector3.SignedAngle(a, Vector3.ProjectOnPlane(rot * f.BallLocal, axis), axis);
        }

        /// <summary>
        /// Down a slope a pinned foot stays flat-ish on the ground: its heel is lowered about the ball to at most HeelLimit
        /// over the flat sole, which is downhillHeelRise while it bears the weight alone and rises to downhillToeOffRise at
        /// heelRiseRate once the other foot is pinned too (the push-off), scaled by the downhill weight. The clip's toe-off
        /// assumes a leg trailing far behind on the flat; with the short steps down a 25 degree ramp the rear foot stood on its
        /// toes (the heel 47 degrees up, the ankle 8 cm over the flat foot's) and the rear leg folded to 0.64. With the heel down
        /// the ankle is lower, so the same hips leave the rear leg straighter. On release the lowering eases out over
        /// releaseTime (Output), so the foot does not flick to the clip's toe-off.
        /// </summary>
        void DownhillHeel(Foot f, float dt, bool grounded)
        {
            f.HeelCut = 0f;
            float down = grounded ? Downhill() : 0f;
            if (down <= 0f) return;
            f.HeelLimit = Mathf.MoveTowards(f.HeelLimit, Other(f).Locked ? downhillToeOffRise : downhillHeelRise, heelRiseRate * dt);
            float over = HeelOver(f, f.OutRot, f.PinN);
            if (over <= f.HeelLimit) return;
            f.HeelCut = (over - f.HeelLimit) * down;
            f.OutRot = RaiseHeel(f, f.OutRot, -f.HeelCut, f.PinN);
        }

        /// <summary>The ground correction under the animated foot (negative: lower), as far as the foot is planted.</summary>
        float PlantedCorrection(Foot f)
        {
            float planted = f.Stepping ? 1f : Mathf.Clamp01(Mathf.Max(f.Contact, idleBlend));
            return Mathf.Min(0f, f.TargetPos.y - f.AnimPos.y) * planted;
        }

        /// <summary>
        /// How far the root rose (or sank) this frame while the ground under its centre stayed where it was: the capsule
        /// riding up or rolling off a kerb or a riser on its round bottom (it starts up a 16 cm kerb before its centre is over
        /// it and sinks off one after). The feet already ask the hips for that height (one foot up on the kerb, one below),
        /// so the flat pelvis takes this off its offset to keep the hips where they were in the world; otherwise they went
        /// down twice, the drop the feet need and then the root sinking under it while the smoothed drop eased off (8 cm under
        /// standing height for a moment stepping off a kerb). On a ramp the ground moves with the root, so this is 0.
        /// </summary>
        float RootStep(float rootY, bool grounded)
        {
            bool hasGround = Ray(root.position, rootY, out var under);
            groundNormal = hasGround && under.normal.y > 0.6f ? under.normal : Vector3.up;
            float groundY = hasGround ? under.point.y : rootY, step = 0f;
            if (rootTracked && grounded && hasGround)
            {
                float dRoot = rootY - lastRootY, dGround = groundY - lastGroundY;
                if (Mathf.Abs(dRoot) < 0.3f && Mathf.Abs(dGround) < 0.25f * Mathf.Abs(dRoot)) step = dRoot;
            }
            lastRootY = rootY; lastGroundY = groundY;
            rootTracked = true;
            return step;
        }

        /// <summary>
        /// Walking, the knee bend (degrees, 0 straight) of the straighter of the legs on the ground in the posed bones (the
        /// last frame's output): a crouched walk keeps even its stance knee bent. -1 with no foot on the ground or before
        /// calibration.
        /// </summary>
        public float StanceKneeFlex()
        {
            if (!Calibrated || feet == null) return -1f;
            float best = -1f;
            foreach (var f in feet)
            {
                if (f.Stepping || f.Swinging || !(f.Locked || f.Contact > 0.5f) || f.UpperLeg == null || f.LowerLeg == null || f.FootBone == null) continue;
                float flex = Vector3.Angle(f.LowerLeg.position - f.UpperLeg.position, f.FootBone.position - f.LowerLeg.position);
                best = best < 0f ? flex : Mathf.Min(best, flex);
            }
            return best;
        }

        /// <summary>The upright lift this frame (m, last set by the IK pass; 0 when off, standing or not needed).</summary>
        public float UprightLift { get; private set; }

        /// <summary>
        /// Walking on the flat with uprightReach on: how far the hips may rise (0 to uprightMaxLift) so every leg is at most
        /// uprightReach of its length from hip to ankle goal, faded out toward standing. The clip's knees are kept where they
        /// are when its legs are already that straight (0). The crowd's slow walk (the clip's, with the stride shortened by
        /// WarpStride at the clip's hip height) kept the stance knee bent about 40 degrees through the whole cycle: a crouch.
        /// The lift is largest at mid-stance and eases off toward each heel strike, as a person's hips bob.
        /// </summary>
        float UprightRise()
        {
            if (uprightReach <= 0f || StairMode || idleBlend >= 1f) return 0f;
            float rise = uprightMaxLift;
            bool any = false;
            foreach (var f in feet)
            {
                // Every foot, planted or in the air: a swinging foot's goal comes down ahead of the hips as it lands, so the lift
                // eases off before the heel strikes instead of dropping when the foot is planted (the hips fell in one frame).
                if (f.UpperLeg == null) continue;
                any = true;
                Vector3 hip = bodyPos + bodyRot * f.HipLocal;
                float r = f.LegLength * uprightReach, h = Horizontal(f.OutPos - hip), v = hip.y - f.OutPos.y;
                rise = Mathf.Min(rise, h >= r ? 0f : Mathf.Sqrt(r * r - h * h) - v);
            }
            return any ? Mathf.Max(0f, rise) * (1f - idleBlend) : 0f;
        }

        /// <summary>How far the pelvis must drop (negative) so this foot's goal is within reachFraction of the leg length.</summary>
        float ReachDrop(Foot f)
        {
            Vector3 hip = bodyPos + bodyRot * f.HipLocal;
            float r = f.LegLength * reachFraction;
            float h = Horizontal(f.OutPos - hip), v = hip.y - f.OutPos.y;
            if (h >= r) return -pelvisMaxDrop;
            return Mathf.Min(0f, Mathf.Sqrt(r * r - h * h) - v);
        }

        /// <summary>Where the animated foot goes on the real ground (no pin): TargetPos, TargetRot.</summary>
        void Ground(Foot f, float rootY)
        {
            float ankleAbove = f.AnimPos.y - rootY;
            Vector3 n = Vector3.up;
            float groundY = rootY;
            if (Ray(f.AnimPos, rootY, out var hit)) { groundY = hit.point.y; n = hit.normal; }
            f.GroundN = n;
            f.GroundAt = new Vector3(f.AnimPos.x, groundY, f.AnimPos.z);
            bool align = quality != Quality.Minimal && n.y > 0.5f;
            Quaternion tilt = align ? Quaternion.FromToRotation(Vector3.up, n) : Quaternion.identity;
            float y = groundY + ankleAbove / (align ? Mathf.Max(0.6f, n.y) : 1f);
            if (quality >= Quality.Medium)
            {
                Vector3 ball = f.AnimPos + f.AnimRot * f.BallLocal;
                float ballAbove = ball.y - rootY;
                if (Ray(ball, rootY, out var ballHit)) y = Mathf.Max(y, ballHit.point.y + ankleAbove - ballAbove);
            }
            f.TargetPos = new Vector3(f.AnimPos.x, y, f.AnimPos.z);
            f.TargetRot = tilt * f.AnimRot;
        }

        bool Ray(Vector3 at, float rootY, out RaycastHit hit)
        {
            var origin = new Vector3(at.x, Mathf.Max(at.y, rootY) + rayUp, at.z);
            return Physics.Raycast(origin, Vector3.down, out hit, rayUp + rayDown + Mathf.Max(0f, at.y - rootY), groundMask, QueryTriggerInteraction.Ignore);
        }

        Vector3 TargetBall(Foot f) => f.TargetPos + f.TargetRot * f.BallLocal;

        /// <summary>The height at <paramref name="p"/> of the plane through <paramref name="at"/> with normal <paramref name="n"/> (flat when n is steep).</summary>
        static float PlaneY(Vector3 at, Vector3 n, Vector3 p)
        {
            if (n.y <= 0.6f) return at.y;
            return at.y - (n.x * (p.x - at.x) + n.z * (p.z - at.z)) / n.y;
        }

        /// <summary>0 on the flat, going down a slope, on a flight or standing; up to 1 at a grade of uphillLeanGrade or more
        /// (the ground under the animated foot, along the way the body walks).</summary>
        float Uphill(Foot f)
        {
            if (StairMode || motor == null || idleBlend >= 0.5f) return 0f;
            Vector3 n = f.GroundN, d = Flat(motor.WalkVelocity);
            if (n.y <= 0.6f || d.sqrMagnitude < 0.01f) return 0f;
            d.Normalize();
            float grade = -(n.x * d.x + n.z * d.z) / n.y;
            return Mathf.Clamp01((grade - 0.02f) / Mathf.Max(0.01f, uphillLeanGrade - 0.02f));
        }

        /// <summary>
        /// On a slope the walk's steps are shortened to PlayerMotor.StrideScale of the clip's (the walk plays faster by as much,
        /// so a foot still keeps pace with the ground): the animated foot is put that much nearer the root along the way the
        /// body walks, before anything is grounded or pinned. Its height and the swing's arc are the clip's.
        /// </summary>
        void WarpStride(Foot f)
        {
            if (strideNow >= 0.999f) return;
            Vector3 d = root.rotation * strideWay;
            f.AnimPos -= d * (Vector3.Dot(f.AnimPos - root.position, d) * (1f - strideNow));
        }

        /// <summary>The step length <see cref="WarpStride"/> uses. Stopping, it eases back to the clip's over
        /// <see cref="strideRelease"/>, while the Animator goes from the walk to standing: let go with the speed, the foot then
        /// in the air jumped the whole difference ahead in one frame (14 cm at the car's door, the thigh into the sill).</summary>
        void StrideNow(float dt)
        {
            Vector3 way = motor != null ? Flat(motor.WalkVelocity) : Vector3.zero;
            if (way.sqrMagnitude >= 0.01f)
            {
                strideWalked = strideNow = motor.StrideScale;
                strideWay = Quaternion.Inverse(root.rotation) * way.normalized;
                strideHold = 1f;
                return;
            }
            strideHold = fresh ? 0f : Mathf.MoveTowards(strideHold, 0f, dt / Mathf.Max(0.01f, strideRelease));
            strideNow = Mathf.Lerp(1f, strideWalked, Smooth(0f, 1f, strideHold));
        }

        /// <summary>0 on the flat, going up, on a flight or standing; up to 1 at a downhill grade of downhillGrade or more (the
        /// motor's grade along the way the body walks, smoothed).</summary>
        float Downhill()
        {
            if (StairMode || motor == null || idleBlend >= 0.5f) return 0f;
            return Mathf.Clamp01((-motor.Grade - 0.03f) / Mathf.Max(0.01f, downhillGrade - 0.03f));
        }

        /// <summary>
        /// Down a slope the hips climb in the world at most downhillRiseRate (from last frame's height, when there was one), so
        /// they come down the slope in steps that only fall: before, the body straightened over each stance foot (the hips 6 cm
        /// higher in the world) and then fell onto the next footfall. Never below pelvisMaxDrop; the reach clamp after it still
        /// holds.
        /// </summary>
        void DownhillHips(float down, float dt)
        {
            if (down <= 0f || hipWorldFrame != Time.frameCount - 1) return;
            float cap = Mathf.Max(hipWorldY + Mathf.Lerp(2f, downhillRiseRate, down) * dt - bodyPos.y, -pelvisMaxDrop);
            if (PelvisOffset <= cap) return;
            PelvisOffset = cap;
            pelvisVel = Mathf.Min(pelvisVel, 0f);
        }

        /// <summary>How far (m) the lowest of the sole's heel, ball and toe tip is above the plane under the foot (negative: in
        /// it); <paramref name="front"/>: the lower of the ball and toe tip alone.</summary>
        float SoleClearance(Foot f, Vector3 ankle, Quaternion rot, Vector3 planeAt, Vector3 n, out float front)
        {
            Vector3 heel = ankle + rot * f.HeelSole, ball = ankle + rot * f.BallSole;
            Vector3 toe = ball + (ball - heel).normalized * toeBeyondBall;
            front = Mathf.Min(ball.y - PlaneY(planeAt, n, ball), toe.y - PlaneY(planeAt, n, toe));
            return Mathf.Min(front, heel.y - PlaneY(planeAt, n, heel));
        }

        /// <summary>For the swing's lift up a slope: 1 from uphillLandTime after the foot left the ground until uphillLandTime
        /// before the clip lands it (its phase in the Locomotion state, or its contact curve rising), easing to 0 at both ends.</summary>
        float SwingClearFade(Foot f)
        {
            float tIn = SwingIn(f);
            float tOut = 1f - Mathf.Clamp01(f.Contact * 2f);
            if (phaseNow >= 0f && motor != null)
            {
                float toLand = Mathf.Repeat(f.LandPhase - phaseNow + 0.25f, 1f) - 0.25f; // a little past the landing is past it, not a cycle off
                tOut = Mathf.Min(tOut, toLand <= 0f ? 0f : Mathf.Clamp01(toLand * CycleSeconds() / uphillLandTime));
            }
            return Mathf.Min(tIn, tOut);
        }

        /// <summary>0 as the foot leaves the ground, 1 from uphillLandTime later.</summary>
        float SwingIn(Foot f) => f.FreeTime < 0f ? 1f : Mathf.Clamp01((Time.time - f.FreeTime) / uphillLandTime);

        /// <summary>
        /// Up a slope, a foot in the air is lifted so the lowest point of its sole is uphillSwingClear above the plane under it
        /// (scaled by the grade). The lift fades in after the foot leaves the ground and out as the clip lands it
        /// (<see cref="SwingClearFade"/>), so the foot lands where the walk puts it. Its ball and toe stay out of the slope
        /// once it is off the ground (faded in like the lift, so the toe-off, heel up, does not pop): MINIMAL's flat foot
        /// dipped its toe 2 cm into the ramp the frame before it landed. The heel is left alone: the
        /// clip's right foot lands toe up with the heel low, and lifting the heel out held the whole foot 10 cm up.
        /// The clip's swing is made for flat ground: up a 15 degree ramp the landing heel skimmed the rising ground for its
        /// last 5 or 6 frames, so the foot looked down long before the clip landed it and both feet were down for a third of
        /// the stride. After the heel rise (HeelUp).
        /// </summary>
        void UphillClear(Foot f, bool grounded)
        {
            f.Lift = 0f;
            if (!grounded || f.Locked || f.Stepping || f.Swinging || f.BallSole == Vector3.zero) return;
            float w = Uphill(f);
            if (w <= 0f) return;
            float low = SoleClearance(f, f.OutPos, f.OutRot, f.GroundAt, f.GroundN, out float front);
            f.Lift = Mathf.Max(SwingClearFade(f) * Mathf.Max(0f, uphillSwingClear * w - low), SwingIn(f) * -front);
            f.OutPos.y += f.Lift;
        }

        /// <summary>
        /// Up a slope, a foot pinned above the ground (it landed on the heel, toes up, the ball where the swing left it) comes
        /// down onto it as the clip rolls it flat: the ball lowers as far as keeps the heel on the ground (a heel rocker), at
        /// least at 0.2 m/s, never below where it rests on the ground (PinBallY); a heel that would go into the ground raises
        /// about the ball instead. Down a slope a ball pinned in the ground rises onto it at settleRiseRate (at once it popped
        /// the landing foot up 2 to 3 cm in one frame). Horizontal only in the drift measure, so the pin does not count as moving.
        /// </summary>
        void SettlePin(Foot f, float dt)
        {
            Vector3 ankle = f.LockBall - f.OutRot * f.BallLocal;
            Vector3 heel = ankle + f.OutRot * f.HeelSole;
            float gap = heel.y - PlaneY(f.PinAt, f.PinN, heel);
            if (f.LockBall.y < f.PinBallY) f.LockBall.y = Mathf.Min(f.PinBallY, f.LockBall.y + settleRiseRate * dt);
            else f.LockBall.y = Mathf.Max(f.PinBallY, f.LockBall.y - Mathf.Max(gap, 0.2f * dt));
            if (Mathf.Abs(f.LockBall.y - f.PinBallY) <= 1e-3f) { f.LockBall.y = f.PinBallY; f.Settle = false; }
            ankle = f.LockBall - f.OutRot * f.BallLocal;
            heel = ankle + f.OutRot * f.HeelSole;
            gap = heel.y - PlaneY(f.PinAt, f.PinN, heel);
            float len = (f.BallSole - f.HeelSole).magnitude;
            if (gap < 0f && len > 0.05f) f.OutRot = RaiseHeel(f, f.OutRot, Mathf.Asin(Mathf.Clamp01(-gap / len)) * Mathf.Rad2Deg);
        }

        void Pin(Foot f, float dt)
        {
            bool plantNow = f.Contact > 0.5f;
            if (f.Stepping) { f.Planted = plantNow; return; }
            bool standing = idleBlend > 0.5f;
            if (plantNow && !f.Planted && !f.Locked) Lock(f);
            else if (!plantNow && f.Planted && f.Locked && !standing) Release(f, f.OutPos);
            f.Planted = plantNow;
            if (f.Locked)
            {
                // A pin the pose has left far behind (walking out of a turn in place, a long frame) is lifted to the pose in a
                // short step, never slid there. Standing, it waits while the other foot is in the air (the stepper's turn).
                Vector3 d = TargetBall(f) - f.LockBall;
                d.y = 0f;
                if (d.magnitude > releaseDistance && !(standing && Other(f).Stepping)) { StartStep(f, f.LockBall, f.LockRot, catchUpDuration); Releases++; }
            }
            else if (standing && f.ReleaseWeight <= 0f && !Other(f).Stepping)
            {
                // Standing with a loose foot (it was swinging when the player stopped, or its pin let go): it steps down where
                // the idle pose wants it rather than gliding along with the pose.
                Vector3 ball = f.OutPos + f.OutRot * f.BallLocal;
                if (Horizontal(TargetBall(f) - ball) > 0.02f) StartStep(f, ball, f.OutRot, stepDuration);
                else Lock(f);
            }
        }

        Foot Other(Foot f) => f == left ? right : left;

        void Lock(Foot f)
        {
            f.Locked = true;
            f.HeelLimit = downhillHeelRise;
            f.ReleaseHeel = 0f;
            f.LockId++;
            f.LockFrame = Time.frameCount;
            f.LockBall = TargetBall(f);
            f.LockRot = f.TargetRot;
            f.ReleaseWeight = 0f;
            f.Settle = false;
            // The ground plane the foot is pinned on (SettlePin, DownhillHeel).
            f.PinAt = f.GroundAt;
            f.PinN = f.GroundN;
            bool up = uphillHeelLanding && Uphill(f) > 0f;
            if (up || (downhillSettle && Downhill() > 0f))
            {
                // Up a slope: pinned where the swing left it (the clip's ball plus last frame's lift, so it does not jump) but
                // never in the ground, and settled onto the ground as the clip rolls the foot flat (SettlePin). Down a slope
                // the same: the right foot lands toe up, its ball over the ramp.
                if (up) f.LockBall.y += f.Lift;
                f.PinBallY = PlaneY(f.PinAt, f.PinN, f.LockBall) + f.BallAbove / (quality == Quality.Minimal ? 1f : Mathf.Max(0.6f, f.PinN.y));
                if (up) f.LockBall.y = Mathf.Max(f.LockBall.y, f.PinBallY);
                f.Settle = Mathf.Abs(f.LockBall.y - f.PinBallY) > 1e-3f;
            }
        }

        void StartStep(Foot f, Vector3 fromBall, Quaternion fromRot, float duration)
        {
            Vector3 off = fromBall - TargetBall(f);
            off.y = 0f;
            float far = off.magnitude;
            if (far > stepFromMax)
            {
                fromBall -= off * (1f - stepFromMax / far);
                FarSteps++;
            }
            f.Stepping = true;
            f.StepFrame = -1;
            f.StepT = 0f;
            f.StepLength = Mathf.Max(0.05f, duration);
            f.StepFrom = fromBall;
            f.StepFromRot = fromRot;
            f.Locked = false;
            f.ReleaseWeight = 0f;
            Steps++;
        }

        void Release(Foot f, Vector3 lastOut)
        {
            f.Locked = false;
            f.Settle = false;
            f.FreeTime = Time.time;
            f.ReleaseOffset = lastOut - f.TargetPos;
            f.ReleaseHeel = f.HeelCut;
            f.HeelCut = 0f;
            f.ReleaseWeight = f.ReleaseOffset.sqrMagnitude > 1e-8f || f.ReleaseHeel > 0f ? 1f : 0f;
        }

        /// <summary>Standing: the foot farthest from where the idle pose wants it steps, one at a time.</summary>
        void StepIfNeeded()
        {
            if (left.Stepping || right.Stepping) return;
            float el = StepError(left), er = StepError(right);
            Foot f = el >= er ? left : right;
            float e = Mathf.Max(el, er);
            if (e < 1f) return;
            if (!f.Locked) return;
            StartStep(f, f.LockBall, f.LockRot, stepDuration);
        }

        /// <summary>How far the pin is from the pose's wish, in units of the step thresholds (1 = time to step).</summary>
        float StepError(Foot f)
        {
            if (!f.Locked) return 0f;
            Vector3 d = TargetBall(f) - f.LockBall;
            d.y = 0f;
            Vector3 a = f.LockRot * Vector3.forward, b = f.TargetRot * Vector3.forward;
            a.y = 0f; b.y = 0f;
            float yaw = a.sqrMagnitude > 1e-6f && b.sqrMagnitude > 1e-6f ? Vector3.Angle(a, b) : 0f;
            return Mathf.Max(d.magnitude / stepTrigger, yaw / stepYawTrigger);
        }

        void Advance(Foot f, float dt)
        {
            if (!f.Stepping) return;
            // a long frame does not skip through the step: the body has moved on, the foot would be up and half way at once
            f.StepT += Mathf.Min(dt, StepFrameMax) / f.StepLength;
            if (f.StepT >= 1f)
            {
                f.Stepping = false;
                // It lands on the pose: pinned there if the foot is planted (or the player stands), else it swings on with the clip.
                if (f.Planted || idleBlend > 0.5f) Lock(f);
                else { f.Locked = false; f.ReleaseWeight = 0f; f.FreeTime = Time.time; }
            }
        }

        void Output(Foot f, float dt, bool grounded)
        {
            Vector3 prev = f.SwingPrev;
            f.SwingPrev = f.TargetPos;
            if (f.Stepping)
            {
                float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(f.StepT));
                Vector3 ball = Vector3.Lerp(f.StepFrom, TargetBall(f), u) + Vector3.up * (stepHeight * Mathf.Sin(Mathf.PI * u));
                f.OutRot = Quaternion.Slerp(f.StepFromRot, f.TargetRot, u);
                f.OutPos = ball - f.OutRot * f.BallLocal;
                f.SwingY = f.OutPos.y; f.SwingYSet = true;
                return;
            }
            if (f.Locked)
            {
                f.OutRot = Quaternion.Slerp(f.TargetRot, f.LockRot, idleBlend);
                if (f.Settle) SettlePin(f, dt);
                DownhillHeel(f, dt, grounded);
                f.OutPos = f.LockBall - f.OutRot * f.BallLocal;
                f.SwingY = f.OutPos.y; f.SwingYSet = true;
                return;
            }
            // Swing (or no lock): the grounded animation, the height eased so a ray crossing a step edge does not pop, plus
            // the fading offset from a pin just let go. The rise of a ramp under the moving foot is carried along at once
            // (eased alone, the height lagged 3 cm behind a 15 degree ramp and the toe scraped up it through the swing).
            Vector3 p = f.TargetPos;
            if (!f.SwingYSet || !grounded) f.SwingY = p.y;
            else
            {
                Vector3 n = f.GroundN;
                float carry = n.y > 0.6f ? Mathf.Clamp(-(n.x * (p.x - prev.x) + n.z * (p.z - prev.z)) / n.y, -0.1f, 0.1f) : 0f;
                f.SwingY = Mathf.Lerp(f.SwingY + carry, p.y, 1f - Mathf.Exp(-swingYRate * dt));
            }
            p.y = f.SwingY;
            f.SwingYSet = true;
            f.HeelCut = 0f;
            f.OutRot = f.TargetRot;
            if (f.ReleaseWeight > 0f)
            {
                p += f.ReleaseOffset * f.ReleaseWeight;
                // A heel DownhillHeel held down eases into the clip's swing (the ankle is p, so the ankle stays put).
                if (f.ReleaseHeel > 0f) f.OutRot = RaiseHeel(f, f.OutRot, -f.ReleaseHeel * f.ReleaseWeight, f.GroundN);
                f.ReleaseWeight = Mathf.Max(0f, f.ReleaseWeight - dt / releaseTime);
            }
            // Kept within swingReach of the leg from its hip once the pelvis is set (KeepInReach).
            f.OutPos = p;
        }

        void LateUpdate()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Late();
            MainTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }

        void Late()
        {
            if (left.Toes == null || right.Toes == null) return;
            if (!Calibrated)
            {
                // The ball of the foot in the IK goal frame and the hip joint in the body frame, from frames with the IK off (the
                // goal is the animated foot); the leg length from the bones.
                if (left.UpperLeg == null || right.UpperLeg == null) return;
                foreach (var f in feet)
                {
                    f.BallSum += Quaternion.Inverse(f.AnimRot) * (f.Toes.position - f.AnimPos);
                    f.HipSum += Quaternion.Inverse(bodyRot) * (f.UpperLeg.position - bodyPos);
                    // The idle pose, flat on the ground: the foot's rotation and heights relative to the root (for stair steps).
                    f.FlatRel = Quaternion.Inverse(root.rotation) * f.AnimRot;
                    // Over the root, as the walk places a foot over the ground under it (Ground): the controller's skin holds the
                    // root 2 cm over the floor, and measured from the floor the feet stood 2 cm over every tread and ramp pin.
                    float groundY = root.position.y;
                    f.BallAbove += Mathf.Max(0f, f.Toes.position.y - groundY) / CalibrationFrames;
                    f.AnkleAbove += (f.AnimPos.y - groundY) / CalibrationFrames;

                    f.BallSide += Vector3.Dot(f.Toes.position - root.position, root.right) / CalibrationFrames;
                    // The sole under the ball and at the back of the heel (heelBehindBall behind it along the foot), in the
                    // goal frame (for the swing's clearance up a slope).
                    Vector3 along = Flat(f.Toes.position - f.AnimPos).normalized;
                    Vector3 ballSole = new Vector3(f.Toes.position.x, groundY, f.Toes.position.z);
                    f.BallSoleSum += Quaternion.Inverse(f.AnimRot) * (ballSole - f.AnimPos);
                    f.HeelSoleSum += Quaternion.Inverse(f.AnimRot) * (ballSole - along * heelBehindBall - f.AnimPos);
                }
                calibrated++;
                if (Calibrated)
                    foreach (var f in feet)
                    {
                        f.BallLocal = f.BallSum / CalibrationFrames;
                        f.HipLocal = f.HipSum / CalibrationFrames;
                        f.BallSole = f.BallSoleSum / CalibrationFrames;
                        f.HeelSole = f.HeelSoleSum / CalibrationFrames;
                        f.LegLength = Vector3.Distance(f.UpperLeg.position, f.LowerLeg.position) + Vector3.Distance(f.LowerLeg.position, f.FootBone.position);
                        f.LockFlat = root.rotation * f.FlatRel;
                    }
                return;
            }
            if (!measure) return;
            long m0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Measure(); }
            finally { MeasureTicks += System.Diagnostics.Stopwatch.GetTimestamp() - m0; }
        }

        /// <summary>The drift measures of this frame's output (<see cref="measure"/> on).</summary>
        void Measure()
        {
            bool grounded = motor == null || motor.Grounded;
            TraceStairs();
            TracePose();
            if (TraceWindowsOverM > 0f) TraceFrame();
            foreach (var f in feet)
            {
                bool stance = ik && lockFeet && grounded && f.Locked && !f.Stepping;
                Vector3 fin = f.Toes.position;
                Vector3 raw = f.AnimPos + f.AnimRot * f.BallLocal;
                // The leg's stretch reads two bone positions (a hierarchy walk each): read once a frame for both windows (U7b
                // follow-up 3: the smoke's measure was 1.8 ms a frame on HIGH on the 3080 Ti).
                float stretchNow = -1f;
                float Stretch() => stretchNow >= 0f ? stretchNow : stretchNow = Vector3.Distance(f.UpperLeg.position, f.FootBone.position) / f.LegLength;
                if (stance && f.InStance && f.LockId != f.StanceLockId)
                {
                    // Re-pinned since the last frame (a step that started and ended in one long frame): close that stance.
                    f.InStance = false;
                    Drift.Add(Segment, f.Name, f.MaxFinal, f.MaxRaw, f.Frames, f.MaxStretch);
                }
                if (stance && !f.InStance)
                {
                    f.InStance = true;
                    f.StanceLockId = f.LockId;
                    f.StartFinal = fin;
                    f.StartRaw = raw;
                    f.MaxFinal = f.MaxRaw = f.MaxStretch = 0f;
                    f.Frames = 0;
                }
                if (stance)
                {
                    f.MaxFinal = Mathf.Max(f.MaxFinal, Horizontal(fin - f.StartFinal));
                    f.MaxRaw = Mathf.Max(f.MaxRaw, Horizontal(raw - f.StartRaw));
                    float stretch = Stretch();
                    f.MaxStretch = Mathf.Max(f.MaxStretch, stretch);
                    if (ReachTrace != null && (stretch > 1f || Horizontal(fin - f.StartFinal) > 0.02f) && ReachTrace.Count < 200)
                    {
                        Vector3 hipEst = bodyPos + bodyRot * f.HipLocal + Vector3.up * PelvisOffset;
                        ReachTrace.Add($"{Time.frameCount} {f.Name} stretch {stretch:0.000} hipErr {(f.UpperLeg.position - hipEst).magnitude:0.000} goalErr {(f.FootBone.position - f.OutPos).magnitude:0.000} " +
                            $"goal-hip {Vector3.Distance(f.OutPos, hipEst) / f.LegLength:0.000} reach {lastReach:0.000} drop {lastDrop:0.000} pelvis {PelvisOffset:0.000} rootY {root.position.y:0.000} lockY {f.LockBall.y:0.000} final {Horizontal(fin - f.StartFinal):0.000}");
                    }
                    f.Frames++;
                }
                else if (f.InStance)
                {
                    f.InStance = false;
                    Drift.Add(Segment, f.Name, f.MaxFinal, f.MaxRaw, f.Frames, f.MaxStretch);
                }

                if (measureClearance && grounded) MeasureClearance(f);
                if (f.LetGoTime >= 0f && (f.Contact <= 0.5f || Time.time - f.LetGoTime >= LetGoLeadCap))
                {
                    LetGoLead.Add(new KeyValuePair<string, float>(f.LetGoSegment ?? "", Mathf.Min(Time.time - f.LetGoTime, LetGoLeadCap)));
                    f.LetGoTime = -1f;
                }
                // A straight-leg step that began after this frame's output still counts this frame's pose (not lifted yet). A
                // planned step (stairs) is a step: the foot is in the air from the clip's lift to its landing.
                bool contact = ik && lockFeet && grounded && !f.Swinging && (f.Stepping ? f.InContact && f.StepFrame == Time.frameCount : f.Contact > 0.5f || f.Locked);
                if (contact && f.InContact && f.Locked && f.LockId != f.ContactLockId) CloseContact(f); // pinned anew: a new plant
                if (contact && !f.InContact)
                {
                    f.InContact = true;
                    f.ContactLetGo = false;
                    f.ContactSegment = Segment;
                    f.ContactLockId = f.LockId;
                    f.ContactStartFinal = fin;
                    f.ContactStartRaw = raw;
                    f.ContactMaxFinal = f.ContactMaxRaw = f.ContactMaxStretch = 0f;
                    f.ContactFrames = 0;
                    f.ContactTags = 0;
                    System.Array.Clear(f.ContactCause, 0, f.ContactCause.Length);
                    f.ContactPrevRaw = raw;
                    f.TraceRows = 0;
                    if (TraceWindowsOverM > 0f)
                    {
                        (f.ContactTrace ??= new System.Text.StringBuilder(4096)).Clear();
                        f.ContactPre = TraceRing();
                    }
                }
                if (contact)
                {
                    f.ContactTags |= WindowTags | (f.Locked && f.Contact <= 0.5f && idleBlend <= 0.5f ? TagHeldLifted : 0);
                    if (!f.ContactLetGo && !f.Locked) f.ContactLetGoTime = Time.time;
                    f.ContactLetGo |= !f.Locked;
                    f.ContactMaxFinal = Mathf.Max(f.ContactMaxFinal, Horizontal(fin - f.ContactStartFinal));
                    f.ContactMaxRaw = Mathf.Max(f.ContactMaxRaw, Horizontal(raw - f.ContactStartRaw));
                    f.ContactMaxStretch = Mathf.Max(f.ContactMaxStretch, Stretch());
                    f.ContactFrames++;
                    float slid = Horizontal(raw - f.ContactPrevRaw);
                    f.ContactPrevRaw = raw;
                    if (slid > 0f) f.ContactCause[WindowCause >= 0 && WindowCause < CauseNames.Length ? WindowCause : CauseNames.Length - 1] += slid;
                    // The trace keeps a window's first 30 frames, then a frame whenever the pose moved 3 mm or the root turned 2
                    // degrees since the last kept one, or the motor noted something (a slow slide over a long stand shows).
                    float yawNow = root.eulerAngles.y;
                    bool keep = f.ContactFrames <= 30 || !string.IsNullOrEmpty(traceNoteNow) || Horizontal(raw - f.TraceLastRaw) >= 0.003f ||
                                Mathf.Abs(Mathf.DeltaAngle(f.TraceLastYaw, yawNow)) >= 2f;
                    if (TraceWindowsOverM > 0f && f.ContactTrace != null && keep && f.TraceRows < 320)
                    {
                        f.TraceRows++;
                        f.TraceLastRaw = raw;
                        f.TraceLastYaw = yawNow;
                        var rp = root.position;
                        f.ContactTrace.Append(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "{0},{1:0.0000},{2:0.000},{3:0.000},{4:0.0},{5:0.000},{6:0.000},{7:0.000},{8:0.000},{9:0.00},{10},{11:0.00},{12:0.000},{13:0.00},{14:0.00},{15},{16},{17}{18:0.00},{19};",
                            Time.frameCount, Time.time, rp.x, rp.z, root.eulerAngles.y, raw.x, raw.z, f.LockBall.x, f.LockBall.z, f.Contact,
                            StateChar(f), idleBlend, phaseNow,
                            motor != null ? motor.AnimSpeed : 0f, motor != null ? motor.LocoRate : 0f, WindowTags, traceAnim, StateChar(Other(f)), Other(f).Contact,
                            traceNoteNow));
                    }
                }
                else if (f.InContact) CloseContact(f);
            }
        }

        /// <summary>
        /// How far the sole's toe tip and heel are below the ground under them (a toe dipping into a step edge, a heel into a
        /// riser): the sole is a line through the ball (at its idle height above the ground) along the foot and its pitch.
        /// </summary>
        void MeasureClearance(Foot f)
        {
            Vector3 ball = f.Toes.position, ankle = f.FootBone.position;
            Vector3 d = ball - ankle, fwd = Flat(d);
            if (fwd.sqrMagnitude < 1e-8f) return;
            fwd.Normalize();
            Vector3 idle = f.FlatRel * f.BallLocal;
            float pitch = Mathf.Atan2(-d.y, Horizontal(d)) - Mathf.Atan2(-idle.y, Horizontal(idle)); // + toe down
            Vector3 sole = ball - Vector3.up * f.BallAbove;
            bool stance = f.Locked && !f.Stepping;
            if (!Clearance.TryGetValue(Segment ?? "", out var c)) Clearance[Segment ?? ""] = c = new float[4];
            for (int i = 0; i < 2; i++)
            {
                float along = i == 0 ? toeBeyondBall : -heelBehindBall;
                Vector3 p = sole + fwd * (along * Mathf.Cos(pitch)) - Vector3.up * (along * Mathf.Sin(pitch));
                if (!Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out var hit, 1.0f, groundMask, QueryTriggerInteraction.Ignore)) continue;
                int slot = (stance ? 0 : 2) + i;
                c[slot] = Mathf.Max(c[slot], hit.point.y - p.y);
            }
        }

        void TraceStairs()
        {
            if (StairTrace == null || motor == null || (motor.StairWeight <= 0f && !StairMode) || StairTrace.Count > 6000) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string Foot(Foot f)
            {
                Vector3 b = BallOf(f);
                string state = f.Swinging ? "S" : f.Stepping ? "T" : f.Locked ? "L" : "F";
                return string.Format(inv, "{0},{1:0.000},{2:0.000},{3:0},{4:0.00},{5:0.000},{6:0.00}", state, b.z, b.y, f.HeelRise, f.Contact,
                    Vector3.Distance(f.UpperLeg.position, f.FootBone.position) / f.LegLength, f.Swinging ? f.PlanU : -1f);
            }
            StairTrace.Add(string.Format(inv, "{0},{1:0.000},{2:0.000},{3:0.000},{4:0.00},{5},{6:0.000},{7:0.000},{8:0.000},{9:0.000},{10:0.000},{11:0.000},{12:0.000},{13},{14},{15:0.00},{16:0.00},{17},{18:0}",
                Time.frameCount, Time.time, root.position.z, root.position.y, motor.StairWeight, StairMode ? 1 : 0, LocoPhase(), motor.PlanarSpeed, motor.LocoRate, motor.AnimSpeed,
                PelvisOffset, lastDrop, lastReach, Foot(left), Foot(right), descend, idleBlend, motor.TurningInPlace ? 1 : 0, root.eulerAngles.y));
        }

        void TracePose()
        {
            if (PoseTrace == null || PoseTrace.Count > 30000) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string State(Foot f) => f.Swinging ? "S" : f.Stepping ? "T" : f.Locked ? "L" : "F";
            float Stretch(Foot f) => Vector3.Distance(f.UpperLeg.position, f.FootBone.position) / f.LegLength;
            var p = root.position;
            var sb = new System.Text.StringBuilder();
            sb.Append(string.Format(inv, "{0},{1:0.0000},{2},{3:0.0000},{4:0.0000},{5:0.0000},{6:0.00},{7:0.0000},{8},{9:0.00},{10},{11},{12:0.000},{13:0.000},{14:0.00},{15:0.00}",
                Time.frameCount, Time.time, Segment, p.x, p.y, p.z, root.eulerAngles.y, PelvisOffset, StairMode ? 1 : 0, Lean,
                State(left), State(right), Stretch(left), Stretch(right), left.Contact, right.Contact));
            foreach (var b in TraceBones)
            {
                var t = anim.GetBoneTransform(b);
                Vector3 q = t != null ? t.position : Vector3.zero;
                sb.Append(string.Format(inv, ",{0:0.0000},{1:0.0000},{2:0.0000}", q.x, q.y, q.z));
            }
            sb.Append(string.Format(inv, ",{0:0.000},{1:0.0000},{2:0.0000},{3:0.00},{4:0.00},{5:0.00},{6:0.00}", phaseNow, left.Lift, right.Lift,
                SwingClearFade(left), SwingClearFade(right), Uphill(left), Uphill(right)));
            sb.Append(string.Format(inv, ",{0:0.0000},{1:0.0000},{2:0.000},{3:0.00}", left.ReachCut, right.ReachCut,
                motor != null ? motor.StrideScale : 1f, Downhill()));
            sb.Append(string.Format(inv, ",{0:0.0},{1:0.0},{2:0.0},{3:0.0},{4:0.0},{5:0.0}", left.HeelOverGround, right.HeelOverGround, left.AnkleOverGround * 100f, right.AnkleOverGround * 100f, left.HeelCut, right.HeelCut));
            PoseTrace.Add(sb.ToString());
        }

        void CloseContact(Foot f)
        {
            if (f.ContactLetGo && f.LetGoTime < 0f) { f.LetGoTime = f.ContactLetGoTime; f.LetGoSegment = f.ContactSegment; }
            f.InContact = false;
            ContactDrift.Add(f.ContactSegment, f.Name, f.ContactMaxFinal, f.ContactMaxRaw, f.ContactFrames, f.ContactMaxStretch, f.ContactLetGo, f.ContactTags,
                (float[])f.ContactCause.Clone());
            if (TraceWindowsOverM > 0f && f.ContactMaxRaw >= TraceWindowsOverM && f.ContactTrace != null)
                lock (WindowTraces)
                {
                    tracesPerTags.TryGetValue(f.ContactTags, out int n);
                    if (WindowTraces.Count < MaxWindowTraces && n < MaxTracesPerTags)
                    {
                        tracesPerTags[f.ContactTags] = n + 1;
                        var cause = new System.Text.StringBuilder();
                        for (int c = 0; c < CauseNames.Length; c++)
                            if (f.ContactCause[c] >= 0.001f) cause.Append(cause.Length > 0 ? " " : "").Append(CauseNames[c]).Append('=').Append((f.ContactCause[c] * 100f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                        WindowTraces.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} {1} {2:0.000} m {3} frames tags {4} letGo {5} cause [{8}]: pre {6} | {7}",
                            name, f.Name, f.ContactMaxRaw, f.ContactFrames, f.ContactTags, f.ContactLetGo, f.ContactPre, f.ContactTrace, cause));
                    }
                }
        }

        static string StateChar(Foot f) => f.Swinging ? "S" : f.Stepping ? "T" : f.Locked ? "L" : "F";

        static readonly int IdleState = Animator.StringToHash("Idle");

        static string StateLetter(int hash) => hash == LocomotionState ? "L" : hash == IdleState ? "I" : hash == 0 ? "0" : "?";

        /// <summary>This IK frame for the window traces: the Animator's state (I idle, L locomotion; "I>L0.25" a transition 25%
        /// through), and a row of both feet and the motor's note into the ring of recent frames.</summary>
        void TraceFrame()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var cur = anim.GetCurrentAnimatorStateInfo(0);
            traceAnim = StateLetter(cur.shortNameHash) + (cur.shortNameHash == LocomotionState ? Mathf.Repeat(cur.normalizedTime, 1f).ToString("0.000", inv) : "");
            if (anim.IsInTransition(0))
            {
                var next = anim.GetNextAnimatorStateInfo(0);
                traceAnim += ">" + StateLetter(next.shortNameHash) + anim.GetAnimatorTransitionInfo(0).normalizedTime.ToString("0.00", inv);
            }
            traceNoteNow = TraceNote ?? "";
            TraceNote = null;
            var rp = root.position;
            Vector3 lr = left.AnimPos + left.AnimRot * left.BallLocal, rr = right.AnimPos + right.AnimRot * right.BallLocal;
            traceRing[traceRingAt++ % traceRing.Length] = string.Format(inv,
                "{0},{1:0.0000},{2},{3:0.000},{4:0.000},{5:0.0},L {6}{7:0.00} {8:0.000} {9:0.000} {10:0.000} {11:0.000} {12},R {13}{14:0.00} {15:0.000} {16:0.000} {17:0.000} {18:0.000} {19},{20},{21:0.00},{22}",
                Time.frameCount, Time.time, traceAnim, rp.x, rp.z, root.eulerAngles.y,
                StateChar(left), left.Contact, lr.x, lr.z, left.LockBall.x, left.LockBall.z, left.LockId,
                StateChar(right), right.Contact, rr.x, rr.z, right.LockBall.x, right.LockBall.z, right.LockId,
                WindowTags, motor != null ? motor.LocoRate : 0f, traceNoteNow);
        }

        string TraceRing()
        {
            var sb = new System.Text.StringBuilder(4096);
            int n = Mathf.Min(traceRingAt, traceRing.Length);
            for (int i = traceRingAt - n; i < traceRingAt; i++) sb.Append(traceRing[i % traceRing.Length]).Append(';');
            return sb.ToString();
        }

        /// <summary>Closes open stances into the log (call before reading <see cref="Drift"/> at the end of a segment). With
        /// <paramref name="contactWindows"/> false an open contact window stays open (it is filed under the segment it started
        /// in), so a route's segment marks never cut a window short.</summary>
        public void FlushStances(bool contactWindows = true)
        {
            foreach (var f in feet)
            {
                if (f.InStance) { f.InStance = false; Drift.Add(Segment, f.Name, f.MaxFinal, f.MaxRaw, f.Frames, f.MaxStretch); }
                if (contactWindows && f.InContact) CloseContact(f);
            }
        }

        static float Horizontal(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    }

    /// <summary>Planted-foot drift per stance, filed by route segment.</summary>
    public sealed class DriftLog
    {
        /// <summary>One stance: worst final and animation-only drift (m), frames, and the straightest the leg got (hip to ankle
        /// over the leg length; 1 is a straight leg).</summary>
        public struct Stance { public string Segment, Foot; public float FinalM, RawM, Stretch; public int Frames; public bool LetGo; public int Tags; public float[] Cause; }

        public readonly List<Stance> Stances = new List<Stance>();

        /// <param name="tags">What happened in the window (<see cref="FootIK.WindowTags"/>), 0 when nobody tags it.</param>
        /// <param name="cause">The pose's slide summed per <see cref="FootIK.CauseNames"/> (m), or null.</param>
        public void Add(string segment, string foot, float finalM, float rawM, int frames, float stretch = 0f, bool letGo = false, int tags = 0, float[] cause = null)
        {
            if (frames < 2) return; // a one-frame touch is not a stance
            Stances.Add(new Stance { Segment = segment ?? "", Foot = foot, FinalM = finalM, RawM = rawM, Frames = frames, Stretch = stretch, LetGo = letGo, Tags = tags, Cause = cause });
        }

        public struct Summary { public int Count; public float P50, P95, Max; }

        public static Summary Summarize(IEnumerable<float> values)
        {
            var v = new List<float>(values);
            if (v.Count == 0) return new Summary();
            v.Sort();
            float At(double q) => v[Math.Min(v.Count - 1, (int)Math.Ceiling(q * v.Count) - 1 < 0 ? 0 : (int)Math.Ceiling(q * v.Count) - 1)];
            return new Summary { Count = v.Count, P50 = At(0.5), P95 = At(0.95), Max = v[v.Count - 1] };
        }
    }
}
