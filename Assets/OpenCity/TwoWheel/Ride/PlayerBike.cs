using System;
using System.Collections.Generic;
using System.Diagnostics;
using GameSystems.TwoWheel;
using GameSystems.TwoWheel.Unity;
using GameSystems.Vehicles;
using GameSystems.Vehicles.Unity;
using OpenCity.Look;
using OpenCity.Tiers;
using OpenCity.Vehicles;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace OpenCity.TwoWheel.Ride
{
    using RiderState = GameSystems.TwoWheel.RiderState; // the core's; OpenCity.TwoWheel has the rider's own of the same name

    /// <summary>
    /// A rideable two-wheeler (Tallow bicycle, Basalt 650 motorcycle): a GameSystems <see cref="TwoWheelRig"/> on a PhysX body
    /// plus its model, lamps, beam, sound and the rider hand-over seam (<see cref="IBikeRiderSeam"/>).
    ///
    /// Body: the Rigidbody's origin is the model's ground origin (midway between the tyre contacts). Its colliders are boxes,
    /// upright in the body frame: one per wheel (tyre width, from 0.2 m over the ground to the top of the tyre, the axle +/- the
    /// wheel radius long), the frame (the Body part's bounds), the handlebar and, while ridden, the rider's volume (seat to head,
    /// shoulder wide). The ray springs of the core carry the bike; the wheels roll up a kerb (the core's tread rays),
    /// the boxes meet walls and other bodies. The rig strips
    /// roll every tick, so the body stays upright and the lean is the model's (TwoWheelRig.ModelPose). Body and model are on
    /// <see cref="PhysicsLayers.Vehicle"/>.
    ///
    /// Clock rule (one physics clock, never two): a ridden bike owns the 120 Hz <see cref="VehicleClock"/> it shares with the cars
    /// (per tick Rig.Tick, one Physics.Simulate(1/120) with the standing cars' solvers, Rig.AfterSimulate; catch-up capped at
    /// 0.25 s a frame; the model interpolated between the last two ticks). One bike owns it at a time; the cars have it back when
    /// the rider is off. Mounting is refused while somebody outside that clock steps physics from a script. A parked bike is
    /// kinematic, owns no clock and is posed once on its stand; a bike that fell and was left lies as a plain dynamic body
    /// simulated by whoever steps physics.
    ///
    /// Getting on and off: the bike stays leaned on its stand while the rider swings on, then comes upright and the stand folds
    /// (<see cref="StandSeconds"/>); getting off is the reverse, the brakes held, and the bike parks when the rider is clear. A
    /// bike lying on its side is first picked up (<see cref="Lift"/>).
    ///
    /// Crash: when the core reports RiderState.Crashed the bike stops being driven: the rig is no longer ticked, the body takes
    /// the model's lean (and lean rate) as its own roll, the rider's box goes, the mass drops to the bike's own and PhysX lets it
    /// fall over and lie down; the model then follows the body.
    /// </summary>
    [DefaultExecutionOrder(-190)]
    public sealed class PlayerBike : MonoBehaviour, CityLight.IBeamSource, OpenCity.Vehicles.ISmashRider
    {
        public const double Step = VehicleDynamics.Step;
        public const float MaxCatchUpSeconds = 0.25f;
        public const int Layer = PhysicsLayers.Vehicle;
        /// <summary>The browser's PhysX/Jolt surface (as PlayerCar): friction 0.65, no restitution.</summary>
        public const float Friction = 0.65f;
        /// <summary>F gets off below this speed (m/s).</summary>
        public const float DismountBelowMps = 1.5f;
        /// <summary>F gets on within this distance (m) of the spec's rider entry point.</summary>
        public const float MountReachM = 1.6f;
        /// <summary>Box bottoms over the ground at ride height (m): clear of a 16 cm kerb, which the wheels roll up.</summary>
        public const float BoxClearanceM = 0.2f;
        /// <summary>An impact is recognised a few ticks after the first touch: the speed the bike arrived with is the highest of
        /// this many ticks before (0.1 s).</summary>
        const int ArrivalTicks = 12;
        /// <summary>The bike between its stand and upright, and from its side back onto its stand.</summary>
        public const float StandSeconds = 0.4f, LiftSeconds = 0.9f;
        /// <summary>Wheel rays and the ground under a parked bike: every default layer but the vehicles'.</summary>
        public static int GroundMask => Physics.DefaultRaycastLayers & ~(1 << Layer) & ~PhysicsLayers.StreetSolidMask;
        /// <summary>What stands in the way of a rider getting on or off (walls, street tree trunks), unlike <see cref="GroundMask"/>
        /// (the wheels' and the ground rays, which leave the trunks out).</summary>
        public static int SolidMask => Physics.DefaultRaycastLayers & ~(1 << Layer);

        static PhysxVehiclePhysics physics;
        static readonly List<PlayerBike> all = new List<PlayerBike>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            physics = null;
            all.Clear();
        }

        public static IReadOnlyList<PlayerBike> All => all;
        public static PlayerBike ClockOwner => VehicleClock.Owner as PlayerBike;

        public BikeData Data { get; private set; }
        public TwoWheelRig Rig { get; private set; }
        /// <summary>Keeps held keys inside the tyres' grip (null: the raw bike).</summary>
        public TwoWheelAids Aids;
        public Rigidbody Body { get; private set; }
        public Transform Model { get; private set; }
        public BikeLamps Lamps { get; private set; }
        public BikeAudio Audio { get; private set; }
        public IBikeRiderSeam Seam { get; private set; }
        public string Tier { get; private set; }
        public readonly List<BoxCollider> Colliders = new List<BoxCollider>();
        public BoxCollider RiderBox { get; private set; }
        BoxCollider wheelBoxF, wheelBoxR;
        PhysicsMaterial material;

        public bool Ridden { get; private set; }
        public bool Crashed { get; private set; }
        /// <summary>Down after a crash and left there (no rider, no clock): a plain dynamic body.</summary>
        public bool Fallen { get; private set; }
        public bool Parked => !Ridden && !Fallen;
        /// <summary>The rider is getting off; the bike holds still until it parks.</summary>
        public bool Dismounting { get; private set; }
        /// <summary>The bike is being picked up off its side onto its stand (it counts as parked).</summary>
        public bool Lifting { get; private set; }
        /// <summary>1 = leaned on the stand, 0 = upright on its wheels.</summary>
        public float OnStand { get; private set; } = 1f;
        public bool AcceptInput = true;
        public bool Lights;
        /// <summary>After a crash the rider gets up (the seam's recovery) and the bike is left lying (no clock). Off: the bike keeps
        /// the clock and stays ridden-but-crashed until <see cref="ResetUpright"/> (the smoke routes and tests measure it lying).</summary>
        public bool AutoRecover = true;
        /// <summary>The on-foot player hidden while riding (the placeholder seam hides and shows it).</summary>
        public GameObject OnFoot;
        public string Problem { get; private set; }

        public BikeIntent Intent { get; private set; }
        public TwoWheelControls Controls { get; private set; }
        public TwoWheelOutput Output => Rig != null ? Rig.Output : default;
        public long Ticks { get; private set; }
        /// <summary>Time the clock took in this frame (s): the frame's own, up to the 0.25 s catch-up cap.</summary>
        public float ClockSeconds { get; private set; }
        public double DistanceM { get; private set; }
        public float MaxAbsLeanRad { get; private set; }
        public bool EverCrashed { get; private set; }
        public TwoWheelCrashCause CrashCause { get; private set; }
        public float CrashSpeedMps { get; private set; }
        public float CrashTime { get; private set; } = float.NegativeInfinity;
        public float StandLeanRad { get; private set; }
        public event Action<PlayerBike> CrashedEvent;

        // ---- measurements (the smoke routes and tests read them) ----
        public bool Measure;
        /// <summary>Per tick: rig tick + PhysX step + read-back (ms).</summary>
        public readonly List<float> TickMs = new List<float>();
        public readonly List<float> SimulateMs = new List<float>();
        /// <summary>Per rendered frame that ran at least one tick: the frame's whole physics time (ms) and its tick count.</summary>
        public readonly List<float> FrameMs = new List<float>();
        public readonly List<int> FrameTicks = new List<int>();
        public readonly List<float> FrameDtMs = new List<float>();
        /// <summary>The deepest PhysX contact of the bike's boxes with anything (m, positive = penetration), every tick.</summary>
        public float WorstContactM { get; private set; }
        public string WorstContactWith { get; private set; } = "";
        /// <summary>The deepest the leaned, posed tyre (crown section) went into the ground under it (m), every tick while riding.</summary>
        public float WorstTyreM { get; private set; }
        public float WorstTyreLeanRad { get; private set; }
        public float WorstTyreHoverM { get; private set; }
        /// <summary>The same where the ground is even under the whole tyre (no kerb within its radius): what the eye can judge.</summary>
        public float WorstTyreEvenM { get; private set; }
        public float WorstTyreEvenHoverM { get; private set; }
        public string WorstTyreEvenAt { get; private set; } = "";
        /// <summary>The same in the ticks a wall stopped the bike in: part of the crash, not of the ride (0 = no worse than the ride).</summary>
        public float WorstTyreCrashM { get; private set; }
        public int ContactsSeen { get; private set; }

        // the core calls a crash in the tick after the hit, and the hit itself can take two ticks: the tyres' worst from before it
        (float depth, float lean, float hover, float even, float evenHover, string evenAt) tyresBeforeHit;
        bool struck;
        long hitTick = long.MinValue / 2;
        const int HitTicks = 6;

        struct NodeRef { public Transform T; public Pose Rest; public TwoWheelNode Node; }

        readonly BikeInput input = new BikeInput();
        readonly List<NodeRef> nodes = new List<NodeRef>();
        Transform kickstand, wheelF, wheelR;
        Quaternion kickRest, kickDown;
        Vector3 ladenInertia;
        Quaternion ladenInertiaRotation;
        double accumulator;
        bool manualGears;
        int pendingShift;
        Pose previousBody, currentBody;
        TwoWheelOutput previousOut, currentOut;
        Vector3 lastPosition;
        float lastContactOffset = -1f, fallSide = 1f;
        int steppedFrame = -1;
        readonly Vector3[] arrival = new Vector3[ArrivalTicks];
        Pose liftFrom;
        float liftStarted;
        List<Pose> liftNodes;
        Quaternion liftKick;
        readonly ContactPoint[] contacts = new ContactPoint[32];

        /// <summary>
        /// A bike <paramref name="id"/> with its ground origin at <paramref name="position"/>. Parked (kinematic, on its stand) unless
        /// <paramref name="ride"/>: then it is mounted at once (no on-foot player) and owns the physics clock.
        /// </summary>
        public static PlayerBike Spawn(string id, Vector3 position, Quaternion rotation, string tier = null, bool ride = false)
        {
            tier ??= QualityTiers.Current;
            var data = BikeCatalog.Load(id);
            var prefab = BikeCatalog.Model(id);
            if (prefab == null) throw new ArgumentException($"no Resources/{BikeCatalog.ModelFolder}{id} model in the build");
            physics ??= new PhysxVehiclePhysics();

            var model = Instantiate(prefab, Vector3.zero, Quaternion.identity);
            model.name = "Bike model " + id;
            foreach (var t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;

            var go = new GameObject("Bike " + id) { layer = Layer };
            go.transform.SetPositionAndRotation(position, Upright(rotation));
            var body = go.AddComponent<Rigidbody>(); // dynamic while the rig places it; Park makes it kinematic
            var bike = go.AddComponent<PlayerBike>();
            bike.Data = data;
            bike.Tier = tier;
            bike.Body = body;
            bike.Model = model.transform;
            bike.BuildColliders();
            bike.Rig = go.AddComponent<TwoWheelRig>();
            bike.Rig.Build(data.Spec, physics, GroundMask);
            bike.Aids = new TwoWheelAids(bike.Rig.Solver);
            bike.Rig.FrontCrownRadiusM = data.FrontCrownM;
            bike.Rig.RearCrownRadiusM = data.RearCrownM;
            bike.ladenInertia = body.inertiaTensor;
            bike.ladenInertiaRotation = body.inertiaTensorRotation;
            bike.FindNodes();
            bike.Lamps = new BikeLamps(bike.Model, !data.IsBicycle);
            try { bike.Audio = new BikeAudio(model, data, TwoWheelAudioConfig.Load()); }
            catch (Exception e) { Debug.LogWarning($"[two-wheel] audio: {e.Message}"); }
            bike.Park(position, rotation);
            if (ride && !bike.Mount(null, true)) throw new InvalidOperationException($"could not ride the {id}: {bike.Problem}");
            return bike;
        }

        static Quaternion Upright(Quaternion rotation)
        {
            Vector3 f = rotation * Vector3.forward;
            f.y = 0f;
            return f.sqrMagnitude < 1e-6f ? Quaternion.identity : Quaternion.LookRotation(f.normalized, Vector3.up);
        }

        // ---------------------------------------------------------------- build

        void BuildColliders()
        {
            material = new PhysicsMaterial("bike body")
            {
                dynamicFriction = Friction, staticFriction = Friction, bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Average, bounceCombine = PhysicsMaterialCombine.Minimum,
            };
            Vector3 fa = Data.FrontAxle, ra = Data.RearAxle;
            wheelBoxF = Box("Wheel F box", Vector3.zero, Vector3.one, material);
            wheelBoxR = Box("Wheel R box", Vector3.zero, Vector3.one, material);
            WheelBoxes(BoxClearanceM);

            // the frame and the handlebar from the model's parts (the prefab is at the origin, unrotated: world = model frame)
            Bounds frame = PartBounds("Body", out bool haveFrame);
            if (!haveFrame) frame = new Bounds(new Vector3(0f, 0.55f, 0f), new Vector3(0.3f, 0.5f, Mathf.Abs(fa.z - ra.z)));
            float bottom = Mathf.Max(frame.min.y, BoxClearanceM + 0.05f);
            float zMin = Mathf.Max(frame.min.z, ra.z), zMax = Mathf.Min(frame.max.z, fa.z);
            Box("Frame box", new Vector3(0f, (bottom + frame.max.y) * 0.5f, (zMin + zMax) * 0.5f),
                new Vector3(Mathf.Min(frame.size.x, Data.DimensionsM.x), frame.max.y - bottom, zMax - zMin), material);
            Vector3 gl = Data.HardPoint("gripL", new Vector3(-0.3f, 1f, 0.3f)), gr = Data.HardPoint("gripR", new Vector3(0.3f, 1f, 0.3f));
            Box("Handlebar box", new Vector3(0f, (gl.y + gr.y) * 0.5f, (gl.z + gr.z) * 0.5f), new Vector3(Mathf.Abs(gr.x - gl.x) + 0.06f, 0.08f, 0.1f), material);

            // the rider: seat to head, shoulder wide, from behind the seat to the grips
            Vector3 seat = Data.HardPoint("seat", new Vector3(0f, 0.85f, -0.15f));
            float riderTop = seat.y + (Data.IsBicycle ? 0.78f : 0.8f), riderBack = seat.z - 0.22f, riderFront = Mathf.Min(gl.z, gr.z) - 0.08f;
            RiderBox = Box("Rider box", new Vector3(0f, (seat.y + 0.05f + riderTop) * 0.5f, (riderBack + riderFront) * 0.5f),
                new Vector3(0.44f, riderTop - seat.y - 0.05f, riderFront - riderBack), material);
            RiderBox.enabled = false;
        }

        /// <summary>The wheels' boxes from <paramref name="bottom"/> over the ground up: clear of kerbs while the springs carry the
        /// bike, down to the tread once it lies on them.</summary>
        void WheelBoxes(float bottom)
        {
            WheelBox(wheelBoxF, Data.FrontAxle.z, Data.FrontRadiusM, Data.FrontTyreWidthM, bottom);
            WheelBox(wheelBoxR, Data.RearAxle.z, Data.RearRadiusM, Data.RearTyreWidthM, bottom);
        }

        static void WheelBox(BoxCollider box, float z, float radius, float width, float bottom)
        {
            box.center = new Vector3(0f, (bottom + 2f * radius) * 0.5f, z);
            box.size = new Vector3(width, 2f * radius - bottom, 2f * radius);
        }

        /// <summary>The wheels' boxes for the crash: down to the tread, or as far as the ground lets them (the bike dives on its
        /// springs and the box has corners the wheel has not), so PhysX has nothing to push out of the ground.</summary>
        void WheelBoxesToGround()
        {
            for (int w = 0; w < 2; w++)
            {
                bool front = w == 0;
                float z = front ? Data.FrontAxle.z : Data.RearAxle.z, r = front ? Data.FrontRadiusM : Data.RearRadiusM;
                float x = (front ? Data.FrontTyreWidthM : Data.RearTyreWidthM) * 0.5f, bottom = 0.01f;
                for (int i = 0; i < 4; i++)
                {
                    Vector3 corner = Body.position + Body.rotation * new Vector3((i & 1) == 0 ? -x : x, 0.01f, z + ((i & 2) == 0 ? -r : r));
                    if (Ground(corner + Vector3.up * 0.4f, out RaycastHit hit)) bottom = Mathf.Max(bottom, 0.015f + hit.point.y - corner.y);
                }
                WheelBox(front ? wheelBoxF : wheelBoxR, z, r, 2f * x, Mathf.Min(bottom, BoxClearanceM));
            }
        }

        void Slip(bool slip)
        {
            var combine = slip ? PhysicsMaterialCombine.Minimum : PhysicsMaterialCombine.Average;
            if (material.frictionCombine == combine) return;
            material.frictionCombine = combine;
            material.staticFriction = slip ? 0.05f : Friction;
            material.dynamicFriction = slip ? 0.05f : Friction;
        }

        BoxCollider Box(string name, Vector3 center, Vector3 size, PhysicsMaterial material)
        {
            var go = new GameObject(name) { layer = Layer };
            go.transform.SetParent(transform, false);
            var box = go.AddComponent<BoxCollider>();
            box.center = center;
            box.size = new Vector3(Mathf.Max(0.02f, size.x), Mathf.Max(0.02f, size.y), Mathf.Max(0.02f, size.z));
            box.sharedMaterial = material;
            Colliders.Add(box);
            return box;
        }

        Bounds PartBounds(string node, out bool found)
        {
            found = false;
            var b = new Bounds();
            foreach (var r in Model.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name != node + "_LOD0") continue;
                if (!found) { b = r.bounds; found = true; }
                else b.Encapsulate(r.bounds);
            }
            return b;
        }

        void FindNodes()
        {
            var byName = new Dictionary<string, Transform>();
            foreach (var t in Model.GetComponentsInChildren<Transform>(true)) byName[t.name] = t;
            foreach (TwoWheelNode node in Enum.GetValues(typeof(TwoWheelNode)))
            {
                if (!byName.TryGetValue(node.ToString(), out Transform t)) continue;
                nodes.Add(new NodeRef { T = t, Rest = new Pose(t.localPosition, t.localRotation), Node = node });
            }
            byName.TryGetValue("Wheel_F", out wheelF);
            byName.TryGetValue("Wheel_R", out wheelR);
            if (byName.TryGetValue("Kickstand", out kickstand)) SolveKickstand();
        }

        /// <summary>
        /// The side stand down: the stand (pivot = the Kickstand node, tip = its LOD0 vertex farthest from the pivot) swings out
        /// and down, and the bike leans onto it until the tip touches the ground: <see cref="StandLeanRad"/> about the ground line
        /// (positive = left, toward a left-hand stand), solved for a lean of 0.14 rad by the stand's outward swing.
        /// </summary>
        void SolveKickstand()
        {
            kickRest = kickstand.localRotation;
            kickDown = kickRest;
            Vector3 pivot = kickstand.position;
            Vector3 tip = pivot;
            float far = -1f;
            foreach (var mf in kickstand.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.name.EndsWith("_LOD0", StringComparison.Ordinal) || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                var m = mf.transform.localToWorldMatrix;
                foreach (var v in mf.sharedMesh.vertices)
                {
                    Vector3 w = m.MultiplyPoint3x4(v);
                    float d = (w - pivot).sqrMagnitude;
                    if (d > far) { far = d; tip = w; }
                }
            }
            if (far <= 0f)
            {
                // an unreadable mesh: the renderer bounds' far corner behind the pivot
                foreach (var r in kickstand.GetComponentsInChildren<Renderer>(true))
                    if (r.name.EndsWith("_LOD0", StringComparison.Ordinal)) { tip = new Vector3(r.bounds.min.x, r.bounds.min.y, r.bounds.min.z); far = (tip - pivot).sqrMagnitude; }
            }
            float length = Mathf.Sqrt(Mathf.Max(far, 0.0001f));
            Vector3 d0 = (tip - pivot) / length;
            float side = pivot.x < 0f ? -1f : 1f;
            const float target = 0.14f;
            float lo = 0f, hi = 85f * Mathf.Deg2Rad, alpha = 0f;
            Vector3 d1 = Vector3.down;
            for (int i = 0; i < 40; i++)
            {
                alpha = (lo + hi) * 0.5f;
                d1 = Dir(alpha, side);
                Vector3 f = pivot + d1 * length;
                float lean = Mathf.Atan2(f.y, Mathf.Abs(f.x));
                if (lean < target) lo = alpha; else hi = alpha;
            }
            Vector3 foot = pivot + d1 * length;
            StandLeanRad = Mathf.Atan2(foot.y, Mathf.Abs(foot.x)) * -side;
            Quaternion parent = kickstand.parent != null ? kickstand.parent.rotation : Quaternion.identity;
            kickDown = Quaternion.Inverse(parent) * (Quaternion.FromToRotation(d0, d1) * kickstand.rotation);
        }

        static Vector3 Dir(float alpha, float side)
        {
            const float back = 0.15f;
            float c = Mathf.Sqrt(1f - back * back);
            return new Vector3(side * Mathf.Sin(alpha) * c, -Mathf.Cos(alpha) * c, -back);
        }

        // ---------------------------------------------------------------- clock

        bool TakeClock()
        {
            if (ClockOwner == this) return true;
            if (VehicleClock.Foreign) { Problem = "physics is already in Script mode under another owner"; return false; }
            if (!VehicleClock.Take(this)) { Problem = $"the {(ClockOwner != null ? ClockOwner.Data.Id : "rider")} already owns the physics clock"; return false; }
            accumulator = 0;
            return true;
        }

        void ReleaseClock() => VehicleClock.Release(this, steppedFrame == Time.frameCount);

        // ---------------------------------------------------------------- states

        /// <summary>Parks the bike at <paramref name="position"/> (ground origin): kinematic, on its stand, no clock.</summary>
        public void Park(Vector3 position, Quaternion rotation)
        {
            ReleaseClock();
            Ridden = Crashed = Fallen = Dismounting = Lifting = false;
            OnStand = 1f;
            RiderBox.enabled = false;
            WheelBoxes(BoxClearanceM);
            Slip(false);
            Body.isKinematic = true;
            Body.interpolation = RigidbodyInterpolation.None;
            Quaternion yaw = Upright(rotation);
            Body.position = position;
            Body.rotation = yaw;
            transform.SetPositionAndRotation(position, yaw);
            Rig.Controls = default;
            PoseParked();
            Audio?.Silence();
            Lamps?.Set(false, 0);
        }

        void PoseParked()
        {
            if (kickstand != null) kickstand.localRotation = kickDown;
            foreach (var n in nodes) n.T.SetLocalPositionAndRotation(n.Rest.position, n.Rest.rotation);
            Pose p = StandPose(transform.position, transform.rotation);
            Model.SetPositionAndRotation(p.position, p.rotation);
        }

        Pose StandPose(Vector3 position, Quaternion rotation) => new Pose(
            position + rotation * Vector3.up * (float)Rig.CrownLiftM(StandLeanRad),
            rotation * Quaternion.AngleAxis(StandLeanRad * Mathf.Rad2Deg, Vector3.forward));

        /// <summary>Picks a fallen bike up onto its stand where it lies (<see cref="LiftSeconds"/>), beside <paramref name="player"/>.</summary>
        public void Lift(Vector3 player)
        {
            if (!Fallen) return;
            if (guard != null) guard.enabled = false;
            var from = new Pose(Model.position, Model.rotation);
            liftNodes = nodes.ConvertAll(n => new Pose(n.T.localPosition, n.T.localRotation));
            liftKick = kickstand != null ? kickstand.localRotation : Quaternion.identity;
            Vector3 at = Body.position;
            if (Ground(at + Vector3.up * 1.5f, out RaycastHit hit)) at.y = hit.point.y;
            Quaternion yaw = Upright(Body.rotation);
            Park(RoomToMount(at, yaw, player), yaw);
            liftFrom = from;
            liftStarted = Time.time;
            Lifting = true;
            PoseLift(0f);
        }

        /// <summary>From its side (0) onto the stand (1), the bars, the fork and the stand from where the crash left them.</summary>
        void PoseLift(float u)
        {
            Pose stand = StandPose(transform.position, transform.rotation);
            float e = u * u * (3f - 2f * u);
            Model.SetPositionAndRotation(Vector3.Lerp(liftFrom.position, stand.position, e), Quaternion.Slerp(liftFrom.rotation, stand.rotation, e));
            for (int i = 0; i < nodes.Count; i++)
                nodes[i].T.SetLocalPositionAndRotation(Vector3.Lerp(liftNodes[i].position, nodes[i].Rest.position, e), Quaternion.Slerp(liftNodes[i].rotation, nodes[i].Rest.rotation, e));
            if (kickstand != null) kickstand.localRotation = Quaternion.Slerp(liftKick, kickDown, e);
        }

        BoxCollider guard;

        /// <summary>
        /// Keeps the player from stepping up onto the fallen bike, whose boxes lie lower than the controller's step: a box round
        /// them, as high as his chest, that only his layer meets. Standing in it (he got up beside the wheels) he has it up to
        /// where he stands: it gives him no way on and fills up behind him as he leaves. It goes when the bike is picked up.
        /// Called every frame by the player's <see cref="BikeEntry"/>; true while he stands in the box, where what little lies
        /// beside him must not be a step either.
        /// </summary>
        public bool GuardFallen(CharacterController player)
        {
            // a player whose capsule is off (a ragdoll, or posed by the ride) has nothing for the guard to stop: its limbs share the layer
            if (!Fallen || player == null || !player.enabled)
            {
                if (guard != null && guard.enabled) guard.enabled = false;
                guardCut = -1;
                return false;
            }
            Quaternion yaw = Upright(Body.rotation), inverse = Quaternion.Inverse(yaw);
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            foreach (var box in Colliders)
            {
                if (!box.enabled) continue;
                Vector3 h = box.size * 0.5f;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = box.center + new Vector3((i & 1) == 0 ? -h.x : h.x, (i & 2) == 0 ? -h.y : h.y, (i & 4) == 0 ? -h.z : h.z);
                    Vector3 p = inverse * (Body.rotation * (Quaternion.Inverse(transform.rotation) * (box.transform.TransformPoint(corner) - transform.position)));
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
            }
            max.y = min.y + 1.2f;
            if (guard == null)
            {
                var go = new GameObject(name + " fallen guard") { layer = 2 }; // Ignore Raycast: no ray of the game meets it
                guard = go.AddComponent<BoxCollider>();
                guard.enabled = false;
            }
            Vector3 at = inverse * (player.transform.position - Body.position);
            float room = player.radius + player.skinWidth + 0.02f;
            float off = new Vector2(Mathf.Max(0f, min.x - at.x, at.x - max.x), Mathf.Max(0f, min.z - at.z, at.z - max.z)).magnitude;
            // clear of the whole box once, it stays whole: the box then stops him
            if (off >= room || (guard.enabled && guardCut < 0)) guardCut = -1;
            else
            {
                // the side that loses least; from then on it only grows back
                Span<float> edge = stackalloc float[] { at.x + room, at.x - room, at.z + room, at.z - room };
                if (guardCut < 0)
                {
                    Span<float> lost = stackalloc float[] { (edge[0] - min.x) / (max.x - min.x), (max.x - edge[1]) / (max.x - min.x), (edge[2] - min.z) / (max.z - min.z), (max.z - edge[3]) / (max.z - min.z) };
                    guardCut = 0;
                    for (int i = 1; i < 4; i++) if (lost[i] < lost[guardCut]) guardCut = i;
                    guardEdge = edge[guardCut];
                }
                else guardEdge = (guardCut & 1) == 0 ? Mathf.Min(guardEdge, edge[guardCut]) : Mathf.Max(guardEdge, edge[guardCut]);
                if (guardCut == 0) min.x = Mathf.Max(min.x, guardEdge);
                else if (guardCut == 1) max.x = Mathf.Min(max.x, guardEdge);
                else if (guardCut == 2) min.z = Mathf.Max(min.z, guardEdge);
                else max.z = Mathf.Min(max.z, guardEdge);
            }
            Vector3 size = max - min;
            if (size.x < 0.05f || size.z < 0.05f) { guard.enabled = false; return true; }
            guard.excludeLayers = ~(1 << player.gameObject.layer);
            guard.transform.SetPositionAndRotation(Body.position + yaw * ((min + max) * 0.5f), yaw);
            guard.size = size;
            guard.enabled = true;
            return guardCut >= 0;
        }

        int guardCut = -1; // the side of the guard that is cut back to the player: -x, +x, -z, +z
        float guardEdge;

        /// <summary>The place a bike is set up at: where it lies, or drawn aside (up to 1.2 m) when it would stand up into
        /// <paramref name="player"/> or a wall stands where the rider has to stand to get on.</summary>
        Vector3 RoomToMount(Vector3 at, Quaternion yaw, Vector3 player)
        {
            float away = (Quaternion.Inverse(yaw) * (player - at)).x < 0f ? 1f : -1f;
            float body = OpenCity.Player.PlayerMotor.Radius, beside = Data.DimensionsM.x * 0.5f + body + 0.05f, along = Data.DimensionsM.z * 0.5f + body;
            Vector3 half = new Vector3(0.12f, 0.3f, Data.DimensionsM.z * 0.5f - 0.15f); // its wheel may stand against a wall
            for (int pass = 0; pass < 2; pass++) // the second: rather into the player than into a wall
                for (int i = 0; i <= 16; i++)
                {
                    float aside = (i % 2 == 0 ? -away : away) * 0.15f * ((i + 1) / 2);
                    Vector3 p = at + yaw * Vector3.right * aside, entry = p + yaw * Data.Entry, to = Quaternion.Inverse(yaw) * (player - p);
                    if (pass == 0 && Mathf.Abs(to.x) < beside && Mathf.Abs(to.z) < along) continue;
                    if (Physics.CheckCapsule(entry + Vector3.up * 0.5f, entry + Vector3.up * 1.4f, 0.28f, SolidMask, QueryTriggerInteraction.Ignore)) continue;
                    if (i > 0)
                    {
                        Vector3 from = at + Vector3.up * 0.6f, d = p - at;
                        if (Physics.CheckBox(p + Vector3.up * 0.6f, half, yaw, SolidMask, QueryTriggerInteraction.Ignore)
                            || Physics.Raycast(from, d.normalized, d.magnitude, SolidMask, QueryTriggerInteraction.Ignore)) continue;
                        if (Ground(p + Vector3.up * 1.5f, out RaycastHit hit)) { if (Mathf.Abs(hit.point.y - at.y) > 0.3f) continue; p.y = hit.point.y; }
                    }
                    return p;
                }
            return at;
        }

        /// <summary>
        /// Gets on: the rider seam takes <paramref name="player"/> over. Refused (false, <see cref="Problem"/>) when the clock cannot
        /// be taken (see the class's clock rule) or the rider cannot mount; the bike is then parked as it was.
        /// </summary>
        public bool Mount(GameObject player, bool instant = false)
        {
            if (Ridden) return true;
            Problem = null;
            if (Lifting) { Problem = "still picking the bike up"; return false; }
            if (!TakeClock())
            {
                Debug.LogWarning($"[two-wheel] {Data.Id}: mount refused: {Problem}");
                return false;
            }
            Vector3 at = Body.position;
            Quaternion yaw = Upright(Fallen ? Body.rotation : transform.rotation);
            if (Ground(at + Vector3.up * 1.5f, out RaycastHit hit)) at.y = hit.point.y;
            Body.isKinematic = false;
            Body.interpolation = RigidbodyInterpolation.None;
            Fallen = Crashed = Dismounting = false;
            OnStand = instant ? 0f : 1f;
            Laden(true);
            Place(at, yaw, 0);
            if (Seam == null || OnFoot != player) // the seam belongs to this rider
            {
                Seam?.Detach(this);
                OnFoot = player;
                Seam = BikeRiderSeams.Create(this);
                Seam.Attach(this);
            }
            Ridden = true;
            manualGears = false;
            if (!Seam.Mount(this, instant, out string problem))
            {
                Problem = problem;
                Debug.LogWarning($"[two-wheel] {Data.Id}: mount refused: {Problem}");
                Park(at, yaw);
                return false;
            }
            return true;
        }

        /// <summary>Starts getting off below <see cref="DismountBelowMps"/> (false otherwise); the bike parks when the rider is clear.</summary>
        public bool Dismount()
        {
            if (!Ridden || Crashed || Dismounting || (Seam != null && Seam.Busy)) { Problem = "the rider is busy"; return false; }
            if (Mathf.Abs((float)Rig.Output.SignedSpeedMps) > DismountBelowMps)
            {
                Problem = FormattableString.Invariant($"too fast to get off ({Rig.Output.SignedSpeedMps:0.0} m/s)");
                return false;
            }
            if (Seam != null && !Seam.Dismount(this)) { Problem = "the rider cannot get off now"; return false; }
            Dismounting = true;
            if (Seam == null || !Seam.Busy) ParkHere();
            return true;
        }

        void ParkHere()
        {
            Vector3 at = Body.position;
            if (Ground(at + Vector3.up * 1.5f, out RaycastHit hit)) at.y = hit.point.y;
            Park(at, Body.rotation);
        }

        /// <summary>Puts the bike upright and at rest where it is (R), the crash undone; still ridden if it was.</summary>
        public void ResetUpright()
        {
            Vector3 at = Body.position;
            if (Ground(at + Vector3.up * 1.5f, out RaycastHit hit)) at.y = hit.point.y;
            Quaternion yaw = Upright(Body.rotation);
            if (!Ridden) { Park(at, yaw); return; }
            Crashed = false;
            Laden(true);
            Place(at + Vector3.up * 0.02f, yaw, 0);
        }

        /// <summary>Puts the ridden bike at <paramref name="position"/> (ground origin) moving at <paramref name="signedSpeed"/>.</summary>
        public void Place(Vector3 position, Quaternion rotation, double signedSpeed = 0)
        {
            Quaternion yaw = Upright(rotation);
            transform.SetPositionAndRotation(position, yaw);
            Rig.Place(position, yaw, signedSpeed);
            accumulator = 0;
            previousBody = currentBody = new Pose(position, yaw);
            previousOut = currentOut = Rig.Output;
            lastPosition = position;
            for (int i = 0; i < ArrivalTicks; i++) arrival[i] = yaw * Vector3.forward * (float)signedSpeed;
            Physics.SyncTransforms();
            PoseRidden(1f);
        }

        void Laden(bool laden)
        {
            RiderBox.enabled = laden;
            Slip(false);
            WheelBoxes(laden ? BoxClearanceM : 0.01f);
            if (laden)
            {
                Body.mass = (float)Data.Spec.MassKg;
                Body.centerOfMass = JsMirror.ToUnity(Data.Spec.ComM);
                Body.inertiaTensorRotation = ladenInertiaRotation;
                Body.inertiaTensor = ladenInertia;
            }
            else
            {
                Body.mass = (float)Data.Spec.BikeMassKg;
                Body.ResetCenterOfMass();
                Body.ResetInertiaTensor();
            }
        }

        /// <summary>The world point where the rider stands to get on (the spec's entry, on the ground).</summary>
        public Vector3 EntryWorld()
        {
            Vector3 p = transform.TransformPoint(Data.Entry);
            if (Ground(p + Vector3.up * 1.5f, out RaycastHit hit)) p.y = hit.point.y;
            return p;
        }

        static bool Ground(Vector3 from, out RaycastHit hit) =>
            Physics.Raycast(from, Vector3.down, out hit, 6f, GroundMask, QueryTriggerInteraction.Ignore);

        /// <summary>The floating origin moved every root object and body by <paramref name="delta"/>: rebase the samples.</summary>
        public void Shift(Vector3 delta)
        {
            liftFrom.position += delta;
            if (Rig != null) Rig.Shift(delta);
            previousBody.position += delta;
            currentBody.position += delta;
            lastPosition += delta;
        }

        // ---------------------------------------------------------------- frame

        void OnEnable()
        {
            all.Add(this);
            VehicleClock.Stepping += ToppleFallen;
            CityLight.BeamSources.Add(this);
            if (!OpenCity.Vehicles.StreetSmash.Riders.Contains(this)) OpenCity.Vehicles.StreetSmash.Riders.Add(this);
        }

        void OnDisable()
        {
            all.Remove(this);
            VehicleClock.Stepping -= ToppleFallen;
            CityLight.BeamSources.Remove(this);
            OpenCity.Vehicles.StreetSmash.Riders.Remove(this);
            VehicleClock.Release(this, true); // nothing steps physics from a teardown
        }

        // ---------------------------------------------------------------- street furniture (StreetSmash)

        // A ridden bike knocks bins, benches and signs and snaps lamps as a car does, at its own mass: the rider takes the jolt,
        // and a hard one (over the bike's crash limit, 4 m/s a bicycle, 6 a motorcycle) is the ordinary crash that throws them.
        bool OpenCity.Vehicles.ISmashRider.SmashActive => Ridden && !Crashed && !Fallen && Rig != null && Body != null && !Body.isKinematic && Model != null && Data != null;
        Rigidbody OpenCity.Vehicles.ISmashRider.SmashBody => Body;
        Transform OpenCity.Vehicles.ISmashRider.SmashModel => Model;
        Vector3 OpenCity.Vehicles.ISmashRider.SmashSize => Data != null ? Data.DimensionsM : new Vector3(0.7f, 1.2f, 2f);
        double OpenCity.Vehicles.ISmashRider.SmashMassKg => Data != null ? Data.Spec.MassKg : 100;
        float OpenCity.Vehicles.ISmashRider.SmashThrottle => (float)Controls.Throttle;

        void OpenCity.Vehicles.ISmashRider.SmashJolt(double deltaVMps)
        {
            if (Rig != null && Data != null && deltaVMps > 0) Rig.ReportImpact(deltaVMps * Data.Spec.MassKg, 1);
        }

        void OpenCity.Vehicles.ISmashRider.CollidersInto(List<Collider> into)
        {
            foreach (var c in Colliders) if (c != null) into.Add(c);
            if (RiderBox != null && !Colliders.Contains(RiderBox)) into.Add(RiderBox);
        }

        void OnDestroy()
        {
            ReleaseClock();
            Seam?.Detach(this);
            if (Model != null) Destroy(Model.gameObject);
            if (guard != null) Destroy(guard.gameObject);
        }

        void Update()
        {
            if (Rig == null) return;
            if (!Ridden)
            {
                if (Fallen) Model.SetPositionAndRotation(transform.position, transform.rotation);
                else if (Lifting)
                {
                    float u = Mathf.Clamp01((Time.time - liftStarted) / LiftSeconds);
                    PoseLift(u);
                    Lifting = u < 1f;
                }
                return;
            }
            if (Dismounting && !Seam.Busy) { ParkHere(); return; }
            bool busy = Seam != null && Seam.Busy && !Crashed;
            OnStand = Mathf.MoveTowards(OnStand, busy ? 1f : 0f, Time.deltaTime / StandSeconds);
            var intent = AcceptInput && !busy ? input.Read(Time.unscaledDeltaTime) : default;
            Intent = intent;
            if (intent.ToggleLights) Lights = !Lights;
            if (!Data.IsBicycle && (intent.GearUp || intent.GearDown)) { manualGears = true; pendingShift = intent.GearUp ? 1 : -1; }
            if (intent.Reset && (!Crashed || Seam == null || Seam.RiderOn)) { ResetUpright(); manualGears = false; }
            bool hold = busy;

            float dt = Mathf.Min(Time.deltaTime, MaxCatchUpSeconds);
            ClockSeconds = dt;
            accumulator += dt;
            double frameMs = 0;
            int ticks = 0;
            while (accumulator >= Step)
            {
                frameMs += TickOnce(intent, hold);
                ticks++;
                accumulator -= Step;
            }
            steppedFrame = Time.frameCount;
            VehicleClock.Alpha = (float)(accumulator / Step);
            if (Measure) FrameDtMs.Add(Time.unscaledDeltaTime * 1000f);
            if (Measure && ticks > 0)
            {
                FrameMs.Add((float)frameMs);
                FrameTicks.Add(ticks);
            }

            float alpha = (float)(accumulator / Step);
            if (Crashed) PoseCrashed(alpha);
            else PoseRidden(alpha);
            double brake = Math.Max(Controls.FrontBrake, Controls.RearBrake);
            Lamps.Set(Lights && !Crashed, Crashed ? 0 : brake);
            Audio?.Update(Rig.Output, Crashed ? 0 : Controls.Throttle, brake, !Crashed, Time.deltaTime);
            Seam?.Pose(this, Frame(alpha));

            if (Crashed && AutoRecover && Time.time - CrashTime > PlaceholderRiderSeam.RecoverSeconds && (Seam == null || !Seam.Busy))
            {
                // the rider is up and on foot: the bike stays where it lies, a plain dynamic body
                Ridden = false;
                Fallen = true;
                ReleaseClock();
            }
        }

        float TickOnce(in BikeIntent intent, bool hold)
        {
            long t0 = Stopwatch.GetTimestamp(), t1, t2;
            if (!Crashed)
            {
                // getting on or off: both brakes, nothing else
                Controls = hold ? new TwoWheelControls { FrontBrake = 1, RearBrake = 1 }
                    : BikeControls.From(intent, Rig.Output.SignedSpeedMps, manualGears, pendingShift);
                if (!hold && Aids != null) Controls = Aids.Apply(Controls, Rig.Output, Rig.SurfaceGrip);
                pendingShift = 0;
                Rig.Controls = Controls;
                Rig.Tick(Step);
                ScaleContactOffset();
                arrival[Ticks % ArrivalTicks] = Body.linearVelocity;
                t1 = Stopwatch.GetTimestamp();
                struck = false;
                VehicleClock.Simulate();
                t2 = Stopwatch.GetTimestamp();
                Rig.AfterSimulate();
                previousOut = currentOut;
                currentOut = Rig.Output;
            }
            else
            {
                Topple();
                t1 = Stopwatch.GetTimestamp();
                VehicleClock.Simulate();
                t2 = Stopwatch.GetTimestamp();
            }
            previousBody = currentBody;
            currentBody = new Pose(Body.position, Body.rotation);
            long t3 = Stopwatch.GetTimestamp();
            Ticks++;
            Vector3 p = Body.position;
            DistanceM += new Vector2(p.x - lastPosition.x, p.z - lastPosition.z).magnitude;
            lastPosition = p;
            float tick = Ms(t3 - t0);
            if (Measure)
            {
                TickMs.Add(tick);
                SimulateMs.Add(Ms(t2 - t1));
            }
            if (!Crashed)
            {
                float lean = Mathf.Abs((float)Rig.Output.LeanRad);
                if (lean > MaxAbsLeanRad) MaxAbsLeanRad = lean;
                if (struck && Ticks - hitTick > HitTicks)
                {
                    hitTick = Ticks;
                    tyresBeforeHit = (WorstTyreM, WorstTyreLeanRad, WorstTyreHoverM, WorstTyreEvenM, WorstTyreEvenHoverM, WorstTyreEvenAt);
                }
                if (Measure && Rig.Output.State != RiderState.Crashed) TrackTyres();
                if (Rig.Output.State == RiderState.Crashed) BeginCrash();
            }
            return tick;
        }

        /// <summary>Once its up axis is this low (64 degrees over) the bike lies on its bars and side; a crashed bike gets this long (s).</summary>
        const float LyingUp = 0.44f, ToppleSeconds = 8f;

        /// <summary>
        /// No bike stays standing on its tyres. A round tyre holds nothing up, but the crashed bike stands on the flat undersides
        /// of its wheel boxes: what those hold (the weight over half the tyre's width) is taken off it, plus a little, until it
        /// is well over. And it slips until it lies, for friction on a wall and on the ground at once would lock it half way.
        /// </summary>
        void Topple()
        {
            KeepOutOfCars();
            Vector3 up = Body.rotation * Vector3.up;
            bool falling = up.y > LyingUp && Time.time - CrashTime < ToppleSeconds;
            Slip(falling);
            if (!falling || up.y < 0.8f) return;
            float tilt = (Body.rotation * Vector3.right).y; // positive = over to the left, as the lean
            if (Mathf.Abs(tilt) > 0.1f) fallSide = Mathf.Sign(tilt);
            float half = 0.5f * (float)Math.Max(Data.FrontTyreWidthM, Data.RearTyreWidthM);
            Body.AddTorque(Body.rotation * Vector3.forward * (fallSide * Body.mass * (9.81f * half + 1f)), ForceMode.Force);
        }

        // left lying, whoever steps physics: the engine itself, or the clock of the cars and the other bikes, once a step
        void FixedUpdate()
        {
            if (Physics.simulationMode != SimulationMode.Script) ToppleFallen();
        }

        void ToppleFallen()
        {
            if (!Fallen) return;
            // between the engine's fixed steps the pose is interpolated; on the vehicles' clock it is that of the last tick
            var smooth = Physics.simulationMode == SimulationMode.Script ? RigidbodyInterpolation.None : RigidbodyInterpolation.Interpolate;
            if (Body.interpolation != smooth) Body.interpolation = smooth;
            Topple();
        }

        /// <summary>How fast a bike lying in a car's footprint is moved out of it (m a tick, 3 m/s).</summary>
        const float OutOfCarStep = 0.025f;

        /// <summary>
        /// A crashed bike never ends up under or inside a car. The car's collider starts a hand over the road and the bike's boxes are
        /// narrow and low, so at speed it slid under the rear and stayed wedged: the car could not back off it and nobody could reach
        /// the bike. Down to the road a car's outline is closed to a bike that has no rider: whatever of it is inside is moved out the
        /// shortest way, and goes no further in.
        /// </summary>
        void KeepOutOfCars()
        {
            foreach (var car in PlayerCar.Active)
            {
                if (car == null || car.Model == null || car.Data == null) continue;
                Vector3 to = Body.position - car.Model.position;
                if (Mathf.Abs(to.y) > 2f || new Vector2(to.x, to.z).magnitude > 5f) continue;
                if (!InFootprint(car, out Vector3 way, out float depth)) continue;
                Body.position += way * Mathf.Min(depth, OutOfCarStep);
                float into = Vector3.Dot(Body.linearVelocity, way);
                if (into < 0f) Body.linearVelocity -= way * into;
                WedgedM = Mathf.Max(WedgedM, depth);
            }
        }

        /// <summary>The deepest this bike was in a car's outline once it had crashed (m).</summary>
        public float WedgedM { get; private set; }

        /// <summary>Whether the bike's boxes overlap a car's outline on the ground (its length and width, seen from above), and the
        /// shortest way out of it.</summary>
        public bool InFootprint(PlayerCar car, out Vector3 way, out float depth)
        {
            way = Vector3.zero;
            depth = float.PositiveInfinity;
            Vector3 half = car.Data.DimensionsM * 0.5f;
            Vector3 carZ = Flat(car.Model.forward), carX = new Vector3(carZ.z, 0f, -carZ.x), bikeZ = Upright(Body.rotation) * Vector3.forward, bikeX = new Vector3(bikeZ.z, 0f, -bikeZ.x);
            for (int a = 0; a < 4; a++)
            {
                Vector3 axis = a == 0 ? carX : a == 1 ? carZ : a == 2 ? bikeX : bikeZ;
                float reach = half.x * Mathf.Abs(Vector3.Dot(carX, axis)) + half.z * Mathf.Abs(Vector3.Dot(carZ, axis)), min = float.PositiveInfinity, max = float.NegativeInfinity;
                foreach (var box in Colliders)
                {
                    if (box == RiderBox) continue;
                    Vector3 h = box.size * 0.5f;
                    float at = Vector3.Dot(Body.position + Body.rotation * box.center - car.Model.position, axis);
                    float r = h.x * Mathf.Abs(Vector3.Dot(Body.rotation * Vector3.right, axis)) + h.y * Mathf.Abs(Vector3.Dot(Body.rotation * Vector3.up, axis)) + h.z * Mathf.Abs(Vector3.Dot(Body.rotation * Vector3.forward, axis));
                    min = Mathf.Min(min, at - r);
                    max = Mathf.Max(max, at + r);
                }
                float plus = reach - min, minus = max + reach; // how far to go along the axis, and against it
                if (plus <= 0f || minus <= 0f) return false;
                if (Mathf.Min(plus, minus) >= depth) continue;
                depth = Mathf.Min(plus, minus);
                way = plus < minus ? axis : -axis;
            }
            return true;
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
        }

        static float Ms(long ticks) => (float)(ticks * 1000.0 / Stopwatch.Frequency);

        /// <summary>
        /// As VehicleRig: the boxes' contact offset grows with the distance a tick covers (x1.25 + 1 cm, 2..30 cm), so a fast bike
        /// meets a wall in the step it arrives instead of a step late and deep in it.
        /// </summary>
        void ScaleContactOffset()
        {
            float travel = Body.linearVelocity.magnitude * (float)Step;
            float offset = Mathf.Clamp(travel * 1.25f + 0.01f, 0.02f, 0.3f);
            if (Mathf.Abs(offset - lastContactOffset) < 0.005f) return;
            lastContactOffset = offset;
            foreach (var box in Colliders) box.contactOffset = offset;
        }

        void BeginCrash(bool riderless = false)
        {
            Crashed = true;
            if (!riderless) EverCrashed = true;
            CrashTime = Time.time;
            CrashCause = Rig.Output.CrashCause;
            if (CrashCause == TwoWheelCrashCause.Impact && Ticks - hitTick <= HitTicks)
            {
                float now = Mathf.Max(WorstTyreEvenM, WorstTyreEvenHoverM);
                WorstTyreCrashM = now > Mathf.Max(tyresBeforeHit.even, tyresBeforeHit.evenHover) ? now : 0f;
                (WorstTyreM, WorstTyreLeanRad, WorstTyreHoverM, WorstTyreEvenM, WorstTyreEvenHoverM, WorstTyreEvenAt) = tyresBeforeHit;
            }
            Vector3 velocity = Body.linearVelocity;
            // into a wall: the rider flies on with what the bike arrived with, not with what the wall has left of it
            if (CrashCause == TwoWheelCrashCause.Impact)
                foreach (Vector3 v in arrival) if (v.sqrMagnitude > velocity.sqrMagnitude) velocity = v;
            CrashSpeedMps = new Vector2(velocity.x, velocity.z).magnitude;
            float lean = (float)Rig.Output.LeanRad, rate = (float)Rig.Output.LeanRateRadS;
            // the body takes the model's lean as its own roll; from here PhysX alone moves it
            Quaternion rolled = Body.rotation * Quaternion.AngleAxis(lean * Mathf.Rad2Deg, Vector3.forward);
            Vector3 forward = rolled * Vector3.forward;
            fallSide = lean >= 0f ? 1f : -1f;
            float push = Mathf.Abs(rate) < 0.4f ? 0.6f * fallSide : 0f;
            Body.rotation = rolled;
            transform.rotation = rolled;
            Body.angularVelocity += forward * (rate + push);
            Laden(false);
            lastContactOffset = 0.01f;
            foreach (var box in Colliders) box.contactOffset = lastContactOffset;
            WheelBoxesToGround();
            Physics.SyncTransforms();
            previousBody = currentBody = new Pose(Body.position, rolled);
            Audio?.Silence();
            Audio?.Crash(CrashSpeedMps);
            if (riderless)
            {
                Debug.Log($"[two-wheel] {Data.Id} left riderless at {CrashSpeedMps:0.0} m/s: it falls where it goes");
                return;
            }
            Debug.Log($"[two-wheel] {Data.Id} crashed ({CrashCause}) at {CrashSpeedMps:0.0} m/s");
            Seam?.Crash(this, velocity);
            CrashedEvent?.Invoke(this);
        }

        /// <summary>
        /// Lane polish-3: the rider is gone from the saddle (he died on it, a ragdoll now): the bike goes over as in a crash, keeps the
        /// speed it had and rolls or slides on by itself, and is left where it ends up (<see cref="Fallen"/>: no rider, no clock, the
        /// lamps off). The rider is the caller's; the seam is not told (no crash throw, no getting up).
        /// </summary>
        public void Abandon()
        {
            if (!Ridden) return;
            if (!Crashed) BeginCrash(true);
            Ridden = false;
            Fallen = true;
            Dismounting = false;
            ReleaseClock();
            Lamps?.Set(false, 0);
        }

        void PoseRidden(float alpha)
        {
            Pose p = Rig.ModelPose(alpha);
            float stand = StandWeight;
            if (stand > 0f)
            {
                Pose s = StandPose(Vector3.Lerp(previousBody.position, currentBody.position, alpha), Quaternion.Slerp(previousBody.rotation, currentBody.rotation, alpha));
                p = new Pose(Vector3.Lerp(p.position, s.position, stand), Quaternion.Slerp(p.rotation, s.rotation, stand));
            }
            Model.SetPositionAndRotation(p.position, p.rotation);
            foreach (var n in nodes)
            {
                Pose local = Rig.NodePose(n.Node, alpha, n.Rest);
                n.T.SetLocalPositionAndRotation(local.position, local.rotation);
            }
            if (kickstand != null) kickstand.localRotation = stand > 0f ? Quaternion.Slerp(kickRest, kickDown, stand) : kickRest;
        }

        float StandWeight => OnStand * OnStand * (3f - 2f * OnStand);

        void PoseCrashed(float alpha)
        {
            Vector3 position = Vector3.Lerp(previousBody.position, currentBody.position, alpha);
            Quaternion rotation = Quaternion.Slerp(previousBody.rotation, currentBody.rotation, alpha);
            Model.SetPositionAndRotation(position, rotation);
        }

        BikeRiderFrame Frame(float alpha)
        {
            float Mix(double a, double b) => (float)(a + (b - a) * alpha);
            return new BikeRiderFrame
            {
                SpeedMps = Mix(previousOut.SignedSpeedMps, currentOut.SignedSpeedMps),
                LeanRad = Mathf.Lerp(Mix(previousOut.LeanRad, currentOut.LeanRad), StandLeanRad, StandWeight),
                SteerRad = Mix(previousOut.SteerRad, currentOut.SteerRad),
                PitchRad = Mix(previousOut.PitchRad, currentOut.PitchRad),
                CrankRad = (float)currentOut.CrankRad,
                CadenceRpm = (float)currentOut.CadenceRpm,
                Throttle = (float)Controls.Throttle,
                Brake = (float)Math.Max(Controls.FrontBrake, Controls.RearBrake),
                State = Crashed ? RiderState.Crashed : currentOut.State,
            };
        }

        // ---------------------------------------------------------------- contact measures

        public void ResetContacts()
        {
            WorstContactM = WorstTyreM = WorstTyreHoverM = WorstTyreEvenM = WorstTyreEvenHoverM = WorstTyreCrashM = 0f;
            WorstTyreLeanRad = 0f;
            WorstContactWith = WorstTyreEvenAt = "";
            ContactsSeen = 0;
        }

        void OnCollisionEnter(Collision collision) => TrackContacts(collision);
        void OnCollisionStay(Collision collision) => TrackContacts(collision);

        Collider touching;
        /// <summary>What the body touched last while measured ("" = nothing yet or gone).</summary>
        public string LastContactWith => touching != null ? $"{touching.name} of {touching.transform.root.name}" : "";

        void TrackContacts(Collision collision)
        {
            if (!Measure) return;
            Vector3 push = collision.impulse;
            push.y = 0f;
            struck |= push.sqrMagnitude > Body.mass * Body.mass; // pushed sideways by more than 1 m/s: no road does that
            int n = collision.GetContacts(contacts);
            for (int i = 0; i < n; i++)
            {
                ContactsSeen++;
                touching = contacts[i].otherCollider;
                float depth = -contacts[i].separation;
                if (depth > WorstContactM)
                {
                    WorstContactM = depth;
                    WorstContactWith = (contacts[i].thisCollider != null ? contacts[i].thisCollider.name : "?") + " / " +
                        (contacts[i].otherCollider != null ? contacts[i].otherCollider.name : "?");
                }
            }
        }

        /// <summary>
        /// The posed tyres against the ground under them, every tick: the model at this tick (alpha 1), each wheel's hub and axle
        /// from its node, the tyre as a torus (wheel radius, the spec tyre's crown radius); its lowest point along the ground
        /// normal against a ray hit. Penetration and hover are both kept (a wheel in the air is skipped).
        /// </summary>
        void TrackTyres()
        {
            PoseRidden(1f);
            // the wheel a wheelie or a stoppie holds up is off the road though its ray still meets it
            Tyre(wheelF, Data.FrontRadiusM, Data.FrontCrownM, Rig.Output.Front.Grounded && Rig.Output.State != RiderState.Wheelie);
            Tyre(wheelR, Data.RearRadiusM, Data.RearCrownM, Rig.Output.Rear.Grounded && Rig.Output.State != RiderState.Stoppie);
        }

        /// <summary>Whether the ground <paramref name="ahead"/> of the hub lies on the plane the ray under it hit.</summary>
        bool Even(Vector3 hub, in RaycastHit under, float ahead)
        {
            Vector3 at = hub + Vector3.ProjectOnPlane(Model.forward, Vector3.up).normalized * ahead + Vector3.up * 0.5f;
            return Physics.Raycast(at, Vector3.down, out RaycastHit hit, Mathf.Abs(ahead) + 1.5f, GroundMask, QueryTriggerInteraction.Ignore)
                && Mathf.Abs(Vector3.Dot(hit.point - under.point, under.normal)) < 0.01f;
        }

        void Tyre(Transform wheel, float radius, float crown, bool grounded)
        {
            if (wheel == null || !grounded) return;
            Vector3 hub = wheel.position, axle = wheel.right;
            if (!Physics.Raycast(hub + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, radius + 1.5f, GroundMask, QueryTriggerInteraction.Ignore)) return;
            Vector3 n = hit.normal;
            Vector3 down = -n - Vector3.Dot(-n, axle) * axle;
            if (down.sqrMagnitude < 1e-8f) return;
            Vector3 lowest = hub + down.normalized * (radius - crown) - n * crown;
            float gap = Vector3.Dot(lowest - hit.point, n);
            if (-gap > WorstTyreM) { WorstTyreM = -gap; WorstTyreLeanRad = (float)Rig.Output.LeanRad; }
            if (gap > WorstTyreHoverM) WorstTyreHoverM = gap;
            if (!Even(hub, hit, radius) || !Even(hub, hit, -radius)) return;
            if (Mathf.Abs(gap) > Mathf.Max(WorstTyreEvenM, WorstTyreEvenHoverM))
            {
                var o = Rig.Output;
                WorstTyreEvenAt = FormattableString.Invariant($"{wheel.name} {gap * 100:0.0} cm, {o.State}, {o.SignedSpeedMps:0.0} m/s, lean {o.LeanRad:0.00}, pitch {o.PitchRad:0.0000}, loads {o.Front.NormalLoadN:0} and {o.Rear.NormalLoadN:0} N, travel {o.Front.CompressionM * 100:0.0} and {o.Rear.CompressionM * 100:0.0} cm, throttle {Controls.Throttle:0.0}, brake {Controls.FrontBrake:0.0}");
            }
            WorstTyreEvenM = Mathf.Max(WorstTyreEvenM, -gap);
            WorstTyreEvenHoverM = Mathf.Max(WorstTyreEvenHoverM, gap);
        }

        // ---- IBeamSource: the motorcycle's head lamp borrows a pooled spot light (CityLight.UpdateBeams), as PlayerCar ----
        public bool BeamLit => Lights && Ridden && !Crashed && !Data.IsBicycle && isActiveAndEnabled;
        public Vector3 BeamPoint => Model.TransformPoint(Data.HardPoint("lampHead", new Vector3(0f, 0.9f, 0.5f)));
        public Vector3 BeamForward => Model.forward;
    }
}
