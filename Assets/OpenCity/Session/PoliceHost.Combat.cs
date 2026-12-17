using System;
using System.Collections.Generic;
using GameSystems.HitReact;
using GameSystems.Police;
using GameSystems.Wanted;
using GameSystems.Weapons;
using OpenCity.Combat;
using OpenCity.Player;
using OpenCity.Tiers;
using OpenCity.Vehicles;
using OpenCity.Wanted;
using OpenCity.Weapons;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane police-combat: officers who fight. They are people the player's rounds hit (an <see cref="IPeople"/>: the walkers' analytic
    /// body capsule and head sphere, <see cref="PersonHealth"/>, a stagger or a knock-down by <see cref="HitReaction"/>), and they die
    /// as the walkers do (a ragdoll within the tier's budget, else a fall about the feet; the body lies by <see cref="BodyRules"/>).
    /// Hurting one is an assault on the police that every officer saw (the whole force turns hostile); killing one is at least three
    /// stars. They carry the player's own guns (the Kestrel pistol; every other officer a Brant shotgun from three stars), drawn and
    /// aimed with the right arm (LimbIK), and fire at the player with the guard brain's reaction, telegraph and spread
    /// (<see cref="OfficerBrain"/>, <see cref="OfficerRules.Spread"/>): a round that meets his capsule takes
    /// <see cref="OfficerRules.PlayerShare"/> of the gun's damage from his armour and health. The shots use the player's tracer, flash
    /// and gun sounds. Their shouts are on-screen lines (<see cref="Bark"/>) with a synthesised whistle; a rise in the stars puts a
    /// dispatcher's line on the scanner (<see cref="RadioLine"/>).
    /// </summary>
    public sealed partial class PoliceHost
    {
        /// <summary>An officer with his gun drawn walks at this pace (m/s).</summary>
        public const float DrawnSpeed = 2.2f;
        /// <summary>How long a shout and a scanner line stay on screen (s), and the least gap between two shouts (s).</summary>
        public const float BarkShown = 2.6f, RadioShown = 3.4f, BarkGap = 1.1f;
        /// <summary>A police gun is heard this far (m): the crowd and the drivers run from it.</summary>
        public const float PoliceLoudness = 90f;
        /// <summary>The aim ray this near an officer's chest (m), within <see cref="AimedRange"/> m, is a gun aimed at the police.</summary>
        public const float AimedNear = 1.1f, AimedRange = 30f;
        /// <summary>A player's round passing this near an officer (m) is a shot at the police.</summary>
        public const float ShotNear = 1.6f;

        public sealed partial class Officer
        {
            public readonly OfficerBrain Brain = new OfficerBrain();
            public OfficerIntent Intent;
            public readonly PersonHealth Health = new PersonHealth();
            public HitReaction Reaction = new HitReaction();
            public bool Dead;
            public float DiedAt, Unseen;
            public Ragdoll Ragdoll;
            public Vector3 FallDir;
            public float FallStart = -1f;
            public Quaternion Upright;
            /// <summary>Down (shoved, knocked over) from <see cref="DownStart"/> until this (time), staggered until <see cref="StaggerUntil"/>.</summary>
            public float DownStart = -1f, DownUntil = -1f, StaggerUntil = -1f;
            public WeaponInfo Weapon;
            public FirearmStats Stats;
            public GameObject Gun;
            public Vector3 GunGrip, GunMuzzle;
            public LimbIK RightArm, LeftArm;
            public float AimWeight;
            /// <summary>A clear line of fire from his gun to the player (looked at again every 0.2 s): no firing into his own car or a wall.</summary>
            public bool ClearShot;
            public float ClearUntil = -1f;
            public Vector3 Cover;
            public bool HasCover;
            public float CoverAt = -10f;
            public float SightUntil;
            public bool Saw;
            public int Shots, Hits;
        }

        /// <summary>The force saw an officer attacked (shot at, hurt, killed): every officer fires on sight until the stars clear.</summary>
        public bool Hostile { get; private set; }
        /// <summary>Officers hit by the player and killed by him; police rounds fired and those that hit the player, and the damage done.</summary>
        public int OfficersHit { get; private set; }
        public int OfficersKilled { get; private set; }
        public int PoliceShots { get; private set; }
        public int PlayerHits { get; private set; }
        public double PlayerDamage { get; private set; }
        /// <summary>Times the player aimed a gun at the police (a menacing crime each).</summary>
        public int AimedAt { get; private set; }
        /// <summary>The last shout (<see cref="BarkShown"/> s on screen from <see cref="BarkAt"/>), and who shouted it.</summary>
        public string Bark { get; private set; } = "";
        public float BarkAt { get; private set; } = float.NegativeInfinity;
        public int Barks { get; private set; }
        public Officer Barker { get; private set; }
        /// <summary>The dispatcher's last line (on a rise in the stars), from <see cref="RadioAt"/>.</summary>
        public string RadioLine { get; private set; } = "";
        public float RadioAt { get; private set; } = float.NegativeInfinity;
        /// <summary>The dead officers lying.</summary>
        public IReadOnlyList<Officer> Fallen => bodies;
        public PoliceNavMesh NavMesh { get; private set; }
        /// <summary>A police gun fired (muzzle, heard within m): for the crowd and the drivers.</summary>
        public event Action<Vector3, float> Gunfire;

        readonly List<Officer> bodies = new List<Officer>();
        readonly List<Collider> playerColliders = new List<Collider>();
        readonly System.Random shotRng = new System.Random(2207);
        AudioSource voice;
        AudioClip whistleClip, callClip;
        float lastPlayerShot = float.NegativeInfinity, lastAimedReport = float.NegativeInfinity, nextBarkOk;
        int lastStars;

        void BeginCombat()
        {
            voice = Source("Officer voice", 0.8f);
            voice.maxDistance = 60f;
            whistleClip = WhistleClip();
            callClip = CallClip();
        }

        // ---- the officer's gun ----------------------------------------------------------------------------------------------------

        void Arm(Officer o, int stars)
        {
            o.Reaction = new HitReaction(HitReactConfig.Default);
            o.Upright = Quaternion.Euler(0f, o.Yaw, 0f);
            var w = OfficerRules.WeaponAt(stars, o.Id);
            o.Brain.Weapon = w;
            string id = w == OfficerWeapon.Shotgun ? "brant" : "kestrel";
            var info = WeaponCatalog.Manifest?.Get(id);
            o.Weapon = info;
            if (info?.Fire != null) o.Stats = new FirearmState(info.Fire).Stats;
            if (o.Anim != null && o.Anim.isHuman)
            {
                o.RightArm = LimbIK.RightArm(o.Anim);
                o.LeftArm = LimbIK.LeftArm(o.Anim);
            }
            var prefab = info != null ? WeaponCatalog.Model(id) : null;
            if (prefab == null) return;
            var gun = Instantiate(prefab);
            gun.name = $"Officer {o.Id} {id}";
            foreach (var t in gun.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            foreach (var c in gun.GetComponentsInChildren<Collider>(true)) Destroy(c);
            RenderLayers.Add(gun, RenderLayers.Characters);
            var cls = PoseClass.For(info);
            var sockets = PoseSockets.Of(info, cls);
            o.GunGrip = WeaponCatalog.ToUnity(sockets.Grip);
            o.GunMuzzle = WeaponCatalog.ToUnity(sockets.Muzzle);
            o.Gun = gun;
            gun.SetActive(false);
        }

        /// <summary>The muzzle (world) and the barrel's direction of an officer's gun; without a model, from his chest.</summary>
        Vector3 Muzzle(Officer o, Vector3 towards, out Vector3 barrel)
        {
            if (o.Gun != null && o.Gun.activeSelf)
            {
                Vector3 m = o.Gun.transform.TransformPoint(o.GunMuzzle);
                // posed in the hand last frame (not yet drawn: wherever it was made)
                if ((m - o.At).sqrMagnitude < 4f)
                {
                    barrel = -o.Gun.transform.forward;
                    return m;
                }
            }
            Vector3 chest = o.At + Vector3.up * 1.4f;
            barrel = (towards - chest).normalized;
            return chest + barrel * 0.5f;
        }

        // ---- firing at the player -------------------------------------------------------------------------------------------------

        void FireAt(Officer o, Vector3 me, bool driving, PlayerCar car, double speed)
        {
            if (Vitals == null || Vitals.Dead) return;
            Vector3 target = driving && car != null && car.Rig != null ? car.Rig.Body.worldCenterOfMass + Vector3.up * 0.35f : me + Vector3.up * 1.15f;
            Vector3 muzzle = Muzzle(o, target, out Vector3 barrel);
            Vector3 aim = target - muzzle;
            float d = aim.magnitude;
            if (d < 0.05f) return;
            aim /= d;
            var stats = o.Stats;
            int pellets = stats != null ? Mathf.Max(1, stats.Pellets) : 1;
            float range = stats != null ? Mathf.Max(10f, (float)stats.Range) : 50f;
            double spread = OfficerRules.Spread(d, speed, 0, o.Brain.Shots) * Mathf.Deg2Rad;
            Vector3 right = Vector3.Cross(Vector3.up, aim).normalized, up = Vector3.Cross(aim, right);
            var fx = ShotEffects.Get();
            int mask = Physics.DefaultRaycastLayers & ~(1 << 2) & (driving ? ~PhysicsLayers.VehicleMask : ~0);
            bool hitPlayer = false;
            for (int p = 0; p < pellets; p++)
            {
                ShotCone.Sample(spread, shotRng.NextDouble(), shotRng.NextDouble(), out double rx, out double uy);
                Vector3 dir = (aim + right * (float)rx + up * (float)uy).normalized;
                var ray = new Ray(muzzle, dir);
                bool world = Physics.Raycast(ray, out var rh, range, mask, QueryTriggerInteraction.Ignore);
                float reach = world ? rh.distance : range;
                bool meets;
                float t;
                if (driving) meets = PeopleHits.Sphere(muzzle, dir, target, 0.85f, out t) && t <= reach;
                else meets = PeopleHits.Standing(ray, reach, me, 1f, out t, out _, out _);
                Vector3 end = meets ? muzzle + dir * t : world ? rh.point : muzzle + dir * range;
                if (meets)
                {
                    double damage = (stats != null ? stats.DamageAt(t) : 38) * OfficerRules.PlayerShare * (driving ? 0.7 : 1);
                    Vitals.Damage(damage, "police");
                    PlayerDamage += damage;
                    hitPlayer = true;
                }
                else if (world)
                {
                    bool markable = rh.rigidbody == null && rh.collider.gameObject.layer != PhysicsLayers.Vehicle;
                    fx.Impact(rh.point, rh.normal, dir, markable, shotRng);
                }
                if (p < 2) fx.Tracer(muzzle, end, pellets > 1 ? 0.012f : 0.018f);
            }
            if (hitPlayer) { PlayerHits++; o.Hits++; }
            o.Shots++;
            PoliceShots++;
            if (stats != null) fx.Flash(muzzle, barrel, stats, shotRng);
            if (o.Weapon != null) GunshotAudio.Get().Shot(o.Weapon, muzzle, false);
            Gunfire?.Invoke(muzzle, PoliceLoudness);
        }

        /// <summary>A clear line from his gun hand to the player (the car's middle while he drives), looked at again every 0.2 s.</summary>
        bool LineOfFire(Officer o, Vector3 me, bool driving, PlayerCar car)
        {
            if (Time.time < o.ClearUntil) return o.ClearShot;
            o.ClearUntil = Time.time + 0.2f;
            Vector3 target = driving && car != null && car.Rig != null ? car.Rig.Body.worldCenterOfMass : me + Vector3.up * 1.2f;
            Vector3 from = o.At + Vector3.up * 1.45f;
            int mask = Physics.DefaultRaycastLayers & ~(1 << 2) & (driving ? ~PhysicsLayers.VehicleMask : ~0);
            o.ClearShot = !Physics.Linecast(from, target, mask, QueryTriggerInteraction.Ignore);
            return o.ClearShot;
        }

        /// <summary>Behind the nearest standing car within <see cref="OfficerRules.CoverSearch"/> m, on its far side from the player
        /// (chosen again every 2 s).</summary>
        bool CoverFor(Officer o, Vector3 me, out Vector3 cover)
        {
            if (Time.time - o.CoverAt < 2f) { cover = o.Cover; return o.HasCover; }
            o.CoverAt = Time.time;
            o.HasCover = false;
            float best = (float)OfficerRules.CoverSearch;
            var traffic = Runner != null ? Runner.Traffic : null;
            if (traffic != null)
                foreach (var c in traffic.Cars)
                {
                    if (Math.Abs(c.Speed) > 0.5) continue;
                    Runner.EnginePose(c, out Vector3 at, out _);
                    Consider(at);
                }
            int n = Physics.OverlapSphereNonAlloc(o.At, (float)OfficerRules.CoverSearch, coverHits, PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var rb = coverHits[i].attachedRigidbody;
                if (rb != null && rb.linearVelocity.magnitude < 0.5f) Consider(rb.position);
            }
            cover = o.Cover;
            return o.HasCover;

            void Consider(Vector3 at)
            {
                Vector3 away = at - me;
                away.y = 0f;
                float far = away.magnitude;
                if (far < 4f || far > OfficerRules.SightRange) return;
                Vector3 spot = Grounded(at + away / far * 1.9f);
                float gap = Vector3.Distance(spot, o.At);
                if (gap >= best || !OfficerNav.Free(spot)) return;
                best = gap;
                o.Cover = spot;
                o.HasCover = true;
            }
        }

        readonly Collider[] coverHits = new Collider[24];

        // ---- the player against the police ---------------------------------------------------------------------------------------

        /// <summary>The player fired (the session's ShotReport): he is fighting; a round past an officer is a shot at the police.</summary>
        public void PlayerFired(Vector3 origin, Vector3 end)
        {
            lastPlayerShot = Time.time;
            Vector3 line = end - origin;
            float length = line.magnitude;
            if (length < 0.01f) return;
            foreach (var o in Officers)
            {
                if (o.Dead) continue;
                Vector3 chest = o.At + Vector3.up * 1.2f;
                float along = Mathf.Clamp(Vector3.Dot(chest - origin, line / length), 0f, length);
                if (Vector3.Distance(origin + line / length * along, chest) > ShotNear) continue;
                if (!Hostile) Debug.Log($"[police] shots at officer {o.Id}: the force is hostile");
                Hostile = true;
                return;
            }
        }

        /// <summary>A gun aimed at an officer who sees it: a menacing crime he witnessed, at least two stars (once in 8 s).</summary>
        void AimedAtPolice(Ray? aim, Vector3 me, int stars)
        {
            if (!aim.HasValue || Busting || Time.time - lastAimedReport < 8f) return;
            var ray = aim.Value;
            foreach (var o in Officers)
            {
                if (o.Dead || Time.time < o.DownUntil) continue;
                Vector3 chest = o.At + Vector3.up * 1.2f;
                float along = Vector3.Dot(chest - ray.origin, ray.direction);
                if (along <= 0f || along > AimedRange) continue;
                if (Vector3.Distance(ray.origin + ray.direction * along, chest) > AimedNear) continue;
                if (!Sees(o, me, Flat(chest - me))) continue;
                lastAimedReport = Time.time;
                AimedAt++;
                if (stars < 2 && !Hostile)
                    Crime.Level.Witnessed(Crimes.Menacing, CrimeReporter.Js(me), Time.time, atLeastStars: 2, officer: "officer-" + o.Id);
                Say(o, PoliceBarks.DropIt, force: true);
                Debug.Log(FormattableString.Invariant($"[police] gun aimed at officer {o.Id} at {stars} star(s)"));
                return;
            }
        }

        // ---- officers hit ---------------------------------------------------------------------------------------------------------

        public bool Raycast(Ray ray, float max, out PersonHit hit)
        {
            hit = default;
            bool any = false;
            float best = max;
            foreach (var o in Officers)
            {
                if (o.Dead || o.Body == null) continue;
                bool met;
                float t;
                Vector3 n;
                Region region;
                if (Time.time < o.DownUntil && Time.time - o.DownStart > 0.3f)
                    met = PeopleHits.Lying(ray, best, o.At, o.Body.transform.up, out t, out n, out region);
                else met = PeopleHits.Standing(ray, best, o.At, 1f, out t, out n, out region);
                if (!met || t > best) continue;
                best = t;
                any = true;
                hit = new PersonHit { Distance = t, Point = ray.origin + ray.direction * t, Normal = n, Region = region, Owner = this, Id = o.Id, Generation = 0, Feet = o.At };
            }
            return any;
        }

        public void Hurt(in PersonHit hit, double damage, Vector3 dir, float impulse, HitCause cause, bool byPlayer)
        {
            Officer o = null;
            foreach (var x in Officers) if (x.Id == hit.Id && !x.Dead) { o = x; break; }
            if (o == null) return;
            o.Health.Take(damage, hit.Region);
            OfficersHit++;
            bool killed = o.Health.Dead;
            Vector3 flat = new Vector3(dir.x, 0f, dir.z);
            flat = flat.sqrMagnitude > 1e-6f ? flat.normalized : -(Quaternion.Euler(0f, o.Yaw, 0f) * Vector3.forward);
            if (o == Cuffer) EndCuffing();
            if (killed) Die(o, flat, impulse, hit.Point);
            else
            {
                var state = o.Reaction.Hit(hit.Region, impulse);
                if (state == BodyState.Down) KnockDown(o, flat, 1.6f + (float)HitReactConfig.Default.RecoverSeconds);
                else o.StaggerUntil = Time.time + 0.35f;
                Say(o, PoliceBarks.Hit, force: true);
            }
            Debug.Log(FormattableString.Invariant($"[police] officer {o.Id} hit in the {hit.Region} for {damage:0}, health {o.Health.Health:0}{(killed ? ": down, dead" : "")}{(byPlayer ? " (by the player)" : "")}"));
            if (byPlayer) Attacked(o, killed);
        }

        /// <summary>An officer hurt by the player: the force hostile, an assault on the police every officer saw (a killing: at
        /// least three stars).</summary>
        void Attacked(Officer o, bool killed)
        {
            Hostile = true;
            lastPlayerShot = Time.time;
            int stars = Crime.Stars;
            Crime.Hit(o.At, "officer:" + o.Id, killed, police: true);
            if (killed)
            {
                Crime.Level.Witnessed(Crimes.PoliceAssault, CrimeReporter.Js(o.At), Time.time, atLeastStars: Math.Max(3, stars + 1), officer: "officer-" + o.Id);
                Officer other = null;
                foreach (var x in Officers) if (!x.Dead && (other == null || Vector3.Distance(x.At, o.At) < Vector3.Distance(other.At, o.At))) other = x;
                Say(other ?? o, PoliceBarks.OfficerDown, force: true);
            }
        }

        void KnockDown(Officer o, Vector3 dir, float seconds)
        {
            o.DownStart = Time.time;
            o.DownUntil = Time.time + seconds;
            o.FallDir = dir;
            o.Intent = default;
            if (o.Gun != null) o.Gun.SetActive(false);
            o.AimWeight = 0f;
        }

        void Die(Officer o, Vector3 dir, float impulse, Vector3 at)
        {
            o.Dead = true;
            o.Reaction.Kill();
            o.DiedAt = Time.time;
            OfficersKilled++;
            Officers.Remove(o);
            bodies.Add(o);
            if (o.Gun != null) { Destroy(o.Gun); o.Gun = null; }
            if (o.Unit != null && Force != null && Force.Unit(o.Unit.Id) == o.Unit) Force.Recall(o.Unit);
            o.FallDir = dir;
            o.Upright = Quaternion.Euler(0f, o.Yaw, 0f);
            o.FallStart = Time.time;
            var quality = InjuryQuality.Of(Tier);
            int ragdolls = 0;
            foreach (var b in bodies) if (b.Ragdoll != null && !b.Ragdoll.Frozen) ragdolls++;
            if (o.Anim != null && quality.Ragdolls > 0 && ragdolls < quality.Ragdolls)
            {
                playerColliders.Clear();
                if (Motor != null) Motor.GetComponentsInChildren(playerColliders);
                o.Ragdoll = Ragdoll.Build(o.Anim, playerColliders);
                if (o.Ragdoll != null)
                {
                    o.Ragdoll.Push(dir * Mathf.Max(impulse, 1f) * 4f + Vector3.up * 0.5f, at);
                    return;
                }
            }
            if (o.Anim != null) o.Anim.speed = 0f; // the pose he was in, falling
        }

        /// <summary>The dead lying: a fall about the feet (no ragdoll), frozen once still, gone by <see cref="BodyRules"/>.</summary>
        void Bodies()
        {
            if (bodies.Count == 0) return;
            var cam = Camera.main;
            float dt = Time.deltaTime;
            float fallSeconds = (float)HitReactConfig.Default.FallSeconds;
            for (int i = bodies.Count - 1; i >= 0; i--)
            {
                var b = bodies[i];
                if (b.Body == null) { bodies.RemoveAt(i); continue; }
                float age = Time.time - b.DiedAt;
                var root = b.Body.transform;
                if (b.Ragdoll != null)
                {
                    if (!b.Ragdoll.Frozen && (age > Ragdoll.MaxSeconds || age > 0.8f && b.Ragdoll.Still())) b.Ragdoll.Freeze();
                }
                else
                {
                    float fall = Mathf.Clamp01(age / fallSeconds), k = fall * fall;
                    Vector3 axis = Vector3.Cross(Vector3.up, b.FallDir);
                    if (axis.sqrMagnitude < 1e-6f) axis = root.right;
                    root.SetPositionAndRotation(b.At, Quaternion.AngleAxis(86f * k, axis.normalized) * b.Upright);
                    if (fall >= 1f && b.Anim != null && b.Anim.enabled) b.Anim.enabled = false;
                }
                Vector3 mid = b.Ragdoll != null && b.Anim != null && b.Anim.isHuman && b.Anim.GetBoneTransform(HumanBodyBones.Hips) != null
                    ? b.Anim.GetBoneTransform(HumanBodyBones.Hips).position : b.At;
                bool seen = cam != null && Vector3.Dot(cam.transform.forward, mid - cam.transform.position) > 0f;
                b.Unseen = seen ? 0f : b.Unseen + dt;
                float far = cam != null ? Vector3.Distance(cam.transform.position, mid) : 0f;
                if (BodyRules.Due(age, b.Unseen, far)) { Destroy(b.Body); bodies.RemoveAt(i); }
            }
        }

        void ClearBodies()
        {
            foreach (var b in bodies) if (b.Body != null) Destroy(b.Body);
            bodies.Clear();
        }

        // ---- voices and the scanner -------------------------------------------------------------------------------------------------

        /// <summary>An officer's shout: on screen for <see cref="BarkShown"/> s (one at a time, <see cref="BarkGap"/> s apart unless
        /// <paramref name="force"/>), with a whistle for "stop" and a short call otherwise.</summary>
        void Say(Officer o, string line, bool force = false)
        {
            if (string.IsNullOrEmpty(line) || o == null) return;
            if (!force && Time.time < nextBarkOk) return;
            nextBarkOk = Time.time + BarkGap;
            Bark = line;
            BarkAt = Time.time;
            Barker = o;
            Barks++;
            if (voice != null)
            {
                voice.transform.position = o.At + Vector3.up * 1.6f;
                voice.PlayOneShot(line == PoliceBarks.Stop || line == PoliceBarks.PullOver ? whistleClip : callClip);
            }
            Debug.Log($"[police] officer {o.Id}: \"{line}\"");
        }

        /// <summary>The stars went up: the dispatcher's line for them on the scanner, and the hostility gone once they are clear.</summary>
        void Escalate(int stars)
        {
            if (stars == 0 && !Busting) Hostile = false;
            if (stars > lastStars && stars > 0)
            {
                RadioLine = PoliceBarks.Radio(stars);
                RadioAt = Time.time;
                PoliceUnit unit = null;
                foreach (var u in Force.Units) if (u.Responding) { unit = u; break; }
                if (unit != null) Chirp(unit, 2);
                Debug.Log($"[police] scanner at {stars} star(s): \"{RadioLine}\"");
            }
            lastStars = stars;
        }

        /// <summary>A police whistle (CC0, made here): two short trilled blasts near 3 kHz.</summary>
        static AudioClip WhistleClip()
        {
            const int rate = 24000;
            int n = (int)(rate * 0.62);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate;
                bool on = t < 0.2 || t > 0.28 && t < 0.6;
                if (!on) continue;
                double local = t < 0.2 ? t : t - 0.28, length = t < 0.2 ? 0.2 : 0.32;
                double env = Math.Min(1, Math.Min(local / 0.012, (length - local) / 0.03));
                // the pea's flutter: the pitch trilled at 28 Hz between two near tones
                double f = 2950 + 160 * Math.Sin(2 * Math.PI * 28 * t);
                double phase = 2 * Math.PI * (2950 * t - 160 / (2 * Math.PI * 28) * Math.Cos(2 * Math.PI * 28 * t));
                double tone = Math.Sin(phase) * 0.7 + Math.Sin(2 * phase) * 0.12;
                data[i] = (float)(tone * 0.38 * Math.Max(0, env) * (f > 0 ? 1 : 0));
            }
            var clip = AudioClip.Create("police-whistle", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>A short call (CC0, made here): a voiced, falling "hey!" of formant-filtered pulses, no words.</summary>
        static AudioClip CallClip()
        {
            const int rate = 24000;
            int n = (int)(rate * 0.34);
            var data = new float[n];
            var noise = new System.Random(11);
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate;
                double f0 = 210 - 70 * t / 0.34;
                phase += 2 * Math.PI * f0 / rate;
                // a buzz through two vowel formants (an open "eh"), with a breath at the start
                double buzz = 0;
                for (int h = 1; h <= 18; h++)
                {
                    double fh = f0 * h;
                    double gain = Math.Exp(-Math.Pow((fh - 600) / 180, 2)) + 0.7 * Math.Exp(-Math.Pow((fh - 1750) / 260, 2));
                    buzz += Math.Sin(phase * h) * gain / h;
                }
                double breath = t < 0.05 ? (noise.NextDouble() * 2 - 1) * 0.3 * (1 - t / 0.05) : 0;
                double env = Math.Min(1, Math.Min(t / 0.02, (0.34 - t) / 0.08));
                data[i] = (float)((buzz * 0.9 + breath) * 0.4 * Math.Max(0, env));
            }
            var clip = AudioClip.Create("police-call", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }
    }
}
