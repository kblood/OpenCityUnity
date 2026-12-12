using System.Collections.Generic;
using OpenCity.City;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Missions
{
    /// <summary>
    /// The mission markers in the world, after the browser's (src/game/missions/index.js): a gold ring (torus, radius 1.15) with a
    /// faint open corona cylinder at every mission start while none runs, and a teal ring (radius 2.8) on the current objective.
    /// Positions are set from JS-frame points each frame through the floating origin, so a rebase cannot strand them.
    /// </summary>
    public sealed class MissionMarkers : MonoBehaviour
    {
        public const string MaterialFolder = "OpenCityMissions/Materials/";
        static readonly Color Gold = new Color32(0xf0, 0xc8, 0x79, 255), Teal = new Color32(0x55, 0xdf, 0xcd, 255);

        public FloatingOrigin origin;
        readonly List<Marker> starts = new List<Marker>();
        Marker goal;
        Mesh ring, corona;
        Material goldMat, tealMat, coronaMat;

        sealed class Marker
        {
            public Transform Root;
            public GameObject Corona;
        }

        public void Build(IReadOnlyList<JsPoint> startPoints)
        {
            ring = Torus(1f, 0.075f, 32, 8);
            corona = OpenCylinder(0.96f, 1.05f, 1.7f, 24);
            goldMat = Mat("MarkerGold", Gold, 0.8f);
            tealMat = Mat("MarkerTeal", Teal, 0.8f);
            coronaMat = Mat("MarkerCorona", Gold, 0.14f);
            foreach (var p in startPoints) starts.Add(Make("MissionStart", goldMat, 1.15f, true));
            goal = Make("MissionGoal", tealMat, 2.8f, false);
            goal.Root.gameObject.SetActive(false);
            Points = startPoints;
        }

        IReadOnlyList<JsPoint> Points;

        Marker Make(string name, Material m, float size, bool withCorona)
        {
            var root = new GameObject(name).transform;
            root.SetParent(transform, false);
            var r = new GameObject("Ring");
            r.transform.SetParent(root, false);
            r.transform.localScale = Vector3.one * size;
            r.transform.localPosition = new Vector3(0, 0.22f, 0);
            r.AddComponent<MeshFilter>().sharedMesh = ring;
            var mr = r.AddComponent<MeshRenderer>();
            mr.sharedMaterial = m; mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
            var marker = new Marker { Root = root };
            if (withCorona)
            {
                var c = new GameObject("Corona");
                c.transform.SetParent(root, false);
                c.transform.localPosition = new Vector3(0, 0.88f, 0);
                c.AddComponent<MeshFilter>().sharedMesh = corona;
                var cr = c.AddComponent<MeshRenderer>();
                cr.sharedMaterial = coronaMat; cr.shadowCastingMode = ShadowCastingMode.Off; cr.receiveShadows = false;
                marker.Corona = c;
            }
            return marker;
        }

        /// <summary>Shows the starts (no mission running) or the goal ring (a mission running, at <paramref name="goalPoint"/>).</summary>
        public void Apply(bool showStarts, JsPoint? goalPoint)
        {
            for (int i = 0; i < starts.Count; i++)
            {
                starts[i].Root.gameObject.SetActive(showStarts);
                if (showStarts) starts[i].Root.position = Engine(Points[i]);
            }
            bool g = !showStarts && goalPoint.HasValue;
            goal.Root.gameObject.SetActive(g);
            if (g) goal.Root.position = Engine(goalPoint.Value);
        }

        Vector3 Engine(JsPoint p) => origin != null ? origin.ToEngine(-p.X, p.Y, p.Z) : new Vector3((float)-p.X, (float)p.Y, (float)p.Z);

        static Material Mat(string name, Color color, float alpha)
        {
            var m = Resources.Load<Material>(MaterialFolder + name);
            if (m != null) return m;
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Universal Render Pipeline/Lit");
            m = new Material(shader) { name = name + " (runtime)" };
            color.a = alpha;
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_Cull", 0f);
            m.SetFloat("_ZWrite", 0f);
            m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)RenderQueue.Transparent;
            return m;
        }

        static Mesh Torus(float radius, float tube, int segments, int sides)
        {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i <= segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                var center = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * radius;
                for (int j = 0; j < sides; j++)
                {
                    float b = j / (float)sides * Mathf.PI * 2f;
                    var n = new Vector3(Mathf.Cos(a) * Mathf.Cos(b), Mathf.Sin(b), Mathf.Sin(a) * Mathf.Cos(b));
                    v.Add(center + n * tube);
                }
            }
            for (int i = 0; i < segments; i++)
                for (int j = 0; j < sides; j++)
                {
                    int a = i * sides + j, b = i * sides + (j + 1) % sides, c = (i + 1) * sides + j, d = (i + 1) * sides + (j + 1) % sides;
                    t.Add(a); t.Add(c); t.Add(b); t.Add(b); t.Add(c); t.Add(d);
                }
            var mesh = new Mesh { name = "MissionRing" };
            mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>The corona: an open tube, radius <paramref name="bottom"/> at the foot and <paramref name="top"/> at the head, drawn from both sides.</summary>
        static Mesh OpenCylinder(float bottom, float top, float height, int segments)
        {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i <= segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f, c = Mathf.Cos(a), s = Mathf.Sin(a);
                v.Add(new Vector3(c * bottom, -height / 2f, s * bottom));
                v.Add(new Vector3(c * top, height / 2f, s * top));
            }
            for (int i = 0; i < segments; i++)
            {
                int a = i * 2, b = a + 1, c = a + 2, d = a + 3;
                t.Add(a); t.Add(b); t.Add(c); t.Add(c); t.Add(b); t.Add(d);
                t.Add(a); t.Add(c); t.Add(b); t.Add(c); t.Add(d); t.Add(b);
            }
            var mesh = new Mesh { name = "MissionCorona" };
            mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.RecalculateBounds();
            return mesh;
        }
    }
}
