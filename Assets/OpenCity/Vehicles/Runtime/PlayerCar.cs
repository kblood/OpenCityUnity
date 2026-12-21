using System.Collections.Generic;
using System.Diagnostics;
using GameSystems.Vehicles;
using GameSystems.Vehicles.Unity;
using OpenCity.Look;
using OpenCity.Tiers;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// The player's car (lane U5): a GameSystems <see cref="VehicleRig"/> (PhysX body driven by the ported chassis solver) plus
    /// its carkit model, dents, lamps, beam and engine sound.
    ///
    /// Timestep (SLICE_PLAN §3 Vehicles): the whole PhysX scene steps at 120 Hz, the browser's FIXED_STEP (1/120) and the
    /// solver's own step, so every tick is one solver tick and one PhysX step, as in the browser's Jolt loop (no sub-stepping, no
    /// second clock). While there is a car, physics runs in <see cref="SimulationMode.Script"/> on the shared <see cref="VehicleClock"/>:
    /// each tick calls the solver (forces for the coming step), Physics.Simulate(1/120), then the crash bookkeeping, so the
    /// order matches the browser's (solver, step, read back) and the cost of the PhysX step is measured on its own. Catch-up is
    /// capped at 0.25 s a frame (the browser's cap). The model is interpolated between the last two ticks. Measured on the
    /// downtown lap (docs/evidence/u5): see the record in SLICE_PLAN §6 for the per-frame cost.
    /// Dents (U5 follow-up): a crumple is queued (<see cref="DentBinding.Queue"/>), crushed on a worker thread and uploaded a few
    /// milliseconds a frame at most (<see cref="DentBinding.Pump"/>, <see cref="DentBudgetMs"/>), as the browser's dent queue
    /// spreads it, instead of 19-82 ms in the frame of the crash.
    /// Paint: the browser's per-car paint (vehicles/index.js spawn: '#396c6b' unless the caller picks one) replaces the model's.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public sealed class PlayerCar : MonoBehaviour, CityLight.IBeamSource
    {
        public const double Step = VehicleDynamics.Step;
        public const float MaxCatchUpSeconds = 0.25f;
        /// <summary>
        /// The chassis layer: <see cref="PhysicsLayers.Vehicle"/>, so traffic and pedestrians can sense the car. The wheel and
        /// impact rays skip the car's own body (VehicleRig's ray filter); the chase camera's sweep leaves the layer out.
        /// </summary>
        public const int Layer = PhysicsLayers.Vehicle;
        /// <summary>The browser's default car paint (src/game/vehicles/index.js spawn).</summary>
        public const string DefaultPaint = "#396c6b";
        /// <summary>Main-thread milliseconds a frame for dent uploads (the browser's dent queue budget is 3 ms for every car).</summary>
        public static double DentBudgetMs = 2.0;
        /// <summary>The browser's PhysX/Jolt surface (physics.js): friction 0.65, no restitution.</summary>
        public const float Friction = 0.65f;

        static PhysxVehiclePhysics physics;
        /// <summary>
        /// The enabled player cars. They share one clock (lane U5e: several parked cars the player can get into): the first of them
        /// to update in a frame runs the frame's ticks for all, each tick every car's solver, one Physics.Simulate, every car's
        /// crash bookkeeping. With one car that is the same order, timing and numbers as before. While a bike is ridden it runs the
        /// ticks (<see cref="VehicleClock.Owner"/>) and the cars stand braked in them.
        /// </summary>
        static readonly List<PlayerCar> active = new List<PlayerCar>();
        /// <summary>
        /// The cars a step goes over, copied from <see cref="active"/>: a crash can add a car while they step (a rammed driver's
        /// car turned into a real one, DriverReactions.Rammed from <see cref="Impact"/>), which threw out of the loop over the list.
        /// </summary>
        static readonly List<PlayerCar> stepping = new List<PlayerCar>();

        static List<PlayerCar> Stepping()
        {
            stepping.Clear();
            stepping.AddRange(active);
            return stepping;
        }
        /// <summary>The enabled cars (read only).</summary>
        public static IReadOnlyList<PlayerCar> Active => active;
        static double accumulator;
        static int steppedFrame = -1;
        static readonly VehicleControls Held = new VehicleControls(0, 1, 0, 1, true);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            physics = null;
            active.Clear();
            accumulator = 0;
            steppedFrame = -1;
            Coasted = 0;
        }

        public CarCatalog.CarData Data { get; private set; }
        public VehicleRig Rig { get; private set; }
        /// <summary>
        /// The width of the car's body (its chassis collider), without the mirrors: what other road users must keep clear of. The box
        /// truck's mirrors stand 0.33 m out each side of a 2.44 m body (<see cref="CarCatalog.CarData.DimensionsM"/> is 3.11 m), above a
        /// passing car's roof, so the traffic kit seeing them put the truck parked at the kerb into the lane beside it.
        /// </summary>
        public float BodyWidthM => Rig != null && Rig.Tuning != null ? (float)Rig.Tuning.ChassisSizeM.X : Data.DimensionsM.x;
        public Transform Model { get; private set; }
        public CarkitVisual Visual { get; private set; }
        public DentBinding Dents { get; private set; }
        /// <summary>The bonnet, bumpers, doors, panes and lamps that open, crack or fall off (the browser's damage rig).</summary>
        public DamagePartsBinding Parts { get; private set; }
        /// <summary>The damage stages over the rig's damage (lane car-damage, GameSystems <see cref="CarBurn"/>): smoke, misfire and power
        /// loss, the fuel tank leak, the fire and the wreck. The crashes add to the same state.</summary>
        public CarBurn Burn { get; private set; }
        /// <summary>The car blew up: a burnt-out wreck nobody drives (<see cref="CarEntry"/> offers no seat in it).</summary>
        public bool Wrecked => Burn != null && Burn.Exploded;
        /// <summary>The tyres' damage: shots and spike strips (lane police-escalation, BACKLOG 40).</summary>
        public CarTyres Tyres { get; private set; }
        int partsHits = -1;
        double partsZones = -1;
        public string Quality { get; private set; }

        public bool AcceptInput = true;
        /// <summary>Lane U5e (CarEntry): held parked (no throttle, full brake, handbrake, first gear) whatever the input says,
        /// while the player walks to the door, climbs in or out.</summary>
        public bool Parked;
        public bool Running = true;
        /// <summary>Lane car-dive (BACKLOG 46): nobody at the wheel of a moving car (the player dived out). It rolls on with no throttle,
        /// a touch of drag (<see cref="CoastBrake"/>) and the wheel straight until it is slower than <see cref="CoastStop"/>, then stands
        /// parked (<see cref="Parked"/> on, this off). Into whatever is in its way, it crashes like any car.</summary>
        public bool Driverless;
        /// <summary>The coasting car's brake (0..1): about 1.2 m/s^2 with the rolling and air drag, so a car left at 50 km/h rolls about 60-100 m.</summary>
        public const double CoastBrake = 0.12;
        /// <summary>A driverless car slower than this (m/s) has coasted to a stop.</summary>
        public const float CoastStop = 0.3f;
        /// <summary>Driverless cars that coasted to a stop by themselves.</summary>
        public static int Coasted { get; private set; }
        static readonly VehicleControls Coast = new VehicleControls(0, CoastBrake, 0, 1, false);
        public bool Lights;
        /// <summary>Lane parked-cars (BACKLOG 18): a parked car whose doors are locked. CarEntry passes it by; F at its driver's door
        /// breaks the side window (<see cref="CarBreakIn"/>), which unlocks it.</summary>
        public bool Locked;
        /// <summary>The car has an alarm, which a break-in sets off.</summary>
        public bool Alarmed;
        /// <summary>The alarm's flash: head, tail and indicator lamps lit while true, whatever the lights say.</summary>
        public bool Flash;
        /// <summary>
        /// BACKLOG 82: the indicator stalk and the hazard switch (GameSystems <see cref="IndicatorState"/>): Z / X (pad LB / RB) set a
        /// side, which cancels itself after the turn; B (pad LB + RB) the hazards. A side shows while the engine runs, the hazards always.
        /// </summary>
        public readonly IndicatorState Indicators = new IndicatorState();
        float indicatorYaw = float.NaN;
        public DrivingIntent Intent { get; private set; }
        public VehicleControls Controls { get; private set; }

        readonly DrivingInput input = new DrivingInput();
        // this frame's ticks, for this car's Update
        double frameMs;
        int ticks;
        int offsetChangesBefore;
        bool dentsWorking;
        CarEngineAudio engine;
        CarHorn horn;
        bool hornArmed;
        int previousGear;
        float shiftUntil;

        // ---- measurements (the drive smoke reads them) ----
        /// <summary>Per tick: solver + PhysX step + crash bookkeeping (ms).</summary>
        public readonly List<float> TickMs = new List<float>();
        /// <summary>Per tick: Physics.Simulate alone (ms).</summary>
        public readonly List<float> SimulateMs = new List<float>();
        /// <summary>Per rendered frame that ran at least one tick: the frame's whole physics time (ms) and its tick count.</summary>
        public readonly List<float> FrameMs = new List<float>();
        public readonly List<int> FrameTicks = new List<int>();
        /// <summary>Per measured frame, aligned with <see cref="FrameMs"/>: the dent work's main-thread share (ms).</summary>
        public readonly List<float> FrameDentMs = new List<float>();
        /// <summary>Every measured frame's whole duration (Time.unscaledDeltaTime, ms): stalls show here whatever caused them.</summary>
        public readonly List<float> FrameDtMs = new List<float>();
        /// <summary>
        /// Per measured frame, aligned with <see cref="FrameDtMs"/>: the CPU time (<see cref="CpuClock"/>) between this Update and
        /// the previous one, the whole process's (every thread: render, jobs, PhysX, audio) and the main thread's. A long frame with
        /// little process CPU was waiting (on the GPU, a present, or the OS holding the process), not computing.
        /// </summary>
        public readonly List<float> FrameCpuMs = new List<float>(), FrameMainMs = new List<float>();
        ulong frameProcess, frameThread;
        /// <summary>Per measured frame, aligned with <see cref="FrameDtMs"/>: the Stopwatch time of its Update.</summary>
        public readonly List<long> FrameStamp = new List<long>();
        /// <summary>
        /// FrameTimingManager's frames as they came in (a few frames late), keyed by their start on the Stopwatch clock: the render
        /// thread, the GPU and the present wait of each frame, so a long frame with little main-thread CPU names where it waited.
        /// </summary>
        public readonly List<(long start, float cpu, float main, float presentWait, float render, float gpu)> Timings =
            new List<(long, float, float, float, float, float)>();
        readonly FrameTiming[] timingScratch = new FrameTiming[8];
        double timingToStopwatch = -1;
        ulong lastTimingStart;
        bool crashedThisFrame, partsSynced;
        public bool Measure;

        /// <summary>What a measured tick was doing besides the step: the worst ticks are reported with these tags.</summary>
        public struct TickTag
        {
            public float SimulateMs, SpeedMps, ContactOffsetM;
            /// <summary>
            /// CPU time of the step (<see cref="CpuClock"/>): the main thread's and the whole process's (PhysX's workers too). A
            /// long step with little of either was held by the OS, not running. The contact reports' time after the step.
            /// </summary>
            public float ThreadMs, ProcessMs, ContactMs;
            public int ContactPairs;
            public long Tick, SincePlace;
            /// <summary>Garbage collections that ran during this tick's Physics.Simulate (any thread can start one).</summary>
            public int Gc;
            /// <summary>A dent crush was running on its worker thread during the step.</summary>
            public bool DentWorking, OffsetChanged;
            public int Touching;
        }
        /// <summary>Per measured tick, aligned with <see cref="SimulateMs"/>.</summary>
        public readonly List<TickTag> TickTags = new List<TickTag>();
        /// <summary>
        /// Per measured frame, aligned with <see cref="FrameDtMs"/>: why the frame may be long, or null. A frame's dt holds the
        /// work done since the previous frame began, so a screenshot taken at the end of frame N or a teleport made after this
        /// component's Update in frame N lands in frame N+1's dt: <see cref="MarkFrame"/> tags that next frame.
        /// </summary>
        public readonly List<string> FrameTags = new List<string>();
        string pendingTag;
        int lastGcCount = -1;
        long placedTick;

        /// <summary>Tags the next measured frame (a screenshot, a teleport) so its length can be attributed.</summary>
        public void MarkFrame(string tag) => pendingTag = pendingTag == null ? tag : pendingTag + "+" + tag;

        /// <summary>The crash bookkeeping's events (onsets, crumples, damage), in order: the wall crash, hit by hit.</summary>
        public struct CrashLogEntry
        {
            public long Tick;
            public int Crash;
            public bool Onset, Crumple;
            public double DeltaV, Speed, Damage, Health;
            public Vec3 LocalPoint, LocalNormal;
            public DamageZone Zone;
        }
        public readonly List<CrashLogEntry> CrashLog = new List<CrashLogEntry>();

        public int DentHits => Dents?.Hits ?? 0;
        /// <summary>Main-thread milliseconds of every dent pump so far, and the worst single frame's.</summary>
        public float DentMs { get; private set; }
        public float DentWorstFrameMs { get; private set; }
        public DentResult? LastDent => Dents?.LastResult;
        public string Paint { get; private set; }
        /// <summary>Every crash report of this car (a crumple, or more health damage): the crash id (negative for a prop) and its delta-v so
        /// far (m/s). One crash reports more than once while its delta-v grows; the session's driver injury pays each crash once.</summary>
        public event System.Action<int, double> Impact;

        /// <summary>The last crumple onset: speed into the surface (m/s) and the crash's delta-v.</summary>
        public double LastImpactSpeed { get; private set; }
        public double LastImpactDeltaV { get; private set; }

        /// <summary>A car <paramref name="id"/> with its model root at <paramref name="root"/>, ready to drive.</summary>
        public static PlayerCar Spawn(string id, Vector3 root, Quaternion rotation, string quality = null, string paint = DefaultPaint)
        {
            quality ??= QualityTiers.Current;
            var data = CarCatalog.Load(id);
            var prefab = CarCatalog.Model(id);
            if (prefab == null) throw new System.ArgumentException($"no Resources/CarModels/{id} model in the build (tools/fetch-vehicles.mjs, GlbImporter)");
            physics ??= new PhysxVehiclePhysics();
            // with its body: the rig's "GetComponent ?? AddComponent" never adds one in the editor (a missing component is not a C# null there)
            var go = new GameObject("Car " + id, typeof(Rigidbody));
            var car = go.AddComponent<PlayerCar>();
            car.Data = data;
            car.Quality = quality;
            car.Rig = go.AddComponent<VehicleRig>();
            var material = new PhysicsMaterial("car body")
            {
                dynamicFriction = Friction, staticFriction = Friction, bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Average, bounceCombine = PhysicsMaterialCombine.Minimum,
            };
            // The browser's player car: the high dynamics tier on HIGH, medium below (scripts/driving-smoke.mjs checks it).
            var tier = string.Equals(quality, "HIGH", System.StringComparison.OrdinalIgnoreCase) ? DynamicsTier.High : DynamicsTier.Medium;
            // every layer the default raycasts see, other cars included; the rig skips this car's own colliders
            car.Rig.Build(data.Tuning, physics, tier, material, Layer, Physics.DefaultRaycastLayers); // trunks too: a wheel that strikes one takes the tyre damage (its wheel rays never stand on a trunk, the body meets it first)
            // the crash impulse estimate's friction: physics.js gives every body 0.65, Jolt's geometric mean keeps it
            car.Rig.ContactFriction = Friction;
            car.Burn = new CarBurn(car.Rig.Damage);

            var model = Instantiate(prefab);
            model.name = "Car model " + id;
            foreach (var t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;
            car.Model = model.transform;
            car.Visual = new CarkitVisual(car.Model);
            car.SetPaint(paint);
            car.Parts = new DamagePartsBinding(car.Model, CarDamageRigs.For(id));
            car.Dents = new DentBinding(car.Model, CrumpleTier.ForQuality(quality.ToUpperInvariant()));
            car.Dents.Prepare(); // the per-car mesh copies now, not in the frame of the first crash
            // a lamp the crush broke stays dark when the lights come on (visuals.js onBreak)
            car.Dents.Broken = (renderer, slot, kind) => { if (kind == DentMeshKind.Lamp) car.Visual.BreakLamp(renderer, slot); };
            car.Tyres = new CarTyres(car);
            car.Place(root, rotation);
            car.SetupAudio();
            return car;
        }

        /// <summary>The car's paint as a CSS hex colour ('#396c6b'), or null for the model's own.</summary>
        public void SetPaint(string hex)
        {
            Paint = hex;
            if (hex != null && ColorUtility.TryParseHtmlString(hex, out Color c)) Visual.SetPaint(c);
            else Visual.SetPaint(null);
        }

        /// <summary>Puts the car (model root) at <paramref name="root"/>, at rest.</summary>
        public void Place(Vector3 root, Quaternion rotation)
        {
            Rig.Place(root, rotation);
            if (active.Count <= 1) accumulator = 0; // others keep the shared clock's phase
            Model.SetPositionAndRotation(root, rotation);
            placedTick = Rig.Ticks;
            MarkFrame("place");
        }

        /// <summary>The floating origin moved everything by <paramref name="delta"/>.</summary>
        public void Shift(Vector3 delta) => Rig.Shift(delta);

        void OnEnable()
        {
            if (!active.Contains(this)) active.Add(this);
            if (active.Count == 1) accumulator = 0;
            VehicleClock.Join(this);
            CityLight.BeamSources.Add(this);
            OpenCity.Weapons.PlayerWeapons.RoundHit += OnRound;
        }

        /// <summary>A player's round that ended on the world: the tyre of this car it went through (or ended by) is punctured.</summary>
        void OnRound(RaycastHit hit, Vector3 direction)
        {
            if (Tyres == null || Rig == null || Rig.Body == null || direction.sqrMagnitude < 1e-6f) return;
            Vector3 dir = direction.normalized;
            Vector3 from = hit.point - dir * hit.distance;
            // only a round that passes within 4 m of this car's middle
            Vector3 mid = Rig.Body.position;
            float along = Mathf.Clamp(Vector3.Dot(mid - from, dir), 0f, hit.distance);
            if ((from + dir * along - mid).sqrMagnitude > 16f) return;
            if (Tyres.ShotAlong(from, dir, hit.distance + 0.05f) < 0) Tyres.Shot(hit.point);
        }

        void OnDisable()
        {
            // a car resting far off (PlaySession.RestCars) or switched off stops its Update: its engine must not hold the last volume
            engine?.Silence();
            horn?.Silence();
            Tyres?.Silence();
            EngineGain = 0f;
            active.Remove(this);
            VehicleClock.Leave(this);
            CityLight.BeamSources.Remove(this);
            OpenCity.Weapons.PlayerWeapons.RoundHit -= OnRound;
        }

        void OnDestroy()
        {
            if (Model != null) Destroy(Model.gameObject);
        }

        /// <summary>The frame's input and ticks for every enabled car, once a frame (the first car's Update calls it).</summary>
        static void StepAll()
        {
            if (steppedFrame == Time.frameCount) return;
            steppedFrame = Time.frameCount;
            bool held = VehicleClock.Owner != null; // a ridden bike runs this frame's ticks
            bool measure = false;
            foreach (var car in Stepping())
            {
                car.frameMs = 0;
                car.ticks = 0;
                if (car == null || car.Rig == null) continue;
                car.Intent = car.AcceptInput && !held ? car.input.Read(Time.unscaledDeltaTime) : default;
                if (car.Intent.ToggleLights) car.Lights = !car.Lights;
                if (car.Intent.IndicateLeft) car.Indicators.Toggle(IndicatorSide.Left);
                if (car.Intent.IndicateRight) car.Indicators.Toggle(IndicatorSide.Right);
                if (car.Intent.ToggleHazards) car.Indicators.ToggleHazards();
                measure |= car.Measure;
            }
            if (held) return;
            accumulator += Mathf.Min(Time.deltaTime, MaxCatchUpSeconds);
            while (accumulator >= Step)
            {
                long t0 = Stopwatch.GetTimestamp();
                foreach (var car in Stepping())
                {
                    if (car == null || car.Rig == null) continue;
                    if (car.Driverless && !car.Parked && System.Math.Abs(car.Rig.SignedSpeed) < CoastStop)
                    {
                        car.Driverless = false;
                        car.Parked = true;
                        Coasted++;
                    }
                    car.Controls = car.Parked ? Held : car.Driverless ? Coast : DrivingControls.From(car.Intent, car.Rig.SignedSpeed);
                    car.offsetChangesBefore = car.Rig.ContactOffsetChanges;
                    car.Rig.RecordContacts = car.Measure;
                    // lane weather (BACKLOG 37): the wet road's grip (GameSystems WetRoad through CityWeather); the brakes stop
                    // on the tyres' grip, so a wet stop is longer by about 1 / grip
                    car.Rig.Step(car.Controls, car.Running, car.Power, Step, CityWeather.Grip);
                    car.dentsWorking = car.Dents != null && car.Dents.Working;
                }
                int gc0 = System.GC.CollectionCount(0);
                ulong thread0 = measure ? CpuClock.Thread() : 0, process0 = measure ? CpuClock.Process() : 0;
                long t1 = Stopwatch.GetTimestamp();
                VehicleClock.Simulate();
                long t2 = Stopwatch.GetTimestamp();
                ulong thread1 = measure ? CpuClock.Thread() : 0, process1 = measure ? CpuClock.Process() : 0;
                int gc = System.GC.CollectionCount(0) - gc0;
                foreach (var car in Stepping()) if (car != null && car.Rig != null) car.Rig.AfterSimulate(Step);
                long t3 = Stopwatch.GetTimestamp();
                float tick = Ms(t3 - t0), simulate = Ms(t2 - t1);
                foreach (var car in Stepping())
                {
                    if (car == null || car.Rig == null) continue;
                    car.frameMs += tick;
                    car.ticks++;
                    if (car.Measure) car.MeasureTick(tick, simulate, gc, CpuClock.Ms(thread1 - thread0), CpuClock.Ms(process1 - process0));
                    car.Crumple();
                    car.Tyres?.Tick(Step);
                }
                accumulator -= Step;
            }
            VehicleClock.Alpha = (float)(accumulator / Step);
        }

        /// <summary>The engine's share of its power this tick: the damage's power loss and misfire (<see cref="CarBurn.PowerScale"/>), none
        /// once it is dead or a wreck.</summary>
        public double Power => Burn == null ? 1 : Burn.PowerScale(Rig.Ticks, Data != null ? Data.Id : "");

        /// <summary>
        /// The burnt-out look of a wreck (lane car-damage): every material of the model near black and matt, no lamp lit, the glass
        /// sooted over. Per-renderer property blocks, so the shared materials and the other cars keep theirs.
        /// </summary>
        public void Char()
        {
            if (Model == null) return;
            var block = new MaterialPropertyBlock();
            foreach (var r in Model.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] == null) continue;
                    r.GetPropertyBlock(block, m);
                    float shade = 0.035f + 0.03f * Mathf.PerlinNoise(m * 0.37f, r.GetInstanceID() * 0.0013f);
                    block.SetColor(CharBaseId, new Color(shade * 1.1f, shade, shade * 0.9f, 1f));
                    block.SetColor(CharEmissionId, Color.black);
                    block.SetFloat(CharSmoothId, 0.12f);
                    block.SetFloat(CharMetallicId, 0.05f);
                    r.SetPropertyBlock(block, m);
                }
            }
            Lights = false;
            Indicators.Clear();
            Charred = true;
        }

        /// <summary><see cref="Char"/> ran.</summary>
        public bool Charred { get; private set; }

        static readonly int CharBaseId = Shader.PropertyToID("_BaseColor"), CharEmissionId = Shader.PropertyToID("_EmissionColor"),
            CharSmoothId = Shader.PropertyToID("_Smoothness"), CharMetallicId = Shader.PropertyToID("_Metallic");

        /// <summary>The cars' ticks of this frame after all: the bike that owned the clock parked without running any.</summary>
        internal static void StepFrame()
        {
            if (active.Count == 0) return;
            steppedFrame = -1;
            StepAll();
        }

        /// <summary>One tick of every car while a bike runs the clock: standing, full brake and handbrake, whatever they were doing.</summary>
        internal static void SolveStanding()
        {
            foreach (var car in active)
            {
                if (car.Rig == null) continue;
                car.Controls = Held;
                car.Rig.RecordContacts = false;
                car.Rig.Step(Held, car.Running, 1, Step);
            }
        }

        /// <summary>The crash bookkeeping of that tick (the bike may have hit a car).</summary>
        internal static void ReadStanding()
        {
            foreach (var car in active)
            {
                if (car.Rig == null) continue;
                car.Rig.AfterSimulate(Step);
                car.Crumple();
                car.Tyres?.Tick(Step); // a punctured tyre goes down while a bike owns the clock too
            }
        }

        void MeasureTick(float tick, float simulate, int gc, float threadMs, float processMs)
        {
            TickMs.Add(tick);
            SimulateMs.Add(simulate);
            TickTags.Add(new TickTag
            {
                SimulateMs = simulate, Tick = Rig.Ticks, SincePlace = Rig.Ticks - placedTick, Gc = gc,
                DentWorking = dentsWorking || (Dents != null && Dents.Working), OffsetChanged = Rig.ContactOffsetChanges != offsetChangesBefore,
                ContactOffsetM = Rig.ContactOffset, Touching = Rig.Touching, SpeedMps = Rig.Body.linearVelocity.magnitude,
                ThreadMs = threadMs, ProcessMs = processMs,
                ContactMs = (float)Rig.LastContactMs, ContactPairs = Rig.LastContactPairs,
            });
        }

        void Update()
        {
            if (Rig == null) return;
            StepAll();
            float dentMs = 0f;
            if (Dents != null)
            {
                long d0 = Stopwatch.GetTimestamp();
                Dents.Pump(DentBudgetMs);
                SyncParts(); // timed with the uploads: a part that opens or falls off is part of the dent's frame cost
                dentMs = Ms(Stopwatch.GetTimestamp() - d0);
                DentMs += dentMs;
                if (dentMs > DentWorstFrameMs) DentWorstFrameMs = dentMs;
            }
            int gcNow = System.GC.CollectionCount(0);
            if (lastGcCount >= 0 && gcNow != lastGcCount) MarkFrame("gc");
            lastGcCount = gcNow;
            if (Measure)
            {
                ulong process = CpuClock.Process(), thread = CpuClock.Thread();
                FrameDtMs.Add(Time.unscaledDeltaTime * 1000f);
                FrameTags.Add(pendingTag);
                FrameCpuMs.Add(frameProcess == 0 ? 0f : CpuClock.Ms(process - frameProcess));
                FrameMainMs.Add(frameThread == 0 ? 0f : CpuClock.Ms(thread - frameThread));
                frameProcess = process;
                frameThread = thread;
                FrameStamp.Add(Stopwatch.GetTimestamp());
                CaptureTimings();
            }
            pendingTag = null;
            // this Update's own events land in the next frame's dt (as a screenshot does): the crash onset and the dent and parts
            // work that follows it, so a long frame after a crash is named (lane U5 polish 2, the untagged Halden LOW frame)
            if (crashedThisFrame) MarkFrame("crash");
            if (partsSynced) MarkFrame("parts");
            if (dentMs > 0.5f) MarkFrame("dent");
            crashedThisFrame = partsSynced = false;
            if (Measure && (ticks > 0 || dentMs > 0.05f))
            {
                FrameMs.Add((float)frameMs + dentMs);
                FrameDentMs.Add(dentMs);
                FrameTicks.Add(ticks);
            }

            Rig.ModelPose(VehicleClock.Alpha, out Vector3 position, out Quaternion rotation);
            Model.SetPositionAndRotation(position, rotation);
            Visual.PoseWheels(Rig.WheelAngle, Rig.Chassis.SteerRad, Rig.Chassis.Wheels, Rig.StaticSagM);
            Tyres?.Frame(Time.deltaTime);
            if (!Charred)
            {
                // the stalk cancels itself after the turn: the model's turn this frame, to the left (Unity's + yaw turns right)
                float yaw = rotation.eulerAngles.y;
                if (!float.IsNaN(indicatorYaw)) Indicators.Tick(Time.deltaTime, -Mathf.DeltaAngle(indicatorYaw, yaw) * Mathf.Deg2Rad);
                indicatorYaw = yaw;
                bool side = Running || Indicators.Hazards;
                // the carkit's *_L / *_FL lamp nodes sit at glTF -x, which with +z forward is the car's right (Unity +x after the
                // import), so CarkitVisual's Left channel lights the right-hand lamps: the left indicator drives its Right channel
                var lamps = LampChannels.From(Lights, Controls.Brake, Controls.Gear, side && Indicators.RightLit, side && Indicators.LeftLit, 0);
                if (!Running) lamps.Brake = lamps.Reverse = false; // the engine off: the held brake lights nothing (a parked car)
                if (Flash) { lamps.Head = lamps.Tail = lamps.Left = lamps.Right = true; }
                Visual.SetLamps(lamps);
            }
            UpdateAudio();
        }

        /// <summary>
        /// The damage parts follow the zone damage and the crush (visuals.js sync), once the dents queued so far have landed:
        /// the crush is read on the main thread while no worker writes it.
        /// </summary>
        void SyncParts()
        {
            if (Parts == null || Parts.Count == 0 || Dents.Busy) return;
            double zones = 0;
            foreach (double z in Rig.Damage.Zones) zones += z;
            if (Dents.Hits == partsHits && zones == partsZones) return;
            partsHits = Dents.Hits;
            partsZones = zones;
            Parts.Sync(Rig.Damage.Zones, Dents.Crumple.CrushAt);
            partsSynced = true;
        }

        static float Ms(long ticks) => (float)(ticks * 1000.0 / Stopwatch.Frequency);

        void CaptureTimings()
        {
            if (timingToStopwatch < 0)
            {
                ulong freq = FrameTimingManager.GetCpuTimerFrequency();
                timingToStopwatch = freq > 0 ? (double)Stopwatch.Frequency / freq : 0;
            }
            if (timingToStopwatch <= 0) return;
            FrameTimingManager.CaptureFrameTimings();
            uint n = FrameTimingManager.GetLatestTimings((uint)timingScratch.Length, timingScratch);
            for (int i = (int)n - 1; i >= 0; i--) // [0] is the newest
            {
                FrameTiming t = timingScratch[i];
                if (t.frameStartTimestamp <= lastTimingStart) continue;
                lastTimingStart = t.frameStartTimestamp;
                Timings.Add(((long)(t.frameStartTimestamp * timingToStopwatch), (float)t.cpuFrameTime, (float)t.cpuMainThreadFrameTime,
                    (float)t.cpuMainThreadPresentWaitTime, (float)t.cpuRenderThreadFrameTime, (float)t.gpuFrameTime));
            }
        }

        /// <summary>
        /// What FrameTimingManager saw of the frame measured frame <paramref name="i"/>'s dt spans: dt i runs from frame i-1's start
        /// to frame i's, so it is the frame that started after Update i-2 and before Update i-1. Its render thread, GPU, present
        /// wait and whole CPU frame (ms; the largest, should two frames fall there), or null when none came in.
        /// </summary>
        public (float render, float gpu, float presentWait, float cpu, int frames)? TimingOf(int i)
        {
            if (i < 2 || i >= FrameStamp.Count) return null;
            long from = FrameStamp[i - 2] + 1, to = FrameStamp[i - 1];
            float render = 0, gpu = 0, wait = 0, cpu = 0;
            int frames = 0;
            foreach (var t in Timings)
            {
                if (t.start < from || t.start > to) continue;
                frames++;
                render = Mathf.Max(render, t.render); gpu = Mathf.Max(gpu, t.gpu); wait = Mathf.Max(wait, t.presentWait); cpu = Mathf.Max(cpu, t.cpu);
            }
            return frames == 0 ? ((float, float, float, float, int)?)null : (render, gpu, wait, cpu, frames);
        }

        int propSerial;

        /// <summary>
        /// A street prop struck this car (OpenCity vehicles index.js propImpact): a crumple report of the prop's own crash at the
        /// model-frame point (JS frame) with a level normal, and with <paramref name="damage"/> the health and zone damage
        /// (vehicle-dynamics damageBody, cause 'prop': no normal, so the zone comes from the point) with a dent report of its own,
        /// as the browser's renderer queues one for every 'vehicle:crumple' and 'vehicle:damaged'. The prop crashes count down
        /// from -1, apart from the PhysX crash ids. The Unity city's props have no physics yet: the car-drive smoke replays the
        /// browser reference's prop hit through here (--prop-replay); a knockable prop calls it once props collide.
        /// </summary>
        public void PropImpact(Vec3 localPoint, Vec3 localNormal, double deltaV, double damage)
        {
            if (Rig == null || Rig.Damage.Health <= 0) return;
            int crash = -++propSerial;
            double level = System.Math.Sqrt(localNormal.X * localNormal.X + localNormal.Z * localNormal.Z);
            var normal = level > 1e-9 ? new Vec3(localNormal.X / level, 0, localNormal.Z / level) : new Vec3(0, 0, 1);
            crashedThisFrame = true;
            Impact?.Invoke(crash, deltaV);
            if (Measure && CrashLog.Count < 256)
                CrashLog.Add(new CrashLogEntry
                {
                    Tick = Rig.Ticks, Crash = crash, Onset = true, Crumple = true, DeltaV = deltaV, Speed = deltaV * 2, Health = Rig.Damage.Health,
                    LocalPoint = localPoint, LocalNormal = normal, Zone = VehicleDamage.Zone(localPoint, Rig.Tuning.ChassisSizeM, normal),
                });
            Dents?.Queue(new DentHit { LocalPoint = localPoint, LocalNormal = normal, DeltaV = deltaV, Crash = crash });
            if (!(damage > 0)) return;
            DamageZone zone = VehicleDamage.Accumulate(Rig.Damage, System.Math.Min(1, damage), localPoint, null, Rig.Tuning.ChassisSizeM);
            if (Measure && CrashLog.Count < 256)
                CrashLog.Add(new CrashLogEntry
                {
                    Tick = Rig.Ticks, Crash = crash, Damage = damage, Health = Rig.Damage.Health, LocalPoint = localPoint, Zone = zone,
                });
            Dents?.Queue(new DentHit { LocalPoint = localPoint, Damage = damage });
        }

        /// <summary>The crumples of the last tick queue dents (crumple.js hit: model-frame point, outward normal, delta-v).</summary>
        void Crumple()
        {
            foreach (CrumpleEvent e in Rig.Crumples)
            {
                crashedThisFrame = true;
                Impact?.Invoke(e.Crash, e.DeltaV);
                if (e.Onset)
                {
                    LastImpactSpeed = e.Speed;
                    LastImpactDeltaV = e.DeltaV;
                }
                Vector3 world = JsMirror.ToUnity(e.Point);
                Vec3 local = Rig.LocalModelPoint(world);
                Vec3 normal = JsMirror.ToJs(Quaternion.Inverse(Rig.Body.rotation) * JsMirror.ToUnity(e.Normal));
                if (Measure && CrashLog.Count < 256)
                    CrashLog.Add(new CrashLogEntry
                    {
                        Tick = Rig.Ticks, Crash = e.Crash, Onset = e.Onset, Crumple = e.Crumple, DeltaV = e.DeltaV, Speed = e.Speed,
                        Damage = e.Damage, Health = Rig.Damage.Health, LocalPoint = local, LocalNormal = normal,
                        Zone = VehicleDamage.Zone(local, Rig.Tuning.ChassisSizeM, normal),
                    });
                // The browser queues a dent for every crumple report and every health-damage report of a crash (vehicle-render
                // renderer.js impact -> queueDent on 'vehicle:crumple' and 'vehicle:damaged'): a crash whose delta-v still grows a
                // little after the onset (too little for a crumple step) deepens its dent by that much. Reports of one crash at one
                // spot merge while they wait (DentBacklog).
                if (!(e.Crumple || e.Damage > 0) || Dents == null) continue;
                // queued: crushed on a worker and uploaded over the next frames (Update's Pump)
                Dents.Queue(new DentHit { LocalPoint = local, LocalNormal = normal, DeltaV = e.DeltaV, Damage = e.Damage, Crash = e.Crash });
                LastImpactDeltaV = e.DeltaV;
            }
        }

        // ---- IBeamSource: the head lamps borrow a pooled spot light (CityLight.UpdateBeams) ----
        public bool BeamLit => Lights && Running && isActiveAndEnabled;
        public Vector3 BeamPoint => Model.TransformPoint(0f, 0.72f, Data.DimensionsM.z * 0.5f);
        public Vector3 BeamForward => Model.forward;

        // ---- engine sound: recorded CC0 loops layered by rpm and load (CarEngineAudio, tools/vehicles/engine-recordings.py) ----
        void SetupAudio()
        {
            var table = CarEngineAudio.Load();
            if (table == null) { Debug.LogWarning("PlayerCar: no Resources/CarAudio/car-engine.json"); return; }
            engine = new CarEngineAudio(Model.gameObject, table, Data.Id);
        }

        public float EngineGain { get; private set; }
        /// <summary>The loudest engine layer's pitch (1 = the speed it was recorded at).</summary>
        public float EnginePitch { get; private set; }
        /// <summary>The loudest engine layer: its clip and its rank by rpm (0 idle, 1 low, 2 mid, 3 high).</summary>
        public string EngineLayer => engine?.LayerClip;
        public int EngineLayerRank => engine?.LayerRank ?? 0;
        /// <summary>An engine loop is playing (a parked car's never is).</summary>
        public bool EngineAudible => engine != null && engine.Audible;
        /// <summary>The engine's loop sources (none until the engine first runs) and the starter/shutdown source.</summary>
        public IReadOnlyList<AudioSource> EngineSources => engine != null ? engine.Sources : System.Array.Empty<AudioSource>();
        public CarEngineAudio EngineAudio => engine;
        /// <summary>The horn (H / left stick press while driving); made with the car, its source on the first press.</summary>
        public CarHorn Horn => horn ??= new CarHorn(Model.gameObject, Data.Id);

        void UpdateAudio()
        {
            var c = Rig.Chassis;
            if (c.Gear != previousGear && c.Gear > 0 && previousGear > 0) shiftUntil = Time.time + 0.12f;
            previousGear = c.Gear;
            bool on = Running && c.Rpm > 0;
            float load = Mathf.Clamp01((float)(System.Math.Abs(c.DriveN) / 10000.0));
            EngineGain = on ? (0.23f + load * 0.27f) * (Time.time < shiftUntil ? 0.44f : 1f) * (float)Data.EngineGain : 0f;
            // the horn needs a fresh press once the player is in: L3 still held from sprinting on foot does not honk on getting in
            if (!AcceptInput) hornArmed = false;
            else if (!Intent.Horn) hornArmed = true;
            Horn.Update(AcceptInput && hornArmed && Intent.Horn, Time.deltaTime);
            if (engine == null) { EnginePitch = 0f; return; }
            // a parked car (engine off) plays nothing at all, not a silent loop
            engine.Update(EngineGain, (float)c.Rpm, (float)System.Math.Abs(Controls.Throttle), Running && Data.EngineGain > 0, Time.deltaTime, Time.time);
            EnginePitch = engine.Pitch;
        }
    }
}
