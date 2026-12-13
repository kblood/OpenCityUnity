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
    /// <summary>
    /// A rideable two-wheeler (Tallow bicycle, Basalt 650 motorcycle): a GameSystems <see cref="TwoWheelRig"/> on a PhysX body
    /// plus its model, lamps, beam, sound and the rider hand-over seam (<see cref="IBikeRiderSeam"/>).
    ///
    /// Body: the Rigidbody's origin is the model's ground origin (midway between the tyre contacts). Its colliders are boxes,
    /// upright in the body frame: one per wheel (tyre width, from 0.12 m over the ground to the top of the tyre, the axle +/- the
    /// wheel radius long), the frame (the Body part's bounds), the handlebar and, while ridden, the rider's volume (seat to head,
    /// shoulder wide). The ray springs of the core carry the bike; the boxes meet walls, kerbs and other bodies. The rig strips
    /// roll every tick, so the body stays upright and the lean is the model's (TwoWheelRig.ModelPose). Body and model are on
    /// <see cref="PhysicsLayers.Vehicle"/>.
    ///
    /// Clock rule (one physics clock, never two): a ridden bike owns the 120 Hz scripted clock exactly as PlayerCar does
    /// (SimulationMode.Script; per tick Rig.Tick, Physics.Simulate(1/120), Rig.AfterSimulate; catch-up capped at 0.25 s a frame;
    /// the model interpolated between the last two ticks). At most one bike owns it (a static owner). Mounting is refused while any
    /// PlayerCar is enabled (PlayerCar steps physics itself and cannot be edited to share) or while physics is already in Script
    /// mode under another owner; a car enabled while a bike is ridden makes the bike hand the clock back and park
    /// (logged as an error). A parked bike is kinematic, owns no clock and is posed once on its stand; a bike that fell and was
    /// left lies as a plain dynamic body simulated by whoever owns physics. Releasing the clock restores the mode from before.
    ///
    /// Crash: when the core reports RiderState.Crashed the bike stops being driven: the rig is no longer ticked, the body takes
    /// the model's lean (and lean rate) as its own roll, the rider's box goes, the mass drops to the bike's own and PhysX lets it
    /// fall over and lie down; the model then follows the body.
    /// </summary>
    [DefaultExecutionOrder(-190)]
    public sealed class PlayerBike : MonoBehaviour, CityLight.IBeamSource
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
        /// <summary>Box bottoms over the ground at ride height (m): above full fork compression, below a kerb's top.</summary>
        public const float BoxClearanceM = 0.12f;
        /// <summary>Wheel rays and the ground under a parked bike: every default layer but the vehicles'.</summary>
        public static int GroundMask => Physics.DefaultRaycastLayers & ~(1 << Layer);

        static PhysxVehiclePhysics physics;
        static PlayerBike clockOwner;
        static SimulationMode savedMode;
        static readonly List<PlayerBike> all = new List<PlayerBike>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            physics = null;
            clockOwner = null;
            all.Clear();
        }

        public static IReadOnlyList<PlayerBike> All => all;
        public static PlayerBike ClockOwner => clockOwner;

        public BikeData Data { get; private set; }
        public TwoWheelRig Rig { get; private set; }
        public Rigidbody Body { get; private set; }
        public Transform Model { get; private set; }
        public BikeLamps Lamps { get; private set; }
        public BikeAudio Audio { get; private set; }
        public IBikeRiderSeam Seam { get; private set; }
        public string Tier { get; private set; }
        public readonly List<BoxCollider> Colliders = new List<BoxCollider>();
        public BoxCollider RiderBox { get; private set; }

        public bool Ridden { get; private set; }
        public bool Crashed { get; private set; }
        /// <summary>Down after a crash and left there (no rider, no clock): a plain dynamic body.</summary>
        public bool Fallen { get; private set; }
        public bool Parked => !Ridden && !Fallen;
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
        public int ContactsSeen { get; private set; }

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
        float lastContactOffset = -1f;
        int carCheckFrame;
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
            var material = new PhysicsMaterial("bike body")
            {
                dynamicFriction = Friction, staticFriction = Friction, bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Average, bounceCombine = PhysicsMaterialCombine.Minimum,
            };
            Vector3 fa = Data.FrontAxle, ra = Data.RearAxle;
            float rf = Data.FrontRadiusM, rr = Data.RearRadiusM;
            Box("Wheel F box", new Vector3(0f, (BoxClearanceM + 2f * rf) * 0.5f, fa.z), new Vector3(Data.FrontTyreWidthM, 2f * rf - BoxClearanceM, 2f * rf), material);
            Box("Wheel R box", new Vector3(0f, (BoxClearanceM + 2f * rr) * 0.5f, ra.z), new Vector3(Data.RearTyreWidthM, 2f * rr - BoxClearanceM, 2f * rr), material);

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

        static bool AnyCarEnabled()
        {
            foreach (var car in FindObjectsByType<PlayerCar>(FindObjectsSortMode.None))
                if (car != null && car.isActiveAndEnabled) return true;
            return false;
        }

        bool TakeClock()
        {
            if (clockOwner == this) return true;
            if (clockOwner != null) { Problem = $"the {clockOwner.Data.Id} already owns the physics clock"; return false; }
            if (AnyCarEnabled()) { Problem = "a PlayerCar is enabled and steps physics itself; a bike cannot be ridden alongside it"; return false; }
            if (Physics.simulationMode == SimulationMode.Script) { Problem = "physics is already in Script mode under another owner"; return false; }
            savedMode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            clockOwner = this;
            accumulator = 0;
            return true;
        }

        void ReleaseClock()
        {
            if (clockOwner != this) return;
            Physics.simulationMode = savedMode;
            clockOwner = null;
        }

        // ---------------------------------------------------------------- states

        /// <summary>Parks the bike at <paramref name="position"/> (ground origin): kinematic, on its stand, no clock.</summary>
        public void Park(Vector3 position, Quaternion rotation)
        {
            ReleaseClock();
            Ridden = Crashed = Fallen = false;
            RiderBox.enabled = false;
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
            Quaternion lean = Quaternion.AngleAxis(StandLeanRad * Mathf.Rad2Deg, Vector3.forward);
            float lift = (float)Rig.CrownLiftM(StandLeanRad);
            Model.SetPositionAndRotation(transform.position + transform.up * lift, transform.rotation * lean);
        }

        /// <summary>
        /// Gets on (the rider seam hands the player over; <paramref name="player"/> is hidden by the placeholder). Refused (false,
        /// <see cref="Problem"/>) when the clock cannot be taken (see the class's clock rule).
        /// </summary>
        public bool Mount(GameObject player, bool instant = false)
        {
            if (Ridden) return true;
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
            Fallen = Crashed = false;
            Laden(true);
            if (kickstand != null) kickstand.localRotation = kickRest;
            Place(at, yaw, 0);
            OnFoot = player;
            Ridden = true;
            manualGears = false;
            if (Seam == null) { Seam = BikeRiderSeams.Create(this); Seam.Attach(this); }
            Seam.Mount(this, instant);
            return true;
        }

        /// <summary>Gets off below <see cref="DismountBelowMps"/> (false otherwise) and parks the bike where it stands.</summary>
        public bool Dismount()
        {
            if (!Ridden || Crashed) return false;
            if (Mathf.Abs((float)Rig.Output.SignedSpeedMps) > DismountBelowMps) return false;
            Seam?.Dismount(this);
            Vector3 at = Body.position;
            if (Ground(at + Vector3.up * 1.5f, out RaycastHit hit)) at.y = hit.point.y;
            Park(at, Body.rotation);
            return true;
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
            Physics.SyncTransforms();
            PoseRidden(1f);
        }

        void Laden(bool laden)
        {
            RiderBox.enabled = laden;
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
            if (Rig != null) Rig.Shift(delta);
            previousBody.position += delta;
            currentBody.position += delta;
            lastPosition += delta;
        }

        // ---------------------------------------------------------------- frame

        void OnEnable()
        {
            all.Add(this);
            CityLight.BeamSources.Add(this);
        }

        void OnDisable()
        {
            all.Remove(this);
            CityLight.BeamSources.Remove(this);
            ReleaseClock();
        }

        void OnDestroy()
        {
            ReleaseClock();
            Seam?.Detach(this);
            if (Model != null) Destroy(Model.gameObject);
        }

        void Update()
        {
            if (Rig == null) return;
            if (!Ridden)
            {
                if (Fallen) Model.SetPositionAndRotation(transform.position, transform.rotation);
                return;
            }
            if (clockOwner != this || (++carCheckFrame % 15 == 0 && AnyCarEnabled()))
            {
                Debug.LogError($"[two-wheel] {Data.Id}: the physics clock is no longer the bike's (a PlayerCar was enabled?); parking it");
                Park(Body.position, Body.rotation);
                return;
            }
            bool busy = Seam != null && Seam.Busy && !Crashed;
            var intent = AcceptInput && !busy ? input.Read(Time.unscaledDeltaTime) : default;
            Intent = intent;
            if (intent.ToggleLights) Lights = !Lights;
            if (!Data.IsBicycle && (intent.GearUp || intent.GearDown)) { manualGears = true; pendingShift = intent.GearUp ? 1 : -1; }
            if (intent.Reset) { ResetUpright(); manualGears = false; }

            float dt = Mathf.Min(Time.deltaTime, MaxCatchUpSeconds);
            accumulator += dt;
            double frameMs = 0;
            int ticks = 0;
            while (accumulator >= Step)
            {
                frameMs += TickOnce(intent);
                ticks++;
                accumulator -= Step;
            }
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
                Body.interpolation = RigidbodyInterpolation.Interpolate;
            }
        }

        float TickOnce(in BikeIntent intent)
        {
            long t0 = Stopwatch.GetTimestamp(), t1, t2;
            if (!Crashed)
            {
                Controls = BikeControls.From(intent, Rig.Output.SignedSpeedMps, manualGears, pendingShift);
                pendingShift = 0;
                Rig.Controls = Controls;
                Rig.Tick(Step);
                ScaleContactOffset();
                t1 = Stopwatch.GetTimestamp();
                Physics.Simulate((float)Step);
                t2 = Stopwatch.GetTimestamp();
                Rig.AfterSimulate();
                previousOut = currentOut;
                currentOut = Rig.Output;
            }
            else
            {
                t1 = Stopwatch.GetTimestamp();
                Physics.Simulate((float)Step);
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
                if (Measure) TrackTyres();
                if (Rig.Output.State == RiderState.Crashed) BeginCrash();
            }
            return tick;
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

        void BeginCrash()
        {
            Crashed = true;
            EverCrashed = true;
            CrashTime = Time.time;
            CrashCause = Rig.Output.CrashCause;
            CrashSpeedMps = (float)Math.Max(previousOut.SpeedMps, Rig.Output.SpeedMps);
            Vector3 velocity = Body.linearVelocity;
            float lean = (float)Rig.Output.LeanRad, rate = (float)Rig.Output.LeanRateRadS;
            // the body takes the model's lean as its own roll; from here PhysX alone moves it
            Quaternion rolled = Body.rotation * Quaternion.AngleAxis(lean * Mathf.Rad2Deg, Vector3.forward);
            Vector3 forward = rolled * Vector3.forward;
            float push = Mathf.Abs(rate) < 0.4f ? 0.6f * (lean >= 0f ? 1f : -1f) : 0f;
            Body.rotation = rolled;
            transform.rotation = rolled;
            Body.angularVelocity += forward * (rate + push);
            Laden(false);
            Physics.SyncTransforms();
            previousBody = currentBody = new Pose(Body.position, rolled);
            Audio?.Silence();
            Audio?.Crash(CrashSpeedMps);
            Debug.Log($"[two-wheel] {Data.Id} crashed ({CrashCause}) at {CrashSpeedMps:0.0} m/s");
            Seam?.Crash(this, velocity);
            CrashedEvent?.Invoke(this);
        }

        void PoseRidden(float alpha)
        {
            Pose p = Rig.ModelPose(alpha);
            Model.SetPositionAndRotation(p.position, p.rotation);
            foreach (var n in nodes)
            {
                Pose local = Rig.NodePose(n.Node, alpha, n.Rest);
                n.T.SetLocalPositionAndRotation(local.position, local.rotation);
            }
            if (kickstand != null) kickstand.localRotation = kickRest;
        }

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
                LeanRad = Mix(previousOut.LeanRad, currentOut.LeanRad),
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
            WorstContactM = WorstTyreM = WorstTyreHoverM = 0f;
            WorstTyreLeanRad = 0f;
            WorstContactWith = "";
            ContactsSeen = 0;
        }

        void OnCollisionEnter(Collision collision) => TrackContacts(collision);
        void OnCollisionStay(Collision collision) => TrackContacts(collision);

        void TrackContacts(Collision collision)
        {
            if (!Measure) return;
            int n = collision.GetContacts(contacts);
            for (int i = 0; i < n; i++)
            {
                ContactsSeen++;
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
            Tyre(wheelF, Data.FrontRadiusM, Data.FrontCrownM, Rig.Output.Front.Grounded);
            Tyre(wheelR, Data.RearRadiusM, Data.RearCrownM, Rig.Output.Rear.Grounded);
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
        }

        // ---- IBeamSource: the motorcycle's head lamp borrows a pooled spot light (CityLight.UpdateBeams), as PlayerCar ----
        public bool BeamLit => Lights && Ridden && !Crashed && !Data.IsBicycle && isActiveAndEnabled;
        public Vector3 BeamPoint => Model.TransformPoint(Data.HardPoint("lampHead", new Vector3(0f, 0.9f, 0.5f)));
        public Vector3 BeamForward => Model.forward;
    }
}
