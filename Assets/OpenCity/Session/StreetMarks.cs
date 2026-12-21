using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Session
{
    /// <summary>
    /// Paint on the street and plain boxes for the session's places (lane car-dealer: the used-car lot and the impound lot): flat
    /// see-through strips, rings and discs in the mission markers' unlit material, and lit boxes for a booth or a pole. No shadows, no
    /// lights; each caller keeps the materials it made (<paramref name="made"/>) and destroys them with its props.
    /// </summary>
    public static class StreetMarks
    {
        /// <summary>A see-through unlit colour: the mission markers' material (built with the project, so its variant is in the build), tinted.</summary>
        public static Material Mark(Color color, float alpha, List<Material> made)
        {
            var src = Resources.Load<Material>(OpenCity.Missions.MissionMarkers.MaterialFolder + "MarkerTeal");
            Material m;
            if (src != null) m = new Material(src) { name = "Street mark" };
            else
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "Street mark (runtime)" };
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_ZWrite", 0f);
                m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
                m.renderQueue = (int)RenderQueue.Transparent;
            }
            color.a = alpha;
            m.SetColor("_BaseColor", color);
            made?.Add(m);
            return m;
        }

        /// <summary>A flat rectangle <paramref name="size"/> (x by z, m) lying at <paramref name="at"/> in <paramref name="parent"/>.</summary>
        public static GameObject Strip(Transform parent, string name, Vector3 at, Vector2 size, Material m)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            var mesh = new Mesh { name = "StreetStrip" };
            float x = size.x / 2f, z = size.y / 2f;
            mesh.SetVertices(new List<Vector3> { new Vector3(-x, 0f, -z), new Vector3(-x, 0f, z), new Vector3(x, 0f, z), new Vector3(x, 0f, -z) });
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            Draw(go, mesh, m);
            return go;
        }

        /// <summary>The outline of a <paramref name="size"/> rectangle (x by z, m) centred on <paramref name="at"/>, lines <paramref name="width"/> wide.</summary>
        public static void Outline(Transform parent, Vector3 at, Vector2 size, float width, Material m)
        {
            float hx = size.x / 2f, hz = size.y / 2f;
            Strip(parent, "front", at + new Vector3(0f, 0.002f, hz - width / 2f), new Vector2(size.x, width), m);
            Strip(parent, "back", at + new Vector3(0f, 0.002f, -hz + width / 2f), new Vector2(size.x, width), m);
            Strip(parent, "left", at + new Vector3(hx - width / 2f, 0.002f, 0f), new Vector2(width, size.y), m);
            Strip(parent, "right", at + new Vector3(-hx + width / 2f, 0.002f, 0f), new Vector2(width, size.y), m);
        }

        public static void Ring(Transform parent, float radius, float width, Material m)
        {
            var go = new GameObject("ring");
            go.transform.SetParent(parent, false);
            var v = new List<Vector3>();
            var t = new List<int>();
            const int n = 40;
            for (int i = 0; i <= n; i++)
            {
                float a = i / (float)n * Mathf.PI * 2f, c = Mathf.Cos(a), s = Mathf.Sin(a);
                v.Add(new Vector3(c * (radius - width), 0.002f, s * (radius - width)));
                v.Add(new Vector3(c * radius, 0.002f, s * radius));
            }
            for (int i = 0; i < n; i++) { int k = i * 2; t.AddRange(new[] { k, k + 1, k + 3, k, k + 3, k + 2 }); }
            var mesh = new Mesh { name = "StreetRing" };
            mesh.SetVertices(v);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            Draw(go, mesh, m);
        }

        public static void Disc(Transform parent, float radius, Material m)
        {
            var go = new GameObject("disc");
            go.transform.SetParent(parent, false);
            var v = new List<Vector3> { Vector3.zero };
            var t = new List<int>();
            const int n = 40;
            for (int i = 0; i <= n; i++)
            {
                float a = i / (float)n * Mathf.PI * 2f;
                v.Add(new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
            }
            for (int i = 1; i <= n; i++) t.AddRange(new[] { 0, i + 1, i });
            var mesh = new Mesh { name = "StreetDisc" };
            mesh.SetVertices(v);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            Draw(go, mesh, m);
        }

        /// <summary>A lit box (its collider kept when <paramref name="solid"/>): a booth's walls, a roof, a pole.</summary>
        public static GameObject Box(Transform parent, string name, Vector3 at, Vector3 size, Material m, bool solid = true, bool shadows = true)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.transform.localScale = size;
            if (!solid) Bare(go);
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return go;
        }

        /// <summary>Takes a primitive's collider off (at once in the editor, where the catalogue's test builds the props).</summary>
        public static void Bare(GameObject go)
        {
            var c = go.GetComponent<Collider>();
            if (Application.isPlaying) Object.Destroy(c); else Object.DestroyImmediate(c);
        }

        static void Draw(GameObject go, Mesh mesh, Material m)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
    }
}
