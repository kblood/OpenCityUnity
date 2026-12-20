using System;
using System.Collections;
using GameSystems.Wanted;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    public static partial class PlaySessionRoute
    {
        sealed partial class Play
        {
            /// <summary>
            /// Lane mugging (BACKLOG 52, 53), about 30 s on foot, no car: the pistol aimed at a walker 2.5-9 m off (walked up to when those near are running; one who pays, a
            /// commuter or a shopper, when one is near) puts their hands up (shot with the gun on them), after the hold their cash lies
            /// glowing at their feet (shot) and they run; the player walks over it and it goes to the wallet, the HUD's "+$" beside the
            /// cash (shot). No walker near is said, not failed; the police are stood down (as for the harm) and the stars cleared after.
            /// </summary>
            IEnumerator Mug()
            {
                // the leg may walk the player a long way (to a calm walker): back where the harm left him after, so the legs after
                // it in the core group start where they always did
                Vector3 home = s.Motor.transform.position;
                float homeYaw = s.Motor.transform.eulerAngles.y;
                yield return HoldUp();
                if (Vector3.Distance(s.Motor.transform.position, home) > 2f)
                {
                    s.Motor.Teleport(home + Vector3.up * 0.05f, homeYaw);
                    yield return rig.Seconds(0.5f);
                }
            }

            IEnumerator HoldUp()
            {
                meter.Begin("mug");
                var m = s.Mugger;
                if (m == null || s.Cash == null || s.Crowd == null || !s.Crowd.Running || s.Weapons == null) { Say("mug: no mugger, cash, crowd or guns"); yield break; }
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = false; }
                Buttons();
                if (s.Crime != null && s.Crime.Stars > 0) { Say(Wanted("harm") + ": cleared before the mugging"); s.Crime.Level.Clear(); }
                if (!s.Weapons.Shown) yield return rig.Tap(Key.Digit1);
                yield return rig.Seconds(0.8f);
                if (!s.Weapons.Shown || s.Weapons.Current == null || !s.Weapons.Current.Firearm) { Say("mug: 1 did not draw the pistol, skipped"); yield break; }

                Say(FormattableString.Invariant($"mug: {s.Cash.Drops.Dropped} wallet(s) dropped before (the harm's kill), {s.Cash.Drops.Count} on the ground"));

                // someone near who will pay; after 6 s anyone near (the thin MINIMAL crowd). The harm's shots leave the walkers near
                // fleeing or cowering: then the player walks toward the nearest calm one (up to 45 m, at most 4 times) and takes them
                // when they are still calm and in sight, else looks again.
                const int clear = ~(1 << 2);
                // why a walker will not do (null: they will): calm, not mugged yet, a payer (or anyone), in sight from the eye and
                // (with back) from behind the shoulder, where the camera is
                string Why(OpenCity.Crowd.CrowdBody r, bool anyKind, bool back)
                {
                    if (r == null || r.Culled) return "gone";
                    int at = s.Crowd.Present(r.Slot, r.Generation);
                    if (at < 0) return "not drawn";
                    string mode = s.Crowd.DrawnAt(at).Mode;
                    if (mode == "flee" || mode == "cower" || mode == "report" || mode == "fight") return mode;
                    string one = CrowdVictims.Id(r.Slot, r.Generation);
                    if (!m.Encounter.Muggable(one)) return "not muggable";
                    if (!anyKind && !MuggingRules.Pays(MuggingRules.OutcomeOf(MuggingRules.ArchetypeOf(one), false))) return "would not pay";
                    Vector3 me = s.Motor.transform.position;
                    Vector3 chest = r.transform.position + Vector3.up * 1.25f;
                    if (Physics.Linecast(me + Vector3.up * 1.4f, chest, clear, QueryTriggerInteraction.Ignore)) return "out of sight";
                    Vector3 cam = me - Vector3.ProjectOnPlane(chest - me, Vector3.up).normalized * 2.2f + Vector3.up * 1.7f;
                    if (back && Physics.Linecast(cam, chest, clear, QueryTriggerInteraction.Ignore)) return "hidden from the camera";
                    return null;
                }
                OpenCity.Crowd.CrowdBody Pick(float min, float max, bool anyKind, bool inLine, bool back)
                {
                    OpenCity.Crowd.CrowdBody found = null;
                    Vector3 me = s.Motor.transform.position;
                    float best = float.PositiveInfinity;
                    foreach (var r in s.Crowd.NearRigs())
                    {
                        if (r == null || r.Culled) continue;
                        float d = Vector3.Distance(r.transform.position, me);
                        if (d < min || d > max || d >= best) continue;
                        string why = Why(r, anyKind, back);
                        if (why != null && !(!inLine && (why == "out of sight" || why == "hidden from the camera"))) continue;
                        best = d;
                        found = r;
                    }
                    return found;
                }
                OpenCity.Crowd.CrowdBody target = null;
                float start = Time.time;
                int walks = 0;
                for (float until = Time.time + 40f; target == null && Time.time < until;)
                {
                    bool anyKind = Time.time - start > 6f;
                    target = Pick(2.5f, 9f, anyKind, true, true) ?? (walks > 0 ? Pick(2.5f, 9f, anyKind, true, false) : null);
                    if (target != null) break;
                    var far = walks < 4 ? Pick(9f, 45f, anyKind, false, false) : null;
                    if (far == null) { yield return rig.Seconds(0.5f); continue; }
                    walks++;
                    var farBody = far.transform;
                    string farId = CrowdVictims.Id(far.Slot, far.Generation);
                    Say(FormattableString.Invariant($"mug: no calm walker near, walking toward {farId} {Vector3.Distance(farBody.position, s.Motor.transform.position):0.0} m off"));
                    yield return rig.WalkTo(() => farBody != null ? farBody.position : s.Motor.transform.position, 4.5f, 10f);
                    if (far == null || far.Slot < 0 || CrowdVictims.Id(far.Slot, far.Generation) != farId) continue;
                    float near = Vector3.Distance(farBody.position, s.Motor.transform.position);
                    string why = near < 2f || near > 10f ? FormattableString.Invariant($"{near:0.0} m off") : Why(far, anyKind, false);
                    if (why == null) target = far;
                    else Say($"mug: {farId} will not do now ({why})");
                }
                if (target == null) { Say("mug: no calm walker in sight 2.5-9 m off (nor one to walk to), skipped"); yield return rig.Tap(Key.Digit1); yield break; }
                string id = CrowdVictims.Id(target.Slot, target.Generation);
                var arch = MuggingRules.ArchetypeOf(id);
                Say(FormattableString.Invariant($"mug: {id}, a {arch.Name}, {Vector3.Distance(target.transform.position, s.Motor.transform.position):0.0} m off"));
                // stopped for the aim (as a walker the gun is turned on does), facing the player
                m.Victims.Hold(id, s.Motor.transform.position, 3);
                var body = target.transform;
                Vector3 last = body.position + Vector3.up * 1.2f;
                Vector3 Chest()
                {
                    if (body == null) return last;
                    var anim = body.GetComponentInChildren<Animator>();
                    var spine = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Chest) : null;
                    return last = spine != null ? spine.position : body.position + Vector3.up * 1.2f;
                }
                MugEvent seen = MugEvent.None;
                void Watch(MugEvent e, string who) { if (who == id && e != MugEvent.Punch) seen = e; }
                m.Happened += Watch;
                yield return Demand(id, arch, Chest, () => seen);
                m.Happened -= Watch;
                Buttons();
                yield return rig.Tap(Key.Digit1); // holstered
                yield return rig.Seconds(0.6f);
                if (s.Crime != null && s.Crime.Stars > 0) s.Crime.Level.Clear();
                meter.Skip();
            }

            /// <summary>The gun kept on <paramref name="id"/> until they act, the shots, and the walk over their cash.</summary>
            IEnumerator Demand(string id, MugArchetype arch, Func<Vector3> chest, Func<MugEvent> seen)
            {
                var m = s.Mugger;
                int cash0 = s.Wallet.Cash, drops0 = s.Cash.Drops.Dropped;
                for (float until = Time.time + 3f; seen() == MugEvent.None && Time.time < until;) yield return AimAt(chest, 1);
                if (seen() != MugEvent.HandsUp) { Say($"mug: WARNING no hands up within 3 s of the gun on them ({seen()}, {m.Encounter.State}, prompt '{m.Prompt}')"); yield break; }
                yield return AimAt(chest, 30); // the hands go up (eased)
                if (m.Prompt != Mugger.HandsUpPrompt) Say($"mug: WARNING the prompt with the hands up is '{m.Prompt}'");
                string shown = s.Leg.Hud().Prompt;
                if (shown != Mugger.HandsUpPrompt && shown != OpenCity.Wanted.CrimeReporter.StopCallPrompt) Say($"mug: WARNING the HUD shows '{shown}' with the hands up");
                Say($"mug: hands up, {m.PosedThisFrame} posed, the crime reported ({Wanted("demand")})");
                yield return Shot("17a-mug-hands-up");
                for (float until = Time.time + 3f; seen() == MugEvent.HandsUp && Time.time < until;) yield return AimAt(chest, 1);
                Buttons();
                Say($"mug: {seen()}, prompt '{m.Prompt}'");
                if (seen() != MugEvent.Paid) { Say($"mug: a {arch.Name} does not pay ({seen()}), no cash to pick up"); yield break; }
                if (s.Cash.Drops.Dropped == drops0) { Fail("mug: paid, but no cash on the ground"); yield break; }
                int amount = m.LastDropped;
                Vector3 drop = m.LastDropAt;
                yield return rig.Seconds(0.8f); // fallen, the victim running off
                Vector3 from = Vector3.ProjectOnPlane(s.Motor.transform.position - drop, Vector3.up).normalized;
                yield return WorldShot("17b-mug-cash", drop + from * 1.8f + Vector3.Cross(Vector3.up, from) * 0.6f + Vector3.up * 1.2f, drop + Vector3.up * 0.1f, 45f);
                yield return rig.WalkTo(() => drop, 0.5f, 10f);
                for (float until = Time.time + 1f; s.Wallet.Cash == cash0 && Time.time < until;) yield return null;
                if (s.Wallet.Cash - cash0 != amount) { Say($"mug: WARNING walked to the cash, the wallet went {cash0} -> {s.Wallet.Cash}, ${amount} dropped, {s.Cash.Drops.Count} on the ground"); yield break; }
                yield return rig.Seconds(0.2f);
                yield return Shot("17c-mug-picked-up");
                Say($"mug: picked up ${amount} ({Wanted("mugging")}); HUD '{s.Missions.Model.CashDelta}'; wads made {s.Cash.Made}, shown {s.Cash.Shown}");
            }
        }
    }
}
