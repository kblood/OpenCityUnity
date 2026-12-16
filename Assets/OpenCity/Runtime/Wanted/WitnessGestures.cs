using System.Collections.Generic;
using OpenCity.Crowd;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.Wanted
{
    /// <summary>
    /// What a witness does with the right arm (BACKLOG 16, the browser's 'report' pose, src/game/combat/pedestrians.js CALL): points at
    /// the crime, then holds a phone to the ear until a moment after the call has gone through; one who only saw it points for a moment.
    /// The pose is laid over the animated one by two-bone IK (<see cref="LimbIK"/>) after the Animator and the foot IK, eased in and out.
    /// <see cref="Pose"/> works on any humanoid; the component does it for the crowd's near rigs (<see cref="CrowdWitnesses"/> adds the calls).
    /// </summary>
    [DefaultExecutionOrder(400)]
    public sealed class WitnessGestures : MonoBehaviour
    {
        /// <summary>A caller points for 45 % of the delay, at most this long (s); an onlooker points this long.</summary>
        public const float PointMax = 0.9f, LookerPoint = 1.6f;
        /// <summary>Easing in, out and from pointing to the phone (s).</summary>
        public const float Ease = 0.25f;

        /// <summary>One witness's gesture timeline, in game seconds.</summary>
        public struct Gesture
        {
            public int Slot, Generation;
            public Vector3 Crime;
            public float Start, PointUntil, End;
            public bool Phone;

            /// <summary>The timeline of a witness who saw a crime at <paramref name="now"/>: a caller phones until <paramref name="talk"/> s after
            /// their <paramref name="delay"/>; an onlooker points only.</summary>
            public static Gesture Of(Vector3 crime, float now, float delay, bool phone, float talk)
            {
                float point = phone ? Mathf.Min(PointMax, 0.45f * delay) : LookerPoint;
                return new Gesture { Crime = crime, Start = now, PointUntil = now + point, End = phone ? now + delay + talk : now + point, Phone = phone };
            }
        }

        public CrowdDirector Crowd;
        readonly List<Gesture> gestures = new List<Gesture>();
        readonly Dictionary<Animator, LimbIK> arms = new Dictionary<Animator, LimbIK>();
        /// <summary>Gestures shown now, and drawn this frame on a rig.</summary>
        public int Showing => gestures.Count;
        public int DrawnThisFrame { get; private set; }
        /// <summary>Gestures shown so far, phone calls among them.</summary>
        public int Shown { get; private set; }
        public int Phoned { get; private set; }

        public void Add(Gesture g)
        {
            // one gesture per person: a call outranks pointing, a later one replaces an earlier one of the same kind
            for (int i = 0; i < gestures.Count; i++)
            {
                var old = gestures[i];
                if (old.Slot != g.Slot || old.Generation != g.Generation) continue;
                if (old.Phone && !g.Phone) return;
                gestures[i] = g;
                Shown++;
                if (g.Phone) Phoned++;
                return;
            }
            gestures.Add(g);
            Shown++;
            if (g.Phone) Phoned++;
        }

        void LateUpdate()
        {
            DrawnThisFrame = 0;
            float now = Time.time;
            for (int i = gestures.Count - 1; i >= 0; i--)
            {
                var g = gestures[i];
                if (now > g.End + Ease) { gestures.RemoveAt(i); continue; }
                if (Crowd == null || Crowd.Rigs == null || !Crowd.Rigs.TryBound(g.Slot, out var body) || body == null || body.Generation != g.Generation) continue;
                var anim = body.Animator;
                if (anim == null || !anim.isHuman) continue;
                if (!arms.TryGetValue(anim, out var arm)) arms[anim] = arm = LimbIK.RightArm(anim);
                if (Pose(anim, arm, g, now)) DrawnThisFrame++;
            }
            if (arms.Count > 64) arms.Clear();
        }

        /// <summary>Lays gesture <paramref name="g"/> at time <paramref name="now"/> over the animated right arm of <paramref name="anim"/>; false outside it.</summary>
        public static bool Pose(Animator anim, LimbIK arm, in Gesture g, float now)
        {
            if (arm == null || now < g.Start || now > g.End + Ease) return false;
            float w = Mathf.Clamp01((now - g.Start) / Ease) * Mathf.Clamp01((g.End + Ease - now) / Ease);
            if (w <= 0f) return false;
            var root = anim.transform;
            Vector3 shoulder = arm.Upper.position, up = Vector3.up, right = root.right, forward = root.forward;
            // pointing: the arm straight out toward the crime, a little above it
            Vector3 to = g.Crime + up * 0.9f - shoulder;
            if (to.sqrMagnitude < 1e-4f) to = forward;
            Vector3 point = shoulder + to.normalized * 0.9f;
            Vector3 pointPole = shoulder - up * 0.4f + right * 0.2f;
            if (!g.Phone || now < g.PointUntil)
            {
                arm.Solve(point, w, pointPole);
                return true;
            }
            // the phone at the right ear: the wrist under and in front of it, the elbow down and out
            var head = anim.GetBoneTransform(HumanBodyBones.Head);
            Vector3 ear = head != null ? head.position : shoulder + up * 0.25f;
            Vector3 phone = ear + right * 0.08f - up * 0.07f + forward * 0.05f;
            Vector3 phonePole = shoulder + right * 0.25f - up * 0.45f + forward * 0.1f;
            float k = Mathf.Clamp01((now - g.PointUntil) / Ease);
            k = k * k * (3f - 2f * k);
            arm.Solve(Vector3.Lerp(point, phone, k), w, Vector3.Lerp(pointPole, phonePole, k));
            return true;
        }
    }

    /// <summary>The session's crowd as witnesses for <see cref="CrimeReporter"/>: the walkers drawn near a crime, held and posed while they call.</summary>
    public sealed class CrowdWitnesses : CrimeReporter.IWitnesses
    {
        readonly System.Func<CrowdDirector> crowd;
        readonly WitnessGestures gestures;
        readonly List<CrowdDirector.Walker> walkers = new List<CrowdDirector.Walker>();

        sealed class Who { public int Slot, Generation; }

        /// <param name="crowd">The crowd now (a tier change makes a new one).</param>
        public CrowdWitnesses(System.Func<CrowdDirector> crowd, WitnessGestures gestures)
        {
            this.crowd = crowd;
            this.gestures = gestures;
        }

        public void Near(Vector3 at, float radius, List<CrimeReporter.Candidate> into)
        {
            var c = crowd();
            if (c == null || !c.Running) return;
            walkers.Clear();
            c.WalkersNear(at, radius, walkers);
            foreach (var w in walkers)
                into.Add(new CrimeReporter.Candidate { Id = $"walker:{w.Slot}#{w.Generation}", Feet = c.EngineOf(w), Tag = new Who { Slot = w.Slot, Generation = w.Generation } });
        }

        public bool Valid(CrimeReporter.Candidate who)
        {
            var c = crowd();
            return who.Tag is Who w && c != null && c.Running && c.Still(w.Slot, w.Generation);
        }

        public void Calling(CrimeReporter.Candidate who, Vector3 crime, float delay, bool phone)
        {
            var c = crowd();
            if (!(who.Tag is Who w) || c == null || !c.Running) return;
            var g = WitnessGestures.Gesture.Of(crime, Time.time, delay, phone, CrimeReporter.TalkSeconds);
            g.Slot = w.Slot;
            g.Generation = w.Generation;
            c.Witness(w.Slot, w.Generation, g.End - g.Start, crime);
            if (gestures != null) { gestures.Crowd = c; gestures.Add(g); }
        }
    }
}
