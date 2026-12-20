using System;
using System.Collections;
using GameSystems.Police;
using GameSystems.Wanted;
using OpenCity.Player;
using OpenCity.Vehicles;
using OpenCity.Wanted;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane police-combat (BACKLOG 50): the arrest. Being in range is no longer a bust. An officer has to reach the player, who must
    /// be on foot and not fighting. A player in a car that has stopped is pulled out first. The officer then takes hold behind him and
    /// the player's hands go behind his back (LimbIK, <see cref="PolicePoses"/>). The cuffing takes
    /// <see cref="OfficerRules.CuffSeconds"/> s (3 s, a hitching frame counting at most <see cref="OfficerRules.CuffMaxStep"/>), during
    /// which the player mashes F (or the pad's south button; every press counted, <see cref="OpenCity.Session.StrugglePresses"/>) to fill
    /// <see cref="CuffAttempt.Progress"/>. A full bar means he breaks free: the officer goes down for
    /// <see cref="OfficerRules.ShoveSeconds"/> s, resisting arrest adds a star, and no officer takes hold again for
    /// <see cref="RegrabAfter"/> s. Running before the grab also gets away. If the bar is short at the end he is busted: the bail,
    /// then the station, as before.
    /// </summary>
    public sealed partial class PoliceHost
    {
        /// <summary>After breaking free, or a cuffing cut short, no officer takes hold again for this long (s).</summary>
        public const float RegrabAfter = 3f;
        /// <summary>The officer stands this far behind the player while he cuffs him (m).</summary>
        public const float CuffBehind = 0.5f;
        /// <summary>The prompt on screen while the player is being cuffed.</summary>
        public const string StrugglePrompt = "Mash F to break free";

        /// <summary>The cuffing under way (null: none), the officer doing it, and when it began.</summary>
        public CuffAttempt Cuffing { get; private set; }
        public Officer Cuffer { get; private set; }
        public float CuffStart { get; private set; } = float.NegativeInfinity;
        /// <summary>Cuffings begun, broken free of, and their last result and length (s).</summary>
        public int Cuffings { get; private set; }
        public int BrokeFree { get; private set; }
        public float BrokeFreeAt { get; private set; } = float.NegativeInfinity;
        public CuffResult LastCuff { get; private set; }
        public float LastCuffSeconds { get; private set; }
        /// <summary>The player held by an officer (pulled out of his car, or being cuffed): his hands go behind his back.</summary>
        public bool Holding => Cuffer != null && (Cuffing != null || Busting);

        /// <summary>Tests only: an officer holds the player as in the drag out of a car (Cuffer set, no cuffing yet); null lets go.</summary>
        public void HoldForTest(Officer o) => Cuffer = o;

        float regrabAfter = float.NegativeInfinity;
        float shake;

        IEnumerator Cuff(Officer o)
        {
            Cuffer = o;
            Hold?.Invoke(true);
            if (Entry != null && Entry.State != CarEntry.Phase.OnFoot)
            {
                // pulled out: the car exit, once the car is still
                Debug.Log($"[police] officer {o.Id} pulls the player out of the car");
                Say(o, PoliceBarks.OutOfTheCar, force: true);
                for (float until = Time.time + 6f; Entry.State != CarEntry.Phase.OnFoot && Time.time < until && Cuffer == o;)
                {
                    if (Entry.State == CarEntry.Phase.Seated) Entry.Press();
                    yield return null;
                }
                if (Entry.State != CarEntry.Phase.OnFoot) Entry.Cancel();
                if (Cuffer != o || Entry.State != CarEntry.Phase.OnFoot) { EndCuffing(); yield break; }
            }
            var attempt = new CuffAttempt();
            Cuffing = attempt;
            CuffStart = Time.time;
            Cuffings++;
            Say(o, PoliceBarks.Cuffing, force: true);
            Debug.Log(FormattableString.Invariant($"[police] officer {o.Id} cuffing the player at {Crime.Stars} star(s)"));
            StrugglePresses?.Invoke(); // presses from before the grab (F at a car door) do not count
            while (!attempt.Done)
            {
                if (Cuffer != o || o.Dead || !Officers.Contains(o) || Busting) { EndCuffing(); yield break; }
                HoldBehind(o);
                // every press since the last frame (lane smoke-flakes: counted by event, so the rate it takes does not depend on the
                // frame rate; the step counts at most CuffMaxStep, so a stalled frame does not eat the struggle's time)
                int pressed = StrugglePresses != null ? StrugglePresses() : Struggle != null && Struggle() ? 1 : 0;
                if (pressed > 0 && Time.timeScale > 0f) { attempt.Press(pressed); shake = 0.14f; } // presses in the pause menu are drained, not counted
                attempt.Step(Time.deltaTime);
                shake = Mathf.Max(0f, shake - Time.deltaTime);
                yield return null;
            }
            LastCuff = attempt.Result;
            LastCuffSeconds = Time.time - CuffStart;
            Debug.Log(FormattableString.Invariant($"[police] cuffing over after {LastCuffSeconds:0.00} s, {attempt.Presses} presses: {attempt.Result}"));
            if (attempt.Result == CuffResult.BrokeFree)
            {
                BreakFree(o);
                yield break;
            }
            Cuffing = null;
            // busted: he stays held through the bail and the fade
            yield return Bust(o);
            Cuffer = null;
        }

        /// <summary>The officer behind the player, facing the way he faces, and the player still.</summary>
        void HoldBehind(Officer o)
        {
            var me = Motor.transform;
            Vector3 fwd = me.forward;
            fwd.y = 0f;
            fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward;
            o.At = Grounded(me.position - fwd * CuffBehind);
            o.Pace = Vector3.zero;
            o.Yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            if (o.Gun != null) o.Gun.SetActive(false);
            o.AimWeight = 0f;
            Place(o);
            if (o.Anim != null) o.Anim.SetFloat(SpeedId, 0f);
        }

        void BreakFree(Officer o)
        {
            Cuffing = null;
            Cuffer = null;
            BrokeFree++;
            BrokeFreeAt = Time.time;
            regrabAfter = Time.time + RegrabAfter;
            // shoved: he staggers back off the player and goes down
            Vector3 back = o.At - Motor.transform.position;
            back.y = 0f;
            back = back.sqrMagnitude > 1e-4f ? back.normalized : -Motor.transform.forward;
            Vector3 to = o.At + back * 0.7f;
            if (OfficerNav.Free(Grounded(to))) o.At = Grounded(to);
            KnockDown(o, back, (float)OfficerRules.ShoveSeconds);
            int stars = Crime.Stars;
            Crime.Level.Witnessed(Crimes.ResistingArrest, CrimeReporter.Js(Motor.transform.position), Time.time, atLeastStars: stars + 1, officer: "officer-" + o.Id);
            Officer other = null;
            foreach (var x in Officers) if (x != o && !x.Dead) { other = x; break; }
            Say(other ?? o, PoliceBarks.Resisting, force: true);
            Hold?.Invoke(false);
            Debug.Log(FormattableString.Invariant($"[police] broke free of officer {o.Id}: resisting arrest, {stars} -> {Crime.Stars} star(s)"));
        }

        /// <summary>A cuffing cut short (the officer hit, the host switched off): the player let go.</summary>
        void EndCuffing()
        {
            bool had = Cuffer != null;
            Cuffing = null;
            Cuffer = null;
            regrabAfter = Time.time + 1f;
            if (had && !Busting) Hold?.Invoke(false);
        }

        // ---- the poses (after the animator: PolicePoses) ---------------------------------------------------------------------------

        LimbIK playerRight, playerLeft;
        Animator playerAnim;

        /// <summary>Called after the animators and the player's own poses: the officers' arms and guns, the cuffed player's hands.</summary>
        internal void LatePose()
        {
            float dt = Time.deltaTime;
            Vector3 me = Motor != null ? Motor.transform.position : Vector3.zero;
            foreach (var o in Officers)
            {
                if (o.Dead || o.Body == null) continue;
                bool drawn = o.Intent.Drawn && o != Cuffer && Time.time >= o.DownUntil;
                if (o.Gun != null && o.Gun.activeSelf != drawn) o.Gun.SetActive(drawn);
                o.AimWeight = Mathf.MoveTowards(o.AimWeight, drawn ? 1f : 0f, dt / 0.25f);
                if (o.AimWeight > 0.001f && o.Anim != null && o.Anim.isHuman) AimArm(o, me);
                else if (drawn && o.Gun != null) HeldOut(o, me);
                if (o == Cuffer && Cuffing != null) Grip(o);
            }
            if (Holding) PlayerHandsBehind();
        }

        void AimArm(Officer o, Vector3 me)
        {
            var shoulder = o.Anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var hand = o.Anim.GetBoneTransform(HumanBodyBones.RightHand);
            if (shoulder == null || hand == null || o.RightArm == null) return;
            Vector3 target = me + Vector3.up * 1.15f;
            Vector3 dir = target - shoulder.position;
            if (dir.sqrMagnitude < 1e-4f) return;
            dir.Normalize();
            o.RightArm.Solve(shoulder.position + dir * 0.56f, o.AimWeight, shoulder.position + Vector3.down * 0.3f + Vector3.Cross(Vector3.up, dir) * 0.2f);
            if (o.LeftArm != null && o.Brain.Weapon == OfficerWeapon.Pistol)
                o.LeftArm.Solve(hand.position + Vector3.down * 0.04f - Vector3.Cross(Vector3.up, dir) * 0.04f, o.AimWeight * 0.85f);
            if (o.Gun == null) return;
            var rot = Quaternion.LookRotation(-dir, Vector3.up);
            o.Gun.transform.SetPositionAndRotation(hand.position + dir * 0.05f - rot * o.GunGrip, rot);
        }

        /// <summary>A body with no humanoid arms (the stand-in): the gun held out from the right shoulder at the player.</summary>
        void HeldOut(Officer o, Vector3 me)
        {
            Vector3 shoulder = o.At + Vector3.up * 1.4f + Quaternion.Euler(0f, o.Yaw, 0f) * Vector3.right * 0.2f;
            Vector3 dir = me + Vector3.up * 1.15f - shoulder;
            if (dir.sqrMagnitude < 1e-4f) return;
            dir.Normalize();
            var rot = Quaternion.LookRotation(-dir, Vector3.up);
            o.Gun.transform.SetPositionAndRotation(shoulder + dir * 0.6f - rot * o.GunGrip, rot);
        }

        /// <summary>The cuffing officer's hands on the player's wrists.</summary>
        void Grip(Officer o)
        {
            if (playerAnim == null) return;
            var rw = playerAnim.GetBoneTransform(HumanBodyBones.RightHand);
            var lw = playerAnim.GetBoneTransform(HumanBodyBones.LeftHand);
            if (rw == null || lw == null) return;
            o.RightArm?.Solve(rw.position, 1f);
            o.LeftArm?.Solve(lw.position, 1f);
        }

        /// <summary>The player's hands behind his back (a cuff pose), shaking while he struggles.</summary>
        void PlayerHandsBehind()
        {
            var anim = Motor != null ? Motor.Animator : null;
            if (anim == null || !anim.isHuman) return;
            if (anim != playerAnim)
            {
                playerAnim = anim;
                playerRight = LimbIK.RightArm(anim);
                playerLeft = LimbIK.LeftArm(anim);
            }
            var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            if (hips == null || playerRight == null || playerLeft == null) return;
            var t = Motor.transform;
            float jolt = shake > 0f ? Mathf.Sin(Time.time * 60f) * 0.05f * (shake / 0.14f) : 0f;
            Vector3 small = hips.position - t.forward * 0.2f + Vector3.up * 0.02f;
            playerRight.Solve(small + t.right * (0.05f + jolt), 1f, hips.position + t.right * 0.4f - t.forward * 0.1f);
            playerLeft.Solve(small - t.right * (0.05f - jolt), 1f, hips.position - t.right * 0.4f - t.forward * 0.1f);
        }
    }
}
