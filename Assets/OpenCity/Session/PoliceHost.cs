using System;
using System.Collections;
using System.Collections.Generic;
using GameSystems.Crowd;
using GameSystems.PlayerState;
using GameSystems.Police;
using GameSystems.Wanted;
using OpenCity.City;
using OpenCity.Combat;
using OpenCity.Crowd;
using OpenCity.Player;
using OpenCity.Tiers;
using OpenCity.Traffic;
using OpenCity.Vehicles;
using OpenCity.Wanted;
using UnityEngine;
using TrafficCar = GameSystems.Traffic.TrafficCar;
using CarCatalog = OpenCity.Traffic.CarCatalog;

namespace OpenCity.Session
{
    /// <summary>
    /// The police (BACKLOG 19-21) on the session's traffic: <see cref="PoliceForce"/> (GameSystems.Police) runs the cars, this draws
    /// what it decides. Patrol cars drive in the traffic (the Halden SUV in the city police's navy, light bar dark); at one star and up a
    /// unit drives to where the player was last seen with the bar flashing and the siren on, runs red lights, and the civilians pull
    /// over; once there an officer gets out and runs at the player (4.3 m/s) and arrests him on foot, or at the door of a car stopped
    /// (under 1.2 m/s). A unit closing in drives the roads to the player (any lane, either way, round what is in the way) and pulls up
    /// 10-20 m short; its officer finds his way on foot (<see cref="OfficerNav"/>: never through a building or a car). Busted: pulled out
    /// of the car (the car exit), $150 bail from the cash (what there is), 1.9 s of "BUSTED", a short fade to black, then the pavement
    /// outside the police station (<see cref="PoliceStation"/>, from the city export) facing the street, the stars gone and every unit
    /// back on patrol. The units are the wanted level's eyes
    /// (<see cref="CrimeReporter.Units"/>): out of their sight long enough, the stars cool and the units go back on patrol. Siren and
    /// scanner chirps are synthesised (no files) and come from the unit (3D, gone by 120 m); automated runs are muted as a whole.
    /// Lane police-combat (BACKLOG 22, 50): the officers on foot find their way on a navmesh built round the player
    /// (<see cref="PoliceNavMesh"/>), act by the stars (<see cref="OfficerBrain"/>: one star walks up, shouts "Police! Stop!" and
    /// cuffs; two draw, order the player down and fire at a threat; three or an attack on the police fire on sight from cover, with
    /// shotguns too) and can be shot and killed (PoliceHost.Combat.cs). Within reach of a player on foot who is not fighting, an
    /// officer takes hold and cuffs him for 2.5 s; mashing F breaks free, puts the officer down and adds a star; not mashing means
    /// busted (PoliceHost.Cuffs.cs).
    /// Lane police-perception: the police know only what they see and hear (PoliceHost.Search.cs).
    /// </summary>
    public sealed partial class PoliceHost : MonoBehaviour, IPeople
    {
        /// <summary>Where the busted player stands again: outside the police station's door, facing the street (JS frame).</summary>
        public static PoliceStation Station => PoliceStation.Current;
        /// <summary>The busted fade: to black (s), held black (s), and back (s).</summary>
        public const float FadeOut = 0.35f, FadeHold = 0.2f, FadeIn = 0.55f;
        /// <summary>The banner stays up this long after the respawn (s).</summary>
        public const float BannerAfter = 1.4f;
        /// <summary>An officer this far from the player gives up and goes (his car may drive again).</summary>
        public const float OfficerGiveUp = 150f;
        /// <summary>The officer stops this short of the player on foot, and of a seated player (at the car door).</summary>
        public const float StopShort = 1.05f, StopShortOfCar = 1.7f;
        /// <summary>The mean gap of the scanner's chatter while a unit responds (s).</summary>
        public const float ScannerEvery = 6f;

        public TrafficRunner Runner;
        public CrimeReporter Crime;
        public PlayerMotor Motor;
        public CarEntry Entry;
        public Wallet Wallet;
        /// <summary>The crowd lends officer bodies in police uniform; without it (tests) an officer is a capsule.</summary>
        public Func<CrowdDirector> Crowd;
        /// <summary>The ground under a JS point (engine position); null: the officer's own ray down.</summary>
        public Func<double, double, Vector3> Ground;
        /// <summary>The controls off and on (the session's Hold) while the player is busted.</summary>
        public Action<bool> Hold;
        public string Tier = "HIGH";
        /// <summary>The player's health and armour, which police rounds take (null: the police do not shoot him).</summary>
        public Vitals Vitals;
        /// <summary>A gun in the player's hands; his aim ray while he aims one (null: not aiming); the struggle key pressed this frame
        /// (F or the pad's south button, read while his controls are held); whether he is down (wasted).</summary>
        public Func<bool> Armed;
        public Func<Ray?> Aim;
        public Func<bool> Struggle;
        /// <summary>Lane smoke-flakes: the struggle key's presses since the last call, counted by input event (two inside one slow
        /// frame both count); when set it is read instead of <see cref="Struggle"/>.</summary>
        public Func<int> StrugglePresses;
        public Func<bool> Down;
        /// <summary>The helicopter (five stars), sent home with the rest on a stand-down.</summary>
        public PoliceHelicopter Helicopter;

        public PoliceForce Force { get; private set; }
        public bool SirenPlaying => siren != null && siren.isPlaying;
        public AudioSource Siren => siren;
        public int Busts { get; private set; }
        public int LastBail { get; private set; }
        public bool Busting { get; private set; }
        /// <summary>The busted screen's line ("BUSTED · Bail $150"), empty when none.</summary>
        public string Banner { get; private set; } = "";
        public int Dispatches { get; private set; }
        public int Deployed { get; private set; }
        /// <summary>Police cars whose whole crew was killed (they stand empty and may be taken; lane playtest-fix).</summary>
        public int Emptied { get; private set; }
        public int Chirps { get; private set; }
        /// <summary>The busted fade, 0 (none) to 1 (black): the session's overlay shows it.</summary>
        public float Fade { get; private set; }
        public event Action<int> Busted;

        public sealed partial class Officer
        {
            public int Id;
            public PoliceUnit Unit;
            public GameObject Body;
            public Animator Anim;
            public Vector3 At;
            public float Yaw;
            public OfficerNav Nav;
        }

        public readonly List<Officer> Officers = new List<Officer>();

        static readonly int SpeedId = Animator.StringToHash("Speed");
        readonly List<Officer> chasing = new List<Officer>();
        AudioSource siren, scanner;
        AudioClip sirenClip, chirpClip;
        int officers;
        float nextChirp, bannerUntil;
        Vector3 lastSirenAt;
        bool sirenHad;

        /// <summary>Starts the force on the runner's traffic (call once the traffic runs).</summary>
        public void Begin()
        {
            Force = new PoliceForce(Runner.Traffic, DispatchWindow.RealCity, 11) { ModelId = CarCatalog.Models[CarCatalog.PoliceModel], Avoid = InView };
            Force.Sees = (ax, az, bx, bz) => Crime == null || Crime.LineOfSight(Engine(ax, az) + Vector3.up * 1.4f, Engine(bx, bz) + Vector3.up * 1.2f);
            Force.Dispatched += u => { Dispatches++; Chirp(u, 3); Debug.Log(FormattableString.Invariant($"[police] {u.Id} dispatched ({Crime?.Stars} star(s), {Force.Responding} responding)")); };
            Force.Arrived += u => { Chirp(u, 2); Debug.Log($"[police] {u.Id} arrived"); };
            Force.Deploy += OnDeploy;
            Force.Released += u => Dismiss(u);
            Force.Lost += u => Dismiss(u);
            Force.Abandon += u => { Emptied++; Debug.Log($"[police] {u.Id} left empty: its crew of {u.Crew} fell ({Force.Emptied} car(s) emptied, reinforcements at these stars: {PoliceRules.Reinforcements(Crime != null ? Crime.Stars : 0)} car(s) past the stars' own)"); };
            NavMesh = PoliceNavMesh.Create(Tier);
            NavMesh.Focus = () => Motor != null ? Motor.transform.position : Vector3.zero;
            NavMesh.Wanted = () => enabled && (Crime != null && Crime.Stars > 0 || Officers.Count > 0);
            NavMesh.Officers = OfficerFeet;
            NavMesh.Cars = () => Runner != null && Runner.Traffic != null ? Runner.Traffic.Cars : null;
            NavMesh.CarPose = c => { Runner.EnginePose(c, out Vector3 p, out Quaternion r); return (p, r); };
            PeopleHits.Register(this);
            BeginCombat();
            gameObject.AddComponent<PolicePoses>().Host = this;
            BeginSearch();
            siren = Source("Siren", 1.1f);
            sirenClip = SirenClip();
            siren.clip = sirenClip;
            siren.loop = true;
            scanner = Source("Scanner", 0.35f, GameSystems.Soundscape.MixBus.Voice);
            chirpClip = ChirpClip();
        }

        AudioSource Source(string name, float volume, string bus = GameSystems.Soundscape.MixBus.Sfx)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var a = OpenCity.Audio.AudioMix.Route(go.AddComponent<AudioSource>(), bus);
            a.playOnAwake = false;
            a.spatialBlend = 1f;
            a.rolloffMode = AudioRolloffMode.Linear;
            a.minDistance = 6f;
            a.maxDistance = (float)PoliceRules.SirenRange;
            a.dopplerLevel = 0f; // the doppler is the browser's, in the pitch
            a.volume = volume;
            return a;
        }

        // ---- every frame -----------------------------------------------------------------------------------------------------------

        void Update()
        {
            if (Force == null || Runner == null || Runner.Traffic == null || Motor == null || Crime == null) return;
            var player = CrimeReporter.Js(Motor.transform.position);
            var q = WantedQuality.Of(Tier);
            int stars = Busting ? 0 : Crime.Stars;
            var car = Entry != null && Entry.State == CarEntry.Phase.Seated ? Entry.Car : null;
            double speed = car != null && car.Rig != null ? car.Rig.Body.linearVelocity.magnitude : Motor.PlanarSpeed;
            var s = new PoliceSituation
            {
                Stars = stars, Cooling = Crime.State == WantedState.Cooling, Pursuit = Crime.State == WantedState.Pursuit,
                PlayerX = player.X, PlayerZ = player.Z, PlayerY = player.Y, Driving = car != null, PlayerSpeed = speed,
                ObserverX = player.X, ObserverZ = player.Z,
                MaxUnits = WantedQuality.PlayerDemand(stars, q.Units), MaxOfficers = Math.Max(1, q.Officers), Patrols = Math.Max(1, q.Units / 2),
                Despawn = Runner.Config.Outer + 30,
            };
            if (stars > 0 && Crime.Level.TryLastSeen(out var seen))
            {
                s.HasTarget = true;
                s.TargetX = seen.X; s.TargetZ = seen.Z; s.TargetY = seen.Y;
                double? heading = Crime.Level.Heading;
                if (heading.HasValue) { s.HeadingX = Math.Sin(heading.Value); s.HeadingZ = Math.Cos(heading.Value); }
            }
            Know(ref s, stars);
            Force.Update(s);
            Eyes();
            Escalate(stars);
            Chase(stars, car != null, speed, car);
            RoadblockStep(stars, car, Motor.transform.position);
            Bodies();
            CarSmoke();
            Sound();
            if (!Busting && bannerUntil > 0f && Time.time >= bannerUntil) { Banner = ""; bannerUntil = 0f; }
        }

        /// <summary>The units and the officers on foot are the wanted level's eyes.</summary>
        void Eyes()
        {
            Crime.Units.Clear();
            foreach (var u in Force.Units)
            {
                if (u.Abandoned) continue; // nobody in it
                var c = Force.Car(u);
                if (c == null) continue;
                Crime.Units.Add(new WantedUnit(u.Id, new WantedPoint(c.Pose.X, c.Pose.HasY ? c.Pose.Y : 0, c.Pose.Z), tag: u));
            }
            foreach (var o in Officers) if (!o.Dead) Crime.Units.Add(new WantedUnit("officer-" + o.Id, CrimeReporter.Js(o.At), tag: o));
        }

        // ---- officers --------------------------------------------------------------------------------------------------------------

        void OnDeploy(PoliceUnit unit, double x, double z, double yaw)
        {
            var c = Force.Car(unit);
            Vector3 at = Engine(x, z, c != null && c.Pose.HasY ? c.Pose.Y : (double?)null);
            var o = PutOut(unit, at, OpenCity.CityData.CityPlacement.YawDegrees(yaw));
            Debug.Log(FormattableString.Invariant($"[police] officer {o.Id} out of {unit?.Id} at JS ({x:0.0}, {z:0.0})"));
        }

        /// <summary>An officer on foot at <paramref name="at"/> (engine; out of any wall he would stand in), for <paramref name="unit"/>.</summary>
        public Officer PutOut(PoliceUnit unit, Vector3 at, float yawDegrees)
        {
            at = Clear(Grounded(at));
            int n = ++officers;
            var o = new Officer
            {
                Id = n, Unit = unit, At = at, Yaw = yawDegrees,
                Nav = new OfficerNav(() => Force?.Paths, () => Runner != null && Runner.Traffic != null ? Runner.Traffic.Cars : null, () => NavMesh),
            };
            o.Body = Body(n, out o.Anim);
            o.Body.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, o.Yaw, 0f));
            Arm(o, Crime != null ? Crime.Stars : 1);
            Officers.Add(o);
            Deployed++;
            return o;
        }

        /// <summary>The nearest spot within 4 m where an officer's capsule fits (the door side of a car parked against a wall).</summary>
        Vector3 Clear(Vector3 at)
        {
            if (OfficerNav.Free(at)) return at;
            for (float r = 0.5f; r <= 4f; r += 0.5f)
                for (int k = 0; k < 12; k++)
                {
                    float a = k * Mathf.PI / 6f;
                    Vector3 p = Grounded(at + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * r);
                    if (OfficerNav.Free(p)) return p;
                }
            return at;
        }

        GameObject Body(int n, out Animator anim)
        {
            anim = null;
            var crowd = Crowd?.Invoke();
            if (crowd != null && crowd.Rigs != null && crowd.Rigs.Ready)
            {
                // 2026-12-18: a cast in a shirt and trousers or a short jacket (a long coat looked like anyone else), in police blue,
                // with a cap, a duty belt, POLICE across the back and a badge (OfficerUniform)
                int cast = OfficerUniform.CastFor(n);
                var look = Looks.LookFor("officer-" + n, 0, Looks.PedestrianCast[cast], crowd.seed, "police");
                OfficerUniform.Dress(look);
                var body = crowd.Extra("Officer " + n, cast, look);
                if (body != null)
                {
                    int kit = OfficerUniform.Kit(body.gameObject, body.Animator);
                    if (n == 1) Debug.Log($"[police] officer uniform: cast {cast}, {kit} piece(s)");
                    // never under his own ray to the ground, nor in a line of sight
                    foreach (var c in body.GetComponentsInChildren<Collider>(true)) c.gameObject.layer = 2;
                    anim = body.Animator;
                    if (anim != null && !HasFloat(anim, SpeedId)) anim = null;
                    return body.gameObject;
                }
            }
            var stand = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            stand.name = "Officer " + n;
            Destroy(stand.GetComponent<Collider>());
            var shape = new GameObject("Officer " + n + " (stand-in)");
            stand.transform.SetParent(shape.transform, false);
            stand.transform.localPosition = Vector3.up * 0.9f;
            stand.transform.localScale = new Vector3(0.5f, 0.9f, 0.5f);
            return shape;
        }

        static bool HasFloat(Animator a, int id)
        {
            foreach (var p in a.parameters) if (p.nameHash == id && p.type == AnimatorControllerParameterType.Float) return true;
            return false;
        }

        void Chase(int stars, bool driving, double speed, PlayerCar car)
        {
            float dt = Time.deltaTime;
            Vector3 me = Motor.transform.position;
            bool down = Down != null && Down();
            bool armed = Armed != null && Armed();
            Ray? aim = Aim?.Invoke();
            bool fighting = Time.time - lastPlayerShot < OfficerRules.FightingGrace;
            bool givingUp = !driving && Surrendering != null && Surrendering(), floored = Floored != null && Floored();
            AimedAtPolice(aim, me, stars);
            // a snapshot: a dismissal (or a bust's first frame) may change the list while it is gone through
            chasing.Clear();
            chasing.AddRange(Officers);
            foreach (var o in chasing)
            {
                if (!Officers.Contains(o)) continue;
                if (o.Body == null) { Officers.Remove(o); continue; }
                Vector3 to = me - o.At;
                to.y = 0f;
                float d = to.magnitude;
                if (d > OfficerGiveUp && !o.Post) { Dismiss(o); continue; }
                o.Reaction.Update(dt);
                // not yet seen or heard where he is: the officer looks round (PoliceHost.Search.cs), unless he is down or holding him
                if (o != Cuffer && Time.time >= o.DownUntil && Time.time >= o.StaggerUntil && Searching(o, dt)) continue;
                float moved = 0f;
                o.Pace = Vector3.zero;
                Vector3 heading = Vector3.zero;
                bool held = o == Cuffer || Time.time < o.DownUntil || Time.time < o.StaggerUntil;
                var intent = default(OfficerIntent);
                // one officer holding the player (pulling him out of a car, or cuffing him): the others hold their fire and stand
                bool holding = Cuffing != null || Cuffer != null;
                bool takesHim = givingUp && d <= HandsUp.Reach;
                if (!held && !Busting && !holding && !down && stars > 0)
                {
                    var sense = new OfficerSense
                    {
                        Now = Time.time, Stars = stars, Hostile = Hostile, Sees = Sees(o, me, d),
                        // at a car's door he is as near as he gets to a seated player
                        Distance = driving ? Mathf.Max(0f, d - 0.6f) : d,
                        Armed = armed, Aiming = aim.HasValue, Fighting = fighting, Driving = driving, Speed = speed,
                        Surrendering = takesHim,
                    };
                    intent = o.Brain.Think(sense);
                    // no line of fire (his own car, a corner, a wall between): he does not fire into it but comes round it
                    if ((intent.Aim || intent.Fire) && !LineOfFire(o, me, driving, car))
                    {
                        intent.Fire = false;
                        intent.Cover = false;
                        intent.Move = true;
                        intent.StopAt = 0;
                        // still none after a moment (boxed in by his own car, a corner): he goes round to a spot that has one
                        if (o.NoLineSince < 0f) o.NoLineSince = Time.time;
                        else if (Time.time - o.NoLineSince > FlankAfter && Time.time >= o.FlankUntil && d < 26f)
                        {
                            o.NoLineSince = Time.time;
                            if (FlankSpot(o, me, driving, car, out Vector3 spot)) { o.Flank = spot; o.FlankUntil = Time.time + FlankFor; o.Flanks++; }
                        }
                    }
                    else { o.NoLineSince = -1f; o.FlankUntil = -1f; }
                }
                else { o.NoLineSince = -1f; o.FlankUntil = -1f; }
                o.Intent = intent;
                if (intent.Bark != null) Say(o, intent.Bark);
                Vector3 goal = me;
                float stop = driving ? StopShortOfCar : StopShort;
                if (Time.time < o.FlankUntil) { goal = o.Flank; stop = 0.3f; }
                else if (intent.Cover && CoverFor(o, me, out Vector3 cover)) { goal = cover; stop = 0.25f; }
                else if (intent.StopAt > 0) stop = Mathf.Max(stop, (float)intent.StopAt);
                // posted at a roadblock: he keeps behind the cars while the player is still coming (PoliceHost.Roadblock.cs)
                if (o.Post && !takesHim && (d > PostHold || driving && speed > PostLeaveSpeed)) { goal = o.PostAt; stop = 0.3f; }
                Vector3 toGoal = goal - o.At;
                toGoal.y = 0f;
                float gap = toGoal.magnitude;
                bool walk = !held && !Busting && !holding && (intent.Move || stars == 0) && !intent.Fire && gap > stop && dt > 0f;
                if (walk)
                {
                    float pace = intent.Drawn ? DrawnSpeed : (float)PoliceRules.OfficerSpeed;
                    float step = Mathf.Min(pace * dt, gap - stop);
                    Vector3 next = o.Nav != null ? o.Nav.Step(o.At, goal, stop, step, Time.time, out heading) : o.At + toGoal / gap * step;
                    Vector3 flat = next - o.At;
                    flat.y = 0f;
                    moved = flat.magnitude;
                    if (moved > 0f) o.At = Grounded(next);
                    o.Pace = flat / dt;
                }
                if (o != Cuffer)
                {
                    bool facing = intent.Aim || intent.Drawn || d < 6f;
                    if (!facing && heading.sqrMagnitude > 0.01f && d > 3f) o.Yaw = Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg;
                    else if (d > 0.05f) o.Yaw = Mathf.MoveTowardsAngle(o.Yaw, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, 540f * dt);
                }
                Place(o);
                if (o.Anim != null) o.Anim.SetFloat(SpeedId, dt > 0f ? moved / dt : 0f);
                if (intent.Fire) FireAt(o, me, driving, car, speed);
                if (intent.Grab && !Busting && Cuffing == null && Cuffer == null && !floored && Time.time >= regrabAfter) StartCoroutine(Cuff(o));
            }
        }

        /// <summary>The officer's body where he is: standing, or down (shoved, or knocked over) and getting up.</summary>
        void Place(Officer o)
        {
            var upright = Quaternion.Euler(0f, o.Yaw, 0f);
            if (Time.time < o.DownUntil)
            {
                // over backwards in 0.35 s, lying, up again in the last 0.7 s
                float since = Time.time - o.DownStart, left = o.DownUntil - Time.time;
                float k = Mathf.Min(Mathf.Clamp01(since / 0.35f), Mathf.Clamp01(left / 0.7f));
                k = k * k * (3f - 2f * k);
                Vector3 axis = Vector3.Cross(Vector3.up, o.FallDir.sqrMagnitude > 1e-4f ? o.FallDir : -(upright * Vector3.forward));
                o.Body.transform.SetPositionAndRotation(o.At, Quaternion.AngleAxis(80f * k, axis.normalized) * upright);
                return;
            }
            o.Body.transform.SetPositionAndRotation(o.At, upright);
        }

        /// <summary>A clear line from his eyes to the player's chest within sight (looked at again every 0.2 s).</summary>
        bool Sees(Officer o, Vector3 me, float d)
        {
            if (d > OfficerRules.SightRange) return false;
            if (Time.time < o.SightUntil) return o.Saw;
            o.SightUntil = Time.time + 0.2f;
            o.Saw = Crime == null || Crime.LineOfSight(o.At + Vector3.up * 1.6f, me + Vector3.up * 1.3f);
            return o.Saw;
        }

        IEnumerable<Vector3> OfficerFeet()
        {
            foreach (var o in Officers) if (!o.Dead) yield return o.At;
        }

        void Dismiss(PoliceUnit unit)
        {
            for (int i = Officers.Count - 1; i >= 0; i--) if (Officers[i].Unit == unit) Dismiss(Officers[i]);
        }

        void Dismiss(Officer o)
        {
            Officers.Remove(o);
            if (o.Gun != null) Destroy(o.Gun);
            if (o.Body != null) Destroy(o.Body);
            if (Force != null && o.Unit != null && Force.Unit(o.Unit.Id) == o.Unit) Force.Recall(o.Unit);
        }

        // ---- busted ----------------------------------------------------------------------------------------------------------------

        IEnumerator Bust(Officer by)
        {
            Busting = true;
            Busts++;
            Debug.Log(FormattableString.Invariant($"[police] busted by officer {by.Id} at {Crime.Stars} star(s), cuffed"));
            Hold?.Invoke(true);
            int bail = Wallet != null ? Wallet.Spend(PoliceRules.Bail, partial: true) : 0;
            LastBail = bail;
            Banner = "BUSTED · Bail $" + bail;
            Busted?.Invoke(bail);
            for (float t = 0f; t < PoliceRules.BustedSeconds - FadeOut; t += Time.deltaTime) yield return null;
            for (float t = 0f; t < FadeOut; t += Time.deltaTime) { Fade = Mathf.Clamp01(t / FadeOut); yield return null; }
            Fade = 1f;
            Crime.ClearWanted();
            Hostile = false;
            Force.ReleaseAll();
            for (int i = Officers.Count - 1; i >= 0; i--) if (i < Officers.Count) Dismiss(Officers[i]);
            var st = Station;
            Vector3 station = Grounded(Engine(st.X, st.Z, st.Y));
            Motor.Teleport(station + Vector3.up * 0.05f, OpenCity.CityData.CityPlacement.YawDegrees(st.Yaw));
            Debug.Log(FormattableString.Invariant($"[police] bail ${bail}, back at the police station {st}"));
            bannerUntil = Time.time + BannerAfter + FadeHold + FadeIn;
            for (float t = 0f; t < FadeHold; t += Time.deltaTime) yield return null;
            for (float t = 0f; t < FadeIn; t += Time.deltaTime) { Fade = 1f - Mathf.Clamp01(t / FadeIn); yield return null; }
            Fade = 0f;
            Busting = false;
            Hold?.Invoke(false);
        }

        // ---- sound -----------------------------------------------------------------------------------------------------------------

        void Sound()
        {
            var unit = Force.SirenUnit;
            var c = unit != null ? Force.Car(unit) : null;
            if (c == null)
            {
                if (siren.isPlaying) siren.Stop();
                sirenHad = false;
                return;
            }
            Runner.EnginePose(c, out Vector3 p, out _);
            p += Vector3.up * 1.6f;
            float dt = Time.deltaTime;
            double radial = 0;
            if (sirenHad && dt > 0f)
            {
                Vector3 listener = Motor.transform.position;
                radial = ((p - listener).magnitude - (lastSirenAt - listener).magnitude) / dt;
            }
            siren.transform.position = p;
            siren.pitch = (float)(SirenSound.Sweep(Time.time) / 1.18 * SirenSound.Doppler(radial));
            if (!siren.isPlaying) siren.Play();
            lastSirenAt = p;
            sirenHad = true;
            if (Time.time >= nextChirp && Force.Responding > 0)
            {
                Chirp(unit, 1);
                nextChirp = Time.time + ScannerEvery * (0.6f + 0.8f * UnityEngine.Random.value);
            }
        }

        /// <summary>The scanner's short beeps from the unit's car (synthesised; the browser's spoken clips are not ported).</summary>
        void Chirp(PoliceUnit unit, int beeps)
        {
            var c = unit != null ? Force.Car(unit) : null;
            if (c == null || scanner == null || PlayerDown) return;
            Runner.EnginePose(c, out Vector3 p, out _);
            scanner.transform.position = p + Vector3.up * 1.2f;
            for (int i = 0; i < beeps; i++) scanner.PlayOneShot(chirpClip);
            Chirps++;
            if (Time.time >= nextChirp) nextChirp = Time.time + ScannerEvery;
        }

        static AudioClip SirenClip()
        {
            const int rate = 24000;
            // one second of the tone: 640 and 1280 Hz are whole cycles in it, so it loops without a click
            var data = new float[rate];
            for (int i = 0; i < data.Length; i++) data[i] = (float)(SirenSound.Sample(i / (double)rate) * 0.42);
            var clip = AudioClip.Create("police-siren", data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        static AudioClip ChirpClip()
        {
            const int rate = 24000;
            // two short squelch beeps (1.9 and 1.45 kHz) with a little hiss between: a radio scanner
            int n = (int)(rate * 0.22);
            var data = new float[n];
            var noise = new System.Random(5);
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate;
                double tone = t < 0.07 ? Math.Sin(2 * Math.PI * 1900 * t) : t > 0.11 && t < 0.18 ? Math.Sin(2 * Math.PI * 1450 * t) : 0;
                double hiss = (noise.NextDouble() * 2 - 1) * 0.08;
                double env = Math.Min(1, Math.Min(t / 0.005, (0.22 - t) / 0.01));
                data[i] = (float)((tone * 0.5 + hiss) * Math.Max(0, env));
            }
            var clip = AudioClip.Create("police-scanner", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // ---- frames ----------------------------------------------------------------------------------------------------------------

        static Vector3 Engine(double x, double z, double? y = null) => CrimeReporter.Engine(new WantedPoint(x, y ?? 0, z));

        Vector3 Grounded(Vector3 at)
        {
            const int mask = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask & ~(1 << 2);
            if (Physics.Raycast(at + Vector3.up * 2.5f, Vector3.down, out RaycastHit hit, 8f, mask, QueryTriggerInteraction.Ignore)) return hit.point;
            if (Ground != null)
            {
                var js = CrimeReporter.Js(at);
                return Ground(js.X, js.Z);
            }
            return at;
        }

        /// <summary>A police car does not appear in view: within 90 m and inside the camera's frame.</summary>
        bool InView(double x, double z)
        {
            var cam = Camera.main;
            if (cam == null) return false;
            Vector3 p = Engine(x, z) + Vector3.up;
            if ((p - cam.transform.position).sqrMagnitude > 90f * 90f) return false;
            Vector3 v = cam.WorldToViewportPoint(p);
            return v.z > 0f && v.x > -0.1f && v.x < 1.1f && v.y > -0.1f && v.y < 1.1f;
        }

        /// <summary>
        /// Every unit and officer gone and the wanted level cleared: before the host is switched off for a while (a smoke leg), so that no
        /// unit is left standing in the street, nor a patrol car driving on with nobody managing it (one went NaN on MINIMAL). The force
        /// notices its cars gone at its next Update and patrols again from there.
        /// </summary>
        public void StandDown()
        {
            Crime?.ClearWanted();
            Crime?.Units.Clear(); // the units are gone: no eyes left to see a crime (the next Update fills them again)
            Hostile = false;
            Force?.ReleaseAll();
            ClearRoadblock("stand-down");
            if (Helicopter != null) Helicopter.Dismiss();
            for (int i = Officers.Count - 1; i >= 0; i--) Dismiss(Officers[i]);
            ClearBodies();
            var traffic = Runner != null ? Runner.Traffic : null;
            if (Force != null && traffic != null)
                foreach (var unit in Force.Units) traffic.Remove(unit.Id, "stand-down");
        }

        /// <summary>Switched off (a smoke leg, a cutscene): the siren stops with it and starts again from the next Update.</summary>
        void OnDisable()
        {
            if (siren != null && siren.isPlaying) siren.Stop();
            sirenHad = false;
            // switched off, the police see nothing: their last cars' places stayed in the reporter's Units, and a crime near them was
            // "seen" by cars long gone (official calls that filled both witness slots on HIGH's two patrols, nobody left for E to stop)
            if (Crime != null) Crime.Units.Clear();
            // deactivated mid-bust: the coroutine is gone, so do not leave the screen black or the bust latched
            if (Busting && !gameObject.activeInHierarchy) { Fade = 0f; Busting = false; }
            // switched off mid-cuffing (a smoke leg): the player let go
            if (Cuffing != null || Cuffer != null) EndCuffing();
        }

        void OnDestroy()
        {
            Fade = 0f;
            if (Crime != null && Crime.Level != null) Crime.Level.Reported -= OnReported;
            PeopleHits.Unregister(this);
            ClearRoadblock("gone");
            foreach (var o in Officers) { if (o.Body != null) Destroy(o.Body); if (o.Gun != null) Destroy(o.Gun); }
            Officers.Clear();
            ClearBodies();
            if (NavMesh != null) Destroy(NavMesh.gameObject);
        }

        /// <summary>The floating origin moved the world by <paramref name="delta"/>: the officers' and bodies' places with it.</summary>
        public void Shift(Vector3 delta)
        {
            foreach (var o in Officers) { o.At += delta; o.Cover += delta; o.Flank += delta; }
            foreach (var o in bodies) o.At += delta;
            ShiftBlock(delta);
        }
    }
}
