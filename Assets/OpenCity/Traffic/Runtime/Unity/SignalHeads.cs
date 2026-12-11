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
    /// The lamps of every signalled junction: the faces <see cref="SignalHeadLayout"/> puts on the corner poles, each a board of three lamps
    /// whose lit lamp is the junction's actuated phase (<see cref="SignalFaces"/>) written to the renderer's Shader User Value. A face
    /// is updated only when its lamp changes, so a steady junction costs a lookup.
    /// </summary>
    public sealed class SignalHeads
    {
        public const double ActiveMetres = 300;

        sealed class Junction
        {
            public string Id;
            public double X, Z;
            public MeshRenderer[] XFaces, ZFaces;
            public SignalLamp LastX = (SignalLamp)(-1), LastZ = (SignalLamp)(-1);
        }

        readonly List<Junction> junctions = new List<Junction>();
        public int Faces { get; private set; }
        public int Junctions => junctions.Count;
        public int Changes { get; private set; }

        public void Build(LaneGraph graph, TrafficSystem traffic, Transform parent)
        {
            var classes = new Dictionary<string, List<string>>();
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
                var xs = new List<MeshRenderer>();
                var zs = new List<MeshRenderer>();
                foreach (var h in heads)
                {
                    var go = new GameObject("Signal " + j.Id + " " + h.Axis);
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
                    (h.Axis == "x" ? xs : zs).Add(r);
                    Faces++;
                }
                junction.XFaces = xs.ToArray();
                junction.ZFaces = zs.ToArray();
                junctions.Add(junction);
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
                var lx = SignalFaces.For(phase.Value, "x");
                var lz = SignalFaces.For(phase.Value, "z");
                if (lx != j.LastX) { j.LastX = lx; Set(j.XFaces, lx); }
                if (lz != j.LastZ) { j.LastZ = lz; Set(j.ZFaces, lz); }
            }
        }

        void Set(MeshRenderer[] faces, SignalLamp lamp)
        {
            uint value = CarCatalog.PackLamp(lamp);
            foreach (var r in faces) r.SetShaderUserValue(value);
            Changes++;
        }

        /// <summary>What a junction's x and z faces show now (for the smoke checks); null for an unknown junction.</summary>
        public bool Shown(string id, out SignalLamp x, out SignalLamp z)
        {
            foreach (var j in junctions) if (j.Id == id) { x = j.LastX; z = j.LastZ; return true; }
            x = z = SignalLamp.Red;
            return false;
        }
    }
}
