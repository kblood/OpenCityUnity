using System;
using System.Collections.Generic;
using GameSystems.Smashables;
using GameSystems.Vehicles;
using GameSystems.Vehicles.Unity;
using OpenCity.CityData;
using OpenCity.Look;
using OpenCity.Tiers;
using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// Lane smash-props (BACKLOG 85): street furniture a car knocks down. A tile's lamps, hydrants, bins and benches stay in its one
    /// batched "street furniture" mesh until a car hits one; then the tile's furniture is built again without it (the lamp's light
    /// and pools go off with it) and a pooled physics piece takes its place: a lamp snaps at the base and falls, a hydrant pops off
    /// and the water sprays for 20-30 s, a bin tumbles and spills, a bench is knocked over. Signal poles (and bollards) never
    /// break: they stop the car, which takes the crash damage the car-damage kit gives any wall.
    /// <para>The rules (speeds, the car's cost, the launch, the debris caps and the reset) are GameSystems smashables; this is the
    /// Unity side. Cheap on every tier: nothing runs per prop until a car or the walking player comes near. Props within the tier's
    /// arm distance of a moving player car, or <see cref="WalkMetres"/> of the player on foot, get a pooled static collider on the Ignore Raycast layer (so the wheels, the cameras and the walkers'
    /// rays never meet it); a car that will reach a breakable one at its knock speed this frame has it taken away again before the
    /// physics step (an analytic swept test of the car's box), and the prop breaks as the car arrives. A slower car meets the
    /// collider and stops. The loose pieces ignore the player cars (they never push a car or lift its wheels) and go to rest when
    /// they settle; the tier caps how many move at once and how many exist. A broken prop comes back once it is far away and out
    /// of sight for a while, and with its tile when the tile streams in again.</para>
    /// </summary>
    [DefaultExecutionOrder(-210)] // before PlayerCar (-200), which steps the physics
    public sealed partial class StreetSmash : MonoBehaviour
    {
        /// <summary>The Unity layer of the props' colliders and the loose pieces: Ignore Raycast, which every ray mask leaves out.</summary>
        public const int PropLayer = 2;
        /// <summary>How often the colliders round the cars are placed again (s).</summary>
        public const float ArmEvery = 0.2f;
        /// <summary>How often the broken props are checked for their reset (s).</summary>
        public const float ResetEvery = 0.5f;
        /// <summary>A car slower than this arms nothing (it cannot hurt a prop, and a parked car never has a collider put into it).</summary>
        public const float ArmSpeed = 0.7f;
        /// <summary>Below this (m/s) a car arms nothing as it goes (it only keeps what is armed round it).</summary>
        public const float CreepMps = 0.05f;

        public static StreetSmash Active { get; private set; }

        /// <summary>The city look whose tiles bring their props (null: only props added by hand).</summary>
        public CityLook Look;
        /// <summary>The camera the reset hides from (null: Camera.main).</summary>
        public Func<Camera> View;

        public enum PropState { Intact, Pending, Broken }

        /// <summary>One street prop: where it stands, what it is, and its state.</summary>
        public sealed class Prop
        {
            public SmashKind Kind;
            public PropState State;
            /// <summary>A stable id (the tile and row), for the launch's side and the jet's length.</summary>
            public string Id;
            /// <summary>The engine position of its foot (kept up to date over origin shifts).</summary>
            public Vector3 World;
            /// <summary>The long axis (a bench's), engine frame, level.</summary>
            public Vector3 Axis = Vector3.right;
            /// <summary>Which way it faces (a lamp's arm), engine frame, level.</summary>
            public Vector3 Facing = Vector3.forward;
            /// <summary>A lamp's height to its arm and its arm's reach (m).</summary>
            public float Height, Arm;
            public Light Light;
            /// <summary>What shows it when it is not in a tile's batched mesh (props added by hand).</summary>
            public GameObject View;
            public float BrokeAt, PendingUntil, Unseen;
            public int Piece = -1, Jet = -1;
            internal Group Group;
            internal int LampRow = -1, PropRow = -1;
            internal Vector3 Local;
            internal Collider Armed;
        }

        internal sealed class Group
        {
            public Transform Frame;
            public Vector3 FramePosition;
            public CityLook.AdoptedTile Tile;
            public MeshRenderer Furniture, Pools;
            public GameObject FurnitureBroken, PoolsBroken;
            /// <summary>The meshes of the rebuilt furniture and pools (destroyed with them, or when the tile unloads).</summary>
            public Mesh FurnitureMesh, PoolsMesh;
            public readonly List<Prop> Props = new List<Prop>();
            public readonly HashSet<int> LampsOut = new HashSet<int>(), PropsOut = new HashSet<int>();
            public float MinX, MinZ, MaxX, MaxZ;
            public bool Dirty, Manual, Placed;
            public int Broken;
        }

        readonly List<Group> groups = new List<Group>();
        readonly List<Prop> pending = new List<Prop>();
        readonly Dictionary<CityLook.AdoptedTile, Group> byTile = new Dictionary<CityLook.AdoptedTile, Group>();
        Group manual;
        SmashTier tier;
        string tierName;
        float armClock, resetClock;
        readonly Plane[] planes = new Plane[6];
        bool planesValid;
        CityLook subscribed;

        // ---- counters (tests, the play-session leg) ----
        public int Smashed { get; private set; }
        public int Resets { get; private set; }
        public int JetsStarted { get; private set; }
        public int SpillBursts { get; private set; }
        public int ArmedNow { get; private set; }
        public int PropCount { get; private set; }
        public SmashTier Tier => tier;
        /// <summary>The cost of this component's Update and LateUpdate (ms): the worst frame and the sum, over <see cref="Frames"/> frames.</summary>
        public double WorstMs { get; private set; }
        public double TotalMs { get; private set; }
        public int Frames { get; private set; }
        readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
        double frameMs;

        void Measure(bool late)
        {
            watch.Stop();
            double ms = watch.Elapsed.TotalMilliseconds;
            watch.Reset();
            if (!late) { frameMs = ms; return; }
            frameMs += ms;
            Frames++;
            TotalMs += frameMs;
            if (frameMs > WorstMs) WorstMs = frameMs;
        }
        /// <summary>A prop broke: the prop, the car and the car's approach speed (m/s).</summary>
        public event Action<Prop, PlayerCar, double> Broke;

        void Awake()
        {
            Active = this;
            ApplyTier();
        }

        void OnDestroy()
        {
            if (Active == this) Active = null;
            if (subscribed != null) subscribed.TileAdopted -= OnTileAdopted;
            foreach (var g in groups) RestoreGroupMeshes(g);
            DestroyVisuals();
        }

        void Start() => Attach(Look);

        /// <summary>Takes the props of <paramref name="look"/>'s tiles, those in now and those that stream in.</summary>
        public void Attach(CityLook look)
        {
            if (look == null || subscribed == look) return;
            if (subscribed != null) subscribed.TileAdopted -= OnTileAdopted;
            Look = look;
            subscribed = look;
            look.TileAdopted += OnTileAdopted;
            foreach (var tile in look.Adopted) OnTileAdopted(tile);
        }

        void ApplyTier()
        {
            tierName = QualityTiers.Current;
            var next = SmashTier.Of(tierName);
            if (tier == next) return;
            tier = next;
            ResizePieces();
            ResizeJets();
        }

        // ---- the props ----

        /// <summary>Takes a tile's lamps, signal poles and props (the look raises it for each tile; the catalogue test calls it).</summary>
        public void OnTileAdopted(CityLook.AdoptedTile tile)
        {
            if (tile == null || tile.Holder == null || tile.Furniture == null || byTile.ContainsKey(tile)) return;
            var g = new Group { Frame = tile.Holder, Tile = tile };
            var streets = tile.Holder.Find("streets");
            if (streets != null)
            {
                var f = streets.Find("street furniture");
                var p = streets.Find("lamp pools");
                if (f != null) g.Furniture = f.GetComponent<MeshRenderer>();
                if (p != null) g.Pools = p.GetComponent<MeshRenderer>();
            }
            var stub = tile.Furniture;
            float curb = stub.curb;
            // without the batched mesh to rebuild, nothing can break; the poles still stop cars
            bool breakable = g.Furniture != null;
            string key = tile.Root != null ? tile.Root.key : tile.X0 + "," + tile.Z0;
            var lamps = new Rows(stub.lamps, stub.fields.lamps);
            int lx = lamps.Field("x"), lz = lamps.Field("z"), lb = lamps.Field("bulbX");
            for (int i = 0; breakable && i < lamps.Count; i++)
            {
                var foot = new Vector3(lamps[i, lx], curb, lamps[i, lz]);
                var bulb = new Vector3(lamps[i, lb], lamps[i, lb + 1], lamps[i, lb + 2]);
                var arm = KitMesh.Mirror(new Vector3(bulb.x - foot.x, 0f, bulb.z - foot.z));
                var prop = new Prop
                {
                    Kind = SmashKind.Lamp, Id = key + ":lamp" + i, LampRow = i, Local = KitMesh.Mirror(foot),
                    Height = bulb.y - curb, Arm = arm.magnitude,
                    Light = tile.Lamps != null && i < tile.Lamps.Count ? tile.Lamps[i] : null,
                };
                prop.Facing = Level(tile.Holder.TransformDirection(arm), Vector3.forward);
                Add(g, prop);
            }
            var poles = new Rows(stub.poles, stub.fields.poles);
            int px = poles.Field("x"), pz = poles.Field("z"), pdx = poles.Field("dx"), pdz = poles.Field("dz");
            for (int i = 0; i < poles.Count; i++)
            {
                var prop = new Prop
                {
                    Kind = SmashKind.SignalPole, Id = key + ":pole" + i, Local = KitMesh.Mirror(new Vector3(poles[i, px], curb, poles[i, pz])),
                    Height = 6.2f,
                };
                prop.Facing = Level(tile.Holder.TransformDirection(KitMesh.Mirror(new Vector3(poles[i, pdx], 0f, poles[i, pdz]))), Vector3.forward);
                Add(g, prop);
            }
            var props = new Rows(stub.props, stub.fields.props);
            int pk = props.Field("kind"), ppx = props.Field("x"), ppz = props.Field("z"), pyaw = props.Field("yaw");
            for (int i = 0; breakable && i < props.Count; i++)
            {
                if (!KindOf((int)props[i, pk], key, props[i, ppx], props[i, ppz], out var kind) || kind == SmashKind.Lamp) continue; // lamps come from the lamp rows
                float yaw = props[i, pyaw];
                var prop = new Prop
                {
                    Kind = kind, Id = key + ":" + SmashKinds.Name(kind) + i, PropRow = i,
                    Local = KitMesh.Mirror(new Vector3(props[i, ppx], curb, props[i, ppz])),
                };
                prop.Axis = Level(tile.Holder.TransformDirection(KitMesh.Mirror(KitMesh.Rotate(Vector3.right, yaw, 0f))), Vector3.right);
                prop.Facing = Level(tile.Holder.TransformDirection(KitMesh.Mirror(KitMesh.Rotate(Vector3.forward, yaw, 0f))), Vector3.forward);
                Add(g, prop);
            }
            if (g.Props.Count == 0) return;
            groups.Add(g);
            byTile[tile] = g;
            Place(g);
        }

        /// <summary>What a stub prop breaks as, by the catalogue (WorldObjects). An unknown one is an error in the log, by its code and
        /// place, and has no body; the rest of the tile goes on.</summary>
        static bool KindOf(int code, string tile, float x, float z, out SmashKind kind)
        {
            kind = default;
            try
            {
                var row = WorldObjects.OfStubProp(code, FormattableString.Invariant($"tile {tile} ({x:0.0}, {z:0.0})"));
                if (SmashKinds.TryParse(row.Smash, out kind)) return true;
                Debug.LogError($"[smash] {row.Name}: '{row.Smash}' is not a SmashKind");
            }
            catch (KeyNotFoundException e) { Debug.LogError("[smash] " + e.Message); }
            return false;
        }

        static Vector3 Level(Vector3 v, Vector3 fallback)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-8f ? v.normalized : fallback;
        }

        void Add(Group g, Prop prop)
        {
            prop.Group = g;
            g.Props.Add(prop);
            PropCount++;
        }

        /// <summary>
        /// A prop by hand (tests, a scene without the city look): <paramref name="kind"/> standing at <paramref name="foot"/>, facing
        /// <paramref name="yawDegrees"/> (its long axis across that), shown by <paramref name="view"/>, which hides while it is
        /// broken; a lamp's <paramref name="light"/> goes off with it.
        /// </summary>
        public Prop AddProp(SmashKind kind, Vector3 foot, float yawDegrees = 0f, GameObject view = null, Light light = null, float height = 0f, float arm = 1.6f)
        {
            if (manual == null)
            {
                manual = new Group { Frame = transform, Manual = true };
                groups.Add(manual);
            }
            var turn = Quaternion.Euler(0f, yawDegrees, 0f);
            var prop = new Prop
            {
                Kind = kind, Id = "manual:" + SmashKinds.Name(kind) + manual.Props.Count, Local = transform.InverseTransformPoint(foot),
                Facing = turn * Vector3.forward, Axis = turn * Vector3.right, View = view, Light = light,
                Height = height > 0f ? height : (float)SmashKinds.Of(kind).Height, Arm = kind == SmashKind.Lamp ? arm : 0f,
            };
            Add(manual, prop);
            manual.Placed = false;
            Place(manual);
            return prop;
        }

        /// <summary>Every prop in play (loaded tiles and those added by hand).</summary>
        public IEnumerable<Prop> Props
        {
            get
            {
                foreach (var g in groups)
                {
                    if (g.Frame == null) continue;
                    Place(g);
                    foreach (var p in g.Props) yield return p;
                }
            }
        }

        /// <summary>Where <paramref name="p"/> stands now (its tile's frame moves with an origin shift).</summary>
        public Vector3 WorldOf(Prop p)
        {
            if (p?.Group != null && p.Group.Frame != null) Place(p.Group);
            return p != null ? p.World : Vector3.zero;
        }

        /// <summary>The nearest prop of <paramref name="kind"/> to <paramref name="at"/> within <paramref name="radius"/> m (level), or null.</summary>
        public Prop Nearest(SmashKind kind, Vector3 at, float radius, PropState state = PropState.Intact)
        {
            Prop best = null;
            float bestD = radius * radius;
            foreach (var g in groups)
            {
                if (g.Frame == null) continue;
                Place(g);
                foreach (var p in g.Props)
                {
                    if (p.Kind != kind || p.State != state) continue;
                    float dx = p.World.x - at.x, dz = p.World.z - at.z, d = dx * dx + dz * dz;
                    if (d < bestD) { bestD = d; best = p; }
                }
            }
            return best;
        }

        /// <summary>The props' engine positions again when their frame moved (an origin shift), and the group's bounds.</summary>
        static void Place(Group g)
        {
            var at = g.Frame.position;
            if (g.Placed && at == g.FramePosition) return;
            g.Placed = true;
            g.FramePosition = at;
            g.MinX = g.MinZ = float.MaxValue;
            g.MaxX = g.MaxZ = float.MinValue;
            foreach (var p in g.Props)
            {
                p.World = g.Frame.TransformPoint(p.Local);
                g.MinX = Mathf.Min(g.MinX, p.World.x); g.MaxX = Mathf.Max(g.MaxX, p.World.x);
                g.MinZ = Mathf.Min(g.MinZ, p.World.z); g.MaxZ = Mathf.Max(g.MaxZ, p.World.z);
            }
        }

        // ---- the frame ----

        void Update()
        {
            watch.Restart();
            try { Tick(); } finally { Measure(false); }
        }

        void Tick()
        {
            if (tierName != QualityTiers.Current) ApplyTier();
            PruneGroups();
            float now = Time.time;
            float dt = Mathf.Min(Time.deltaTime, PlayerCar.MaxCatchUpSeconds) + (float)PlayerCar.Step;
            CollectMovers(false);
            for (int c = 0; c < movers.Count; c++)
            {
                var m = movers[c];
                Vector3 v = m.Body.linearVelocity;
                v.y = 0f;
                // pressed against a light prop with the throttle on (stopped by its collider, or creeping): it goes over
                if (m.Throttle > 0.3f && v.magnitude < PushMps) Push(m);
                // a car still creeping arms what it closes on (the arming round arms only from ArmSpeed); breaking takes MinPayingMps
                if (v.magnitude < CreepMps) continue;
                bool paying = v.magnitude >= SmashRules.MinPayingMps;
                var box = BoxOf(m);
                var ahead = box.Swept(v.x, v.z, dt + 1.0 / 60 + SmashRules.Look, SmashRules.Pad);
                var reach = box.Swept(v.x, v.z, dt, 0.03);
                float near = v.magnitude * (dt + 0.1f) + (float)Math.Max(box.HalfLength, box.HalfWidth) + 3f;
                foreach (var g in groups)
                {
                    if (g.Frame == null) continue;
                    Place(g);
                    var at = m.Model.position;
                    if (at.x < g.MinX - near || at.x > g.MaxX + near || at.z < g.MinZ - near || at.z > g.MaxZ + near) continue;
                    foreach (var p in g.Props)
                    {
                        if (p.State == PropState.Broken) continue;
                        var spec = SmashKinds.Of(p.Kind);
                        float dx = p.World.x - at.x, dz = p.World.z - at.z;
                        if (dx * dx + dz * dz > near * near) continue;
                        if (!SweptFootprint.Touches(ahead, p.Kind, p.World.x, p.World.z, p.Axis.x, p.Axis.z)) continue;
                        double approach = paying && !spec.Solid ? SmashRules.Approach(p.World.x - box.X, p.World.z - box.Z, v.x, v.z) : 0;
                        if (spec.Solid || !paying || (p.State == PropState.Intact && !SmashRules.Breaks(p.Kind, approach)))
                        {
                            // it stops the car: a fast car can outrun the arming round, and a creeping one arms none, so arm it now
                            if (p.Armed == null && p.State == PropState.Intact && !Inside(box, p, spec)) ArmOne(p, spec);
                            continue;
                        }
                        if (p.State == PropState.Intact)
                        {
                            // it breaks as the car arrives: no collider in the way of this frame's physics
                            p.State = PropState.Pending;
                            p.PendingUntil = now + (float)SmashRules.PendingSeconds;
                            pending.Add(p);
                            Disarm(p);
                        }
                        if (SweptFootprint.Touches(reach, p.Kind, p.World.x, p.World.z, p.Axis.x, p.Axis.z))
                            Break(p, m, Math.Max(approach, spec.KnockMps), v);
                    }
                }
            }
            // the pieces lying in the road: a machine driving into one bumps it (BumpPieces, StreetSmash.Pieces)
            BumpPieces(now);
            // a pending prop the car never reached (it braked, it turned) stands again
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var p = pending[i];
                if (p.State != PropState.Pending) pending.RemoveAt(i);
                else if (now > p.PendingUntil) { p.State = PropState.Intact; pending.RemoveAt(i); }
            }

            armClock -= Time.deltaTime;
            if (armClock <= 0f) { armClock = ArmEvery; Arm(); }
            UpdatePieces(Time.deltaTime);
            UpdateJets(now);
            resetClock -= Time.deltaTime;
            if (resetClock <= 0f) { resetClock = ResetEvery; CheckResets(now, ResetEvery); }
        }

        void LateUpdate()
        {
            watch.Restart();
            try { foreach (var g in groups) if (g.Dirty) Rebuild(g); } finally { Measure(true); }
        }

        void PruneGroups()
        {
            for (int i = groups.Count - 1; i >= 0; i--)
            {
                var g = groups[i];
                if (g.Frame != null) continue;
                // the tile unloaded: its props went with it (it comes back pristine), only the pieces and jets are ours
                foreach (var p in g.Props) Release(p);
                // the rebuilt meshes are ours too (their GameObjects went with the tile)
                if (g.FurnitureMesh != null) Destroy(g.FurnitureMesh);
                if (g.PoolsMesh != null) Destroy(g.PoolsMesh);
                if (g.Tile != null) byTile.Remove(g.Tile);
                PropCount -= g.Props.Count;
                groups.RemoveAt(i);
                if (g == manual) manual = null;
            }
        }

        // ---- the machines: the player cars and the ridden bikes ----

        /// <summary>The ridden bikes (<see cref="ISmashRider"/>, registered by the bike while it is enabled); the cars are <see cref="PlayerCar.Active"/>.</summary>
        public static readonly List<ISmashRider> Riders = new List<ISmashRider>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetRiders() => Riders.Clear();

        /// <summary>Props a ridden bike broke, and the bumps machines gave pieces lying in the road.</summary>
        public int RiderSmashed { get; private set; }

        /// <summary>A machine that knocks props: a player car (<see cref="Car"/>) or a ridden bike (<see cref="Rider"/>).</summary>
        struct Mover
        {
            public PlayerCar Car;
            public ISmashRider Rider;
            public Rigidbody Body;
            public Transform Model;
            public Vector3 Size;
            public double MassKg;
            public float Throttle;
            public bool Reverse;
            public bool Valid => Body != null && Model != null;
        }

        readonly List<Mover> movers = new List<Mover>();

        static Mover MoverOf(PlayerCar car)
        {
            if (car == null || car.Rig == null || car.Rig.Body == null || car.Model == null) return default;
            return new Mover
            {
                Car = car, Body = car.Rig.Body, Model = car.Model,
                Size = car.Data != null ? car.Data.DimensionsM : new Vector3(1.9f, 1.5f, 4.5f),
                MassKg = car.Rig.Body.mass, Throttle = (float)car.Controls.Throttle, Reverse = car.Controls.Gear < 0,
            };
        }

        static bool Alive(ISmashRider r) => r != null && !(r is UnityEngine.Object o && o == null);

        /// <summary>This frame's machines: the player cars (wrecks too when <paramref name="wrecks"/>) and the bikes ridden upright.</summary>
        void CollectMovers(bool wrecks)
        {
            movers.Clear();
            var cars = PlayerCar.Active;
            for (int c = 0; c < cars.Count; c++)
            {
                var car = cars[c];
                if (car == null || (!wrecks && car.Wrecked)) continue;
                var m = MoverOf(car);
                if (m.Valid) movers.Add(m);
            }
            for (int r = 0; r < Riders.Count; r++)
            {
                var rider = Riders[r];
                if (!Alive(rider) || !rider.SmashActive) continue;
                var m = new Mover
                {
                    Rider = rider, Body = rider.SmashBody, Model = rider.SmashModel, Size = rider.SmashSize,
                    MassKg = rider.SmashMassKg, Throttle = rider.SmashThrottle,
                };
                if (m.Valid) movers.Add(m);
            }
        }

        /// <summary>The machine's footprint: its chassis box's middle (a car's model root moved by vehicle.json dynamics.chassisOffsetM
        /// z: the Tolvan's body is 0.31 m back of its root, lane car-models; a bike's root) and heading, the catalogue's size.</summary>
        static CarBox BoxOf(in Mover m)
        {
            var f = Level(m.Model.forward, Vector3.forward);
            var tuning = m.Car != null && m.Car.Data != null ? m.Car.Data.Tuning : null;
            var at = m.Model.position + f * (tuning != null ? (float)tuning.ChassisOffsetM.Z : 0f);
            return new CarBox(at.x, at.z, f.x, f.z, m.Size.x * 0.5, m.Size.z * 0.5);
        }

        /// <summary>The machine's solid colliders (the loose pieces ignore them and are kept out of them).</summary>
        static void MoverColliders(in Mover m, List<Collider> into)
        {
            into.Clear();
            if (m.Car != null) m.Car.GetComponentsInChildren(false, into);
            else if (Alive(m.Rider)) m.Rider.CollidersInto(into);
        }

        /// <summary>Below this (m/s) a car with the throttle on pushes over the light props at its nose (tail, in reverse).</summary>
        public const float PushMps = 1.6f;
        /// <summary>The heaviest prop a car pushes over from a standstill (kg): bins, benches, signs; not hydrants or lamps.</summary>
        public const double PushKg = 70;

        /// <summary>
        /// A car pushing at a light prop it touches (a bin's or a bench's collider holds a stopped car, which then never gets up to
        /// its knock speed): the prop goes over at its knock speed, the way the car is going.
        /// </summary>
        void Push(in Mover m)
        {
            var box = BoxOf(m);
            var at = m.Model.position;
            Vector3 heading = Level(m.Model.forward, Vector3.forward) * (m.Reverse ? -1f : 1f);
            float near = (float)Math.Max(box.HalfLength, box.HalfWidth) + 2f;
            foreach (var g in groups)
            {
                if (g.Frame == null) continue;
                Place(g);
                if (at.x < g.MinX - near || at.x > g.MaxX + near || at.z < g.MinZ - near || at.z > g.MaxZ + near) continue;
                foreach (var p in g.Props)
                {
                    if (p.State != PropState.Intact) continue;
                    var spec = SmashKinds.Of(p.Kind);
                    if (spec.Solid || spec.MassKg > PushKg) continue;
                    Vector3 rel = p.World - at;
                    rel.y = 0f;
                    if (rel.sqrMagnitude > near * near || Vector3.Dot(rel, heading) < box.HalfLength - 0.4) continue;
                    if (SweptFootprint.Clearance(box, p.World.x, p.World.z, p.Axis.x, p.Axis.z, spec.HalfLength, spec.Radius) > 0.1 + CornerOf(p, spec)) continue;
                    Break(p, m, spec.KnockMps, heading * (float)spec.KnockMps);
                }
            }
        }

        // ---- breaking ----

        /// <summary>Breaks <paramref name="p"/> under <paramref name="car"/> coming in at <paramref name="speed"/> (m/s).</summary>
        void Break(Prop p, in Mover m, double speed, Vector3 velocity)
        {
            var car = m.Car;
            if (p.State == PropState.Broken) return;
            var spec = SmashKinds.Of(p.Kind);
            p.State = PropState.Broken;
            p.BrokeAt = Time.time;
            p.Unseen = 0f;
            Disarm(p);
            Smashed++;
            var g = p.Group;
            g.Broken++;
            if (p.LampRow >= 0) { g.LampsOut.Add(p.LampRow); g.Dirty = true; }
            if (p.PropRow >= 0) { g.PropsOut.Add(p.PropRow); g.Dirty = true; }
            if (p.View != null) p.View.SetActive(false);
            if (p.Light != null) p.Light.gameObject.SetActive(false);

            var dir = velocity.sqrMagnitude > 1e-6f ? velocity.normalized : m.Model != null ? Level(m.Model.forward, p.Facing) : p.Facing;
            dir.y = 0f;
            dir = Level(dir, p.Facing);
            // the car pays: some of its speed, and a crumple (and a little health) where the prop met it
            var cost = SmashRules.Cost(p.Kind, speed);
            if (car != null && car.Rig != null && car.Rig.Body != null)
            {
                Slow(car.Rig.Body, cost.SpeedLossMps);
                if (cost.Crumples) car.PropImpact(LocalPoint(car, p.World + Vector3.up * 0.5f), LocalNormal(car, dir), cost.DentDeltaV, cost.Damage);
            }
            else if (m.Rider != null && m.Body != null)
            {
                // a bike pays by the masses: a bin shoves it, a lamp post throws the rider (over the bike's crash limit)
                double jolt = SmashRules.RiderJolt(p.Kind, speed, m.MassKg);
                Slow(m.Body, jolt);
                if (jolt > 0 && Alive(m.Rider)) m.Rider.SmashJolt(jolt);
                RiderSmashed++;
            }

            Launch(p, spec, spec.Behaviour == SmashBehaviour.Snap ? FallOf(p, m.Model, dir) : dir, speed);
            if (p.Kind == SmashKind.Hydrant) StartJet(p);
            if (p.Kind == SmashKind.Bin) Spill(p, dir, (float)speed);
            Broke?.Invoke(p, car, speed);
        }

        /// <summary>
        /// Where a snapped post falls: ahead and out to the side of the car it met (the side of the car's line it stood on; dead
        /// ahead, the prop's own scatter side), so the car driving on passes its base and not along the whole fallen pole.
        /// </summary>
        static Vector3 FallOf(Prop p, Transform machine, Vector3 dir)
        {
            var right = Vector3.Cross(Vector3.up, dir);
            float lat = machine != null ? Vector3.Dot(p.World - machine.position, right) : 0f;
            float sign = Mathf.Abs(lat) > 0.15f ? Mathf.Sign(lat) : SmashRules.Side(p.Id) < 0 ? -1f : 1f;
            return (dir + right * sign).normalized;
        }

        /// <summary>The model-frame (JS) point where the prop met the car: on the body where the line to the prop meets it (vehicles index.js propImpact).</summary>
        static Vec3 LocalPoint(PlayerCar car, Vector3 world)
        {
            var local = car.Rig.LocalModelPoint(world);
            var size = car.Data != null ? car.Data.DimensionsM : new Vector3(1.9f, 1.5f, 4.5f);
            double hx = size.x / 2, hz = size.z / 2;
            return new Vec3(Math.Max(-hx, Math.Min(hx, local.X)), Math.Max(0.35, Math.Min(size.y * 0.65, local.Y)), Math.Max(-hz, Math.Min(hz, local.Z)));
        }

        /// <summary>The level normal out of the car towards the prop, model frame (JS).</summary>
        static Vec3 LocalNormal(PlayerCar car, Vector3 dir)
        {
            var local = JsMirror.ToJs(Quaternion.Inverse(car.Rig.Body.rotation) * dir);
            return new Vec3(local.X, 0, local.Z);
        }

        /// <summary>Breaks <paramref name="p"/> as a car at <paramref name="speed"/> going <paramref name="direction"/> would (tests, the route).</summary>
        public void Knock(Prop p, Vector3 direction, double speed, PlayerCar car = null)
        {
            if (p == null || p.State == PropState.Broken) return;
            Break(p, MoverOf(car), speed, Level(direction, Vector3.forward) * (float)speed);
        }

        /// <summary>Takes up to <paramref name="lossMps"/> off the body's level speed.</summary>
        static void Slow(Rigidbody body, double lossMps)
        {
            if (body == null || !(lossMps > 0)) return;
            var lv = body.linearVelocity;
            var flat = new Vector3(lv.x, 0f, lv.z);
            float keep = flat.magnitude > 1e-3f ? Mathf.Max(0f, 1f - (float)lossMps / flat.magnitude) : 1f;
            body.linearVelocity = new Vector3(lv.x * keep, lv.y, lv.z * keep);
        }

        // ---- arming: colliders round the moving cars ----

        readonly List<Collider> freeCapsules = new List<Collider>(), freeBoxes = new List<Collider>();
        readonly List<Prop> armed = new List<Prop>();
        readonly List<CarBox> armCars = new List<CarBox>();
        readonly List<Vector3> armAt = new List<Vector3>();
        /// <summary>Per car: how far round it props are armed (0: too slow to arm new ones; it still keeps those it has).</summary>
        readonly List<float> armReach = new List<float>();

        void Arm()
        {
            armCars.Clear();
            armAt.Clear();
            armReach.Clear();
            CollectMovers(true);
            float baseReach = (float)tier.ArmMetres;
            bool any = false;
            for (int c = 0; c < movers.Count; c++)
            {
                var m = movers[c];
                var v = m.Body.linearVelocity;
                float speed = new Vector2(v.x, v.z).magnitude;
                var box = BoxOf(m);
                armCars.Add(box);
                armAt.Add(m.Model.position);
                // every car, moving or not, keeps the colliders near it (one pressed against a pole stays stopped); only a
                // moving one arms more, as far out as it can get before the next round
                float reach = speed < ArmSpeed ? 0f : baseReach + speed * (ArmEvery + 0.1f) + (float)box.HalfLength;
                armReach.Add(reach);
                any |= reach > 0f;
            }
            // the player on foot arms the props round him too (StreetSmash.Walker.cs): before, a lamp was solid only beside a car
            any |= ArmWalker();
            // disarm what no car is near now
            for (int i = armed.Count - 1; i >= 0; i--)
            {
                var p = armed[i];
                if (p.Group == null || p.Group.Frame == null || p.State != PropState.Intact || !NearAny(p, 2f, baseReach + 2f) || LeftByWalker(p)) { Disarm(p); }
            }
            if (!any) { ArmedNow = armed.Count; return; }
            foreach (var g in groups)
            {
                if (g.Frame == null) continue;
                Place(g);
                bool close = false;
                for (int c = 0; c < armAt.Count && !close; c++)
                {
                    var at = armAt[c];
                    float reach = armReach[c];
                    close = reach > 0f && at.x >= g.MinX - reach && at.x <= g.MaxX + reach && at.z >= g.MinZ - reach && at.z <= g.MaxZ + reach;
                }
                if (!close) continue;
                foreach (var p in g.Props)
                {
                    if (p.Armed != null || p.State != PropState.Intact || !NearAny(p, 0f, 0f)) continue;
                    var spec = SmashKinds.Of(p.Kind);
                    // never inside a car: PhysX would throw it out
                    bool inside = false;
                    foreach (var box in armCars) if (Inside(box, p, spec)) { inside = true; break; }
                    if (inside) continue;
                    ArmOne(p, spec);
                    NoteArmed(p);
                }
            }
            ArmedNow = armed.Count;
        }

        /// <summary>Would <paramref name="p"/>'s collider overlap the car? The footprint is round-ended; a box collider's square
        /// corners (bins, benches) reach radius x (sqrt 2 - 1) further.</summary>
        static bool Inside(CarBox box, Prop p, KindSpec spec) =>
            SweptFootprint.Clearance(box, p.World.x, p.World.z, p.Axis.x, p.Axis.z, spec.HalfLength, spec.Radius)
                < 0.02 + CornerOf(p, spec);

        /// <summary>How far a box collider's square corners reach past the round-ended footprint (bins, benches).</summary>
        static double CornerOf(Prop p, KindSpec spec) => spec.HalfLength > 0 || p.Kind == SmashKind.Bin ? spec.Radius * 0.4143 : 0;

        /// <summary>Is <paramref name="p"/> within a car's arm reach (plus <paramref name="slack"/>; at least <paramref name="floor"/> m of any car)?</summary>
        bool NearAny(Prop p, float slack, float floor)
        {
            for (int c = 0; c < armAt.Count; c++)
            {
                var at = armAt[c];
                float reach = Mathf.Max(floor, armReach[c] > 0f ? armReach[c] + slack : 0f);
                if (reach <= 0f) continue;
                float dx = p.World.x - at.x, dz = p.World.z - at.z;
                if (dx * dx + dz * dz <= reach * reach) return true;
            }
            return false;
        }

        void ArmOne(Prop p, KindSpec spec)
        {
            bool box = spec.HalfLength > 0 || p.Kind == SmashKind.Bin;
            var list = box ? freeBoxes : freeCapsules;
            Collider col;
            if (list.Count > 0) { col = list[list.Count - 1]; list.RemoveAt(list.Count - 1); col.gameObject.SetActive(true); }
            else
            {
                var go = new GameObject(box ? "prop box" : "prop post") { layer = PropLayer };
                go.transform.SetParent(ArmRoot, false);
                col = box ? go.AddComponent<BoxCollider>() : (Collider)go.AddComponent<CapsuleCollider>();
            }
            float h = Mathf.Max(0.4f, p.Kind == SmashKind.Lamp && p.Height > 0f ? p.Height : (float)spec.Height);
            var t = col.transform;
            t.SetPositionAndRotation(p.World + Vector3.up * (h * 0.5f), Quaternion.LookRotation(p.Facing, Vector3.up));
            if (col is BoxCollider b)
            {
                float across = p.Kind == SmashKind.Bin ? (float)spec.Radius * 2f : (float)(spec.HalfLength + spec.Radius) * 2f;
                float deep = (float)spec.Radius * 2f;
                b.size = new Vector3(across, h, deep);
                // a bench's long axis: its right
                t.rotation = Quaternion.LookRotation(Vector3.Cross(p.Axis, Vector3.up), Vector3.up);
            }
            else if (col is CapsuleCollider c)
            {
                c.direction = 1;
                c.radius = (float)spec.Radius;
                c.height = h;
            }
            p.Armed = col;
            armed.Add(p);
        }

        void Disarm(Prop p)
        {
            if (p.Armed == null) return;
            var col = p.Armed;
            p.Armed = null;
            armed.Remove(p);
            byWalker.Remove(p);
            if (col == null) return;
            col.gameObject.SetActive(false);
            (col is BoxCollider ? freeBoxes : freeCapsules).Add(col);
        }

        Transform armRoot;
        Transform ArmRoot
        {
            get
            {
                if (armRoot == null)
                {
                    armRoot = new GameObject("prop colliders").transform;
                    armRoot.SetParent(transform, false);
                }
                return armRoot;
            }
        }

        // ---- the batched meshes ----

        void Rebuild(Group g)
        {
            g.Dirty = false;
            if (g.Manual || g.Tile == null || g.Furniture == null) return;
            if (g.LampsOut.Count == 0 && g.PropsOut.Count == 0) { RestoreGroupMeshes(g); return; }
            var metal = new KitMesh();
            var pools = new KitMesh();
            StreetKit.StreetFurniture(g.Tile.Furniture, metal, pools, g.LampsOut.Contains, g.PropsOut.Contains);
            g.FurnitureBroken = Swap(g.Furniture, g.FurnitureBroken, ref g.FurnitureMesh, metal, "street furniture (smashed)");
            if (g.Pools != null) g.PoolsBroken = Swap(g.Pools, g.PoolsBroken, ref g.PoolsMesh, pools, "lamp pools (smashed)");
        }

        /// <summary>Hides the baked <paramref name="original"/> and shows <paramref name="kit"/> in a sibling made like it.</summary>
        static GameObject Swap(MeshRenderer original, GameObject previous, ref Mesh made, KitMesh kit, string name)
        {
            if (made != null) { Destroy(made); made = null; }
            if (previous != null) Destroy(previous);
            original.enabled = false;
            var mesh = kit.Build(name);
            if (mesh == null) return null;
            made = mesh;
            var go = new GameObject(name) { layer = original.gameObject.layer };
            go.transform.SetParent(original.transform.parent, false);
            go.transform.localPosition = original.transform.localPosition;
            go.transform.localRotation = original.transform.localRotation;
            go.transform.localScale = original.transform.localScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = original.sharedMaterial;
            r.shadowCastingMode = original.shadowCastingMode;
            r.receiveShadows = original.receiveShadows;
            r.lightProbeUsage = original.lightProbeUsage;
            r.reflectionProbeUsage = original.reflectionProbeUsage;
            r.renderingLayerMask = original.renderingLayerMask;
            return go;
        }

        static void RestoreGroupMeshes(Group g)
        {
            Unswap(g.Furniture, ref g.FurnitureBroken, ref g.FurnitureMesh);
            Unswap(g.Pools, ref g.PoolsBroken, ref g.PoolsMesh);
        }

        static void Unswap(MeshRenderer original, ref GameObject broken, ref Mesh made)
        {
            if (made != null) { Destroy(made); made = null; }
            if (broken != null) { Destroy(broken); broken = null; }
            if (original != null) original.enabled = true;
        }

        // ---- the reset ----

        void CheckResets(float now, float step)
        {
            var cam = View != null ? View() : Camera.main;
            planesValid = cam != null;
            if (planesValid) GeometryUtility.CalculateFrustumPlanes(cam, planes);
            var eye = cam != null ? cam.transform.position : Vector3.zero;
            foreach (var g in groups)
            {
                if (g.Broken == 0 || g.Frame == null) continue;
                Place(g);
                foreach (var p in g.Props)
                {
                    if (p.State != PropState.Broken) continue;
                    bool seen = Seen(p.World, 3f) || (p.Piece >= 0 && PieceSeen(p.Piece));
                    p.Unseen = seen ? 0f : p.Unseen + step;
                    float distance = cam != null ? Flat(eye, p.World) : float.MaxValue;
                    if (p.Piece >= 0) distance = Mathf.Min(distance, cam != null ? Flat(eye, PiecePosition(p.Piece)) : float.MaxValue);
                    if (SmashReset.Due(now - p.BrokeAt, p.Unseen, distance)) Reset(p);
                }
            }
        }

        static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        bool Seen(Vector3 at, float size)
        {
            if (!planesValid) return false;
            return GeometryUtility.TestPlanesAABB(planes, new Bounds(at + Vector3.up * size * 0.5f, new Vector3(size, size * 2f, size)));
        }

        /// <summary>Puts <paramref name="p"/> back as it stood (its piece and jet go back to their pools).</summary>
        public void Reset(Prop p)
        {
            if (p.State != PropState.Broken) { p.State = PropState.Intact; return; }
            Release(p);
            p.State = PropState.Intact;
            var g = p.Group;
            g.Broken = Mathf.Max(0, g.Broken - 1);
            if (p.LampRow >= 0) { g.LampsOut.Remove(p.LampRow); g.Dirty = true; }
            if (p.PropRow >= 0) { g.PropsOut.Remove(p.PropRow); g.Dirty = true; }
            if (p.View != null) p.View.SetActive(true);
            if (p.Light != null) p.Light.gameObject.SetActive(true);
            Resets++;
        }

        void Release(Prop p)
        {
            if (p.Piece >= 0) FreePiece(p.Piece);
            if (p.Jet >= 0) StopJet(p.Jet);
            Disarm(p);
        }
    }
}
