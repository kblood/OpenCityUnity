using System;
using System.Collections.Generic;
using GameSystems.Vehicles;
using GameSystems.Vehicles.Unity;
using GameSystems.Weapons;
using OpenCity.Combat;
using OpenCity.MissionCars;
using OpenCity.Player;
using OpenCity.Tiers;
using OpenCity.Traffic;
using OpenCity.Vehicles;
using OpenCity.Weapons;
using UnityEngine;
using TrafficCar = GameSystems.Traffic.TrafficCar;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane car-damage (BACKLOG 41): cars that burn and blow up. Every car (the player's and the parked ones, <see cref="CarEntry.Cars"/>,
    /// and the traffic, police cars too) has a <see cref="CarBurn"/> over its damage: rounds (<see cref="Shot"/>), crashes (the rig's own
    /// damage, the same state) and blasts run it healthy, white smoke, black smoke with misfire and power loss, engine fire, an explosion
    /// after a short fuse, a burnt-out wreck. A round low in the back holes the tank: it leaks, and another there sets it alight.
    /// <para>
    /// The explosion hurts by distance (<see cref="CarBurn.BlastFalloff"/>): the player (<see cref="Vitals"/>; a wall between shelters),
    /// the people (<see cref="PeopleBlast"/>: the crowd's and the officers' own hit reactions and ragdolls, no gore), the cars near (their
    /// own burn: one close enough catches fire) and whatever moves; it shakes the camera (not with <see cref="ReducedMotion"/>). A
    /// traffic car stops for good once its engine is dead and becomes a parked car of the session when it blows up, so the wreck stays
    /// where it burnt out. A wreck is charred, never driven again (no power, <see cref="CarEntry"/> offers no seat), and goes once it has
    /// stood <see cref="CarBurn.WreckSeconds"/> out of sight.
    /// </para>
    /// The police's own record of a shot-up police car (PoliceHost.HitCar, the crime and the halt) stays; the same rounds give the same
    /// health here, so a police car shot dead is the Dark stage and its smoke is drawn here (PoliceHost.SmokeByDamage).
    /// </summary>
    public sealed class CarWrecks : MonoBehaviour
    {
        /// <summary>The player's damage at the heart of a blast (health; 100 is whole, armour takes its share).</summary>
        public const double PlayerBlastDamage = 120;
        /// <summary>A person's damage at the heart of a blast (health 100), and the push (N s) there and at the edge.</summary>
        public const double PersonBlastDamage = 160;
        public const float PersonPushCore = 48f, PersonPushEdge = 8f;
        /// <summary>The push on cars and loose bodies (an explosion force, N at the heart) and the wreck's own hop (m/s up).</summary>
        public const float CarPush = 9000f, WreckHop = 3.2f;
        /// <summary>The camera shakes within this distance of a blast (m), hardest at its heart.</summary>
        public const float ShakeRadius = 40f;
        /// <summary>A wreck smoulders this long (s): flames die down after <see cref="WreckFlames"/>.</summary>
        public const float WreckSmoke = 40f, WreckFlames = 10f;
        /// <summary>A round within this margin of a car's chassis box hit it (m).</summary>
        public const float HitMargin = 0.3f;

        public TrafficRunner Runner;
        /// <summary>Turns an exploding traffic car into a session car (the carjack's street); null: the traffic car is only removed.</summary>
        public CarJack.IStreet Street;
        /// <summary>The player's body, vitals and car entry (each may be null).</summary>
        public Transform Player;
        public GameSystems.PlayerState.Vitals Vitals;
        public CarEntry Entry;
        public Camera View;
        /// <summary>Gets the player out of a car that blew up with them in it (the session stands them by its door).</summary>
        public Action<PlayerCar> Eject;
        /// <summary>A session car was made from an exploded traffic car (the session lists it).</summary>
        public Action<PlayerCar> Made;
        /// <summary>A wreck went away out of sight (the session forgets it).</summary>
        public Action<PlayerCar> Despawned;
        /// <summary>A car caught fire at a point (engine frame), and whether the player set it off; a car blew up there.</summary>
        public Action<Vector3, bool> Ignited, Exploded;

        public int Hits { get; private set; }
        public int Ignitions { get; private set; }
        public int Explosions { get; private set; }
        /// <summary>How many times session car <paramref name="car"/> blew up (0 when it never did or has gone).</summary>
        public int ExplosionsOf(PlayerCar car) => car != null && blown.TryGetValue(car, out int n) ? n : 0;
        public int Despawns { get; private set; }
        public int Leaks { get; private set; }
        /// <summary>The last blast: what the player took, people hurt, cars it reached, and where it was.</summary>
        public double LastPlayerDamage { get; private set; }
        public int LastPeopleHurt { get; private set; }
        public int LastCarsReached { get; private set; }
        public Vector3 LastBlastAt { get; private set; }

        sealed class Fx
        {
            public float NextPuff, NextFlame, NextVapour, BlewAt = -1f;
            public bool ByPlayer;
            /// <summary>The fire started at the holed tank (a second round into the leak): it burns low in the back, not in the engine bay.</summary>
            public bool TankFire;
            /// <summary>How long the fire truck's water has been on this wreck (s, BACKLOG 106).</summary>
            public float Hosed;
        }

        /// <summary>Water on a wreck puts its flames out after <see cref="HoseFlames"/> s and its smoke (white steam by then) after
        /// <see cref="HoseOut"/> s.</summary>
        public const float HoseFlames = 2.5f, HoseOut = 11f;

        /// <summary>Whether the fire truck is on its way to (or at) a wreck standing here (engine frame): it smoulders on with small flames
        /// until the water comes, however long the drive (FireResponse.LongestDrive at most), instead of dying down by itself first.</summary>
        public Func<Vector3, bool> Awaited;

        /// <summary>The nearest wreck that still smokes within <paramref name="reach"/> m of <paramref name="from"/> (flat): what the
        /// fire truck's water goes on. False when there is none.</summary>
        public bool Smouldering(Vector3 from, float reach, out PlayerCar wreck)
        {
            wreck = null;
            float best = reach * reach;
            foreach (var kv in fx)
            {
                var car = kv.Key;
                if (car == null || car.Model == null || car.Burn == null || !car.Burn.Exploded || kv.Value.Hosed >= HoseOut) continue;
                if (car.Burn.WreckAge >= WreckSmoke && (Awaited == null || !Awaited(car.Model.position))) continue;
                Vector3 d = car.Model.position - from;
                d.y = 0f;
                if (d.sqrMagnitude >= best) continue;
                best = d.sqrMagnitude;
                wreck = car;
            }
            return wreck != null;
        }

        /// <summary>Water on <paramref name="wreck"/> for <paramref name="dt"/> s; true once it is out.</summary>
        public bool Hose(PlayerCar wreck, float dt)
        {
            if (wreck == null || !fx.TryGetValue(wreck, out var f)) return true;
            f.Hosed += dt;
            return f.Hosed >= HoseOut;
        }

        sealed class TrafficBurn
        {
            public CarBurn Burn = new CarBurn();
            public Fx Fx = new Fx();
            /// <summary>How long a dead traffic car has stood out of sight and away from the player (s).</summary>
            public float Unseen;
        }

        /// <summary>A traffic car shot dead (not burning) is towed away once it has stood this long out of sight (s) and this far from
        /// the player (m): the traffic queued behind it cannot drive round it.</summary>
        public const float TowSeconds = 20f, TowBeyond = 40f;
        public int Towed { get; private set; }

        /// <summary>Traffic car <paramref name="id"/> stands with a dead engine (shot dead or burning): it stands on purpose.</summary>
        public bool Dead(string id) => traffic.TryGetValue(id, out var s) && s.Burn.EngineDead;

        readonly Dictionary<PlayerCar, Fx> fx = new Dictionary<PlayerCar, Fx>();
        readonly Dictionary<PlayerCar, int> blown = new Dictionary<PlayerCar, int>();
        readonly Dictionary<string, TrafficBurn> traffic = new Dictionary<string, TrafficBurn>();
        readonly Dictionary<string, FirearmStats> stats = new Dictionary<string, FirearmStats>();
        readonly List<PlayerCar> cars = new List<PlayerCar>();
        readonly List<string> ids = new List<string>();
        readonly List<(float d, Vector3 at, float seed)> fires = new List<(float, Vector3, float)>();
        readonly System.Random rng = new System.Random(23);
        readonly Plane[] planes = new Plane[6];

        Fx FxOf(PlayerCar car) => fx.TryGetValue(car, out var f) ? f : fx[car] = new Fx();

        // ---- hits -------------------------------------------------------------------------------------------------------------------

        /// <summary>One shot of the player's: its rounds that hit a car damage it by the gun's vehicle damage (as the police count it).</summary>
        public void Shot(in ShotReport shot)
        {
            if (!shot.FirstHit || shot.Weapon?.Fire == null) return;
            int rounds = Math.Max(1, shot.Hits - shot.PeopleHits);
            var st = stats.TryGetValue(shot.Weapon.Id, out var s) ? s : stats[shot.Weapon.Id] = new FirearmState(shot.Weapon.Fire).Stats;
            Hit(shot.FirstEnd, st.VehicleDamage * rounds, true);
        }

        /// <summary>A round (or anything like it) of <paramref name="damage"/> ended at <paramref name="point"/>: the car there takes it.
        /// False when no car was there.</summary>
        public bool Hit(Vector3 point, double damage, bool byPlayer)
        {
            if (!(damage > 0)) return false;
            PlayerCar best = null;
            float bestD = float.MaxValue;
            Vec3 bestLocal = default;
            foreach (var car in CarEntry.Cars)
            {
                if (car == null || car.Rig == null || car.Rig.Body == null || car.Burn == null) continue;
                var body = car.Rig.Body;
                Vec3 local = ShellLocal(car, point, out Vec3 size);
                // the belly box and the wheels hang below the shell
                double below = car.Rig.Tuning.ChassisSizeM.Y * car.Rig.Tuning.ChassisBelly + 0.2;
                if (Math.Abs(local.X) > size.X * 0.5 + HitMargin || local.Y > size.Y * 0.5 + HitMargin || local.Y < -size.Y * 0.5 - below - HitMargin
                    || Math.Abs(local.Z) > size.Z * 0.5 + HitMargin) continue;
                float d = (point - body.position).sqrMagnitude;
                if (d < bestD) { bestD = d; best = car; bestLocal = local; }
            }
            if (best != null)
            {
                HitCar(best, point, bestLocal, damage, byPlayer);
                return true;
            }
            if (Runner == null || Runner.Traffic == null) return false;
            foreach (var car in Runner.Traffic.Cars)
            {
                if (IsPlayers(car)) continue;
                Runner.EnginePose(car, out Vector3 at, out Quaternion rot);
                Vector3 l = Quaternion.Inverse(rot) * (point - at);
                // the model's box (CarCatalog.ProxyBoxes, as its collision proxy): the old three the one car box, the truck 7.6 m long
                var box = OpenCity.Traffic.CarCatalog.ProxyBoxes[OpenCity.Traffic.CarCatalog.ModelOf(car)];
                float width = box[0], height = box[1], length = box[2], centreZ = box[3];
                if (Mathf.Abs(l.x) > width * 0.5f + HitMargin || l.y < -0.3f || l.y > height + HitMargin
                    || Mathf.Abs(l.z - centreZ) > length * 0.5f + HitMargin) continue;
                var s = StreetOf(car.Id);
                var local = new Vec3(-l.x, l.y - height * 0.5f, l.z - centreZ);
                var size = new Vec3(width, height, length);
                bool leaking = s.Burn.Leaking;
                var events = s.Burn.Hit(damage, local, size);
                Hits++;
                s.Fx.ByPlayer |= byPlayer;
                if ((events & BurnEvents.Ignited) != 0 && leaking && CarBurn.SpotOf(local, size) == HitSpot.Tank) s.Fx.TankFire = true;
                Report(events, s.Burn, at + Vector3.up * 0.8f, "traffic car " + car.Id, byPlayer);
                return true;
            }
            return false;
        }

        /// <summary>A round of <paramref name="damage"/> into session car <paramref name="car"/> at <paramref name="point"/> (on or
        /// near its body: it counts at the nearest point of the shell). Lane car-damage-polish: the police's rounds into the car the
        /// player drives come here (PoliceHost.CarRound), as his own rounds into any car do through <see cref="Hit"/>.</summary>
        public bool HitCar(PlayerCar car, Vector3 point, double damage, bool byPlayer)
        {
            if (car == null || car.Rig == null || car.Rig.Body == null || car.Burn == null || !(damage > 0)) return false;
            Vec3 local = ShellLocal(car, point, out Vec3 size);
            local = new Vec3(Clamp(local.X, size.X * 0.5), Clamp(local.Y, size.Y * 0.5), Clamp(local.Z, size.Z * 0.5));
            HitCar(car, point, local, damage, byPlayer);
            return true;
        }

        static double Clamp(double v, double half) => Math.Max(-half, Math.Min(half, v));

        /// <summary>Police rounds (and the like, not the player's) that damaged a session car.</summary>
        public int OtherHits { get; private set; }

        void HitCar(PlayerCar best, Vector3 point, Vec3 bestLocal, double damage, bool byPlayer)
        {
            ShellLocal(best, point, out Vec3 shell);
            bool leaking = best.Burn.Leaking;
            var events = best.Burn.Hit(damage, bestLocal, shell);
            Hits++;
            if (!byPlayer) OtherHits++;
            var f = FxOf(best);
            f.ByPlayer |= byPlayer;
            if ((events & BurnEvents.Ignited) != 0 && leaking && CarBurn.SpotOf(bestLocal, shell) == HitSpot.Tank) f.TankFire = true;
            // lane car-damage (BACKLOG 81, cheap): every round leaves a small dent, and cracks glass it lands on (the kit's crumple)
            if (best.Dents != null && !best.Burn.Exploded)
                best.Dents.Queue(new DentHit { LocalPoint = best.Rig.LocalModelPoint(point), Damage = RoundDent });
            Report(events, best.Burn, best.Rig.Body.worldCenterOfMass, "car " + best.Data.Id, byPlayer);
        }

        /// <summary>
        /// A world point relative to the centre of a car's shell, the chassis box above its ground clearance (JS frame: x right, y up,
        /// z forward), and the shell's size. Rounds end on the shell collider, so the burn's spots (the front quarter the engine, the
        /// low rear quarter the tank) are measured on it, not on the whole chassis box, whose lower half is the empty clearance.
        /// </summary>
        public static Vec3 ShellLocal(PlayerCar car, Vector3 world, out Vec3 size)
        {
            var t = car.Rig.Tuning;
            double clearance = t.ChassisSizeM.Y * t.ChassisClearance;
            size = new Vec3(t.ChassisSizeM.X, t.ChassisSizeM.Y - clearance, t.ChassisSizeM.Z);
            return car.Rig.LocalModelPoint(world) - (t.ChassisOffsetM + new Vec3(0, clearance / 2, 0));
        }

        /// <summary>The world point at <paramref name="local"/> from the centre of a car's shell (the inverse of <see cref="ShellLocal"/>).</summary>
        public static Vector3 ShellPoint(PlayerCar car, Vec3 local)
        {
            var t = car.Rig.Tuning;
            double clearance = t.ChassisSizeM.Y * t.ChassisClearance;
            Vec3 fromCentre = t.ChassisOffsetM + new Vec3(0, clearance / 2, 0) - t.CenterM + local;
            return car.Rig.Body.position + car.Rig.Body.rotation * JsMirror.ToUnity(fromCentre);
        }

        /// <summary>Where to aim at a car's fuel tank from its <paramref name="side"/> (a flat world direction): the low rear quarter of
        /// the shell, a little in from that side.</summary>
        public static Vector3 TankAim(PlayerCar car, Vector3 side)
        {
            ShellLocal(car, car.Rig.Body.position, out Vec3 shell);
            return ShellPoint(car, new Vec3(0, -shell.Y * 0.25, -shell.Z * 0.36)) + side.normalized * (float)(shell.X * 0.3);
        }

        /// <summary>A round's dent (the kit's damage units: about 3 cm deep).</summary>
        public const double RoundDent = 0.012;

        static bool IsPlayers(TrafficCar car) => car.Kind == "player" || car.Kind == "player-car" || car.Kind == "pedestrian";

        TrafficBurn StreetOf(string id) => traffic.TryGetValue(id, out var s) ? s : traffic[id] = new TrafficBurn();

        /// <summary>The burn of traffic car <paramref name="id"/> (null: never hurt).</summary>
        public CarBurn BurnOf(string id) => traffic.TryGetValue(id, out var s) ? s.Burn : null;

        void Report(BurnEvents events, CarBurn burn, Vector3 at, string what, bool byPlayer)
        {
            if ((events & BurnEvents.Leak) != 0)
            {
                Leaks++;
                Debug.Log($"[wreck] {what}: tank holed, leaking");
            }
            if ((events & BurnEvents.Ignited) != 0)
            {
                Ignitions++;
                Debug.Log(FormattableString.Invariant($"[wreck] {what} on fire (health {burn.State.Health:0.00}, engine {burn.State.Engine:0.00}): {CarBurn.FireFuseSeconds:0} s fuse"));
                Ignited?.Invoke(at, byPlayer);
            }
            else if ((events & BurnEvents.Stage) != 0)
                Debug.Log(FormattableString.Invariant($"[wreck] {what}: {burn.Stage} (health {burn.State.Health:0.00}, engine {burn.State.Engine:0.00})"));
        }

        // ---- time -------------------------------------------------------------------------------------------------------------------

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            fires.Clear();
            var effects = CarFireEffects.Get();
            var spend = effects.Spend;
            Vector3 eye = View != null ? View.transform.position : Player != null ? Player.position : Vector3.zero;
            if (View != null) GeometryUtility.CalculateFrustumPlanes(View, planes);

            cars.Clear();
            cars.AddRange(CarEntry.Cars);
            foreach (var car in cars)
            {
                if (car == null || car.Burn == null || car.Rig == null || car.Model == null) continue;
                var b = car.Burn;
                var events = b.Update(dt); // also sees the crash damage the rig added
                if (events == BurnEvents.None && b.Stage == EngineStage.Clean && !b.Leaking) continue;
                var f = FxOf(car);
                if (b.EngineDead && car.Running) car.Running = false;
                Report(events & ~BurnEvents.Exploded, b, car.Rig.Body.worldCenterOfMass, "car " + car.Data.Id, f.ByPlayer);
                if ((events & BurnEvents.Exploded) != 0) Blow(car, f);
                var an = CarFireAnchors.Of(car.Data.Id);
                Draw(b, f, car.Model.TransformPoint(an.Engine), car.Model.TransformPoint(an.Tank), car.Model.right, an.EngineWidth, an.Box.size.x, eye, spend, effects, car.GetInstanceID());
                if (b.Exploded && b.CanDespawn(Seen(car)))
                {
                    Despawns++;
                    Debug.Log(FormattableString.Invariant($"[wreck] wreck {car.Data.Id} gone after {b.WreckAge:0} s, out of sight"));
                    fx.Remove(car);
                    blown.Remove(car);
                    CarEntry.Unregister(car);
                    Despawned?.Invoke(car);
                    Destroy(car.gameObject);
                }
            }
            foreach (var key in new List<PlayerCar>(fx.Keys)) if (key == null) fx.Remove(key);
            if (blown.Count > 0) foreach (var key in new List<PlayerCar>(blown.Keys)) if (key == null) blown.Remove(key);

            if (Runner != null && Runner.Traffic != null && traffic.Count > 0)
            {
                ids.Clear();
                ids.AddRange(traffic.Keys);
                foreach (var id in ids)
                {
                    var s = traffic[id];
                    var car = Runner.Traffic.Get(id);
                    if (car == null) { traffic.Remove(id); continue; }
                    var b = s.Burn;
                    var events = b.Update(dt);
                    Runner.EnginePose(car, out Vector3 at, out Quaternion rot);
                    if (b.EngineDead && car.HaltUntil < Runner.SimTime + 60) Runner.Traffic.Halt(id, 3600);
                    Report(events & ~BurnEvents.Exploded, b, at + Vector3.up * 0.8f, "traffic car " + id, s.Fx.ByPlayer);
                    if ((events & BurnEvents.Exploded) != 0) { BlowTraffic(id, s, at, rot); continue; }
                    if (b.EngineDead && !b.Burning && Tow(id, s, at, dt)) continue;
                    var an = CarFireAnchors.Of(OpenCity.Traffic.CarCatalog.Models[OpenCity.Traffic.CarCatalog.ModelOf(car)]);
                    Draw(b, s.Fx, at + rot * an.Engine, at + rot * an.Tank, rot * Vector3.right, an.EngineWidth, an.Box.size.x, eye, spend, effects, id.GetHashCode() * 0.001f);
                }
            }

            // the nearest fires light up and are heard
            if (fires.Count > 0)
            {
                fires.Sort((a, c) => a.d.CompareTo(c.d));
                var audio = CarFireAudio.Get();
                foreach (var fire in fires)
                {
                    effects.FireLight(fire.at + Vector3.up * 0.45f, fire.seed);
                    audio.Burning(fire.at);
                }
            }
        }

        /// <summary>
        /// The smoke and flames of one car this frame, by its stage (a tier's budget of puffs). <paramref name="engine"/> is the engine bay
        /// just under the bonnet (<see cref="CarFireAnchors"/>): smoke comes out of the bonnet's seams, flames root under it and lick up
        /// through it; a tank fire burns low in the back (<paramref name="tank"/>); a wreck burns through the cabin between the two.
        /// </summary>
        void Draw(CarBurn b, Fx f, Vector3 engine, Vector3 tank, Vector3 right, float width, float carWidth, Vector3 eye, CarFireEffects.Budget spend, CarFireEffects effects, float seed)
        {
            float now = Time.time;
            float wreckAge = b.Exploded ? (float)b.WreckAge : 0f;
            bool awaited = b.Exploded && wreckAge >= WreckFlames && Awaited != null && Awaited(engine);
            bool flames = b.Burning || b.Exploded && (wreckAge < WreckFlames || awaited) && f.Hosed < HoseFlames;
            bool smoke = b.Smoking || b.Exploded && (wreckAge < WreckSmoke || awaited);
            if (b.Exploded && f.Hosed >= HoseOut) smoke = false;
            bool tankFire = f.TankFire && !b.Exploded;
            Vector3 seams = engine + Vector3.up * CarFireAnchors.UnderHood;
            Vector3 fire = b.Exploded ? Vector3.Lerp(engine, tank, 0.45f) : tankFire ? tank : engine;
            if (smoke && now >= f.NextPuff)
            {
                bool dark = b.Stage >= EngineStage.Dark && f.Hosed <= 0f; // steam under the hose
                float rate = spend.SmokePerSecond * (b.Stage == EngineStage.Light ? 0.6f : 1f) * (b.Exploded ? Mathf.Lerp(1.3f, 0.3f, wreckAge / WreckSmoke) : 1f);
                f.NextPuff = now + 1f / Mathf.Max(0.5f, rate);
                Vector3 from = flames ? fire + Vector3.up * (b.Exploded ? 1.1f : tankFire ? 0.9f : 0.75f) : seams;
                effects.Smoke(from, dark, b.Exploded ? 1.4f : 1f, rng);
            }
            if (flames && now >= f.NextFlame)
            {
                f.NextFlame = now + spend.FlameEvery * (awaited ? 2.5f : 1f); // it has burnt low by then
                float w = b.Exploded ? carWidth * 0.8f : tankFire ? carWidth : width;
                effects.Flames(fire, right, w, awaited ? 0.9f : b.Exploded ? 1.25f : 1f, rng, sides: tankFire);
            }
            if (b.Leaking && !b.Burning && now >= f.NextVapour)
            {
                f.NextVapour = now + 0.45f;
                effects.Smoke(tank, false, 0.35f, rng); // fuel vapour from the holed tank
            }
            if (flames) fires.Add(((fire - eye).sqrMagnitude, fire, seed));
        }

        /// <summary>Counts a dead traffic car's time out of sight and away from the player; tows it (out of the traffic) when it is up.</summary>
        bool Tow(string id, TrafficBurn s, Vector3 at, float dt)
        {
            bool near = Player != null && (Player.position - at).sqrMagnitude < TowBeyond * TowBeyond;
            bool seen = View != null && (at - View.transform.position).sqrMagnitude < 250f * 250f
                && GeometryUtility.TestPlanesAABB(planes, new Bounds(at + Vector3.up * 0.7f, new Vector3(5f, 2f, 5f)));
            s.Unseen = near || seen ? 0f : s.Unseen + dt;
            if (s.Unseen < TowSeconds) return false;
            traffic.Remove(id);
            Runner.Traffic.Remove(id, "towed");
            Towed++;
            Debug.Log($"[wreck] traffic car {id}: dead engine, towed away out of sight");
            return true;
        }

        /// <summary>Tows every traffic car with a dead engine or on fire now, seen or not (the route clears the street between legs: the
        /// traffic queued behind one cannot drive round it); how many went.</summary>
        public int TowDead()
        {
            if (Runner == null || Runner.Traffic == null) return 0;
            int n = 0;
            foreach (var id in new List<string>(traffic.Keys))
            {
                var b = traffic[id].Burn;
                if (!b.EngineDead && !b.Burning) continue;
                traffic.Remove(id);
                if (Runner.Traffic.Get(id) == null) continue;
                Runner.Traffic.Remove(id, "towed");
                Towed++;
                n++;
                Debug.Log($"[wreck] traffic car {id}: {(b.Burning ? "on fire" : "dead engine")}, towed away");
            }
            return n;
        }

        /// <summary>The wreck is where the camera looks and not far (a wreck the player sees stays).</summary>
        bool Seen(PlayerCar car)
        {
            if (View == null) return false;
            Vector3 c = car.Model.position;
            if ((c - View.transform.position).sqrMagnitude > 250f * 250f) return false;
            return GeometryUtility.TestPlanesAABB(planes, new Bounds(c + Vector3.up * 0.7f, car.Data.DimensionsM + Vector3.one));
        }

        // ---- explosions -------------------------------------------------------------------------------------------------------------

        /// <summary>A garage repaired <paramref name="car"/> (lane respray-shop): its smoke, flames and vapour go with the burn's state.</summary>
        public void Repaired(PlayerCar car)
        {
            if (car != null) fx.Remove(car);
        }

        /// <summary>Blows up session car <paramref name="car"/> now (tests; the fuse does it otherwise).</summary>
        public void Detonate(PlayerCar car)
        {
            if (car == null || car.Burn == null || car.Burn.Exploded) return;
            car.Burn.Explode();
            Blow(car, FxOf(car));
        }

        void Blow(PlayerCar car, Fx f)
        {
            f.BlewAt = Time.time;
            blown[car] = ExplosionsOf(car) + 1;
            Vector3 at = car.Rig.Body.worldCenterOfMass;
            if (Entry != null && Entry.Car == car && Entry.State != CarEntry.Phase.OnFoot)
            {
                if (Eject != null) Eject(car); else Entry.Cancel();
            }
            car.Running = false;
            car.Parked = true;
            car.AcceptInput = false;
            car.Char();
            BlowDoorAjar(car);
            if (car.Dents != null)
            {
                Vector3 d = car.Data.DimensionsM;
                car.Dents.Queue(new DentHit { LocalPoint = car.Rig.LocalModelPoint(car.Model.TransformPoint(0f, d.y * 0.7f, d.z * 0.3f)), Damage = 0.06 });
                car.Dents.Queue(new DentHit { LocalPoint = car.Rig.LocalModelPoint(car.Model.TransformPoint(0f, d.y, 0f)), Damage = 0.04 });
            }
            var body = car.Rig.Body;
            if (!body.isKinematic)
            {
                body.AddForce(Vector3.up * WreckHop, ForceMode.VelocityChange);
                body.AddTorque(new Vector3((float)rng.NextDouble() - 0.5f, 0f, (float)rng.NextDouble() - 0.5f) * 1.2f, ForceMode.VelocityChange);
            }
            Debug.Log(FormattableString.Invariant($"[wreck] car {car.Data.Id} exploded at ({at.x:0.0}, {at.y:0.0}, {at.z:0.0})"));
            Blast(at, car, null, f.ByPlayer);
        }

        /// <summary>How far the blast swings one front door open (rad): ajar, not flung wide (the rig opens a door 0.75).</summary>
        public const float DoorAjar = 0.32f;
        /// <summary>Doors the explosions blew ajar (one a car at most).</summary>
        public int DoorsAjar { get; private set; }

        /// <summary>The blast blows one front door ajar, the only way a door opens without someone opening it (the damage rig keeps
        /// them shut: CarDamageRigs.KeepDoorsShut). The hinge as the rig turns it: the node's origin, about Unity's down axis.</summary>
        void BlowDoorAjar(PlayerCar car)
        {
            if (car.Model == null) return;
            bool left = rng.NextDouble() < 0.5;
            Transform door = Find(car.Model, left ? "Door_FL" : "Door_FR");
            if (door == null) { left = !left; door = Find(car.Model, left ? "Door_FL" : "Door_FR"); }
            if (door == null || !door.gameObject.activeInHierarchy) return;
            door.localRotation *= Quaternion.AngleAxis((left ? DoorAjar : -DoorAjar) * Mathf.Rad2Deg, Vector3.down);
            DoorsAjar++;
        }

        static Transform Find(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
            return null;
        }

        void BlowTraffic(string id, TrafficBurn s, Vector3 at, Quaternion rot)
        {
            traffic.Remove(id);
            Vector3 centre = at + Vector3.up * 0.8f;
            PlayerCar wreck = null;
            if (Street != null && Street.Take(id, out var taken))
            {
                try
                {
                    wreck = PlayerCar.Spawn(taken.Model, taken.Position + Vector3.up * 0.05f, taken.Rotation, null, string.IsNullOrEmpty(taken.Paint) ? PlayerCar.DefaultPaint : taken.Paint);
                }
                catch (Exception e) { Debug.LogWarning($"[wreck] traffic car {id}: no wreck ({e.Message})"); }
            }
            else Runner.Traffic.Remove(id, "exploded");
            if (wreck != null)
            {
                CarVehicleLeg.Park(wreck);
                Array.Copy(s.Burn.State.Zones, wreck.Rig.Damage.Zones, Math.Min(s.Burn.State.Zones.Length, wreck.Rig.Damage.Zones.Length));
                wreck.Rig.Damage.Health = 0;
                wreck.Rig.Damage.Engine = 1;
                wreck.Burn.Explode();
                CarEntry.Register(wreck);
                Made?.Invoke(wreck);
                var f = FxOf(wreck);
                f.ByPlayer = s.Fx.ByPlayer;
                Blow(wreck, f);
                return;
            }
            Debug.Log(FormattableString.Invariant($"[wreck] traffic car {id} exploded at ({centre.x:0.0}, {centre.y:0.0}, {centre.z:0.0})"));
            Blast(centre, null, id, s.Fx.ByPlayer);
        }

        /// <summary>The blast of a car at <paramref name="at"/> (<paramref name="self"/> or traffic car <paramref name="selfId"/>): the
        /// fireball, light, sound and shake, then the damage by distance to the player, the people, the cars and loose bodies.</summary>
        void Blast(Vector3 at, PlayerCar self, string selfId, bool byPlayer)
        {
            Explosions++;
            LastBlastAt = at;
            CarFireEffects.Get().Blast(at, rng);
            CarFireAudio.Get().Explode(at);
            float radius = (float)CarBurn.BlastRadius;
            int cover = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask;

            // the camera
            if (View != null)
            {
                float d = Vector3.Distance(View.transform.position, at);
                if (d < ShakeRadius) CameraShake.On(View).Shake(Mathf.Pow(1f - d / ShakeRadius, 1.5f));
            }

            // the player
            LastPlayerDamage = 0;
            if (Player != null && Vitals != null && !Vitals.Dead)
            {
                Vector3 chest = Player.position + Vector3.up * 1.1f;
                float d = Vector3.Distance(chest, at);
                double falloff = CarBurn.BlastFalloff(d);
                if (falloff > 0 && !PeopleBlast.Sheltered(at, chest, cover))
                {
                    bool inCar = Entry != null && Entry.State == CarEntry.Phase.Seated && Entry.Car != self;
                    LastPlayerDamage = PlayerBlastDamage * falloff * (inCar ? 0.5 : 1);
                    Vitals.Damage(LastPlayerDamage, "blast");
                }
            }

            // the people
            LastPeopleHurt = PeopleBlast.Blast(at, radius,
                d => PersonBlastDamage * CarBurn.BlastFalloff(d),
                d => Mathf.Lerp(PersonPushEdge, PersonPushCore, (float)CarBurn.BlastFalloff(d)), byPlayer, cover);

            // the cars
            LastCarsReached = 0;
            var reached = new List<PlayerCar>(CarEntry.Cars); // its own list: a blast comes from inside the update's loop over the cars
            foreach (var car in reached)
            {
                if (car == null || car == self || car.Rig == null || car.Rig.Body == null || car.Burn == null) continue;
                Vector3 c = car.Rig.Body.worldCenterOfMass;
                double falloff = CarBurn.BlastFalloff(Vector3.Distance(c, at));
                if (falloff <= 0) continue;
                LastCarsReached++;
                var f = FxOf(car);
                f.ByPlayer |= byPlayer;
                var events = car.Burn.Blast(falloff);
                Report(events, car.Burn, c, "car " + car.Data.Id, byPlayer);
                if (!car.Rig.Body.isKinematic) car.Rig.Body.AddExplosionForce(CarPush, at, radius, 0.6f, ForceMode.Impulse);
            }
            if (Runner != null && Runner.Traffic != null)
            {
                var hit = new List<string>();
                foreach (var car in Runner.Traffic.Cars)
                {
                    if (car.Id == selfId || IsPlayers(car)) continue;
                    Runner.EnginePose(car, out Vector3 p, out _);
                    if (CarBurn.BlastFalloff(Vector3.Distance(p + Vector3.up * 0.7f, at)) > 0) hit.Add(car.Id);
                }
                foreach (var id in hit)
                {
                    var car = Runner.Traffic.Get(id);
                    if (car == null) continue;
                    Runner.EnginePose(car, out Vector3 p, out _);
                    double falloff = CarBurn.BlastFalloff(Vector3.Distance(p + Vector3.up * 0.7f, at));
                    var s = StreetOf(id);
                    s.Fx.ByPlayer |= byPlayer;
                    LastCarsReached++;
                    var events = s.Burn.Blast(falloff);
                    if (s.Burn.EngineDead) Runner.Traffic.Halt(id, 3600);
                    Report(events, s.Burn, p + Vector3.up * 0.8f, "traffic car " + id, byPlayer);
                }
            }

            // loose bodies (not cars: they were pushed above; not people: their own reactions)
            foreach (var col in Physics.OverlapSphere(at, radius, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore))
            {
                var rb = col.attachedRigidbody;
                if (rb == null || rb.isKinematic || pushed.Contains(rb)) continue;
                pushed.Add(rb);
                rb.AddExplosionForce(rb.mass * 6f, at, radius, 0.4f, ForceMode.Impulse);
            }
            pushed.Clear();

            Debug.Log(FormattableString.Invariant($"[wreck] blast: player took {LastPlayerDamage:0.0}, {LastPeopleHurt} people hurt, {LastCarsReached} cars reached"));
            Exploded?.Invoke(at, byPlayer);
        }

        readonly HashSet<Rigidbody> pushed = new HashSet<Rigidbody>();

    }
}
