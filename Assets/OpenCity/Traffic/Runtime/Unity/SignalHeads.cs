using System;
using System.Collections.Generic;
using GameSystems.Traffic;
using OpenCity.City;
using OpenCity.CityData;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Traffic
{
    /// <summary>
    /// The lamps of every signalled junction: the faces <see cref="SignalHeadLayout"/> puts on the corner poles, each a board of three
    /// lamps and a left-arrow lamp whose lit lamp is the junction's actuated phase as the face's own approach sees it
    /// (<see cref="SignalHeadLayout.Lamp"/>), written to the renderer's Shader User Value. A protected left lights the arrow only on the
    /// faces of the approach that turns; the opposite approach on the same axis shows red (life-view.js drawSignals: the left colour only
    /// where the group is `${axis}:${dx + dz}`). The faces of one approach are updated together, and only when their lamp changes, so a
    /// steady junction costs a lookup.
    /// </summary>
    public sealed class SignalHeads
    {
        public const double ActiveMetres = 300;
        /// <summary>The four approaches of a junction: axis and direction of travel, in this order.</summary>
        public static readonly string[] ApproachAxis = { "x", "x", "z", "z" };
        public static readonly int[] ApproachSign = { 1, -1, 1, -1 };

        static int ApproachIndex(string axis, int sign) => (axis == "x" ? 0 : 2) + (sign > 0 ? 0 : 1);

        sealed class Junction
        {
            public string Id;
            public double X, Z;
            public MeshRenderer[][] Faces = new MeshRenderer[4][];
            public SignalHead[][] Heads = new SignalHead[4][];
            public SignalLamp[] Last = { (SignalLamp)(-1), (SignalLamp)(-1), (SignalLamp)(-1), (SignalLamp)(-1) };
        }

        readonly List<Junction> junctions = new List<Junction>();
        readonly Dictionary<string, Junction> byJunction = new Dictionary<string, Junction>();
        public int Faces { get; private set; }
        public int Junctions => junctions.Count;
        public int Changes { get; private set; }

        public void Build(LaneGraph graph, TrafficSystem traffic, Transform parent)
        {
            var byId = new Dictionary<string, LaneEdge>();
            foreach (var e in graph.Edges) byId[e.Id] = e;
            var mesh = TrafficMeshes.SignalBoard();
            var material = TrafficMeshes.CarMaterial;
            foreach (var j in graph.Intersections)
            {
                if (j.Mode != "signal") continue;
                var cls = new List<string>();
                foreach (var id in j.Incoming) if (byId.TryGetValue(id, out var e) && e.Class != null && !cls.Contains(e.Class)) cls.Add(e.Class);
                var heads = SignalHeadLayout.Heads(j, cls);
                var junction = new Junction { Id = j.Id, X = j.X, Z = j.Z };
                var faces = new List<MeshRenderer>[4];
                var served = new List<SignalHead>[4];
                for (int a = 0; a < 4; a++) { faces[a] = new List<MeshRenderer>(); served[a] = new List<SignalHead>(); }
                foreach (var h in heads)
                {
                    var go = new GameObject("Signal " + j.Id + " " + h.Axis + (SignalHeadLayout.Approach(h) > 0 ? "+" : "-"));
                    go.transform.SetParent(parent, false);
                    // JS frame to Unity: x mirrored. Look direction along the axis, facing sign
                    var look = h.Axis == "x" ? new Vector3(-h.Facing, 0f, 0f) : new Vector3(0f, 0f, h.Facing);
                    go.transform.SetPositionAndRotation(OriginPosition(-h.X, h.Y, h.Z), Quaternion.LookRotation(look, Vector3.up));
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var r = go.AddComponent<MeshRenderer>();
                    r.sharedMaterial = material;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.lightProbeUsage = LightProbeUsage.Off;
                    r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    r.SetShaderUserValue(1u);
                    int a = ApproachIndex(h.Axis, SignalHeadLayout.Approach(h));
                    faces[a].Add(r);
                    served[a].Add(h);
                    Faces++;
                }
                for (int a = 0; a < 4; a++) { junction.Faces[a] = faces[a].ToArray(); junction.Heads[a] = served[a].ToArray(); }
                junctions.Add(junction);
                byJunction[j.Id] = junction;
            }
        }

        static Vector3 OriginPosition(double unityX, double y, double unityZ)
        {
            var o = FloatingOrigin.Active;
            return o != null ? o.ToEngine(unityX, y, unityZ) : new Vector3((float)unityX, (float)y, (float)unityZ);
        }

        /// <summary>Faces follow the phase of the junctions near the observer; the rest are caught up when the observer comes near.</summary>
        public void Update(TrafficSystem traffic, double observerX, double observerZ)
        {
            double r2 = ActiveMetres * ActiveMetres;
            foreach (var j in junctions)
            {
                double dx = j.X - observerX, dz = j.Z - observerZ;
                if (dx * dx + dz * dz > r2) continue;
                var phase = traffic.Phase(j.Id);
                if (phase == null) continue;
                Apply(j, phase.Value);
            }
        }

        /// <summary>Shows <paramref name="phase"/> on junction <paramref name="id"/>'s faces now; false for an unknown junction.</summary>
        public bool Apply(string id, SignalState phase)
        {
            if (!byJunction.TryGetValue(id, out var j)) return false;
            Apply(j, phase);
            return true;
        }

        void Apply(Junction j, SignalState phase)
        {
            for (int a = 0; a < 4; a++)
            {
                var lamp = SignalFaces.For(phase, ApproachAxis[a], ApproachSign[a]);
                if (lamp == j.Last[a]) continue;
                j.Last[a] = lamp;
                uint value = CarCatalog.PackLamp(lamp);
                foreach (var r in j.Faces[a]) r.SetShaderUserValue(value);
                Changes++;
            }
        }

        /// <summary>What each of a junction's approaches shows now, in <see cref="ApproachAxis"/> order; false for an unknown junction.</summary>
        public bool Shown(string id, out SignalLamp[] approaches)
        {
            if (byJunction.TryGetValue(id, out var j)) { approaches = (SignalLamp[])j.Last.Clone(); return true; }
            approaches = new[] { SignalLamp.Red, SignalLamp.Red, SignalLamp.Red, SignalLamp.Red };
            return false;
        }

        /// <summary>The lamps for a note: "x+=Left x-=Red z+=Red z-=Red" (the sign is the approach's direction of travel).</summary>
        public string Describe(string id)
        {
            Shown(id, out var lamps);
            var parts = new string[4];
            for (int a = 0; a < 4; a++) parts[a] = ApproachAxis[a] + (ApproachSign[a] > 0 ? "+" : "-") + "=" + lamps[a];
            return string.Join(" ", parts);
        }

        /// <summary>Every face of a junction with the lamp it shows now (for tests and the smoke checks).</summary>
        public List<(SignalHead head, SignalLamp lamp, MeshRenderer renderer)> FacesOf(string id)
        {
            var list = new List<(SignalHead, SignalLamp, MeshRenderer)>();
            if (!byJunction.TryGetValue(id, out var j)) return list;
            for (int a = 0; a < 4; a++)
                for (int i = 0; i < j.Faces[a].Length; i++) list.Add((j.Heads[a][i], j.Last[a], j.Faces[a][i]));
            return list;
        }
    }
}
