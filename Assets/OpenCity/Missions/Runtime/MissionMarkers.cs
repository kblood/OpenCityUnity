using System.Collections.Generic;
using OpenCity.City;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Missions
{
    /// <summary>
    /// The mission markers in the world, after the browser's (src/game/missions/index.js): a gold ring (torus, radius 1.15) with a
    /// faint open corona cylinder at every mission start while none runs, and a teal ring (radius 2.8) on the current objective.
    /// An objective that is a person or a car (follow the target, escape the rival) gets a small pointer over it instead: an
    /// inverted pyramid, yellow for a target and red for an enemy, that bobs and turns slowly and keeps a readable size on screen
    /// far off (<see cref="ApplyTarget"/>).
    /// Positions are set from JS-frame points each frame through the floating origin, so a rebase cannot strand them.
    /// </summary>
    public sealed class MissionMarkers : MonoBehaviour
    {
        public const string MaterialFolder = "OpenCityMissions/Materials/";
        static readonly Color Gold = new Color32(0xf0, 0xc8, 0x79, 255), Teal = new Color32(0x55, 0xdf, 0xcd, 255);
        /// <summary>The pointer's colours: the map's target yellow and enemy red (OpenCity.Hud.MapStyle, MissionTarget and MissionEnemy).</summary>
        public static readonly Color TargetYellow = new Color32(0xfa, 0xe0, 0x8a, 255), EnemyRed = new Color32(0xfc, 0x69, 0x72, 255);
        /// <summary>The pointer's tip above the point given to <see cref="ApplyTarget"/> (m): over a person's feet, over a car's
        /// ground point (it clears the roof).</summary>
        public const float PersonHeight = 2.6f, CarHeight = 2.4f;
        /// <summary>The pointer's size (m: its height, and the half-width of its top), its bob (m, cycles per second) and its turn (degrees per second).</summary>
        public const float PointerHeight = 0.55f, PointerHalfWidth = 0.3f, BobMetres = 0.12f, BobHz = 0.6f, SpinDegrees = 70f;

        public FloatingOrigin origin;
        readonly List<Marker> starts = new List<Marker>();
        Marker goal;
        Mesh ring, corona, pointer;
        Material goldMat, tealMat, coronaMat, targetMat, enemyMat;
        Transform pointerRoot;
        MeshRenderer pointerRenderer;

        /// <summary>The pointer is shown (a target or an enemy), its tip (engine frame) and its scale (1 near, more far off) this frame.</summary>
        public bool TargetShown => pointerRoot != null && pointerRoot.gameObject.activeSelf;
        public Vector3 TargetAt => pointerRoot != null ? pointerRoot.position : Vector3.zero;
        public float TargetScale => pointerRoot != null ? pointerRoot.localScale.y : 0f;
        /// <summary>The pointer shows an enemy (red), not a target (yellow).</summary>
        public bool TargetEnemy { get; private set; }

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
            pointer = Pointer(PointerHalfWidth, PointerHeight);
            targetMat = Mat("MarkerTarget", TargetYellow, 0.85f);
            enemyMat = Mat("MarkerEnemy", EnemyRed, 0.85f);
            foreach (var p in startPoints) starts.Add(Make("MissionStart", goldMat, 1.15f, true));
            goal = Make("MissionGoal", tealMat, 2.8f, false);
            goal.Root.gameObject.SetActive(false);
            var t = new GameObject("MissionTargetPointer");
            t.transform.SetParent(transform, false);
            t.AddComponent<MeshFilter>().sharedMesh = pointer;
            pointerRenderer = t.AddComponent<MeshRenderer>();
            pointerRenderer.sharedMaterial = targetMat; pointerRenderer.shadowCastingMode = ShadowCastingMode.Off; pointerRenderer.receiveShadows = false;
            pointerRoot = t.transform;
            t.SetActive(false);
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

        /// <summary>Shows the pointer over the objective's person or car at <paramref name="at"/> (JS frame; null hides it), its tip
        /// <paramref name="height"/> m above that point (<see cref="PersonHeight"/>, <see cref="CarHeight"/>), red for an
        /// <paramref name="enemy"/>, else yellow. Call it every frame while it shows: it bobs, turns, and grows with distance so it
        /// keeps about the witness markers' size on screen (OpenCity.Wanted.CallMarkers.SizeAt), never smaller than its own.</summary>
        public void ApplyTarget(JsPoint? at, bool enemy, float height)
        {
            if (pointerRoot == null) return;
            bool on = at.HasValue;
            if (pointerRoot.gameObject.activeSelf != on) pointerRoot.gameObject.SetActive(on);
            if (!on) return;
            float now = Time.time;
            Vector3 tip = Engine(at.Value) + Vector3.up * (height + BobMetres * Mathf.Sin(now * BobHz * Mathf.PI * 2f));
            float scale = 1f;
            var cam = Camera.main;
            if (cam != null)
            {
                float k = 2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / 1080f; // metres per reference pixel at 1 m
                float size = OpenCity.Wanted.CallMarkers.SizeAt(Vector3.Distance(cam.transform.position, tip), k);
                scale = Mathf.Max(1f, size / OpenCity.Wanted.CallMarkers.MinSize);
            }
            // the mesh's pivot is its tip, so a pointer drawn bigger far off grows upward, clear of the head or the roof
            pointerRoot.SetPositionAndRotation(tip, Quaternion.Euler(0f, Mathf.Repeat(now * SpinDegrees, 360f), 0f));
            pointerRoot.localScale = new Vector3(scale, scale, scale);
            if (TargetEnemy != enemy) pointerRenderer.sharedMaterial = enemy ? enemyMat : targetMat;
            TargetEnemy = enemy;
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

        /// <summary>The pointer: an inverted square pyramid, its tip at the origin and its top (half-width <paramref name="half"/>) at
        /// <paramref name="height"/>, with a lid; drawn from both sides by the marker materials.</summary>
        static Mesh Pointer(float half, float height)
        {
            var v = new List<Vector3>
            {
                Vector3.zero,
                new Vector3(-half, height, -half), new Vector3(half, height, -half), new Vector3(half, height, half), new Vector3(-half, height, half),
            };
            var t = new List<int> { 0, 2, 1, 0, 3, 2, 0, 4, 3, 0, 1, 4, 1, 2, 3, 1, 3, 4 };
            var mesh = new Mesh { name = "MissionPointer" };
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
