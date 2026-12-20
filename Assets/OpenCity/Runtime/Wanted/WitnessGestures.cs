using System.Collections.Generic;
using GameSystems.Wanted;
using OpenCity.Crowd;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.Wanted
{
    /// <summary>
    /// What a witness does with the right arm (BACKLOG 16, the browser's 'report' pose, src/game/combat/pedestrians.js CALL), now in the
    /// stages of a call (lane witness-stop): nothing while they react (run a few steps, duck), a short point at the crime, the phone
    /// held in front of the face while they dial, then at the ear until a moment after the call has gone through; one who only saw
    /// it points for a moment. A small phone sits in the hand from the dial on; a stopped call drops it to the ground. The pose is
    /// laid over the animated one by two-bone IK (<see cref="LimbIK"/>) after the Animator and the foot IK, eased in and out.
    /// <see cref="Pose"/> works on any humanoid; the component does it for the crowd's near rigs (<see cref="CrowdWitnesses"/> adds the calls).
    /// </summary>
    [DefaultExecutionOrder(400)]
    public sealed class WitnessGestures : MonoBehaviour
    {
        /// <summary>A caller points for at most this long just before the phone comes out (s); an onlooker points this long.</summary>
        public const float PointMax = 0.9f, LookerPoint = 1.6f;
        /// <summary>Easing in, out and between the stages (s).</summary>
        public const float Ease = 0.25f;
        /// <summary>A dropped phone lies on the ground this long (s).</summary>
        public const float DroppedSeconds = 8f;
        /// <summary>The phone: 7.5 x 15 cm, 1.2 cm thick.</summary>
        static readonly Vector3 PhoneSize = new Vector3(0.075f, 0.15f, 0.012f);

        /// <summary>One witness's gesture timeline, in game seconds.</summary>
        public struct Gesture
        {
            public int Slot, Generation;
            public Vector3 Crime;
            /// <summary>The crime seen; pointing from; the phone out; the talk begun; the end.</summary>
            public float Start, PointFrom, PhoneAt, TalkAt, End;
            public bool Phone;

            /// <summary>The timeline of a witness who saw a crime at <paramref name="now"/>: a caller reacts, points a moment, dials and
            /// talks per <paramref name="call"/> and on for <paramref name="talk"/> s after the call went through; an onlooker points only.</summary>
            public static Gesture Of(Vector3 crime, float now, CallTimeline call, bool phone, float talk)
            {
                if (!phone) return new Gesture { Crime = crime, Start = now, PointFrom = now, PhoneAt = now + LookerPoint, TalkAt = now + LookerPoint, End = now + LookerPoint };
                float phoneAt = now + (float)call.React, talkAt = phoneAt + (float)call.Dial;
                return new Gesture
                {
                    Crime = crime, Start = now, PointFrom = phoneAt - Mathf.Min(PointMax, 0.45f * (float)call.React), PhoneAt = phoneAt, TalkAt = talkAt,
                    End = talkAt + (float)call.Talk + talk, Phone = true,
                };
            }
        }

        public CrowdDirector Crowd;
        readonly List<Gesture> gestures = new List<Gesture>();
        readonly Dictionary<Animator, LimbIK> arms = new Dictionary<Animator, LimbIK>();
        /// <summary>Phones in hands now (one per gesture in its phone stages) and dropped ones on the ground.</summary>
        readonly List<Transform> phones = new List<Transform>();
        readonly List<(Transform phone, float born, float fallFrom, float ground)> dropped = new List<(Transform, float, float, float)>();
        readonly Dictionary<(int, int), Transform> held = new Dictionary<(int, int), Transform>();
        readonly HashSet<(int, int)> drawn = new HashSet<(int, int)>();
        Material phoneMaterial;
        /// <summary>Gestures shown now, and drawn this frame on a rig.</summary>
        public int Showing => gestures.Count;
        public int DrawnThisFrame { get; private set; }
        /// <summary>Gestures shown so far, phone calls among them; phones in hands now; phones dropped so far.</summary>
        public int Shown { get; private set; }
        public int Phoned { get; private set; }
        public int PhonesInHand => held.Count;
        public int Dropped { get; private set; }

        public void Add(Gesture g)
        {
            // one gesture per person: a call outranks pointing, a later one replaces an earlier one of the same kind
            for (int i = 0; i < gestures.Count; i++)
            {
                var old = gestures[i];
                if (old.Slot != g.Slot || old.Generation != g.Generation) continue;
                if (old.Phone && !g.Phone && Time.time < old.End) return;
                gestures[i] = g;
                Shown++;
                if (g.Phone) Phoned++;
                return;
            }
            gestures.Add(g);
            Shown++;
            if (g.Phone) Phoned++;
        }

        /// <summary>Ends the gesture of the person in <paramref name="slot"/> now (eased out); with <paramref name="drop"/> a phone in their hand falls.</summary>
        public void Stop(int slot, int generation, bool drop)
        {
            float now = Time.time;
            for (int i = 0; i < gestures.Count; i++)
            {
                var g = gestures[i];
                if (g.Slot != slot || g.Generation != generation) continue;
                if (g.End > now) g.End = now;
                if (g.PhoneAt > now) g.PhoneAt = g.TalkAt = now + 10f; // no phone after this
                gestures[i] = g;
            }
            if (!held.TryGetValue((slot, generation), out var phone)) return;
            held.Remove((slot, generation));
            if (!drop) { phone.gameObject.SetActive(false); phones.Add(phone); return; }
            float ground = phone.position.y - 1.4f;
            if (Physics.Raycast(phone.position + Vector3.up * 0.05f, Vector3.down, out var hit, 3f, ~(1 << 2), QueryTriggerInteraction.Ignore)) ground = hit.point.y;
            dropped.Add((phone, now, phone.position.y, ground + PhoneSize.z * 0.5f));
            Dropped++;
        }

        void LateUpdate()
        {
            DrawnThisFrame = 0;
            float now = Time.time;
            drawn.Clear();
            for (int i = gestures.Count - 1; i >= 0; i--)
            {
                var g = gestures[i];
                if (now > g.End + Ease) { gestures.RemoveAt(i); continue; }
                if (Crowd == null || Crowd.Rigs == null || !Crowd.Rigs.TryBound(g.Slot, out var body) || body == null || body.Generation != g.Generation) continue;
                var anim = body.Animator;
                if (anim == null || !anim.isHuman) continue;
                if (!arms.TryGetValue(anim, out var arm)) arms[anim] = arm = LimbIK.RightArm(anim);
                if (Pose(anim, arm, g, now)) DrawnThisFrame++;
                if (g.Phone && now >= g.PhoneAt && now <= g.End)
                {
                    var phone = Phone(g.Slot, g.Generation);
                    PlacePhone(phone, anim, arm, g, now);
                    drawn.Add((g.Slot, g.Generation));
                }
            }
            // phones whose person is not drawn, or whose call is over, go back to the pool
            if (held.Count > drawn.Count)
            {
                releasing.Clear();
                foreach (var kv in held) if (!drawn.Contains(kv.Key)) releasing.Add(kv.Key);
                foreach (var k in releasing) { var p = held[k]; held.Remove(k); p.gameObject.SetActive(false); phones.Add(p); }
            }
            for (int i = dropped.Count - 1; i >= 0; i--)
            {
                var (p, born, from, ground) = dropped[i];
                float t = now - born;
                if (t > DroppedSeconds || p == null) { if (p != null) { p.gameObject.SetActive(false); phones.Add(p); } dropped.RemoveAt(i); continue; }
                var pos = p.position;
                pos.y = Mathf.Max(ground, from - 4.9f * t * t);
                p.position = pos;
                if (pos.y <= ground + 1e-3f) p.rotation = Quaternion.Euler(90f, p.rotation.eulerAngles.y, 0f);
            }
            if (arms.Count > 64) arms.Clear();
        }

        readonly List<(int, int)> releasing = new List<(int, int)>();

        /// <summary>The phone in the hand of the person in <paramref name="slot"/> (made or taken from the pool).</summary>
        Transform Phone(int slot, int generation)
        {
            if (held.TryGetValue((slot, generation), out var p) && p != null) return p;
            if (phones.Count > 0) { p = phones[phones.Count - 1]; phones.RemoveAt(phones.Count - 1); }
            else
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = "Witness phone";
                Object.Destroy(go.GetComponent<Collider>());
                go.layer = 2;
                go.transform.SetParent(transform, false);
                go.transform.localScale = PhoneSize;
                var r = go.GetComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (phoneMaterial == null)
                {
                    // unlit, from the mission marker's material so its shader variant is surely in the build (a Shader.Find one may be stripped)
                    var src = Resources.Load<Material>("OpenCityMissions/Materials/MarkerCorona");
                    phoneMaterial = src != null ? new Material(src) : new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                    phoneMaterial.name = "Witness phone";
                    phoneMaterial.SetTexture("_BaseMap", Texture2D.whiteTexture);
                    phoneMaterial.mainTexture = Texture2D.whiteTexture;
                    phoneMaterial.SetColor("_BaseColor", new Color(0.09f, 0.12f, 0.16f, 1f));
                    phoneMaterial.SetFloat("_ZWrite", 1f);
                    phoneMaterial.SetFloat("_Cull", 2f);
                }
                r.sharedMaterial = phoneMaterial;
                p = go.transform;
            }
            p.gameObject.SetActive(true);
            held[(slot, generation)] = p;
            return p;
        }

        /// <summary>The phone in the right hand: in front of the face while dialling (screen to the eyes), at the ear while talking.</summary>
        static void PlacePhone(Transform phone, Animator anim, LimbIK arm, in Gesture g, float now)
        {
            var hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            var head = anim.GetBoneTransform(HumanBodyBones.Head);
            if (hand == null) return;
            Vector3 up = Vector3.up, right = anim.transform.right, forward = anim.transform.forward;
            Vector3 eyes = head != null ? head.position + forward * 0.08f : hand.position + up * 0.3f;
            Vector3 palm = hand.position + (hand.position - arm.Lower.position).normalized * 0.06f;
            if (now < g.TalkAt)
            {
                phone.position = palm;
                Vector3 toEyes = eyes - palm;
                phone.rotation = Quaternion.LookRotation(toEyes.sqrMagnitude > 1e-4f ? -toEyes.normalized : -forward, up);
            }
            else
            {
                phone.position = palm;
                phone.rotation = Quaternion.LookRotation(-right, up);
            }
        }

        /// <summary>Lays gesture <paramref name="g"/> at time <paramref name="now"/> over the animated right arm of <paramref name="anim"/>; false outside it.</summary>
        public static bool Pose(Animator anim, LimbIK arm, in Gesture g, float now)
        {
            if (arm == null || now < g.PointFrom || now > g.End + Ease) return false;
            float w = Mathf.Clamp01((now - g.PointFrom) / Ease) * Mathf.Clamp01((g.End + Ease - now) / Ease);
            if (w <= 0f) return false;
            var root = anim.transform;
            Vector3 shoulder = arm.Upper.position, up = Vector3.up, right = root.right, forward = root.forward;
            // pointing: the arm straight out toward the crime, a little above it
            Vector3 to = g.Crime + up * 0.9f - shoulder;
            if (to.sqrMagnitude < 1e-4f) to = forward;
            Vector3 point = shoulder + to.normalized * 0.9f;
            Vector3 pointPole = shoulder - up * 0.4f + right * 0.2f;
            if (!g.Phone || now < g.PhoneAt)
            {
                arm.Solve(point, w, pointPole);
                return true;
            }
            var head = anim.GetBoneTransform(HumanBodyBones.Head);
            Vector3 ear = head != null ? head.position : shoulder + up * 0.25f;
            // dialling: the phone in front of the face, 30 cm out and a little below the eyes
            Vector3 dial = ear + forward * 0.3f - up * 0.12f + right * 0.04f;
            Vector3 dialPole = shoulder + right * 0.1f - up * 0.5f;
            float k = Mathf.Clamp01((now - g.PhoneAt) / Ease);
            k = k * k * (3f - 2f * k);
            if (now < g.TalkAt)
            {
                arm.Solve(Vector3.Lerp(point, dial, k), w, Vector3.Lerp(pointPole, dialPole, k));
                return true;
            }
            // talking: the phone at the right ear, the wrist under and in front of it, the elbow down and out
            Vector3 phone = ear + right * 0.08f - up * 0.07f + forward * 0.05f;
            Vector3 phonePole = shoulder + right * 0.25f - up * 0.45f + forward * 0.1f;
            float m = Mathf.Clamp01((now - g.TalkAt) / Ease);
            m = m * m * (3f - 2f * m);
            arm.Solve(Vector3.Lerp(dial, phone, m), w, Vector3.Lerp(dialPole, phonePole, m));
            return true;
        }
    }

    /// <summary>The session's crowd as witnesses for <see cref="CrimeReporter"/>: the walkers drawn near a crime, reacting, held and posed while they call.</summary>
    public sealed class CrowdWitnesses : CrimeReporter.IWitnesses, CrimeReporter.IWitnessHeads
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
            {
                var one = Candidate(c, w);
                if (Busy != null && Busy(one.Id)) continue;
                into.Add(one);
            }
        }

        /// <summary>Lane mugging: walkers (by id, "walker:12#3") who are no witnesses now: the mugging's victim, hands up or running
        /// off (ducking as a witness with the gun out would keep them down); their own call, if any, comes by <see cref="Victim"/>.</summary>
        public System.Func<string, bool> Busy;

        static CrimeReporter.Candidate Candidate(CrowdDirector c, in CrowdDirector.Walker w) =>
            new CrimeReporter.Candidate { Id = $"walker:{w.Slot}#{w.Generation}", Feet = c.EngineOf(w), Tag = new Who { Slot = w.Slot, Generation = w.Generation } };

        public bool Valid(CrimeReporter.Candidate who)
        {
            var c = crowd();
            return who.Tag is Who w && c != null && c.Running && c.Still(w.Slot, w.Generation);
        }

        public void Calling(CrimeReporter.Candidate who, Vector3 crime, CallTimeline call, bool phone, bool gunOut)
        {
            var c = crowd();
            if (!(who.Tag is Who w) || c == null || !c.Running) return;
            var g = WitnessGestures.Gesture.Of(crime, Time.time, call, phone, CrimeReporter.TalkSeconds);
            g.Slot = w.Slot;
            g.Generation = w.Generation;
            if (phone) c.ReactThenCall(w.Slot, w.Generation, crime, call.React, call.Dial + call.Talk + CrimeReporter.TalkSeconds, gunOut);
            else c.Witness(w.Slot, w.Generation, g.End - g.Start, crime);
            if (gestures != null) { gestures.Crowd = c; gestures.Add(g); }
        }

        public bool Where(CrimeReporter.Candidate who, out Vector3 feet)
        {
            feet = who.Feet;
            var c = crowd();
            if (!(who.Tag is Who w) || c == null || !c.Running || !c.Drawn(w.Slot, w.Generation, out var walker)) return false;
            feet = c.EngineOf(walker);
            return true;
        }

        public void Stopped(CrimeReporter.Candidate who, Vector3 from, CallStop why, bool cower)
        {
            var c = crowd();
            if (!(who.Tag is Who w)) return;
            gestures?.Stop(w.Slot, w.Generation, why == CallStop.Threatened || why == CallStop.Hit);
            if (c == null || !c.Running) return;
            var then = why == CallStop.LostSight || why == CallStop.Other ? CrowdDirector.StopMode.WalkOn : cower ? CrowdDirector.StopMode.Cower : CrowdDirector.StopMode.Run;
            c.StopCall(w.Slot, w.Generation, from, then);
        }

        /// <summary>Lane mugging: whether a walker's own id ("walker:12#3", a mugging's victim) may be found as the victim calling it
        /// in now (once they have run off); null: only the carjack's joiners are.</summary>
        public System.Func<string, bool> WalkerVictims;

        static bool Walker(string id, out int slot, out int generation)
        {
            slot = generation = -1;
            if (id == null || !id.StartsWith("walker:", System.StringComparison.Ordinal)) return false;
            int hash = id.IndexOf('#');
            return hash > 7 && int.TryParse(id.Substring(7, hash - 7), out slot) && int.TryParse(id.Substring(hash + 1), out generation);
        }

        /// <summary>The pulled-out driver himself (lane polish-1): the walker who joined the crowd as <paramref name="victim"/>
        /// (StreetJack gives the joiner the carjack's victim id), not whoever joined last.</summary>
        public bool Victim(string victim, Vector3 at, out CrimeReporter.Candidate who)
        {
            who = default;
            var c = crowd();
            if (c == null || !c.Running) return false;
            if (!c.JoinedAs(victim, out int slot, out int generation) && !(WalkerVictims != null && WalkerVictims(victim) && Walker(victim, out slot, out generation))) return false;
            if (!c.Drawn(slot, generation, out var walker)) return false;
            who = Candidate(c, walker);
            return true;
        }

        public bool Head(CrimeReporter.Candidate who, out Vector3 head)
        {
            head = default;
            var c = crowd();
            if (!(who.Tag is Who w) || c == null || c.Rigs == null || !c.Rigs.TryBound(w.Slot, out var body) || body == null || body.Generation != w.Generation) return false;
            var anim = body.Animator;
            var bone = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
            if (bone == null) return false;
            head = bone.position;
            return true;
        }
    }
}
