using System;
using System.Collections.Generic;
using GameSystems.Traffic;
using OpenCity.Hud;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Session
{
    /// <summary>
    /// The GPS (BACKLOG 61): a route over the traffic's lane graph (GameSystems <see cref="GpsPlanner"/>, one-way lanes respected) to the
    /// player's waypoint, or with none to the mission's current objective. It is planned again when the goal moves, when the player has left
    /// the line by more than <see cref="GpsTracker.OffRouteDistance"/> (25 m; at most once a <see cref="RerouteSeconds"/>), and dropped when
    /// he arrives (a waypoint reached is cleared). <see cref="Fill"/> puts the line still ahead and the waypoint into the HUD model, where
    /// the minimap and the pause map draw it. Times are the caller's (real time: the map plans while the game is paused).
    /// </summary>
    public sealed class SessionGps
    {
        public const string Objective = "Mission objective";
        /// <summary>What the goal that is not the player's waypoint is called on the map (the mission's objective, a phoned job's start).</summary>
        public string ObjectiveName = Objective;
        public const float RerouteSeconds = 1f, RetrySeconds = 2f;
        public readonly GpsPlanner Planner;
        public readonly GpsTracker Tracker = new GpsTracker();
        public bool HasWaypoint { get; private set; }
        public double WaypointX { get; private set; }
        public double WaypointZ { get; private set; }
        /// <summary>The route leads to the mission's objective (no waypoint set).</summary>
        public bool ToObjective { get; private set; }
        /// <summary>Routes planned, of them reroutes (left the line), and whether the player has arrived at the current goal.</summary>
        public int Plans { get; private set; }
        public int Reroutes { get; private set; }
        public bool Arrived { get; private set; }
        public bool HasRoute => Tracker.Path != null;
        /// <summary>Fires when the player reaches his waypoint (it is cleared).</summary>
        public event Action WaypointReached;

        bool hasGoal;
        double goalX, goalZ;
        float lastPlan = float.NegativeInfinity;
        readonly List<GraphPoint> ahead = new List<GraphPoint>();

        public SessionGps(TrafficGraph roads) { Planner = new GpsPlanner(roads); }

        public void SetWaypoint(double x, double z)
        {
            HasWaypoint = true;
            WaypointX = x; WaypointZ = z;
            hasGoal = false;
        }

        public void ClearWaypoint()
        {
            HasWaypoint = false;
            hasGoal = false;
        }

        /// <summary>One step: the player at (<paramref name="x"/>, <paramref name="z"/>) JS frame, facing <paramref name="heading"/> when
        /// driving (null on foot); <paramref name="objective"/> is the mission's goal, if any; <paramref name="now"/> in seconds.</summary>
        public void Tick(double x, double z, double? heading, (double x, double z)? objective, float now)
        {
            bool toObjective = !HasWaypoint && objective.HasValue;
            if (!HasWaypoint && !objective.HasValue)
            {
                if (hasGoal || Tracker.Path != null) { Tracker.Set(null); hasGoal = false; }
                return;
            }
            double gx = HasWaypoint ? WaypointX : objective.Value.x, gz = HasWaypoint ? WaypointZ : objective.Value.z;
            if (!hasGoal || toObjective != ToObjective || Math.Abs(gx - goalX) + Math.Abs(gz - goalZ) > 2)
            {
                hasGoal = true;
                goalX = gx; goalZ = gz;
                ToObjective = toObjective;
                Arrived = false;
                Plan(x, z, heading, now);
                return;
            }
            if (Arrived) return;
            if (Tracker.Path == null)
            {
                if (now - lastPlan >= RetrySeconds) Plan(x, z, heading, now);
                return;
            }
            var status = Tracker.Update(x, z);
            if (status == GpsStatus.OffRoute && now - lastPlan >= RerouteSeconds)
            {
                Reroutes++;
                Plan(x, z, heading, now);
            }
            else if (status == GpsStatus.Arrived)
            {
                Arrived = true;
                Tracker.Set(null);
                if (HasWaypoint)
                {
                    HasWaypoint = false;
                    hasGoal = false;
                    WaypointReached?.Invoke();
                }
            }
        }

        void Plan(double x, double z, double? heading, float now)
        {
            lastPlan = now;
            Plans++;
            var path = Planner.Plan(x, z, heading, goalX, goalZ);
            Tracker.Set(path);
            if (path == null) return;
            // off the road (a park, a plaza): the line starts at the nearest lane, so leaving means further off than that
            Tracker.OffRouteDistance = Math.Max(25, path.Start.Gap + 10);
            if (Tracker.Update(x, z) == GpsStatus.Arrived) { Arrived = true; Tracker.Set(null); }
        }

        /// <summary>The line still ahead (from the player's point on it), the route's kind and the waypoint blip, into the HUD model.</summary>
        public void Fill(HudModel m)
        {
            m.Route.Clear();
            m.RouteToObjective = ToObjective;
            if (Tracker.Path != null)
            {
                Tracker.Ahead(ahead);
                foreach (var p in ahead) m.Route.Add(new MapPoint(p.X, p.Z));
            }
            m.Waypoint = HasWaypoint;
            m.WaypointX = WaypointX; m.WaypointZ = WaypointZ;
            if (HasWaypoint) m.Blips.Add(new MapBlip { X = WaypointX, Z = WaypointZ, Kind = BlipKind.Waypoint });
        }

        /// <summary>"Waypoint · 640 m", "Mission objective · 1.2 km", "Waypoint · no road leads there", or "" with no goal.</summary>
        public string Describe()
        {
            if (!HasWaypoint && !ToObjective || !hasGoal) return "";
            string what = HasWaypoint ? "Waypoint" : ObjectiveName;
            if (Tracker.Path == null) return Arrived ? what + " · here" : what + " · no road leads there";
            double d = Tracker.Remaining;
            return what + " · " + (d >= 1000 ? (d / 1000).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " km" : Math.Round(d / 10) * 10 + " m");
        }

        /// <summary>The line ahead for the ground line: points every <paramref name="step"/> m, from <paramref name="from"/> m to <paramref name="to"/> m ahead.</summary>
        public void Sample(List<GraphPoint> into, double from, double to, double step)
        {
            into.Clear();
            var path = Tracker.Path;
            if (path == null || path.Points.Count < 2) return;
            double start = Tracker.Along + from, end = Math.Min(path.Length, Tracker.Along + to);
            int i = Math.Max(0, Tracker.Segment);
            for (double s = start; s <= end; s += step)
            {
                while (i + 1 < path.Points.Count - 1 && path.Along[i + 1] < s) i++;
                double span = path.Along[i + 1] - path.Along[i];
                double t = span > 0 ? Math.Max(0, Math.Min(1, (s - path.Along[i]) / span)) : 0;
                into.Add(new GraphPoint(path.Points[i].X + (path.Points[i + 1].X - path.Points[i].X) * t, path.Points[i].Z + (path.Points[i + 1].Z - path.Points[i].Z) * t));
            }
        }
    }

    /// <summary>
    /// The GPS line on the street (BACKLOG 61, optional): a flat translucent ribbon 0.5 m wide along the next 120 m of the route, a few
    /// centimetres over the ground. Cheap: one LineRenderer, refreshed four times a second (about 40 ground rays). Off on MINIMAL.
    /// </summary>
    public sealed class GpsGroundLine : MonoBehaviour
    {
        public const float Width = 0.5f, Ahead = 120f, Step = 3f, Refresh = 0.25f;
        public SessionGps Gps;
        public Func<double, double, Vector3> Ground;
        LineRenderer line;
        Material material;
        float next;
        readonly List<GraphPoint> points = new List<GraphPoint>();
        Vector3[] buffer = new Vector3[64];
        public int Count => line != null && line.enabled ? line.positionCount : 0;

        void Awake()
        {
            line = gameObject.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.alignment = LineAlignment.TransformZ;
            transform.rotation = Quaternion.LookRotation(Vector3.up, Vector3.forward); // the ribbon faces up: it lies on the ground
            line.widthMultiplier = Width;
            line.numCornerVertices = 2;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.lightProbeUsage = LightProbeUsage.Off;
            line.reflectionProbeUsage = ReflectionProbeUsage.Off;
            material = MakeMaterial();
            line.sharedMaterial = material;
            line.enabled = false;
        }

        /// <summary>A URP Unlit alpha-blended material from the mission marker's (its variant is surely in the build).</summary>
        static Material MakeMaterial()
        {
            var src = Resources.Load<Material>("OpenCityMissions/Materials/MarkerCorona");
            Material m = src != null ? new Material(src) : new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            m.name = "GpsGroundLine";
            m.SetFloat("_Surface", 1f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetFloat("_Cull", 0f);
            m.SetFloat("_ZWrite", 0f);
            m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            m.SetTexture("_BaseMap", Texture2D.whiteTexture);
            m.mainTexture = Texture2D.whiteTexture;
            m.renderQueue = (int)RenderQueue.Transparent + 40;
            return m;
        }

        void Update()
        {
            if (Gps == null || Ground == null) return;
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + Refresh;
            Gps.Sample(points, 4, Ahead, Step);
            if (points.Count < 2) { line.enabled = false; return; }
            if (buffer.Length < points.Count) buffer = new Vector3[points.Count * 2];
            for (int i = 0; i < points.Count; i++) buffer[i] = Ground(points[i].X, points[i].Z) + Vector3.up * 0.06f;
            line.positionCount = points.Count;
            line.SetPositions(buffer);
            Color c = Gps.ToObjective ? MapStyle.ObjectiveRoute : MapStyle.WaypointRoute;
            material.SetColor("_BaseColor", new Color(c.r, c.g, c.b, 0.42f));
            line.enabled = true;
        }

        void OnDisable()
        {
            if (line != null) line.enabled = false;
            next = 0f;
        }

        void OnDestroy()
        {
            if (material != null) Destroy(material);
        }
    }
}
