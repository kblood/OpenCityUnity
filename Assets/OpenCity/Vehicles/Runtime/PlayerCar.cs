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
    /// second clock). While a car is driven, physics runs in <see cref="SimulationMode.Script"/>: this component owns the clock and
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
        // Physics runs in Script mode while any player car is enabled; the mode from before the first comes back after the last.
        static int clockOwners;
        static SimulationMode savedMode;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            physics = null;
            clockOwners = 0;
        }

        public CarCatalog.CarData Data { get; private set; }
        public VehicleRig Rig { get; private set; }
        public Transform Model { get; private set; }
        public CarkitVisual Visual { get; private set; }
        public DentBinding Dents { get; private set; }
        /// <summary>The bonnet, bumpers, doors, panes and lamps that open, crack or fall off (the browser's damage rig).</summary>
        public DamagePartsBinding Parts { get; private set; }
        int partsHits = -1;
        double partsZones = -1;
        public string Quality { get; private set; }

        public bool AcceptInput = true;
        /// <summary>Lane U5e (CarEntry): held parked (no throttle, full brake, handbrake, first gear) whatever the input says,
        /// while the player walks to the door, climbs in or out.</summary>
        public bool Parked;
        public bool Running = true;
        public bool Lights;
        public DrivingIntent Intent { get; private set; }
        public VehicleControls Controls { get; private set; }

        readonly DrivingInput input = new DrivingInput();
        double accumulator;
        AudioSource engine;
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
            var go = new GameObject("Car " + id);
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
            car.Rig.Build(data.Tuning, physics, tier, material, Layer, Physics.DefaultRaycastLayers);
            // the crash impulse estimate's friction: physics.js gives every body 0.65, Jolt's geometric mean keeps it
            car.Rig.ContactFriction = Friction;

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
            accumulator = 0;
            Model.SetPositionAndRotation(root, rotation);
            placedTick = Rig.Ticks;
            MarkFrame("place");
        }

        /// <summary>The floating origin moved everything by <paramref name="delta"/>.</summary>
        public void Shift(Vector3 delta) => Rig.Shift(delta);

        void OnEnable()
        {
            if (clockOwners++ == 0)
            {
                savedMode = Physics.simulationMode;
                Physics.simulationMode = SimulationMode.Script;
            }
            CityLight.BeamSources.Add(this);
        }

        void OnDisable()
        {
            if (--clockOwners == 0) Physics.simulationMode = savedMode;
            CityLight.BeamSources.Remove(this);
        }

        void OnDestroy()
        {
            if (Model != null) Destroy(Model.gameObject);
        }

        void Update()
        {
            if (Rig == null) return;
            float dt = Mathf.Min(Time.deltaTime, MaxCatchUpSeconds);
            Intent = AcceptInput ? input.Read(Time.unscaledDeltaTime) : default;
            if (Intent.ToggleLights) Lights = !Lights;
            accumulator += dt;
            double frameMs = 0;
            int ticks = 0;
            while (accumulator >= Step)
            {
                Controls = Parked ? new VehicleControls(0, 1, 0, 1, true) : DrivingControls.From(Intent, Rig.SignedSpeed);
                int offsetChanges = Rig.ContactOffsetChanges;
                Rig.RecordContacts = Measure;
                long t0 = Stopwatch.GetTimestamp();
                Rig.Step(Controls, Running, 1, Step);
                bool working = Dents != null && Dents.Working;
                int gc0 = System.GC.CollectionCount(0);
                ulong thread0 = Measure ? CpuClock.Thread() : 0, process0 = Measure ? CpuClock.Process() : 0;
                long t1 = Stopwatch.GetTimestamp();
                Physics.Simulate((float)Step);
                long t2 = Stopwatch.GetTimestamp();
                ulong thread1 = Measure ? CpuClock.Thread() : 0, process1 = Measure ? CpuClock.Process() : 0;
                int gc = System.GC.CollectionCount(0) - gc0;
                Rig.AfterSimulate(Step);
                long t3 = Stopwatch.GetTimestamp();
                float tick = Ms(t3 - t0);
                frameMs += tick;
                ticks++;
                if (Measure)
                {
                    float simulate = Ms(t2 - t1);
                    TickMs.Add(tick);
                    SimulateMs.Add(simulate);
                    TickTags.Add(new TickTag
                    {
                        SimulateMs = simulate, Tick = Rig.Ticks, SincePlace = Rig.Ticks - placedTick, Gc = gc,
                        DentWorking = working || (Dents != null && Dents.Working), OffsetChanged = Rig.ContactOffsetChanges != offsetChanges,
                        ContactOffsetM = Rig.ContactOffset, Touching = Rig.Touching, SpeedMps = Rig.Body.linearVelocity.magnitude,
                        ThreadMs = CpuClock.Ms(thread1 - thread0), ProcessMs = CpuClock.Ms(process1 - process0),
                        ContactMs = (float)Rig.LastContactMs, ContactPairs = Rig.LastContactPairs,
                    });
                }
                Crumple();
                accumulator -= Step;
            }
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

            Rig.ModelPose((float)(accumulator / Step), out Vector3 position, out Quaternion rotation);
            Model.SetPositionAndRotation(position, rotation);
            Visual.PoseWheels(Rig.WheelAngle, Rig.Chassis.SteerRad, Rig.Chassis.Wheels, Rig.StaticSagM);
            Visual.SetLamps(LampChannels.From(Lights, Controls.Brake, Controls.Gear, false, false, 0));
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

        // ---- engine sound (OpenCity src/game/sound/city.js own-engine loop) ----
        void SetupAudio()
        {
            var clip = Resources.Load<AudioClip>("CarAudio/engine-loop");
            if (clip == null) { Debug.LogWarning("PlayerCar: no Resources/CarAudio/engine-loop clip"); return; }
            engine = Model.gameObject.AddComponent<AudioSource>();
            engine.clip = clip;
            engine.loop = true;
            engine.spatialBlend = 0f;
            engine.playOnAwake = false;
            engine.volume = 0f;
            engine.Play();
        }

        /// <summary>The clip's fundamental is 4x the browser buffer's (tools/vehicles/engine-audio.mjs): Unity's pitch tops out at 3.</summary>
        public const float ClipRateScale = 4f;

        public float EngineGain { get; private set; }
        public float EnginePitch { get; private set; }

        void UpdateAudio()
        {
            var c = Rig.Chassis;
            if (c.Gear != previousGear && c.Gear > 0 && previousGear > 0) shiftUntil = Time.time + 0.12f;
            previousGear = c.Gear;
            bool on = Running && c.Rpm > 0;
            float load = Mathf.Clamp01((float)(System.Math.Abs(c.DriveN) / 10000.0));
            EngineGain = on ? (0.23f + load * 0.27f) * (Time.time < shiftUntil ? 0.44f : 1f) * (float)Data.EngineGain : 0f;
            EnginePitch = Mathf.Clamp((float)(c.Rpm / 820.0), 0.8f, 7f) / ClipRateScale;
            if (engine == null) return;
            engine.volume = EngineGain;
            engine.pitch = EnginePitch;
        }
    }
}
