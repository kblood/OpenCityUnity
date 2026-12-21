// DriverReactions (BACKLOG 12): traffic drivers react to the player's guns and to his car hitting theirs.
//  - A gun aimed at a driver (the camera's ray through the crosshair passing within AimWidth of the car, up to AimRange m, a clear
//    line to it) or a shot fired within CloseRadius m: the driver stops and raises his hands, or bails out and runs, or floors it
//    (Choose, by the car's id: about 45 / 35 / 20 %; past the tier's MaxActive the rest floor it). The car leaves the traffic for
//    a player car of its model and paint (as the carjack does), so the driver can be seen through the glass and the doors open.
//      Hands up: he sits with his hands up while the gun is on him; the player walking up to the door (on foot, within GetOutRange m)
//      makes him get out and run; ThreatOver s after the gun went away (and the player kept off) he drives on, fleeing.
//      Bail out: once the car is nearly still, the door opens, he gets out in a hurry and runs from the player. The car stays in the
//      road with the engine running and the door shut, an ordinary player car: F gets in, no pull.
//  - The player's car hitting a traffic car at RamDeltaV m/s or more: a honk, then the driver gets out, faces the player shaking his
//    fist for AngrySeconds and gets back in and drives on (no fighting yet); or he honks and drives off. If the player takes the car
//    while its driver stands outside, the driver runs and it is a carjack.
//  - Drivers report what was done to them like witnesses: a gun aimed at them is menacing, a hard hit on their car vandalism, both
//    through the host's Report (CrimeReporter.Report, with the driver as the victim who calls once he is safely away: the stoppable
//    call rules apply to him like to any caller once he is among the people).
//  - A left car the player has not driven is towed after TowSeconds once he is TowNear m off and it is out of his view (or TowFar m
//    off): the traffic cannot drive round it, and the cars behind it would queue for ever (the MINIMAL smoke's ride, 2026-12-17).
//    Only sitting in it does not make it his (lane smoke-flakes: one sat in and left again 12 m before a stop line was never towed,
//    and the car behind it stood for the rest of the session): it is his once he has driven it HisAfterMetres m from where it was left.

using System;
using System.Collections.Generic;
using OpenCity.Player;
using OpenCity.Tiers;
using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>Traffic drivers reacting to guns and to the player's car (see the note at the top of this file).</summary>
    public sealed class DriverReactions : MonoBehaviour
    {
        public enum Reaction { None, HandsUp, BailOut, FloorIt, Angry, DriveOff }
        public enum Stage { Seated, GettingOut, Outside, GettingIn, Gone }

        /// <summary>The ray through the crosshair counts as aimed at a car within this far (m) and this close to its centre line (m).</summary>
        public const float AimRange = 32f, AimWidth = 1.5f;
        /// <summary>A shot this close to a car (m) is "gunfire close": its driver stops or bails out; farther drivers floor it (the traffic's alarm).</summary>
        public const float CloseRadius = 14f;
        /// <summary>A hands-up driver gets out and runs when the player on foot comes this close to the car (m).</summary>
        public const float GetOutRange = 5f;
        /// <summary>... or this close to the driver's door (m): a long car's door is far from its middle (lane car-dive, MINIMAL
        /// vehicles: the player at a Tolvan box truck's cab door stood 5 m from its centre and the driver stayed put).</summary>
        public const float GetOutDoorRange = 3.2f;
        /// <summary>A hands-up driver drives on this long after the gun last pointed at him (s), with the player at least KeepOff m away.</summary>
        public const float ThreatOver = 3f, KeepOff = 8f;
        /// <summary>The driver opens the door once the car is slower than this (m/s).</summary>
        public const float DoorSpeed = 1.2f;
        /// <summary>The exit take runs this much faster for a driver bailing out.</summary>
        public const float BailSpeed = 1.35f;
        /// <summary>A hit of the player's car at this delta-v (m/s) or more is a hard one: the other driver reacts.</summary>
        public const float RamDeltaV = 3f;
        /// <summary>A traffic car's centre within this of the player's car (m) is the one he hit.</summary>
        public const float RamReach = 5.5f;
        /// <summary>How long an angry driver stands at his door shaking his fist (s).</summary>
        public const float AngrySeconds = 4.5f;
        /// <summary>A fleeing driver's panic (s) and the drive-off (s).</summary>
        public const float FleeSeconds = 12f, DriveOffSeconds = 8f;
        /// <summary>Cars the drivers left in the road kept at most (the oldest out of the way goes first).</summary>
        public const int MaxLeft = 6;
        /// <summary>The hands up: eased in over this (s).</summary>
        public const float HandsIn = 0.35f;
        /// <summary>A left car nobody drove goes after this long (s) once the player is <see cref="TowNear"/> m off and it is out of
        /// his view, or <see cref="TowFar"/> m off.</summary>
        public const float TowSeconds = 15f, TowNear = 30f, TowFar = 90f;
        /// <summary>Driven this far (m) from where its driver left it, a left car is the player's like any other (no longer towed).</summary>
        public const float HisAfterMetres = 8f;

        /// <summary>What the reactions need from the street besides the carjack's (traffic cars, the driver's body, the crowd).</summary>
        public interface IStreet : CarJack.IStreet
        {
            /// <summary>The driver of traffic car <paramref name="id"/> speeds away from the player for <paramref name="seconds"/> s; with
            /// <paramref name="reckless"/> he runs red lights for a while too.</summary>
            bool Flee(string id, float seconds, bool reckless);
            /// <summary>Car <paramref name="id"/> back into the traffic where <paramref name="car"/> stands, its driver at the wheel; false
            /// when there is no lane for it there.</summary>
            bool Return(string id, PlayerCar car);
            /// <summary>The driver reports a crime of <paramref name="kind"/> at <paramref name="at"/>, as the victim <paramref name="victim"/>.</summary>
            void Report(string kind, Vector3 at, string victim, PlayerCar car);
        }

        /// <summary>One reacting driver and his car.</summary>
        public sealed class Driver
        {
            public string Id;
            public Reaction Reaction;
            public Stage Stage;
            public PlayerCar Car;
            public GameObject Body;
            public object Who;
            public Animator Anim;
            public VehiclePose Pose;
            public VehicleClip Seat, Out;
            public LimbIK ArmL, ArmR;
            public float T, Since, AimedAt, HandsUp, Release, Fist;
            public Transform Door;
            public Quaternion DoorClosed;
            public float DoorOpen;
            public bool Reported, Registered;
            public string Cause;
            /// <summary>The roof edge over his seat, height in the car's frame (m; NaN: the car data has none).</summary>
            public float Roof = float.NaN;
        }

        public IStreet Street;
        /// <summary>The player's aim through the crosshair while a gun is up; null otherwise.</summary>
        public Func<Ray?> Aim;
        /// <summary>The player's root (it moves with what he drives) and whether he is on foot.</summary>
        public Transform Player;
        public Func<bool> OnFoot;
        /// <summary>The car the player sits in now (null on foot).</summary>
        public Func<PlayerCar> Driving;
        /// <summary>Reactions at once at most (the rest floor it): 3, 2 on LOW, 1 on MINIMAL.</summary>
        public int MaxActive = 3;
        /// <summary>Tests and the smoke: every reaction to a gun is this one (None: <see cref="Choose"/>).</summary>
        public Reaction Force = Reaction.None;
        public Reaction ForceRam = Reaction.None;

        public readonly List<Driver> Drivers = new List<Driver>();
        /// <summary>Cars the drivers left in the road (oldest first).</summary>
        public readonly List<PlayerCar> Left = new List<PlayerCar>();
        public int Reacted { get; private set; }
        public int HandsUpCount { get; private set; }
        public int Bailed { get; private set; }
        public int Floored { get; private set; }
        public int Angered { get; private set; }
        public int DroveOff { get; private set; }
        public int Returned { get; private set; }
        public int Honks { get; private set; }
        public int Towed { get; private set; }
        /// <summary>The last driver who reacted and to what.</summary>
        public Driver Last { get; private set; }
        public event Action<Driver> Reacting;

        readonly List<CarJack.TrafficCar> near = new List<CarJack.TrafficCar>();
        /// <summary>Drivers who floored it or drove on, by car id: until when (game time) they are not set off again. An entry goes
        /// once that passes or the car is released (<see cref="Release"/>): the traffic reuses ids, and a set that was never cleared
        /// left a reused car that never reacted again.</summary>
        readonly Dictionary<string, float> floored = new Dictionary<string, float>();
        readonly List<string> expired = new List<string>();
        float nextPrune;
        /// <summary>A driver who floored it is left alone this long after his flee (s) before he may react again.</summary>
        public const float FlooredGrace = 2f;
        readonly List<Driver> scratch = new List<Driver>();
        AudioSource horn;
        static AudioClip hornClip;

        /// <summary>The crime kinds the drivers report (GameSystems.Wanted.Crimes' names; this assembly does not see the kit).</summary>
        public const string Menacing = "menacing", Vandalism = "vandalism", CarjackKind = "carjack";

        public static string VictimId(string carId) => "driver:" + carId;

        /// <summary>The reaction of the driver of car <paramref name="id"/> to a gun (by the id: about 45 % hands up, 35 % bail out, 20 % floor it).</summary>
        public static Reaction Choose(string id)
        {
            uint h = Hash(id);
            int r = (int)(h % 100);
            return r < 45 ? Reaction.HandsUp : r < 80 ? Reaction.BailOut : Reaction.FloorIt;
        }

        /// <summary>The reaction to a hard hit on the car (by the id: half get out angry, half drive off).</summary>
        public static Reaction ChooseRam(string id) => (Hash(id) >> 8) % 2 == 0 ? Reaction.Angry : Reaction.DriveOff;

        static uint Hash(string s)
        {
            uint h = 2166136261u;
            if (s != null) foreach (char c in s) { h ^= c; h *= 16777619u; }
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
            return h;
        }

        public Driver Of(string id)
        {
            foreach (var d in Drivers) if (d.Id == id) return d;
            return null;
        }

        /// <summary>Car <paramref name="id"/>'s driver floored it or drove on and is not set off again yet.</summary>
        public bool IsFloored(string id)
        {
            if (id == null || !floored.TryGetValue(id, out float until)) return false;
            if (Time.time < until) return true;
            floored.Remove(id);
            return false;
        }

        /// <summary>How many floored drivers are held now (tests).</summary>
        public int FlooredHeld => floored.Count;

        void Floor(string id, float seconds) => floored[id] = Time.time + seconds + FlooredGrace;

        /// <summary>Car <paramref name="id"/> left the traffic (despawned, towed, its id free for another car): its driver's
        /// reaction is forgotten, so a car that gets the id reacts again.</summary>
        public void Release(string id)
        {
            if (id != null) floored.Remove(id);
        }

        /// <summary>Drops the floored drivers whose time is up (about once a second).</summary>
        void Prune()
        {
            if (Time.time < nextPrune || floored.Count == 0) return;
            nextPrune = Time.time + 1f;
            expired.Clear();
            foreach (var kv in floored) if (Time.time >= kv.Value) expired.Add(kv.Key);
            foreach (var id in expired) floored.Remove(id);
        }

        int Active
        {
            get
            {
                int n = 0;
                foreach (var d in Drivers) if (d.Stage != Stage.Gone) n++;
                return n;
            }
        }

        // ---------------------------------------------------------------- what sets them off

        void Update()
        {
            if (Street == null) return;
            Aimed();
            Run(Time.deltaTime);
        }

        static readonly RaycastHit[] Hits = new RaycastHit[16];

        /// <summary>The car the crosshair is on, if a gun is up: its driver reacts, or keeps his hands up.</summary>
        void Aimed()
        {
            var ray = Aim?.Invoke();
            if (!ray.HasValue) return;
            Ray r = ray.Value;
            // a reacting driver the gun is on still
            foreach (var d in Drivers)
            {
                if (d.Stage == Stage.Gone || d.Car == null || d.Car.Model == null) continue;
                if (OnLine(r, d.Car.Model.position + Vector3.up * 0.9f, out _)) d.AimedAt = Time.time;
            }
            near.Clear();
            Street.Near(r.origin, AimRange, near);
            CarJack.TrafficCar best = default;
            float bestAlong = float.MaxValue;
            bool found = false;
            foreach (var c in near)
            {
                if (string.IsNullOrEmpty(c.Model) || Of(c.Id) != null || IsFloored(c.Id)) continue;
                Vector3 centre = c.Position + Vector3.up * 0.9f;
                if (!OnLine(r, centre, out float along) || along >= bestAlong) continue;
                if (Blocked(r.origin, centre)) continue;
                best = c;
                bestAlong = along;
                found = true;
            }
            if (found) React(best, Force != Reaction.None ? Force : Choose(best.Id), "aimed at");
        }

        static bool OnLine(Ray r, Vector3 p, out float along)
        {
            Vector3 d = p - r.origin;
            along = Vector3.Dot(d, r.direction);
            if (along <= 0.5f || along > AimRange) return false;
            return (d - r.direction * along).magnitude <= AimWidth;
        }

        bool Blocked(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float length = d.magnitude;
            if (length < 1e-3f) return false;
            int n = Physics.RaycastNonAlloc(a, d / length, Hits, length - 1.2f, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask & ~(1 << 2), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (Player == null || !Hits[i].collider.transform.IsChildOf(Player)) return true;
            return false;
        }

        /// <summary>A shot fired at engine point <paramref name="at"/>: the drivers within <see cref="CloseRadius"/> react (call before the
        /// traffic's alarm, which sends the farther ones off). Returns how many reacted.</summary>
        public int Gunfire(Vector3 at)
        {
            if (Street == null) return 0;
            near.Clear();
            Street.Near(at, CloseRadius, near);
            int n = 0;
            foreach (var c in near)
            {
                if (string.IsNullOrEmpty(c.Model) || Of(c.Id) != null || IsFloored(c.Id)) continue;
                if (React(c, Force != Reaction.None ? Force : Choose(c.Id), "gunfire") != Reaction.None) n++;
            }
            return n;
        }

        /// <summary>The player's car <paramref name="mine"/> hit something at <paramref name="deltaV"/> m/s: if it was a traffic car and hard,
        /// its driver honks and gets out angry or drives off.</summary>
        public Reaction Rammed(PlayerCar mine, double deltaV)
        {
            if (Street == null || mine == null || mine.Model == null || deltaV < RamDeltaV) return Reaction.None;
            near.Clear();
            Street.Near(mine.Model.position, RamReach, near);
            CarJack.TrafficCar best = default;
            float nearest = float.MaxValue;
            bool found = false;
            foreach (var c in near)
            {
                if (string.IsNullOrEmpty(c.Model) || Of(c.Id) != null) continue;
                float d = Vector3.Distance(c.Position, mine.Model.position);
                if (d < nearest) { nearest = d; best = c; found = true; }
            }
            if (!found) return Reaction.None;
            return React(best, ForceRam != Reaction.None ? ForceRam : ChooseRam(best.Id), "rammed");
        }

        /// <summary>The driver of <paramref name="c"/> reacts with <paramref name="what"/>.</summary>
        public Reaction React(CarJack.TrafficCar c, Reaction what, string cause)
        {
            if (what == Reaction.None || Of(c.Id) != null) return Reaction.None;
            bool aimed = cause == "aimed at";
            if ((what == Reaction.HandsUp || what == Reaction.BailOut || what == Reaction.Angry) && Active >= MaxActive)
                what = what == Reaction.Angry ? Reaction.DriveOff : Reaction.FloorIt;
            if (what == Reaction.FloorIt || what == Reaction.DriveOff)
            {
                bool floor = what == Reaction.FloorIt;
                if (!Street.Flee(c.Id, floor ? FleeSeconds : DriveOffSeconds, floor)) return Reaction.None;
                Floor(c.Id, floor ? FleeSeconds : DriveOffSeconds);
                Honk(c.Position, what == Reaction.DriveOff ? 1 : 0);
                if (floor) Floored++; else DroveOff++;
                Reacted++;
                var shown = new Driver { Id = c.Id, Reaction = what, Stage = Stage.Gone, Cause = cause };
                Last = shown;
                if (aimed) Street.Report(Menacing, c.Position, VictimId(c.Id), null);
                else if (what == Reaction.DriveOff) Street.Report(Vandalism, c.Position, VictimId(c.Id), null);
                Debug.Log(FormattableString.Invariant($"[drivers] {c.Id} ({c.Model}) {cause}: {(floor ? "floors it" : "honks and drives off")}"));
                Reacting?.Invoke(shown);
                return what;
            }
            if (!Street.Take(c.Id, out var taken)) return Reaction.None;
            var car = PlayerCar.Spawn(taken.Model, taken.Position + Vector3.up * 0.1f, taken.Rotation, null, string.IsNullOrEmpty(taken.Paint) ? PlayerCar.DefaultPaint : taken.Paint);
            car.AcceptInput = false;
            car.Parked = true; // brakes to a stop
            car.Running = true;
            if (car.Rig?.Body != null && taken.Speed > 0.05f) car.Rig.Body.linearVelocity = taken.Rotation * Vector3.forward * taken.Speed;
            var d = new Driver { Id = c.Id, Reaction = what, Stage = Stage.Seated, Car = car, Since = Time.time, AimedAt = aimed ? Time.time : -1f, Cause = cause };
            Seat(d);
            Drivers.Add(d);
            Reacted++;
            Last = d;
            if (what == Reaction.HandsUp) HandsUpCount++;
            else if (what == Reaction.BailOut) Bailed++;
            else if (what == Reaction.Angry) { Angered++; Honk(taken.Position, 2); }
            if (aimed) { Street.Report(Menacing, taken.Position, VictimId(c.Id), car); d.Reported = true; }
            else if (what == Reaction.Angry) { Street.Report(Vandalism, taken.Position, VictimId(c.Id), car); d.Reported = true; }
            Debug.Log(FormattableString.Invariant($"[drivers] {c.Id} ({taken.Model}) {cause} at {taken.Speed:0.0} m/s: {what}{(d.Body == null ? " (no driver body)" : "")}"));
            Reacting?.Invoke(d);
            return what;
        }

        // ---------------------------------------------------------------- the drivers

        void Seat(Driver d)
        {
            d.Body = Street.Driver(out d.Who);
            if (d.Body == null) return;
            string model = d.Car.Data.Id;
            d.Seat = VehicleClips.Get(VehicleClips.Take(model, "idle"));
            d.Out = VehicleClips.Get(VehicleClips.Take(model, "exit_d"));
            d.Anim = d.Body.GetComponentInChildren<Animator>();
            d.Pose = d.Anim != null && d.Anim.isHuman ? new VehiclePose(d.Anim, d.Body.transform) : null;
            if (d.Seat == null || d.Out == null || d.Pose == null || !d.Pose.Has(d.Seat) || !d.Pose.Has(d.Out))
            {
                Debug.LogWarning($"[drivers] no driver takes for {model} ({d.Pose?.Problem ?? "no humanoid"}): the car is empty");
                Destroy(d.Body);
                d.Body = null;
                return;
            }
            d.Anim.applyRootMotion = false;
            d.Anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            d.Body.transform.SetParent(d.Car.Model, false);
            d.ArmL = LimbIK.LeftArm(d.Anim);
            d.ArmR = LimbIK.RightArm(d.Anim);
            var seat = CarEntryData.Car(model)?.Seat("driver");
            if (seat?.anchors?.roofEdge != null && seat.anchors.roofEdge.Length == 3) d.Roof = CarFrame.Point(seat.anchors.roofEdge).y;
            float stand = d.Out.EventTime("stand", d.Out.duration * 0.6f);
            d.Release = Mathf.Lerp(stand, d.Out.duration, 0.5f);
            BindDoor(d);
            PoseClip(d, d.Seat, 0f);
        }

        void BindDoor(Driver d)
        {
            var clip = d.Out;
            var data = CarEntryData.Car(d.Car.Data.Id);
            var info = data?.Door(clip.doorId) ?? data?.DoorByNode(clip.doorNode);
            string node = !string.IsNullOrEmpty(clip.doorNode) ? clip.doorNode : info?.node;
            if (string.IsNullOrEmpty(node)) return;
            d.Door = CarEntry.FindDeep(d.Car.Model, node);
            if (d.Door == null) return;
            var prefab = CarCatalog.Model(d.Car.Data.Id);
            var closed = prefab != null ? CarEntry.FindDeep(prefab.transform, node) : null;
            d.DoorClosed = closed != null ? closed.localRotation : d.Door.localRotation;
            d.DoorOpen = info != null ? info.openAngle : clip.openAngle;
        }

        void DoorTo(Driver d, float f)
        {
            if (d.Door == null) return;
            d.Door.localRotation = CarFrame.Door(d.DoorClosed, d.DoorOpen, Mathf.Clamp01(f));
        }

        void Run(float dt)
        {
            scratch.Clear();
            scratch.AddRange(Drivers);
            foreach (var d in scratch) Step(d, dt);
            Drivers.RemoveAll(d => d.Stage == Stage.Gone && d.Body == null);
            Prune();
            Tidy();
        }

        float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        // the player's distance from the driver's door (m); infinite with no door data
        float ToDoor(Driver d)
        {
            if (Player == null || d.Car == null || d.Car.Model == null) return float.MaxValue;
            var seat = CarEntryData.Car(d.Car.Data.Id)?.Seat("driver");
            return seat?.entry != null ? Flat(Player.position, d.Car.Model.TransformPoint(CarFrame.Point(seat.entry))) : float.MaxValue;
        }

        void Step(Driver d, float dt)
        {
            if (d.Stage == Stage.Gone) return;
            if (d.Car == null || d.Car.Model == null) { Leave(d, toCrowd: true); return; }
            float speed = d.Car.Rig?.Body != null ? d.Car.Rig.Body.linearVelocity.magnitude : 0f;
            bool onFoot = OnFoot == null || OnFoot();
            float toPlayer = Player != null ? Flat(Player.position, d.Car.Model.position) : float.MaxValue;
            switch (d.Stage)
            {
                case Stage.Seated:
                    d.T += dt;
                    if (d.Reaction == Reaction.HandsUp)
                    {
                        d.HandsUp = Mathf.MoveTowards(d.HandsUp, 1f, dt / HandsIn);
                        bool close = onFoot && (toPlayer < GetOutRange || ToDoor(d) < GetOutDoorRange);
                        if (close && speed < DoorSpeed) { d.Reaction = Reaction.BailOut; StartOut(d); break; }
                        bool over = Time.time - d.AimedAt > ThreatOver && d.T > ThreatOver && toPlayer > KeepOff;
                        if (over && speed < DoorSpeed) Drive(d, flee: true);
                    }
                    else if (d.Reaction == Reaction.BailOut && speed < DoorSpeed && d.T > 0.25f) StartOut(d);
                    else if (d.Reaction == Reaction.Angry && speed < DoorSpeed && d.T > 0.8f) StartOut(d);
                    if (d.Body == null && d.Stage == Stage.Seated && d.Reaction != Reaction.HandsUp && d.T > 0.6f && speed < DoorSpeed)
                    {
                        // no body to show: the car is left in the road as he would leave it
                        LeaveCar(d);
                        d.Stage = Stage.Gone;
                    }
                    break;
                case Stage.GettingOut:
                    d.T += dt * (d.Reaction == Reaction.BailOut ? BailSpeed : 1f);
                    d.HandsUp = Mathf.MoveTowards(d.HandsUp, 0f, dt / HandsIn);
                    if (d.T >= d.Release && !d.Registered && d.Reaction != Reaction.Angry) LeaveCar(d);
                    if (d.T >= d.Out.duration)
                    {
                        if (d.Reaction == Reaction.Angry) { LeaveCar(d); d.Stage = Stage.Outside; d.T = 0f; StandOutside(d); }
                        else Leave(d, toCrowd: true);
                    }
                    break;
                case Stage.Outside:
                    d.T += dt;
                    var mine = Driving?.Invoke();
                    if (mine == d.Car) { Taken(d); break; }
                    if (d.T >= AngrySeconds || toPlayer > 40f)
                    {
                        // back in: off the list of cars the player may take first
                        if (CarEntry.Cars.Contains(d.Car)) { CarEntry.Unregister(d.Car); Left.Remove(d.Car); Forget(d.Car); d.Registered = false; }
                        d.Stage = Stage.GettingIn;
                        d.T = d.Out.duration;
                    }
                    break;
                case Stage.GettingIn:
                    if (Driving?.Invoke() == d.Car) { Taken(d); break; }
                    d.T -= dt;
                    if (d.T <= 0f) Drive(d, flee: false);
                    break;
            }
        }

        /// <summary>The driver's door opens and he gets out (the take's own door curve).</summary>
        void StartOut(Driver d)
        {
            if (d.Body == null) return;
            d.Stage = Stage.GettingOut;
            d.T = 0f;
            d.Car.Parked = true;
        }

        void StandOutside(Driver d)
        {
            if (d.Body == null) return;
            // where the take left him, in the street (still a child of the car: he stands by its door)
            d.Pose.Release();
        }

        /// <summary>The car stays in the road with the engine running, an ordinary player car from here.</summary>
        void LeaveCar(Driver d)
        {
            if (d.Registered || d.Car == null) return;
            DoorTo(d, 0f);
            d.Car.Parked = true;
            d.Car.Running = true;
            d.Car.AcceptInput = false;
            CarEntry.Register(d.Car);
            d.Registered = true;
            if (!Left.Contains(d.Car)) Left.Add(d.Car);
            leftAt[d.Car] = Time.time;
            leftWhere[d.Car] = d.Car.Model.position;
        }

        /// <summary>The player took the car while its driver stood outside: a carjack, and the driver runs.</summary>
        void Taken(Driver d)
        {
            Street.Report(CarjackKind, d.Car.Model.position, VictimId(d.Id), d.Car);
            Left.Remove(d.Car); Forget(d.Car);
            Leave(d, toCrowd: true);
        }

        /// <summary>The driver at the wheel again: the car back in the traffic (fleeing or not), the player car gone.</summary>
        void Drive(Driver d, bool flee)
        {
            if (!Street.Return(d.Id, d.Car))
            {
                // no lane for it: he gets out and goes instead
                if (d.Stage == Stage.Seated && d.Body != null) { d.Reaction = Reaction.BailOut; StartOut(d); }
                else Leave(d, toCrowd: true);
                return;
            }
            Returned++;
            if (flee) Street.Flee(d.Id, FleeSeconds, true);
            Floor(d.Id, flee ? FleeSeconds : DriveOffSeconds);
            if (CarEntry.Cars.Contains(d.Car)) CarEntry.Unregister(d.Car);
            Left.Remove(d.Car); Forget(d.Car);
            if (d.Body != null) Destroy(d.Body);
            d.Body = null;
            DestroyCar(d.Car);
            d.Car = null;
            d.Stage = Stage.Gone;
            Debug.Log($"[drivers] {d.Id} drives on{(flee ? ", fleeing" : "")}");
        }

        /// <summary>The driver goes: to the crowd as a walker who runs from the player, or simply away.</summary>
        void Leave(Driver d, bool toCrowd)
        {
            d.Stage = Stage.Gone;
            if (d.Body == null) return;
            var tf = d.Body.transform;
            tf.SetParent(null, true);
            Vector3 at = tf.position;
            at.y = Ground(at, at.y);
            float yaw = tf.eulerAngles.y;
            tf.SetPositionAndRotation(at, Quaternion.Euler(0f, yaw, 0f));
            d.Pose?.Release();
            var handed = d.Body;
            d.Body = null;
            Vector3 from = Player != null ? Player.position : at - tf.forward;
            if (toCrowd) Street.Joins(handed, d.Who, at, yaw, from);
            else Destroy(handed);
        }

        void LateUpdate()
        {
            foreach (var d in Drivers)
            {
                if (d.Body == null || d.Car == null || d.Car.Model == null) continue;
                switch (d.Stage)
                {
                    case Stage.Seated:
                        PoseClip(d, d.Seat, d.Seat.loop && d.Seat.duration > 0f ? d.T % d.Seat.duration : Mathf.Min(d.T, d.Seat.duration));
                        if (d.HandsUp > 0f) HandsUpPose(d, d.HandsUp, seated: true);
                        break;
                    case Stage.GettingOut:
                    case Stage.GettingIn:
                        float at = Mathf.Clamp(d.T, 0f, d.Out.duration);
                        PoseClip(d, d.Out, at);
                        DoorTo(d, d.Out.Float(d.Out.door, at));
                        if (d.HandsUp > 0f) HandsUpPose(d, d.HandsUp, seated: true);
                        break;
                    case Stage.Outside:
                        Face(d);
                        AngryPose(d, Mathf.Clamp01(d.T / 0.35f) * Mathf.Clamp01((AngrySeconds - d.T) / 0.35f));
                        break;
                }
            }
        }

        void PoseClip(Driver d, VehicleClip clip, float at)
        {
            clip.Root(at, out Vector3 js, out float yaw);
            d.Body.transform.localPosition = CarFrame.Point(js);
            d.Body.transform.localRotation = Quaternion.Euler(0f, CarFrame.Yaw(yaw), 0f);
            d.Pose.Apply(clip, at, null, 0f, 1f, 1f);
        }

        /// <summary>Standing by his door, turned to the player.</summary>
        void Face(Driver d)
        {
            if (Player == null) return;
            var tf = d.Body.transform;
            Vector3 to = Player.position - tf.position;
            to.y = 0f;
            if (to.sqrMagnitude < 0.01f) return;
            Quaternion want = Quaternion.LookRotation(to.normalized, Vector3.up);
            tf.rotation = Quaternion.RotateTowards(Quaternion.Euler(0f, tf.eulerAngles.y, 0f), want, 240f * Time.deltaTime);
        }

        /// <summary>Both hands up by the head, palms out, elbows bent out to the sides (lower in a seat, under the roof).</summary>
        static void HandsUpPose(Driver d, float w, bool seated)
        {
            if (d.ArmL == null || d.ArmR == null || d.Anim == null) return;
            float e = w * w * (3f - 2f * w);
            // the frame from the shoulders themselves: the body root's own axes need not be the way the clip turns the hips
            // (the first smoke showed one hand reaching across to the mirror and the other lost by the pillar)
            Vector3 l = d.ArmL.Upper.position, r = d.ArmR.Upper.position;
            Vector3 up = d.Car != null && d.Car.Model != null && seated ? d.Car.Model.up : Vector3.up;
            Vector3 right = Vector3.ProjectOnPlane(r - l, up);
            if (right.sqrMagnitude < 1e-4f) right = d.Body.transform.right;
            right.Normalize();
            Vector3 fwd = Vector3.Cross(right, up);
            // palms by the ears, elbows out; in a seat the hands stay inside the car: over the shoulders (not out past the door,
            // the MINIMAL smoke put one through the pillar at 0.16 m out), lower (under the roof) and in front of the face
            // 2026-12-18: in a low car (the Vireo's roof is 0.8 m over the seat) a fixed lift put the fingers through the roof on LOW:
            // the lift is what the cabin leaves over his shoulders (SeatedLift)
            float lift = seated ? SeatedLift(ShoulderHeight(d, l, r), d.Roof) : 0.42f;
            float ahead = seated ? 0.18f : 0.08f, wide = seated ? 0.02f : 0.2f, elbow = seated ? 0.26f : 0.4f;
            d.ArmL.Solve(l + up * lift + fwd * ahead - right * wide, e, l - right * elbow - up * 0.05f + fwd * 0.15f);
            d.ArmR.Solve(r + up * lift + fwd * ahead + right * wide, e, r + right * elbow - up * 0.05f + fwd * 0.15f);
        }

        /// <summary>A seated driver's raised wrists go at most this high over his shoulders (m), at least this (still hands up), and the
        /// hand above the wrist (fingers up) keeps this much under the roof edge (m).</summary>
        public const float SeatedLiftMax = 0.26f, SeatedLiftMin = 0.05f, HandOverWrist = 0.17f;

        /// <summary>How high over his shoulders (<paramref name="shoulder"/>, car frame) a seated driver raises his wrists under a roof edge
        /// at <paramref name="roof"/> (car frame; NaN: no roof known, the full lift).</summary>
        public static float SeatedLift(float shoulder, float roof)
        {
            if (float.IsNaN(roof) || float.IsNaN(shoulder)) return SeatedLiftMax;
            return Mathf.Clamp(roof - HandOverWrist - shoulder, SeatedLiftMin, SeatedLiftMax);
        }

        /// <summary>The shoulders' height in the car's frame (NaN without a car).</summary>
        static float ShoulderHeight(Driver d, Vector3 l, Vector3 r)
        {
            if (d.Car == null || d.Car.Model == null) return float.NaN;
            return d.Car.Model.InverseTransformPoint((l + r) * 0.5f).y;
        }

        /// <summary>The right fist raised at the player and shaken.</summary>
        void AngryPose(Driver d, float w)
        {
            if (d.ArmR == null || w <= 0f) return;
            var root = d.Body.transform;
            Vector3 s = d.ArmR.Upper.position;
            float shake = Mathf.Sin(d.T * Mathf.PI * 2f * 4.5f) * 0.07f;
            Vector3 fist = s + Vector3.up * (0.32f + shake) + root.forward * 0.3f - root.right * 0.02f;
            d.ArmR.Solve(fist, w, s + root.right * 0.3f - Vector3.up * 0.1f + root.forward * 0.1f);
        }

        // ---------------------------------------------------------------- the left cars and the horn

        /// <summary>Past <see cref="MaxLeft"/> left cars the oldest one nobody uses, out of the way, goes.</summary>
        void Tidy()
        {
            for (int i = Left.Count - 1; i >= 0; i--)
                if (Left[i] == null || Left[i].Model == null) { Forget(Left[i]); Left.RemoveAt(i); }
            FollowOrigin();
            var mine = Driving?.Invoke();
            // one he drove is his now, like any car he leaves: no longer ours to tow; one he only sat in stays ours, its clock running
            // from when he gets out again
            if (mine != null && Left.Contains(mine))
            {
                // measured from where he sat down, so a car a blast or a ram moved before he got in is not counted as driven
                if (mine != seatedIn) leftWhere[mine] = mine.Model.position;
                if (leftWhere.TryGetValue(mine, out var was) && Flat(mine.Model.position, was) >= HisAfterMetres) { Left.Remove(mine); Forget(mine); }
                else leftAt[mine] = Time.time;
            }
            seatedIn = mine;
            for (int i = 0; i < Left.Count; i++)
            {
                var c = Left[i];
                if (c == mine) continue;
                if (!leftAt.TryGetValue(c, out float since) || Time.time - since < TowSeconds || Player == null) continue;
                float off = Flat(c.Model.position, Player.position);
                if (off < TowNear || off < TowFar && InView(c.Model.position)) continue;
                Tow(c);
                i--;
            }
            if (Left.Count <= MaxLeft) return;
            for (int i = 0; i < Left.Count && Left.Count > MaxLeft; i++)
            {
                var c = Left[i];
                if (c == mine || Player != null && Flat(c.Model.position, Player.position) < 60f) continue;
                Left.RemoveAt(i);
                Forget(c);
                CarEntry.Unregister(c);
                DestroyCar(c);
                i--;
            }
        }

        readonly Dictionary<PlayerCar, float> leftAt = new Dictionary<PlayerCar, float>();
        /// <summary>Where each left car stood when its driver left it (engine frame).</summary>
        readonly Dictionary<PlayerCar, Vector3> leftWhere = new Dictionary<PlayerCar, Vector3>();

        readonly List<PlayerCar> leftKeys = new List<PlayerCar>();
        OpenCity.City.FloatingOrigin shiftSource;
        /// <summary>The car he sat in last frame (null on foot): a left car's spot is taken again the frame he sits down in it.</summary>
        PlayerCar seatedIn;

        void Forget(PlayerCar c)
        {
            if (ReferenceEquals(c, null)) return;
            leftAt.Remove(c);
            leftWhere.Remove(c);
        }

        /// <summary>Keeps the left spots in step with the floating origin (a shift moves the cars, not the spots).</summary>
        void FollowOrigin()
        {
            var o = OpenCity.City.FloatingOrigin.Active;
            if (o == shiftSource) return;
            if (shiftSource != null) shiftSource.Shifted -= Shift;
            shiftSource = o;
            if (o != null) o.Shifted += Shift;
        }

        void Shift(Vector3 offset)
        {
            leftKeys.Clear();
            leftKeys.AddRange(leftWhere.Keys);
            foreach (var c in leftKeys) leftWhere[c] += offset;
        }

        /// <summary>A left car goes (towed off the street).</summary>
        public void Tow(PlayerCar c)
        {
            if (c == null) return;
            Left.Remove(c);
            Forget(c);
            if (CarEntry.Cars.Contains(c)) CarEntry.Unregister(c);
            DestroyCar(c);
            Towed++;
        }

        /// <summary>Every left car nobody drives now goes (the smoke, before a leg that needs the street clear).</summary>
        public int TowAll()
        {
            var mine = Driving?.Invoke();
            int n = 0;
            for (int i = Left.Count - 1; i >= 0; i--) if (Left[i] != null && Left[i] != mine) { Tow(Left[i]); n++; }
            return n;
        }

        static bool InView(Vector3 at)
        {
            var cam = Camera.main;
            if (cam == null) return false;
            Vector3 v = cam.WorldToViewportPoint(at + Vector3.up * 0.8f);
            return v.z > 0f && v.x > -0.1f && v.x < 1.1f && v.y > -0.1f && v.y < 1.1f;
        }

        static void DestroyCar(PlayerCar car)
        {
            if (car == null) return;
            if (car.Model != null) Destroy(car.Model.gameObject);
            Destroy(car.gameObject);
        }

        /// <summary>A honk (or two) from a car at <paramref name="at"/>; 0: none.</summary>
        void Honk(Vector3 at, int times)
        {
            if (times <= 0) return;
            Honks += times;
            if (horn == null)
            {
                var go = new GameObject("Driver horn");
                go.transform.SetParent(transform, false);
                horn = OpenCity.Audio.AudioMix.Route(go.AddComponent<AudioSource>(), GameSystems.Soundscape.MixBus.Vehicles);
                horn.playOnAwake = false;
                horn.spatialBlend = 1f;
                horn.rolloffMode = AudioRolloffMode.Linear;
                horn.minDistance = 5f;
                horn.maxDistance = 90f;
                horn.dopplerLevel = 0f;
                horn.volume = 0.8f;
            }
            if (hornClip == null) hornClip = HornClip();
            horn.transform.position = at + Vector3.up;
            horn.clip = hornClip;
            for (int i = 0; i < times; i++) horn.PlayOneShot(hornClip);
        }

        /// <summary>A car horn (two detuned square-ish tones at 415 and 520 Hz), two short blasts: synthesised, no file.</summary>
        static AudioClip HornClip()
        {
            const int rate = 24000;
            int n = (int)(rate * 0.78);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate;
                bool on = t < 0.26 || t > 0.36 && t < 0.74;
                if (!on) continue;
                double local = t < 0.3 ? t : t - 0.36, end = t < 0.3 ? 0.26 : 0.38;
                double env = Math.Min(1, Math.Min(local / 0.012, (end - local) / 0.02));
                double a = Math.Tanh(3 * Math.Sin(2 * Math.PI * 415 * t)), b = Math.Tanh(3 * Math.Sin(2 * Math.PI * 520 * t));
                data[i] = (float)((a + b) * 0.22 * Math.Max(0, env));
            }
            var clip = AudioClip.Create("driver-horn", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        static float Ground(Vector3 at, float fallback)
        {
            int mask = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask & ~(1 << 2);
            return Physics.Raycast(at + Vector3.up * 1f, Vector3.down, out RaycastHit hit, 2.5f, mask, QueryTriggerInteraction.Ignore) ? hit.point.y : fallback;
        }

        void OnDestroy()
        {
            if (shiftSource != null) shiftSource.Shifted -= Shift;
            foreach (var d in Drivers) if (d.Body != null) Destroy(d.Body);
        }
    }
}
