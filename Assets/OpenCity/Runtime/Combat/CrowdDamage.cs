using System;
using System.Collections.Generic;
using GameSystems.HitReact;
using OpenCity.CityData;
using OpenCity.Crowd;
using OpenCity.Player;
using OpenCity.Tiers;
using OpenCity.Weapons;
using UnityEngine;

namespace OpenCity.Combat
{
    /// <summary>
    /// The crowd's people get hurt (lane npc-damage; BACKLOG 8, 9, 13), on the crowd's GameObject:
    /// <list type="bullet">
    /// <item>Hit shapes: the nearest walkers drawn (<see cref="InjuryQuality.Hitboxes"/> a tier) are analytic hit capsules for the
    /// player's rounds (<see cref="PeopleHits"/>), where they are drawn this frame.</item>
    /// <item>Health and reaction per person (GameSystems.HitReact, the browser's pedestrians.js and hitreact numbers): 100 health, a head
    /// x1.6; a hit flinches the torso on a spring and sends them running; enough at once staggers, more knocks them down
    /// (<see cref="HitReaction"/>); at 0 they die.</item>
    /// <item>Down or dead, the walker leaves the crowd's drawing (<see cref="CrowdDirector.Take"/>) and its rig is taken over: a fall
    /// (the dead go limp, a ragdoll on every tier, the oldest frozen past the tier's cap of live ones; the knocked down fall about the feet), on the ground, then up again and back
    /// into the crowd running (<see cref="CrowdDirector.GetUp"/>), or a body that goes once out of sight a while
    /// (<see cref="BodyRules"/>, a cap per tier), with a small dark stain under it (none on MINIMAL).</item>
    /// <item>Cars: the player's car and the traffic near him (<see cref="CollectCars"/>) knock down a walker they hit above 2.5 m/s,
    /// hurt by speed (<see cref="CarImpact"/>: a kill from 73 km/h), the traffic driver stops a moment (<see cref="Halt"/>); a walker
    /// who sees a fast car coming in time steps out of its way (half of them can).</item>
    /// <item>Cowering walkers (the sim's "cower") crouch with their hands over their heads and stand again when it ends.</item>
    /// <item>Panic: a death sends everyone within 40 m running for 9 s; a hurt, those within 16 m.</item>
    /// </list>
    /// After the Animator, the foot IK (0) and the witnesses' gestures (400) in LateUpdate.
    /// </summary>
    [DefaultExecutionOrder(410)]
    public sealed class CrowdDamage : MonoBehaviour, IPeople, IPeopleNear
    {
        /// <summary>One person hurt: where, who (the witness id format "walker:slot#generation"), how.</summary>
        public struct Report
        {
            public Vector3 At;
            public string Victim;
            public bool Killed, Down, ByPlayer;
            public HitCause Cause;
            public double Damage;
            public Region Region;
        }

        /// <summary>A car that can hit people, browser frame (forward is (sin yaw, cos yaw)); <see cref="Speed"/> signed along it.</summary>
        public struct Car
        {
            public string Id;
            public bool Player;
            public double X, Z, Yaw, Speed, HalfLength, HalfWidth;
        }

        /// <summary>Raised for every hit on a person (shots, cars).</summary>
        public event Action<Report> Harmed;
        /// <summary>Fills the list with the traffic cars near the player each frame (the player's own comes from <see cref="CrowdDirector.Vehicle"/>).</summary>
        public Action<List<Car>> CollectCars;
        /// <summary>Stops traffic car <c>id</c> for <c>seconds</c> (its driver hit someone).</summary>
        public Action<string, double> Halt;
        /// <summary>How long a traffic driver who hit someone stops (s).</summary>
        public const double HaltSeconds = 3.5;
        /// <summary>The cower crouch: the hips' drop (m) and the easing in and out (s).</summary>
        public const float CowerDrop = 0.42f, CowerIn = 0.35f, CowerOut = 0.6f;

        public CrowdDirector Crowd { get; private set; }
        public InjuryQuality Quality { get; private set; } = InjuryQuality.High;
        public HitReactConfig Config = HitReactConfig.Default;

        /// <summary>Totals: hits taken, deaths, knock-downs, people who got up, car hits, ragdolls made, bodies gone, flinches posed, cowering poses drawn now.</summary>
        public int Hits { get; private set; }
        public int Kills { get; private set; }
        public int Downs { get; private set; }
        public int GotUp { get; private set; }
        public int CarHits { get; private set; }
        public int Ragdolls { get; private set; }
        /// <summary>The dead whose rig could not go limp (no humanoid bones: <see cref="Ragdoll.LastProblem"/>).</summary>
        public int RagdollFailures { get; private set; }
        public int BodiesGone { get; private set; }
        public int Flinched { get; private set; }
        public int CoweringPosed { get; private set; }
        public int CowerPosedTotal { get; private set; }
        public int Bodies => bodies.Count;
        public int RagdollsActive { get { int n = 0; foreach (var b in bodies) if (b.Ragdoll != null && !b.Ragdoll.Frozen) n++; return n; } }

        sealed class Person
        {
            public int Slot, Generation, Cast;
            public readonly PersonHealth Health = new PersonHealth();
            public HitReaction Reaction;
            public readonly Spring3 Lean = new Spring3();
            public float LastHit;
            public Body Body;
        }

        sealed class Body
        {
            public Person Who;
            public CrowdBody Rig;
            public bool Dead, Extra;
            public float Born, Unseen, FallStart, GetUpStart = -1f, HandBackStart = -1f;
            public Vector3 FallDir, Slide, Source;
            public Quaternion Upright;
            public Ragdoll Ragdoll;
            public bool Settled, Stained;
        }

        readonly Dictionary<long, Person> people = new Dictionary<long, Person>();
        readonly List<Body> bodies = new List<Body>();
        readonly List<Car> cars = new List<Car>();
        readonly Dictionary<long, float> cower = new Dictionary<long, float>();
        readonly List<long> scratch = new List<long>();
        readonly Dictionary<Animator, Limbs> limbs = new Dictionary<Animator, Limbs>();
        readonly Plane[] planes = new Plane[6];
        readonly List<Collider> ignore = new List<Collider>();
        readonly System.Random rng = new System.Random(6151);

        static long Key(int slot, int generation) => ((long)slot << 32) | (uint)generation;

        void Awake()
        {
            Crowd = GetComponent<CrowdDirector>();
            PeopleHits.Register(this);
        }

        void OnDestroy()
        {
            PeopleHits.Unregister(this);
            foreach (var b in bodies) if (b.Rig != null) Destroy(b.Rig.gameObject);
            bodies.Clear();
        }

        bool Ready => Crowd != null && Crowd.Running && Crowd.Rigs != null && Crowd.Rigs.Ready && !Crowd.Paused;

        // ---- hit shapes ----------------------------------------------------------------------------------------------------------

        int HitboxCount => Math.Min(Crowd.DrawnCount, Quality.Hitboxes);

        /// <summary>Where walker <paramref name="w"/> stands this frame: its rig's root when one draws it, else its glide.</summary>
        Vector3 FeetOf(in CrowdDirector.Walker w, double now, out CrowdBody rig)
        {
            if (Crowd.Rigs.TryBound(w.Slot, out rig) && rig != null && rig.Generation == w.Generation) return rig.transform.position;
            rig = null;
            return Crowd.Presented(w, now);
        }

        /// <summary>How long a stretch of a walker's glide <see cref="PaceOf"/> reads (s).</summary>
        const double PaceGlide = 0.05;

        /// <summary>
        /// How fast and which way walker <paramref name="w"/> is going (m/s, flat, engine frame; zero standing): its rig's own step
        /// when it is drawn by one (<paramref name="rig"/>), else the way its glide between the simulation's last two samples goes
        /// as it is shown now, at its ground speed, else its heading at its ground speed (no glide shown).
        /// </summary>
        Vector3 PaceOf(in CrowdDirector.Walker w, double now, CrowdBody rig)
        {
            if (w.GroundSpeed < 0.15f) return Vector3.zero;
            Vector3 v = rig != null ? rig.WalkVelocity : Vector3.zero;
            if (v.sqrMagnitude < 0.01f && w.HasSample)
            {
                Vector3 glide = Crowd.Presented(w, now) - Crowd.Presented(w, now - PaceGlide);
                glide.y = 0f;
                if (glide.sqrMagnitude > 1e-8f) v = glide.normalized * w.GroundSpeed;
            }
            if (v.sqrMagnitude < 0.01f) v = Quaternion.Euler(0f, CityPlacement.YawDegrees(w.Yaw), 0f) * Vector3.forward * w.GroundSpeed;
            v.y = 0f;
            return v;
        }

        bool Taken(in CrowdDirector.Walker w) => people.TryGetValue(Key(w.Slot, w.Generation), out var p) && p.Body != null;

        public bool Raycast(Ray ray, float max, out PersonHit hit)
        {
            hit = default;
            if (!Ready) return false;
            double now = Crowd.Now;
            int n = HitboxCount;
            float best = max;
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                ref readonly var w = ref Crowd.DrawnAt(i);
                if (Taken(w)) continue;
                Vector3 feet = FeetOf(w, now, out _);
                // quick out: the ray passes nowhere near this person's middle
                Vector3 mid = feet + Vector3.up * 0.9f, to = mid - ray.origin;
                float along = Vector3.Dot(to, ray.direction);
                if (along < -1.2f || along > best + 1.2f || (to - ray.direction * along).sqrMagnitude > 1.44f) continue;
                float scale = cower.TryGetValue(Key(w.Slot, w.Generation), out float c) ? 1f - 0.3f * c : 1f;
                if (!PeopleHits.Standing(ray, best, feet, scale, out float d, out Vector3 normal, out Region region) || d > best) continue;
                best = d;
                any = true;
                hit = new PersonHit { Distance = d, Point = ray.origin + ray.direction * d, Normal = normal, Region = region, Owner = this, Id = w.Slot, Generation = w.Generation, Feet = feet };
            }
            // the people down (not the dead, not those handed back): a round can still find them where they lie
            foreach (var b in bodies)
            {
                if (b.Dead || b.HandBackStart >= 0f || b.Rig == null || b.Who == null) continue;
                var root = b.Rig.transform;
                if (!PeopleHits.Lying(ray, best, root.position, root.up, out float d, out Vector3 normal, out Region region) || d > best) continue;
                best = d;
                any = true;
                hit = new PersonHit { Distance = d, Point = ray.origin + ray.direction * d, Normal = normal, Region = region, Owner = this, Id = b.Who.Slot, Generation = b.Who.Generation, Feet = root.position };
            }
            return any;
        }

        /// <summary>The walkers standing and the people down within <paramref name="radius"/> of <paramref name="at"/> (an explosion, lane car-damage).</summary>
        public void Near(Vector3 at, float radius, List<PersonHit> into)
        {
            if (!Ready) return;
            double now = Crowd.Now;
            int n = HitboxCount;
            float r2 = radius * radius;
            for (int i = 0; i < n; i++)
            {
                ref readonly var w = ref Crowd.DrawnAt(i);
                if (Taken(w)) continue;
                Vector3 feet = FeetOf(w, now, out _);
                Vector3 chest = feet + Vector3.up * 1.1f;
                if ((chest - at).sqrMagnitude > r2) continue;
                into.Add(new PersonHit { Distance = Vector3.Distance(chest, at), Point = chest, Normal = Vector3.up, Region = Region.Chest, Owner = this, Id = w.Slot, Generation = w.Generation, Feet = feet });
            }
            foreach (var b in bodies)
            {
                if (b.Dead || b.HandBackStart >= 0f || b.Rig == null || b.Who == null) continue;
                Vector3 feet = b.Rig.transform.position, chest = feet + b.Rig.transform.up * 1.1f;
                if ((chest - at).sqrMagnitude > r2) continue;
                into.Add(new PersonHit { Distance = Vector3.Distance(chest, at), Point = chest, Normal = Vector3.up, Region = Region.Chest, Owner = this, Id = b.Who.Slot, Generation = b.Who.Generation, Feet = feet });
            }
        }

        /// <summary>A round into someone lying down (or getting up): it can finish them where they are.</summary>
        void HurtDown(Person p, in PersonHit hit, double damage, Vector3 dir, HitCause cause, bool byPlayer)
        {
            var b = p.Body;
            if (b == null || b.Dead || b.HandBackStart >= 0f || b.Rig == null) return;
            p.LastHit = Time.time;
            double dealt = p.Health.Take(damage, hit.Region);
            Hits++;
            bool killed = p.Health.Dead;
            if (killed)
            {
                p.Reaction.Kill();
                Kills++;
                Crowd.Kill(p.Slot, p.Generation);
                b.Dead = true;
                b.Slide = Vector3.zero;
                if (b.GetUpStart >= 0f)
                {
                    // shot as they rose: back down from where they are
                    float up = Mathf.Clamp01((Time.time - b.GetUpStart) / (float)Config.RecoverSeconds);
                    float k = 1f - up * up * (3f - 2f * up);
                    b.FallStart = Time.time - Mathf.Sqrt(k) * (float)Config.FallSeconds;
                    b.GetUpStart = -1f;
                }
                // limp from where they lie (or rose to): a ragdoll as any death
                if (!GoLimp(b, Vector3.zero, dir * 3f + Vector3.up * 0.3f, hit.Point) && b.Rig.Animator != null) b.Rig.Animator.speed = 0f;
            }
            Crowd.Panic(hit.Point, (float)(killed ? PanicRules.DeathRadius : PanicRules.HurtRadius), killed ? PanicRules.DeathFleeSeconds : 5.2);
            Harmed?.Invoke(new Report
            {
                At = hit.Feet, Victim = $"walker:{p.Slot}#{p.Generation}", Killed = killed, Down = true,
                ByPlayer = byPlayer, Cause = cause, Damage = dealt, Region = hit.Region,
            });
        }

        Person PersonOf(int slot, int generation, int cast)
        {
            long k = Key(slot, generation);
            if (!people.TryGetValue(k, out var p))
            {
                p = new Person { Slot = slot, Generation = generation, Cast = cast, Reaction = new HitReaction(Config) };
                people[k] = p;
            }
            return p;
        }

        /// <summary>The state of the person in <paramref name="slot"/> (Standing when nobody hurt them).</summary>
        public BodyState StateOf(int slot, int generation) => people.TryGetValue(Key(slot, generation), out var p) ? p.Reaction.State : BodyState.Standing;
        /// <summary>The health of the person in <paramref name="slot"/> (full when nobody hurt them).</summary>
        public double HealthOf(int slot, int generation) => people.TryGetValue(Key(slot, generation), out var p) ? p.Health.Health : PersonHealth.Max;
        /// <summary>How far the walker in <paramref name="slot"/> is crouched in its cower pose (0 standing, 1 down).</summary>
        public float CowerWeight(int slot, int generation) => cower.TryGetValue(Key(slot, generation), out float c) ? c : 0f;
        /// <summary>Whether the crowd draws the walker in <paramref name="slot"/> again (not down, not dead).</summary>
        public bool Walking(int slot, int generation) => !people.TryGetValue(Key(slot, generation), out var p) || p.Body == null;

        public void Hurt(in PersonHit hit, double damage, Vector3 dir, float impulse, HitCause cause, bool byPlayer)
        {
            if (!Ready) return;
            if (people.TryGetValue(Key(hit.Id, hit.Generation), out var held) && held.Body != null)
            {
                HurtDown(held, hit, damage, dir, cause, byPlayer);
                return;
            }
            int index = Crowd.Present(hit.Id, hit.Generation);
            if (index < 0) return;
            ref readonly var w = ref Crowd.DrawnAt(index);
            var p = PersonOf(w.Slot, w.Generation, w.Cast);
            if (p.Body != null) return;
            p.LastHit = Time.time;
            double dealt = p.Health.Take(damage, hit.Region);
            Hits++;
            bool killed = p.Health.Dead;
            var state = killed ? BodyState.Dead : p.Reaction.Hit(hit.Region, impulse);
            Vector3 flat = new Vector3(dir.x, 0f, dir.z);
            flat = flat.sqrMagnitude > 1e-6f ? flat.normalized : Vector3.forward;
            Vector3 source = hit.Point - flat * 6f;
            if (killed)
            {
                p.Reaction.Kill();
                TakeDown(p, w, flat, impulse, hit.Point, source, true, 0.2f);
            }
            else if (state == BodyState.Down) TakeDown(p, w, flat, impulse, hit.Point, source, false, 0.15f);
            else
            {
                if (Quality.Flinch)
                {
                    double kick = p.Reaction.Kick(impulse) * Config.ChainKick * Config.RegionScale(hit.Region);
                    p.Lean.Kick(flat.x * kick, 0, flat.z * kick);
                }
                Crowd.Dodge(w.Slot, w.Generation, source);
            }
            Crowd.Panic(hit.Point, (float)(killed ? PanicRules.DeathRadius : PanicRules.HurtRadius), killed ? PanicRules.DeathFleeSeconds : 5.2);
            Harmed?.Invoke(new Report
            {
                At = hit.Feet, Victim = $"walker:{w.Slot}#{w.Generation}", Killed = killed, Down = killed || state == BodyState.Down,
                ByPlayer = byPlayer, Cause = cause, Damage = dealt, Region = hit.Region,
            });
        }

        // ---- down and dead ------------------------------------------------------------------------------------------------------

        void TakeDown(Person p, in CrowdDirector.Walker w, Vector3 dir, float impulse, Vector3 at, Vector3 source, bool dead, float slide)
        {
            double now = Crowd.Now;
            Vector3 feet = FeetOf(w, now, out var rig);
            // the pace the walker was going at goes on into the fall (lane limp-green): a runner shot goes over the way he ran
            Vector3 pace = PaceOf(w, now, rig);
            Crowd.Take(w.Slot, w.Generation);
            bool extra = false;
            if (rig != null) rig = Crowd.Rigs.Detach(w.Slot);
            if (rig == null)
            {
                // drawn as a figure: a rig of its own for the fall
                rig = Crowd.Extra($"Body {w.Slot}#{w.Generation}", w.Cast, w.Look);
                extra = true;
                if (rig != null)
                {
                    rig.transform.SetPositionAndRotation(feet, Quaternion.Euler(0f, CityPlacement.YawDegrees(w.Yaw), 0f));
                    if (rig.Animator != null) rig.Animator.enabled = true;
                }
            }
            if (dead)
            {
                Kills++;
                Crowd.Kill(w.Slot, w.Generation);
            }
            else Downs++;
            if (rig == null)
            {
                // no rig to show the fall (the rigs not made yet): the person is simply gone, or gets up at once
                if (!dead) Crowd.GetUp(w.Slot, w.Generation, feet, source);
                Crowd.Untake(w.Slot, w.Generation);
                return;
            }
            if (rig.Feet != null) rig.Feet.enabled = false;
            var b = new Body
            {
                Who = p, Rig = rig, Dead = dead, Extra = extra, Born = Time.time, FallStart = Time.time, FallDir = dir, Source = source,
                Slide = dir * slide * Mathf.Max(1f, impulse * 0.25f), Upright = Quaternion.Euler(0f, rig.transform.eulerAngles.y, 0f),
            };
            p.Body = b;
            CapBodies();
            bodies.Add(b);
            // a rig made for the fall has not been posed yet: its first pose (else the ragdoll starts from the bind pose)
            if (extra && rig.Animator != null && rig.Animator.enabled) rig.Animator.Update(0f);
            if (dead && GoLimp(b, pace, dir * Mathf.Max(impulse, 1f) * 4f + Vector3.up * 0.5f, at)) return;
            if (rig.Animator != null) rig.Animator.speed = 0f; // the pose it was in, falling
        }

        /// <summary>
        /// The dead go limp on every tier (lane ragdoll-death): a ragdoll under the tier's cap of live ones (past it the oldest freezes
        /// where it lies, <see cref="Ragdoll.Build(Animator, IList{Collider}, int)"/>), moving at the walker's <paramref name="pace"/>
        /// and pushed by <paramref name="impulse"/> at <paramref name="at"/>. False only for a rig without a humanoid's bones (it falls
        /// about its feet).
        /// </summary>
        bool GoLimp(Body b, Vector3 pace, Vector3 impulse, Vector3 at)
        {
            if (b.Ragdoll != null || b.Rig == null) return b.Ragdoll != null;
            PlayerColliders();
            b.Ragdoll = Ragdoll.Build(b.Rig.Animator, ignore, Quality.Ragdolls);
            if (b.Ragdoll == null)
            {
                RagdollFailures++;
                if (RagdollFailures <= 3) Debug.LogWarning($"[harm] no ragdoll for {b.Rig.name} ({(b.Extra ? "made for the fall" : "a crowd rig")}): {Ragdoll.LastProblem}");
                return false;
            }
            Ragdolls++;
            b.Ragdoll.Move(pace);
            b.Ragdoll.Push(impulse, at);
            return true;
        }

        void PlayerColliders()
        {
            ignore.Clear();
            var focus = Crowd.focus;
            if (focus == null) return;
            var root = focus.GetComponentInParent<PlayerMotor>();
            if (root != null) root.GetComponentsInChildren(ignore);
        }

        /// <summary>At the tier's cap, the oldest dead body goes (one out of sight first).</summary>
        void CapBodies()
        {
            int dead = 0;
            foreach (var b in bodies) if (b.Dead) dead++;
            while (dead >= Math.Max(1, Quality.Bodies))
            {
                Body oldest = null;
                foreach (var b in bodies) if (b.Dead && (oldest == null || b.Unseen > 0 && oldest.Unseen <= 0 || (b.Unseen > 0) == (oldest.Unseen > 0) && b.Born < oldest.Born)) oldest = b;
                if (oldest == null) break;
                Remove(oldest);
                dead--;
            }
        }

        void Remove(Body b)
        {
            bodies.Remove(b);
            if (b.Rig != null) Destroy(b.Rig.gameObject);
            if (b.Who != null)
            {
                Crowd.Untake(b.Who.Slot, b.Who.Generation);
                people.Remove(Key(b.Who.Slot, b.Who.Generation));
                b.Who.Body = null;
            }
            BodiesGone++;
        }

        // ---- cars -----------------------------------------------------------------------------------------------------------------

        void CarsHit(float dt)
        {
            cars.Clear();
            var v = Crowd.Vehicle;
            if (v.Active)
            {
                double along = v.VX * Math.Sin(v.Yaw) + v.VZ * Math.Cos(v.Yaw);
                cars.Add(new Car { Id = null, Player = true, X = v.X, Z = v.Z, Yaw = v.Yaw, Speed = along, HalfLength = v.HalfLength, HalfWidth = v.HalfWidth });
            }
            CollectCars?.Invoke(cars);
            if (cars.Count == 0) return;
            double now = Crowd.Now;
            int n = Math.Min(Crowd.DrawnCount, Math.Max(Quality.Hitboxes, Crowd.Tier != null ? Crowd.Tier.Near : 0));
            const double radius = 0.28;
            foreach (var car in cars)
            {
                double speed = Math.Abs(car.Speed);
                if (!(speed >= 0.5) || double.IsInfinity(speed) || double.IsNaN(car.X + car.Z + car.Yaw)) continue; // still, or not a number
                double fx = Math.Sin(car.Yaw), fz = Math.Cos(car.Yaw), sweep = speed * dt * 0.5, way = Math.Sign(car.Speed);
                // the footprint swept over the frame (centre half a frame back, half a frame longer)
                double cx = car.X - fx * way * sweep, cz = car.Z - fz * way * sweep, hl = car.HalfLength + sweep;
                for (int i = 0; i < n; i++)
                {
                    ref readonly var w = ref Crowd.DrawnAt(i);
                    if (Taken(w)) continue;
                    Vector3 feet = FeetOf(w, now, out _);
                    Crowd.ToBrowser(feet, out double px, out double pz);
                    double dx = px - car.X, dz = pz - car.Z;
                    if (dx * dx + dz * dz > (hl + 25) * (hl + 25)) continue;
                    if (CarImpact.Touches(cx, cz, car.Yaw, hl, car.HalfWidth, px, pz, radius, out double ahead, out double side))
                    {
                        if (speed >= CarImpact.KnockSpeed && ahead * way > -car.HalfLength) Knock(w, feet, car, speed, side);
                        continue;
                    }
                    if (speed < 4) continue;
                    double ttc = CarImpact.TimeToContact(ahead, side, car.Speed, car.HalfLength, car.HalfWidth, radius);
                    if (CarImpact.CanDodge(ttc, (w.Slot & 1) == 0))
                    {
                        // from the point of the car's line beside them: they step off it sideways
                        double lx = car.X + fx * ahead, lz = car.Z + fz * ahead;
                        Crowd.Dodge(w.Slot, w.Generation, Crowd.ToEngine(lx, feet.y, lz));
                    }
                }
            }
        }

        void Knock(in CrowdDirector.Walker w, Vector3 feet, in Car car, double speed, double side)
        {
            var p = PersonOf(w.Slot, w.Generation, w.Cast);
            if (p.Body != null) return;
            double fx = Math.Sin(car.Yaw) * Math.Sign(car.Speed), fz = Math.Cos(car.Yaw) * Math.Sign(car.Speed);
            // engine frame: x mirrored; thrown along the car's way and a little off its side
            Vector3 forward = new Vector3((float)-fx, 0f, (float)fz), right = new Vector3((float)-fz, 0f, (float)-fx);
            Vector3 dir = (forward + right * (float)(Math.Sign(side) * 0.45)).normalized;
            double damage = CarImpact.Damage(speed);
            p.LastHit = Time.time;
            double dealt = p.Health.Take(damage, Region.Chest);
            bool killed = p.Health.Dead;
            if (killed) p.Reaction.Kill();
            else p.Reaction.KnockDown(CarImpact.DownSeconds(speed));
            Hits++;
            CarHits++;
            float impulse = (float)CarImpact.Impulse(speed);
            Vector3 source = feet - forward * 8f;
            TakeDown(p, w, dir, impulse, feet + Vector3.up * 0.9f, source, killed, (float)Math.Min(6, speed * 0.35) / Mathf.Max(1f, impulse * 0.25f));
            if (!car.Player && car.Id != null) Halt?.Invoke(car.Id, HaltSeconds);
            Crowd.Panic(feet, (float)(killed ? PanicRules.DeathRadius : PanicRules.HurtRadius), killed ? PanicRules.DeathFleeSeconds : 5.2);
            Harmed?.Invoke(new Report
            {
                At = feet, Victim = $"walker:{w.Slot}#{w.Generation}", Killed = killed, Down = true, ByPlayer = car.Player, Cause = HitCause.Car,
                Damage = dealt, Region = Region.Chest,
            });
        }

        // ---- the frame ------------------------------------------------------------------------------------------------------------

        void Update()
        {
            if (!Ready) return;
            Quality = InjuryQuality.Of(Crowd.Tier != null ? Crowd.Tier.Name : QualityTiers.Current);
            float dt = Time.deltaTime;
            CarsHit(dt);
            scratch.Clear();
            foreach (var kv in people)
            {
                var p = kv.Value;
                p.Reaction.Update(dt);
                p.Lean.Step(dt, Config.ChainFrequency, Config.ChainDamping, Config.ChainMaxAngle);
                // forgotten a while after the last hit, once up and still (the slot may hold someone else by then)
                if (p.Body == null && Time.time - p.LastHit > 30f && p.Lean.Resting()) scratch.Add(kv.Key);
            }
            foreach (long k in scratch) people.Remove(k);
            var cam = Camera.main;
            if (cam != null) GeometryUtility.CalculateFrustumPlanes(cam, planes);
            for (int i = bodies.Count - 1; i >= 0; i--) Tick(bodies[i], cam, dt);
        }

        void Tick(Body b, Camera cam, float dt)
        {
            if (b.Rig == null) { bodies.Remove(b); return; }
            var root = b.Rig.transform;
            float age = Time.time - b.Born;
            if (b.Ragdoll != null)
            {
                if (!b.Ragdoll.Frozen && (age > Ragdoll.MaxSeconds || age > 0.8f && b.Ragdoll.Still())) b.Ragdoll.Freeze();
                if (b.Ragdoll.Frozen) b.Settled = true; // still, or frozen under the cap by a newer one
            }
            else
            {
                var r = b.Who.Reaction;
                float fall = Mathf.Clamp01((Time.time - b.FallStart) / (float)Config.FallSeconds);
                float up = 0f;
                if (!b.Dead && r.State == BodyState.Recovering)
                {
                    if (b.GetUpStart < 0f) b.GetUpStart = Time.time;
                    up = Mathf.Clamp01((Time.time - b.GetUpStart) / (float)Config.RecoverSeconds);
                }
                else if (!b.Dead && r.State == BodyState.Standing) up = 1f;
                // falling: accelerating about the feet, sliding on with the hit; getting up: the reverse, eased
                float k = fall * fall;
                if (up > 0f) k = 1f - up * up * (3f - 2f * up);
                if (fall < 1f) root.position += b.Slide * (dt * (1f - fall));
                Vector3 axis = Vector3.Cross(Vector3.up, b.FallDir);
                if (axis.sqrMagnitude < 1e-6f) axis = root.right;
                root.rotation = Quaternion.AngleAxis(86f * k, axis.normalized) * b.Upright;
                if (b.Rig.Animator != null)
                {
                    if (b.Dead && fall >= 1f && b.Rig.Animator.enabled) b.Rig.Animator.enabled = false; // lying still: no more posing
                    else if (up > 0f) b.Rig.Animator.speed = 1f;
                }
                if (b.Dead && fall >= 1f) b.Settled = true;
                if (!b.Dead && up >= 1f) { HandBack(b); return; }
            }
            if (!b.Dead) return;
            if (b.Settled && !b.Stained) Stain(b);
            Vector3 hips = Hips(b);
            bool seen = cam != null && GeometryUtility.TestPlanesAABB(planes, new Bounds(hips, Vector3.one * 2f));
            b.Unseen = seen ? 0f : b.Unseen + dt;
            float far = cam != null ? Vector3.Distance(cam.transform.position, hips) : 0f;
            if (BodyRules.Due(age, b.Unseen, far)) Remove(b);
        }

        Vector3 Hips(Body b)
        {
            var anim = b.Rig.Animator;
            var h = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Hips) : null;
            return h != null ? h.position : b.Rig.transform.position + Vector3.up * 0.3f;
        }

        void Stain(Body b)
        {
            b.Stained = true;
            if (Quality.Stains <= 0) return;
            Vector3 hips = Hips(b);
            const int mask = ~((1 << 2) | PhysicsLayers.VehicleMask);
            if (Physics.Raycast(hips + Vector3.up * 0.6f, Vector3.down, out var hit, 2.5f, mask, QueryTriggerInteraction.Ignore))
                ShotEffects.Get().Stain(hit.point, hit.normal, Quality.Stains, rng);
        }

        /// <summary>Up again: the walker runs on in the crowd from where it got up, drawn by this rig.</summary>
        void HandBack(Body b)
        {
            var p = b.Who;
            if (b.HandBackStart < 0f)
            {
                b.HandBackStart = Time.time;
                b.Rig.transform.rotation = b.Upright;
                Crowd.GetUp(p.Slot, p.Generation, b.Rig.transform.position, b.Source);
            }
            // the crowd has them again once the snapshot does (a tick or two)
            bool back = Crowd.Present(p.Slot, p.Generation) >= 0;
            if (!back && Time.time - b.HandBackStart < 2f) return;
            bodies.Remove(b);
            p.Body = null;
            p.Reaction.Reset();
            p.Lean.Clear();
            var rig = b.Rig;
            if (rig.Animator != null) { rig.Animator.enabled = true; rig.Animator.speed = 1f; }
            if (back)
            {
                rig.Forget();
                Crowd.Rigs.Adopt(p.Slot, rig, p.Cast);
            }
            else Destroy(rig.gameObject);
            Crowd.Untake(p.Slot, p.Generation);
            GotUp++;
        }

        // ---- poses over the animation -------------------------------------------------------------------------------------------

        sealed class Limbs
        {
            public LimbIK LeftArm, RightArm, LeftLeg, RightLeg;
            public Transform Hips, Spine, Chest, Head;
        }

        Limbs LimbsOf(Animator anim)
        {
            if (limbs.TryGetValue(anim, out var l)) return l;
            l = new Limbs
            {
                LeftArm = LimbIK.LeftArm(anim), RightArm = LimbIK.RightArm(anim),
                LeftLeg = LimbIK.Of(anim, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
                RightLeg = LimbIK.Of(anim, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot),
                Hips = anim.GetBoneTransform(HumanBodyBones.Hips), Spine = anim.GetBoneTransform(HumanBodyBones.Spine),
                Chest = anim.GetBoneTransform(HumanBodyBones.Chest), Head = anim.GetBoneTransform(HumanBodyBones.Head),
            };
            if (limbs.Count > 128) limbs.Clear();
            limbs[anim] = l;
            return l;
        }

        void LateUpdate()
        {
            CoweringPosed = 0;
            if (!Ready) return;
            float dt = Time.deltaTime;
            int near = Crowd.Tier != null ? Math.Min(Crowd.DrawnCount, Crowd.Tier.Near) : 0;
            // the cowering walkers' crouch, eased in and out
            scratch.Clear();
            foreach (var kv in cower) scratch.Add(kv.Key);
            foreach (long k in scratch) cower[k] = Mathf.MoveTowards(cower[k], 0f, dt / CowerOut);
            for (int i = 0; i < near; i++)
            {
                ref readonly var w = ref Crowd.DrawnAt(i);
                if (w.Mode != "cower") continue;
                long k = Key(w.Slot, w.Generation);
                cower.TryGetValue(k, out float c);
                cower[k] = Mathf.Min(1f, c + dt / CowerIn + dt / CowerOut); // undo this frame's easing out, then in
            }
            scratch.Clear();
            foreach (var kv in cower)
            {
                if (kv.Value <= 0f) { scratch.Add(kv.Key); continue; }
                int slot = (int)(kv.Key >> 32), generation = (int)(kv.Key & 0xffffffff);
                if (!Crowd.Rigs.TryBound(slot, out var rig) || rig == null || rig.Generation != generation || rig.Band != CrowdBody.NearBand || rig.Culled) continue;
                var anim = rig.Animator;
                if (anim == null || !anim.isHuman || !anim.isActiveAndEnabled) continue;
                float e = kv.Value * kv.Value * (3f - 2f * kv.Value);
                Crouch(anim, LimbsOf(anim), e);
                CoweringPosed++;
            }
            foreach (long k in scratch) cower.Remove(k);
            CowerPosedTotal += CoweringPosed;
            if (!Quality.Flinch) return;
            // flinches: the torso leans with the hit on its spring
            foreach (var p in people.Values)
            {
                if (p.Body != null || p.Lean.Length < 0.003) continue;
                if (!Crowd.Rigs.TryBound(p.Slot, out var rig) || rig == null || rig.Generation != p.Generation || rig.Culled) continue;
                var anim = rig.Animator;
                if (anim == null || !anim.isHuman || !anim.isActiveAndEnabled) continue;
                Flinch(LimbsOf(anim), new Vector3((float)p.Lean.X, 0f, (float)p.Lean.Z));
                Flinched++;
            }
        }

        /// <summary>The torso leans along <paramref name="lean"/> (radians as a flat vector): the spine half, the chest a third, the head the rest.</summary>
        static void Flinch(Limbs l, Vector3 lean)
        {
            float angle = lean.magnitude * Mathf.Rad2Deg;
            if (angle < 0.1f) return;
            Vector3 axis = Vector3.Cross(Vector3.up, lean / lean.magnitude);
            if (l.Spine != null) l.Spine.rotation = Quaternion.AngleAxis(angle * 0.5f, axis) * l.Spine.rotation;
            if (l.Chest != null) l.Chest.rotation = Quaternion.AngleAxis(angle * 0.3f, axis) * l.Chest.rotation;
            if (l.Head != null) l.Head.rotation = Quaternion.AngleAxis(angle * 0.2f, axis) * l.Head.rotation;
        }

        /// <summary>
        /// A cowering crouch at weight <paramref name="w"/>: the hips down with the feet kept where they stand (two-bone leg IK, knees
        /// forward), the back bent forward, the head down and both hands over it.
        /// </summary>
        public static void Crouch(Animator anim, float w)
        {
            if (anim == null || !anim.isHuman) return;
            var l = new Limbs
            {
                LeftArm = LimbIK.LeftArm(anim), RightArm = LimbIK.RightArm(anim),
                LeftLeg = LimbIK.Of(anim, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
                RightLeg = LimbIK.Of(anim, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot),
                Hips = anim.GetBoneTransform(HumanBodyBones.Hips), Spine = anim.GetBoneTransform(HumanBodyBones.Spine),
                Chest = anim.GetBoneTransform(HumanBodyBones.Chest), Head = anim.GetBoneTransform(HumanBodyBones.Head),
            };
            Crouch(anim, l, w);
        }

        static void Crouch(Animator anim, Limbs l, float w)
        {
            if (w <= 0f || l.Hips == null || l.LeftLeg == null || l.RightLeg == null) return;
            var root = anim.transform;
            Vector3 up = Vector3.up, forward = root.forward, right = root.right;
            var lf = l.LeftLeg.End;
            var rf = l.RightLeg.End;
            Vector3 lfp = lf.position, rfp = rf.position;
            Quaternion lfr = lf.rotation, rfr = rf.rotation;
            l.Hips.position += -up * (CowerDrop * w) - forward * (0.08f * w);
            if (l.Spine != null) l.Spine.rotation = Quaternion.AngleAxis(32f * w, right) * l.Spine.rotation;
            if (l.Chest != null) l.Chest.rotation = Quaternion.AngleAxis(14f * w, right) * l.Chest.rotation;
            if (l.Head != null) l.Head.rotation = Quaternion.AngleAxis(22f * w, right) * l.Head.rotation;
            l.LeftLeg.Solve(lfp, 1f, l.LeftLeg.Lower.position + forward * 0.6f, lfr);
            l.RightLeg.Solve(rfp, 1f, l.RightLeg.Lower.position + forward * 0.6f, rfr);
            if (l.Head == null) return;
            // the hands over the back of the head, the elbows out in front
            var neck = l.Chest != null ? l.Chest : l.Spine;
            Vector3 head = l.Head.position, headUp = neck != null && (head - neck.position).sqrMagnitude > 1e-4f ? (head - neck.position).normalized : up;
            Vector3 crown = head + headUp * 0.12f - forward * 0.03f;
            if (l.LeftArm != null)
                l.LeftArm.Solve(crown - right * 0.07f, w, l.LeftArm.Upper.position + forward * 0.35f - right * 0.25f - up * 0.1f);
            if (l.RightArm != null)
                l.RightArm.Solve(crown + right * 0.07f, w, l.RightArm.Upper.position + forward * 0.35f + right * 0.25f - up * 0.1f);
        }
    }
}
