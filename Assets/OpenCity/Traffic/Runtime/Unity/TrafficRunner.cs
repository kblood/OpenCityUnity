using System;
using System.Collections.Generic;
using System.Diagnostics;
using GameSystems.Traffic;
using OpenCity.City;
using OpenCity.CityData;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Traffic
{
    /// <summary>
    /// The city's traffic in Unity: GameSystems.Traffic (IDM, MOBIL, junction rules, actuated signals) on the export's lane graph, with the
    /// scheduler's three bands round the observer (near, visible, far), the quality tier's car budget, and cars drawn as pooled one-material
    /// renderers (the near mesh within <see cref="NearMeshMetres"/>, the 1.1k-triangle far mesh beyond) that the GPU Resident Drawer batches;
    /// paint, shade and brake lamps travel as the Renderer Shader User Value. Poses come from the sim at its band rates and the views
    /// extrapolate along the heading between them. Everything simulates in the JS frame (right-handed, +z south; Unity x is -x).
    /// </summary>
    public sealed class TrafficRunner : MonoBehaviour
    {
        public const double NearMeshMetres = 38, NearMeshHysteresis = 6;
        public Transform observer;
        public FloatingOrigin origin;
        public double Density = 1;
        public double TimeScale = 1;
        /// <summary>Hide the car views (CPU measure of the sim alone).</summary>
        public bool DrawCars = true, DrawSignals = true;

        public TrafficSystem Traffic { get; private set; }
        public LaneGraph Graph { get; private set; }
        public SignalHeads Signals { get; private set; }
        public Quality Quality { get; private set; } = Quality.Medium;
        public double SimTime { get; private set; }
        public int Drawn, DrawnFar, Steps;
        /// <summary>Time of this component's Update (scheduler tick, car views, signal faces) per frame, in ms.</summary>
        public readonly List<float> FrameMs = new List<float>();
        public readonly List<float> TickMs = new List<float>();
        public int RedLightRuns, Entries, StuckSeen;

        SimulationScheduler scheduler;
        readonly SchedulerContext context = new SchedulerContext { Active = true, Ambient = true };
        readonly Dictionary<string, CarView> views = new Dictionary<string, CarView>();
        readonly Stack<CarView> pool = new Stack<CarView>();
        readonly List<string> gone = new List<string>();
        int frame;
        Transform root;
        Vector3 observerEngine;
        double observerX, observerZ;

        sealed class NearAdapter : TrafficAdapter
        {
            public double X, Z, Radius = 60;
            public override bool? Visible(TrafficPose pose) => Math.Sqrt((pose.X - X) * (pose.X - X) + (pose.Z - Z) * (pose.Z - Z)) < Radius;
        }
        NearAdapter adapter;

        sealed class CarView
        {
            public GameObject Go;
            public Transform Tf;
            public MeshFilter Filter;
            public MeshRenderer Renderer;
            public int Model = -1, Lod = -1, Stamp;
            public double X, Z, Yaw, Stamped, Speed;
            public uint Value = uint.MaxValue;
            public bool Visible;
        }

        public bool Begin(LaneGraph graph, long seed, Quality quality)
        {
            Graph = graph;
            adapter = new NearAdapter();
            scheduler = new SimulationScheduler();
            Traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = graph, Scheduler = scheduler, Random = TrafficRun.Lcg(seed), ParallelSpacing = 0, GroupedJunctions = true,
                SignalControl = "actuated", Adapter = adapter,
            });
            SetQuality(quality);
            root = new GameObject("Traffic").transform;
            root.SetParent(transform, false);
            Signals = new SignalHeads();
            Signals.Build(graph, Traffic, root);
            return true;
        }

        public void SetQuality(Quality q)
        {
            Quality = q;
            if (Traffic != null) Traffic.SetQuality(q);
        }

        public TrafficQualityConfig Config => TrafficQualityConfig.For(Quality);

        /// <summary>The observer in the JS frame.</summary>
        public void Observer(out double jsX, out double jsZ)
        {
            jsX = observerX;
            jsZ = observerZ;
        }

        void Update()
        {
            if (Traffic == null || observer == null) return;
            var sw = Stopwatch.StartNew();
            observerEngine = observer.position;
            double wx, wy, wz;
            if (origin != null) origin.ToWorld(observerEngine, out wx, out wy, out wz); else { wx = observerEngine.x; wz = observerEngine.z; }
            observerX = -wx;
            observerZ = wz;
            adapter.X = observerX;
            adapter.Z = observerZ;
            SimTime += Math.Min(Time.unscaledDeltaTime, 0.1) * TimeScale;
            context.ObserverX = observerX;
            context.ObserverZ = observerZ;
            context.Density = Density;
            var tick = Stopwatch.StartNew();
            scheduler.Tick(SimTime, context);
            double tickMs = tick.Elapsed.TotalMilliseconds;
            Steps++;
            if (DrawCars) UpdateViews(); else HideAll();
            if (DrawSignals) Signals.Update(Traffic, observerX, observerZ);
            FrameMs.Add((float)sw.Elapsed.TotalMilliseconds);
            TickMs.Add((float)tickMs);
        }

        /// <summary>Runs the sim ahead without drawing (cars spawn at their band rates, signals cycle): the scene's warm-up.</summary>
        public void FastForward(double seconds)
        {
            Observer(out double ox, out double oz);
            if (observer != null && origin != null) { origin.ToWorld(observer.position, out double wx, out _, out double wz); ox = -wx; oz = wz; observerX = ox; observerZ = oz; }
            adapter.X = observerX;
            adapter.Z = observerZ;
            context.ObserverX = observerX;
            context.ObserverZ = observerZ;
            context.Density = Density;
            double end = SimTime + seconds;
            while (SimTime < end) { SimTime += 0.05; scheduler.Tick(SimTime, context); }
        }

        void HideAll()
        {
            foreach (var kv in views) Hide(kv.Value);
            Drawn = DrawnFar = 0;
        }

        void Hide(CarView v)
        {
            if (v.Visible) { v.Go.SetActive(false); v.Visible = false; }
        }

        void UpdateViews()
        {
            frame++;
            double draw = Config.Draw;
            int drawn = 0, far = 0;
            foreach (var car in Traffic.Cars)
            {
                var pose = car.Pose;
                double dx = pose.X - observerX, dz = pose.Z - observerZ;
                double d = Math.Sqrt(dx * dx + dz * dz);
                if (d > draw) continue;
                if (!views.TryGetValue(car.Id, out var v)) views[car.Id] = v = Spawn();
                v.Stamp = frame;
                // a fresh pose from the sim: re-anchor, then extrapolate along the heading at the car's speed
                if (v.X != pose.X || v.Z != pose.Z || v.Yaw != pose.Yaw) { v.X = pose.X; v.Z = pose.Z; v.Yaw = pose.Yaw; v.Stamped = SimTime; v.Speed = car.Speed; }
                double ahead = Math.Min(SimTime - v.Stamped, 0.3) * v.Speed;
                double x = v.X + Math.Sin(v.Yaw) * ahead, z = v.Z + Math.Cos(v.Yaw) * ahead;
                int model = CarCatalog.ModelOf(car.Id);
                int lod = d > (v.Lod == 0 ? NearMeshMetres + NearMeshHysteresis : NearMeshMetres - NearMeshHysteresis) ? 1 : 0;
                if (model != v.Model || lod != v.Lod)
                {
                    var mesh = TrafficMeshes.Car(model, lod);
                    if (mesh == null) continue;
                    v.Filter.sharedMesh = mesh;
                    v.Model = model;
                    v.Lod = lod;
                }
                uint value = CarCatalog.Pack(CarCatalog.PaintOf(car.Paint), CarCatalog.ShadeOf(car.Id), car.Braking || car.Speed < 0.3);
                if (value != v.Value) { v.Renderer.SetShaderUserValue(value); v.Value = value; }
                double y = pose.HasY ? pose.Y : 0;
                var p = origin != null ? origin.ToEngine(-x, y, z) : new Vector3((float)-x, (float)y, (float)z);
                v.Tf.SetPositionAndRotation(p, Quaternion.Euler(0f, CityPlacement.YawDegrees(v.Yaw), 0f));
                if (!v.Visible) { v.Go.SetActive(true); v.Visible = true; }
                drawn++;
                if (lod == 1) far++;
            }
            Drawn = drawn;
            DrawnFar = far;
            gone.Clear();
            foreach (var kv in views) if (kv.Value.Stamp != frame) gone.Add(kv.Key);
            foreach (string id in gone)
            {
                var v = views[id];
                views.Remove(id);
                Hide(v);
                pool.Push(v);
            }
        }

        CarView Spawn()
        {
            if (pool.Count > 0) { var reuse = pool.Pop(); reuse.Value = uint.MaxValue; reuse.Model = reuse.Lod = -1; reuse.Stamped = double.NegativeInfinity; return reuse; }
            var go = new GameObject("Car");
            go.transform.SetParent(root, false);
            var v = new CarView { Go = go, Tf = go.transform, Filter = go.AddComponent<MeshFilter>(), Renderer = go.AddComponent<MeshRenderer>(), X = double.NaN, Visible = true };
            v.Renderer.sharedMaterial = TrafficMeshes.CarMaterial;
            v.Renderer.shadowCastingMode = ShadowCastingMode.On;
            v.Renderer.receiveShadows = true;
            v.Renderer.lightProbeUsage = LightProbeUsage.Off;
            v.Renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return v;
        }

        void OnDestroy()
        {
            Traffic?.Dispose();
            scheduler?.Dispose();
        }
    }
}
