using System;
using System.Collections.Generic;
using GameSystems.Weapons;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.Weapons
{
    /// <summary>One shot the player fired (all its pellets): what the session tells the crowd and the traffic.</summary>
    public struct ShotReport
    {
        public WeaponInfo Weapon;
        /// <summary>The shooter's chest and the muzzle (engine frame).</summary>
        public Vector3 Origin, Muzzle;
        /// <summary>Where the first pellet ended (a hit, or the end of the range).</summary>
        public Vector3 FirstEnd;
        public int Pellets, Hits;
        /// <summary>Pellets that hit a person (lane npc-damage).</summary>
        public int PeopleHits;
        /// <summary>Whether the first pellet hit something, and the hearing radius of the shot (m; the browser's loudness).</summary>
        public bool FirstHit;
        public float Loudness;
    }

    /// <summary>
    /// Lane shooting (BACKLOG 6, 10, 11): firing. Left mouse or the right trigger fires the weapon in hand: hitscan rounds for
    /// the pistol and the rifle, nine pellets for the shotgun, each through the weapon's cone (hip or aimed, widened by recoil
    /// heat: GameSystems.Weapons.RecoilState, ShotCone), from the camera's eye to find what the crosshair covers and then from
    /// the muzzle to it (cover between the gun and the mark stops the round). The trigger from the hip raises the weapon first
    /// (GTA style: a short forced aim, the shot when the gun is up). Each weapon keeps its own magazine and reserve
    /// (FirearmState: the rifle fires automatic, the shotgun loads round by round); R (or the pad's X while aiming) reloads, an
    /// empty trigger clicks dry and starts a reload. A shot kicks the camera up and a little sideways, flashes at the muzzle,
    /// draws tracers, sparks and scorches where it hits (ShotEffects), pushes what moves, and sounds by distance (GunshotAudio).
    /// No firing in or on a vehicle (not on foot), and putting the weapon away stops its reload. Time is the game clock.
    /// </summary>
    public sealed partial class PlayerWeapons
    {
        /// <summary>The forced aim of a trigger from the hip (s), how long a press waits for the gun to come up (s), and how far up it must be.</summary>
        public const float RaiseSeconds = 0.8f, PressLatch = 0.5f, ReadyWeight = 0.5f;
        /// <summary>Pellets of one shot drawn as tracers (a shotgun's nine would be a fan).</summary>
        public const int TracersPerShot = 3;
        /// <summary>The camera kick of one shot against the browser's (its camera is closer).</summary>
        public const float KickScale = 1f;

        /// <summary>Raised once per shot fired (all pellets), after its effects.</summary>
        public event Action<ShotReport> Fired;
        /// <summary>
        /// A player's round that ended on the world (not a person): where, and the way it flew. A car's tyres listen
        /// (PlayerCar: a round by a wheel punctures it; lane police-escalation).
        /// </summary>
        public static event Action<RaycastHit, Vector3> RoundHit;
        /// <summary>Shots fired, pellets fired, pellets that hit something, reloads started.</summary>
        public int Shots { get; private set; }
        public int PelletsFired { get; private set; }
        public int PelletHits { get; private set; }
        public int Reloads { get; private set; }
        public ShotReport LastShot { get; private set; }
        /// <summary>The trigger is held (read from the devices, or set by a test with <see cref="readDevices"/> off).</summary>
        public bool TriggerHeld { get; set; }
        /// <summary>The game clock of the weapons (s; Time.deltaTime summed, so it stops with the game).</summary>
        public double Clock { get; private set; }
        public RecoilState Recoil { get; } = new RecoilState();
        /// <summary>Shots that hit something alive or movable (a body, a vehicle, a rigidbody), and the clock of the last one (the HUD's hit marker).</summary>
        public int TargetHits { get; private set; }
        public double LastTargetHitAt { get; private set; } = double.NegativeInfinity;

        /// <summary>The cone of the next shot of the weapon in hand (radians: hip or aimed, widened by recoil heat); 0 holstered.</summary>
        public float CurrentSpread
        {
            get
            {
                var stats = CurrentAmmo?.Stats;
                return stats == null ? 0f : (float)Recoil.Spread(stats, Aim.Weight > 0.9 && AimHeld);
            }
        }

        readonly Dictionary<string, FirearmState> ammo = new Dictionary<string, FirearmState>();
        readonly System.Random shotRng = new System.Random(4127);
        double raiseUntil = double.NegativeInfinity, pressedAt = double.NegativeInfinity;
        bool reloadQueued;
        double lastShotAt = double.NegativeInfinity;
        string lastWeapon;

        /// <summary>The ammunition of weapon <paramref name="id"/> (made full on first use; null: not a firearm).</summary>
        public FirearmState Ammo(string id)
        {
            if (id == null) return null;
            if (ammo.TryGetValue(id, out var a)) return a;
            var info = Manifest?.Get(id);
            if (info?.Fire == null || info.Fire.Capacity <= 0) return null;
            a = new FirearmState(info.Fire);
            ammo[id] = a;
            return a;
        }

        /// <summary>Weapon <paramref name="id"/> with these rounds in the magazine and in reserve (a loaded save), clamped to what it
        /// holds; any reload is dropped. False when it is not a firearm of the catalog.</summary>
        public bool SetAmmo(string id, int rounds, int reserve)
        {
            var info = id != null ? Manifest?.Get(id) : null;
            if (info?.Fire == null || info.Fire.Capacity <= 0) return false;
            ammo[id] = new FirearmState(info.Fire, Math.Max(0, rounds), Math.Max(0, reserve));
            return true;
        }

        /// <summary>The ammunition of the weapon in hand, null when holstered.</summary>
        public FirearmState CurrentAmmo => Ammo(Current?.Id);

        /// <summary>A fresh press of the trigger (as the left mouse button; for tests).</summary>
        public void PullTrigger() => pressedAt = Clock;

        /// <summary>The reload button (as R; for tests). Starts on the next update.</summary>
        public void PressReload() => reloadQueued = true;

        bool Raised => Clock < raiseUntil;

        /// <summary>Called by Update before the aim eases: the trigger from the hip raises the weapon.</summary>
        void TriggerInput(bool onFoot, bool pressed, bool reload)
        {
            if (pressed) pressedAt = Clock;
            if (reload) reloadQueued = true;
            var info = Current;
            if (!onFoot || info == null) return;
            bool pending = Clock - pressedAt <= PressLatch;
            if ((pending || TriggerHeld) && !AimHeld && info.Fire != null) raiseUntil = Clock + RaiseSeconds;
        }

        /// <summary>Called by Update after the aim eased: reloads, the trigger, recoil recovery.</summary>
        void UpdateFiring(bool onFoot, float dt)
        {
            var info = Current;
            string id = info?.Id;
            if (id != lastWeapon)
            {
                if (lastWeapon != null && ammo.TryGetValue(lastWeapon, out var put)) put.CancelReload();
                Recoil.Clear();
                lastWeapon = id;
            }
            var a = Ammo(id);
            if (!onFoot || a == null)
            {
                a?.CancelReload();
                pressedAt = double.NegativeInfinity;
                raiseUntil = double.NegativeInfinity;
                reloadQueued = false;
                Recoil.Clear();
                return;
            }
            var stats = a.Stats;
            Recoil.Recover(dt, stats);
            a.Update(Clock);
            if (reloadQueued)
            {
                reloadQueued = false;
                if (a.Reload(Clock)) Reloads++;
            }
            bool pending = Clock - pressedAt <= PressLatch;
            bool up = Aim.Weight >= ReadyWeight;
            if (!up) return;
            if (!pending && !TriggerHeld && !a.Bursting) return;
            // held fire is timed from the last round, not from this frame, so a low frame rate does not slow the rifle down
            // (still one round a frame at most)
            double at = Clock;
            if (!pending && lastShotAt > double.NegativeInfinity)
                at = Math.Min(Clock, Math.Max(lastShotAt + stats.Interval, Clock - dt));
            var result = a.Fire(at, pending);
            if (result == TriggerResult.Shot) lastShotAt = at;
            // a press the gun was not ready for (the interval, a magazine change) stays latched a moment
            if (result != TriggerResult.None) pressedAt = double.NegativeInfinity;
            if (result == TriggerResult.Empty)
            {
                DryClick();
                if (a.Reload(Clock)) Reloads++;
                return;
            }
            if (result == TriggerResult.Shot) Shoot(info, stats);
        }

        void Shoot(WeaponInfo info, FirearmStats stats)
        {
            Transform eye = follow != null ? follow.transform : (Camera.main != null ? Camera.main.transform : transform);
            Vector3 chest = transform.position + Vector3.up * 1.4f;
            Vector3 muzzle = chest + transform.forward * 0.5f, barrel = eye.forward;
            if (held.TryGetValue(info.Id, out var h) && h != null && h.Root.activeInHierarchy)
            {
                muzzle = h.Root.transform.TransformPoint(h.Muzzle);
                barrel = -h.Root.transform.forward;
            }
            bool aimed = Aim.Weight > 0.9 && AimHeld;
            double spread = Recoil.Spread(stats, aimed);
            int pellets = Mathf.Max(1, stats.Pellets);
            float range = Mathf.Max(1f, (float)stats.Range);
            var fx = ShotEffects.Get();
            int hits = 0;
            Vector3 firstEnd = muzzle;
            bool firstHit = false, target = false;
            const int mask = ~(1 << 2);
            int peopleHits = 0;
            for (int p = 0; p < pellets; p++)
            {
                ShotCone.Sample(spread, shotRng.NextDouble(), shotRng.NextDouble(), out double right, out double upOff);
                Vector3 dir = (eye.forward + eye.right * (float)right + eye.up * (float)upOff).normalized;
                // what the crosshair covers, then the round from the muzzle to it. Both from the shooter's place on the eye ray on: nothing
                // between the camera and the player is aimed at, neither a person (lane npc-damage) nor a street tree trunk, which the
                // camera passes rather than pulling in (lane tree-colliders: a trunk behind the player took every round)
                float eyeReach = range + Vector3.Distance(eye.position, muzzle);
                float skip = Mathf.Max(0f, Vector3.Dot(chest - eye.position, dir));
                Vector3 eyeFrom = eye.position + dir * skip;
                float ahead = Mathf.Max(0.1f, eyeReach - skip);
                Vector3 mark = Physics.Raycast(eyeFrom, dir, out var eyeHit, ahead, mask, QueryTriggerInteraction.Ignore)
                    ? eyeHit.point : eyeFrom + dir * ahead;
                float markReach = Vector3.Distance(eyeFrom, mark);
                if (OpenCity.Combat.PeopleHits.Raycast(new Ray(eyeFrom, dir), markReach, out var eyePerson)) mark = eyePerson.Point + dir * 0.05f;
                Vector3 path = mark - muzzle;
                if (Vector3.Dot(path, dir) <= 0.05f) path = dir; // the mark is behind the muzzle (pressed against a wall)
                Vector3 shotDir = path.normalized;
                float reach = Mathf.Min(range, path.magnitude + 0.015f);
                bool hit = Physics.Raycast(muzzle, shotDir, out var rh, reach, mask, QueryTriggerInteraction.Ignore);
                Vector3 end = hit ? rh.point : muzzle + shotDir * reach;
                // a person in the round's way: from the chest through the muzzle on (one pressed against the gun is hit too), nearer
                // than what the physics ray met
                Vector3 grip = chest, toEnd = end - grip;
                var ph = default(OpenCity.Combat.PersonHit);
                bool person = toEnd.sqrMagnitude > 1e-4f && OpenCity.Combat.PeopleHits.Raycast(new Ray(grip, toEnd.normalized), toEnd.magnitude, out ph);
                if (person)
                {
                    hit = false;
                    end = ph.Point;
                    hits++;
                    peopleHits++;
                    target = true;
                    double damage = stats.DamageAt(Vector3.Distance(muzzle, ph.Point));
                    ph.Owner.Hurt(ph, damage, shotDir, (float)Math.Max(stats.Impulse, 0.5), GameSystems.HitReact.HitCause.Shot, true);
                    fx.Flesh(ph.Point, ph.Normal, shotDir, shotRng);
                    if (p == 0) { firstEnd = end; firstHit = true; }
                }
                else if (hit)
                {
                    hits++;
                    var body = rh.rigidbody;
                    if (body != null && !body.isKinematic)
                        body.AddForceAtPosition(shotDir * (float)Math.Max(stats.Impulse, 0.5), rh.point, ForceMode.Impulse);
                    bool markable = body == null && rh.collider.gameObject.layer != 8;
                    target |= body != null || rh.collider.gameObject.layer == OpenCity.Tiers.PhysicsLayers.Vehicle || rh.collider.GetComponentInParent<Animator>() != null;
                    fx.Impact(rh.point, rh.normal, shotDir, markable, shotRng);
                    RoundHit?.Invoke(rh, shotDir);
                }
                if (p < TracersPerShot) fx.Tracer(muzzle, end, pellets > 1 ? 0.012f : 0.018f);
                if (p == 0 && !person) { firstEnd = end; firstHit = hit; }
            }
            fx.Flash(muzzle, barrel, stats, shotRng);
            GunshotAudio.Get().Shot(info, muzzle, true);
            Recoil.Shot(stats);
            RecoilState.Kick(stats, shotRng.NextDouble(), out double pitchUp, out double yaw);
            if (motor != null)
            {
                motor.cameraPitch = Mathf.Max(motor.pitchMin, motor.cameraPitch - (float)pitchUp * KickScale);
                motor.cameraYaw += (float)yaw * KickScale * Mathf.Rad2Deg;
            }
            if (h != null && h.Spring != null)
                h.Spring.Kick(Math.Max(0.5, Math.Min(3.5, stats.Kick > 0 ? stats.Kick / h.KickRef : 1)));
            Shots++;
            if (target) { TargetHits++; LastTargetHitAt = Clock; }
            PelletsFired += pellets;
            PelletHits += hits;
            var report = new ShotReport
            {
                Weapon = info, Origin = chest, Muzzle = muzzle, FirstEnd = firstEnd, FirstHit = firstHit,
                Pellets = pellets, Hits = hits, PeopleHits = peopleHits, Loudness = (float)(info.Loudness > 0 ? info.Loudness : 35),
            };
            LastShot = report;
            Fired?.Invoke(report);
        }
    }
}
