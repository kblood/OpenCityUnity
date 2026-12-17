using System;
using System.Collections.Generic;
using OpenCity.Tiers;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using TrafficCar = GameSystems.Traffic.TrafficCar;

namespace OpenCity.Session
{
    /// <summary>
    /// The officers' navmesh (com.unity.ai.navigation). The city streams in chunks, so nothing is baked: while the police are after the
    /// player, a <see cref="NavMeshSurface"/> is built at run time from the physics colliders inside a box round him. That covers the
    /// ground, the roads, the pavements and the plazas, with the buildings and props as holes; it leaves out the vehicles and anything on
    /// Ignore Raycast (the player, walkers, officers). The box is <see cref="Volume"/> m wide by tier and rebuilt asynchronously once he
    /// is <see cref="Rebuild"/> m from its centre. With no stars and no officer out nothing is built, so the cost is zero.
    /// Cars have no part in the build. The traffic cars standing near an officer (a queue at a light, his own car) and the parked or
    /// player cars standing there get a carving <see cref="NavMeshObstacle"/> from a small pool (<see cref="Carvers"/> a tier). Moving
    /// cars are left to <see cref="OfficerNav"/>'s local avoidance.
    /// </summary>
    public sealed class PoliceNavMesh : MonoBehaviour
    {
        /// <summary>The officer agent: his capsule (OfficerNav.Radius, the head height), a kerb or a step he takes, the slope he walks.</summary>
        public const float AgentRadius = OfficerNav.Radius, AgentHeight = OfficerNav.Head, AgentClimb = OfficerNav.Knee, AgentSlope = 40f;
        /// <summary>The build box's height (m), and the smallest island kept (m^2).</summary>
        public const float BoxHeight = 40f, MinIsland = 2f;
        /// <summary>A car slower than this (m/s) within this far of an officer (m) is carved out.</summary>
        public const float StandingSpeed = 0.6f, CarveNear = 28f;
        /// <summary>How often the carved cars are chosen again (s).</summary>
        public const float CarveEvery = 0.5f;

        /// <summary>The build box's width (m), the voxel (m), the distance off its centre that rebuilds it (m), the carvers: by tier.</summary>
        public float Volume { get; private set; } = 150f;
        public float Voxel { get; private set; } = 0.12f;
        public float Rebuild { get; private set; } = 30f;
        public int Carvers { get; private set; } = 10;

        /// <summary>What the box is centred on (the player), and whether a build is wanted now (the police are after him).</summary>
        public Func<Vector3> Focus;
        public Func<bool> Wanted;
        /// <summary>The officers' feet now, for the cars carved round them.</summary>
        public Func<IEnumerable<Vector3>> Officers;
        /// <summary>The traffic cars, and their engine pose.</summary>
        public Func<IEnumerable<TrafficCar>> Cars;
        public Func<TrafficCar, (Vector3 at, Quaternion rot)> CarPose;

        public NavMeshSurface Surface { get; private set; }
        public int AgentType { get; private set; } = -1;
        /// <summary>Builds started and finished, the last one's time (ms of the main thread to start it), and whether one is done.</summary>
        public int Started { get; private set; }
        public int Builds { get; private set; }
        public float LastStartMs { get; private set; }
        public bool Ready { get; private set; }
        public bool Building => op != null && !op.isDone;
        /// <summary>Where the last finished build was centred (engine frame).</summary>
        public Vector3 BuiltAt { get; private set; }
        /// <summary>Cars carved out now.</summary>
        public int Carved { get; private set; }

        static int agentType = -1;
        AsyncOperation op;
        NavMeshData data;
        Vector3 dataOrigin, pendingAt;
        bool fresh = true;
        float nextCarve;
        readonly List<NavMeshObstacle> carvers = new List<NavMeshObstacle>();
        readonly List<(Vector3 at, Quaternion rot, float length)> standing = new List<(Vector3, Quaternion, float)>();
        readonly Collider[] overlap = new Collider[48];
        readonly HashSet<Rigidbody> bodies = new HashSet<Rigidbody>();
        NavMeshPath path;

        /// <summary>The officer agent type (made once a run: NavMesh.CreateSettings).</summary>
        public static int OfficerAgent()
        {
            if (agentType >= 0 && NavMesh.GetSettingsByID(agentType).agentTypeID == agentType) return agentType;
            var s = NavMesh.CreateSettings();
            s.agentRadius = AgentRadius;
            s.agentHeight = AgentHeight;
            s.agentClimb = AgentClimb;
            s.agentSlope = AgentSlope;
            agentType = s.agentTypeID;
            return agentType;
        }

        /// <summary>A navmesh for the officers, its sizes by <paramref name="tier"/> (QualityTiers name).</summary>
        public static PoliceNavMesh Create(string tier)
        {
            // a root object: the floating origin moves it with the city, and the surface moves its data with it
            var go = new GameObject("Police NavMesh");
            go.SetActive(false);
            var nav = go.AddComponent<PoliceNavMesh>();
            nav.AgentType = OfficerAgent();
            var s = nav.Surface = go.AddComponent<NavMeshSurface>();
            s.agentTypeID = nav.AgentType;
            s.collectObjects = CollectObjects.Volume;
            s.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
            s.layerMask = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask & ~(1 << 2);
            s.ignoreNavMeshAgent = true;
            s.ignoreNavMeshObstacle = true;
            s.overrideVoxelSize = true;
            s.minRegionArea = MinIsland;
            s.buildHeightMesh = false;
            nav.SetTier(tier);
            go.SetActive(true);
            return nav;
        }

        public void SetTier(string tier)
        {
            int level = QualityTiers.LevelIndex(tier);
            // MINIMAL 0 .. HIGH 3: a smaller box at a coarser voxel below HIGH (a coarser voxel narrows the gaps a little)
            Volume = level >= 3 ? 150f : level == 2 ? 120f : level == 1 ? 100f : 84f;
            Voxel = level >= 3 ? 0.12f : level == 2 ? 0.15f : 0.18f;
            Rebuild = Volume * 0.2f;
            Carvers = level >= 3 ? 10 : level == 2 ? 8 : level == 1 ? 6 : 4;
            if (Surface != null) Surface.voxelSize = Voxel;
        }

        void Update()
        {
            if (Surface == null || Focus == null) return;
            bool wanted = Wanted == null || Wanted();
            if (op != null && op.isDone)
            {
                op = null;
                Builds++;
                Ready = true;
                BuiltAt = pendingAt;
            }
            if (!wanted) { ClearCarvers(); return; }
            if (transform.position != dataOrigin) fresh = true; // the floating origin moved it: build again in the new frame
            Vector3 at = Focus();
            if (op == null && (fresh || !Ready || Flat(at - BuiltAt) > Rebuild)) BuildAround(at);
            if (Time.time >= nextCarve) { nextCarve = Time.time + CarveEvery; Carve(); }
        }

        void BuildAround(Vector3 at)
        {
            float t0 = Time.realtimeSinceStartup;
            Prepare(at);
            op = Surface.UpdateNavMesh(data);
            Started++;
            LastStartMs = (Time.realtimeSinceStartup - t0) * 1000f;
        }

        void Prepare(Vector3 at)
        {
            if (fresh || data == null)
            {
                Surface.RemoveData();
                if (data != null) Destroy(data);
                data = new NavMeshData(AgentType) { name = "police-navmesh", position = transform.position, rotation = Quaternion.identity };
                dataOrigin = transform.position;
                Surface.navMeshData = data;
                Surface.AddData();
                Ready = false;
                fresh = false;
            }
            Surface.center = at - transform.position;
            Surface.size = new Vector3(Volume, BoxHeight, Volume);
            pendingAt = at;
        }

        /// <summary>Builds the box round <paramref name="at"/> now, on this thread (tests; a build in flight is waited out first).</summary>
        public void BuildNow(Vector3 at)
        {
            if (op != null && !op.isDone) return;
            op = null;
            if (transform.position != dataOrigin) fresh = true;
            Prepare(at);
            var size = new Vector3(Volume, BoxHeight, Volume);
            var sources = new List<NavMeshBuildSource>();
            NavMeshBuilder.CollectSources(new Bounds(at, size), Surface.layerMask, Surface.useGeometry, 0, new List<NavMeshBuildMarkup>(), sources);
            NavMeshBuilder.UpdateNavMeshData(data, Surface.GetBuildSettings(), sources, new Bounds(at - transform.position, size));
            Started++;
            Builds++;
            Ready = true;
            BuiltAt = at;
        }

        /// <summary>
        /// The officer's way from <paramref name="from"/> to <paramref name="to"/> on the navmesh (the corners after the start, the end the
        /// navmesh point nearest the goal). False when either end is off it or no way joins them; <paramref name="partial"/>: the way stops
        /// short of the goal.
        /// </summary>
        public bool Path(Vector3 from, Vector3 to, List<Vector3> corners, out bool partial)
        {
            partial = false;
            corners.Clear();
            if (!Ready) return false;
            var filter = new NavMeshQueryFilter { agentTypeID = AgentType, areaMask = NavMesh.AllAreas };
            if (!NavMesh.SamplePosition(from, out var a, 2.5f, filter)) return false;
            if (!NavMesh.SamplePosition(to, out var b, 4f, filter)) return false;
            path ??= new NavMeshPath();
            if (!NavMesh.CalculatePath(a.position, b.position, filter, path) || path.status == NavMeshPathStatus.PathInvalid) return false;
            partial = path.status == NavMeshPathStatus.PathPartial;
            var c = path.corners;
            for (int i = 1; i < c.Length; i++) corners.Add(c[i]);
            return corners.Count > 0;
        }

        /// <summary>Is <paramref name="at"/> on the navmesh (within <paramref name="within"/> m)?</summary>
        public bool On(Vector3 at, float within = 0.6f)
        {
            if (!Ready) return false;
            var filter = new NavMeshQueryFilter { agentTypeID = AgentType, areaMask = NavMesh.AllAreas };
            return NavMesh.SamplePosition(at, out _, within, filter);
        }

        // ---- carved cars ---------------------------------------------------------------------------------------------------------

        void Carve()
        {
            standing.Clear();
            var feet = Officers?.Invoke();
            if (feet == null) { ClearCarvers(); return; }
            bodies.Clear();
            foreach (var o in feet)
            {
                var cars = Cars?.Invoke();
                if (cars != null && CarPose != null)
                    foreach (var c in cars)
                    {
                        if (Math.Abs(c.Speed) > StandingSpeed) continue;
                        var (p, r) = CarPose(c);
                        if (Flat(p - o) > CarveNear || Contains(p)) continue;
                        standing.Add((p, r, double.IsNaN(c.Length) ? 4.6f : (float)c.Length));
                    }
                int n = Physics.OverlapSphereNonAlloc(o, CarveNear, overlap, PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    var rb = overlap[i].attachedRigidbody;
                    if (rb == null || !bodies.Add(rb) || rb.linearVelocity.magnitude > StandingSpeed) continue;
                    var b = overlap[i].bounds;
                    foreach (var col in rb.GetComponentsInChildren<Collider>()) if (col.gameObject.layer == PhysicsLayers.Vehicle) b.Encapsulate(col.bounds);
                    if (Contains(rb.position)) continue;
                    Vector3 fwd = rb.transform.forward;
                    fwd.y = 0f;
                    var rot = fwd.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(fwd) : Quaternion.identity;
                    float length = Mathf.Max(b.size.x, b.size.z);
                    standing.Add((new Vector3(rb.position.x, b.min.y, rb.position.z), rot, Mathf.Clamp(length, 2f, 7f)));
                }
            }
            Vector3 centre = Focus != null ? Focus() : transform.position;
            standing.Sort((x, y) => Flat(x.at - centre).CompareTo(Flat(y.at - centre)));
            int used = Mathf.Min(Carvers, standing.Count);
            while (carvers.Count < used) carvers.Add(Carver(carvers.Count));
            for (int i = 0; i < carvers.Count; i++)
            {
                var ob = carvers[i];
                bool on = i < used;
                if (on)
                {
                    var s = standing[i];
                    // moved only when the car is somewhere else (a carve that stays put costs nothing)
                    if (Flat(ob.transform.position - s.at) > 0.3f || Quaternion.Angle(ob.transform.rotation, s.rot) > 5f)
                        ob.transform.SetPositionAndRotation(s.at, s.rot);
                    ob.size = new Vector3(1.95f, 1.6f, s.length);
                }
                if (ob.gameObject.activeSelf != on) ob.gameObject.SetActive(on);
            }
            Carved = used;
        }

        bool Contains(Vector3 p)
        {
            foreach (var s in standing) if (Flat(s.at - p) < 0.5f) return true;
            return false;
        }

        NavMeshObstacle Carver(int i)
        {
            var go = new GameObject("Police NavMesh carve " + i);
            go.transform.SetParent(transform, false);
            var ob = go.AddComponent<NavMeshObstacle>();
            ob.shape = NavMeshObstacleShape.Box;
            ob.center = new Vector3(0f, 0.8f, 0f);
            ob.carving = true;
            ob.carveOnlyStationary = false;
            ob.carvingMoveThreshold = 0.3f;
            ob.carvingTimeToStationary = 0f;
            go.SetActive(false);
            return ob;
        }

        void ClearCarvers()
        {
            if (Carved == 0) return;
            foreach (var c in carvers) if (c != null && c.gameObject.activeSelf) c.gameObject.SetActive(false);
            Carved = 0;
        }

        static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

        void OnDestroy()
        {
            if (Surface != null) Surface.RemoveData();
            if (data != null) Destroy(data);
        }
    }
}
