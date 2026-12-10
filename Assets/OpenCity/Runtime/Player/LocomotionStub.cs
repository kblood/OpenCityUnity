using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Player
{
    /// <summary>
    /// The locomotion test ground, built at runtime (no scene asset): a flat 1 m grid floor and, along +Z, a 6 m wide course
    /// with a 15 degree ramp up (z 36..44, 2.14 m), a plateau, a 25 degree ramp down (z 48..52.6), then a stair of eight 0.18 m
    /// risers on 0.28 m treads up to a 3 m landing at 1.44 m and eight steps down again (z 56..63.5). A sun with shadows, a
    /// flat sky colour. Everything is on the Default layer; the player goes on Ignore Raycast.
    /// </summary>
    public static class LocomotionStub
    {
        public const float SlopeUpStart = 36f, SlopeUpEnd = 44f, SlopeUpDeg = 15f, PlateauEnd = 48f, SlopeDownDeg = 25f;
        public const float StairsStart = 56f, Rise = 0.18f, Run = 0.28f, Landing = 3f, CourseHalfWidth = 3f;
        public const int Steps = 8;

        public static float SlopeTop => (SlopeUpEnd - SlopeUpStart) * Mathf.Tan(SlopeUpDeg * Mathf.Deg2Rad);
        public static float SlopeDownEnd => PlateauEnd + SlopeTop / Mathf.Tan(SlopeDownDeg * Mathf.Deg2Rad);
        public static float StairsTopStart => StairsStart + Steps * Run;
        public static float StairsDownStart => StairsTopStart + Landing;
        public static float StairsEnd => StairsDownStart + Steps * Run;

        /// <summary>Course segment at a Z (for the drift log and the shots).</summary>
        public static string SegmentAt(float z)
        {
            if (z >= SlopeUpStart && z < SlopeUpEnd) return "slope-up";
            if (z >= SlopeUpEnd && z < PlateauEnd) return "plateau";
            if (z >= PlateauEnd && z < SlopeDownEnd) return "slope-down";
            if (z >= StairsStart && z < StairsTopStart) return "stairs-up";
            if (z >= StairsTopStart && z < StairsDownStart) return "landing";
            if (z >= StairsDownStart && z < StairsEnd) return "stairs-down";
            return "course-flat";
        }

        /// <summary>Ground height of the course at (x, z) (0 off the course).</summary>
        public static float HeightAt(float x, float z)
        {
            if (Mathf.Abs(x) > CourseHalfWidth) return 0f;
            if (z >= SlopeUpStart && z < SlopeUpEnd) return (z - SlopeUpStart) * Mathf.Tan(SlopeUpDeg * Mathf.Deg2Rad);
            if (z >= SlopeUpEnd && z < PlateauEnd) return SlopeTop;
            if (z >= PlateauEnd && z < SlopeDownEnd) return SlopeTop - (z - PlateauEnd) * Mathf.Tan(SlopeDownDeg * Mathf.Deg2Rad);
            if (z >= StairsStart && z < StairsTopStart) return Rise * (Mathf.Floor((z - StairsStart) / Run) + 1);
            if (z >= StairsTopStart && z < StairsDownStart) return Rise * Steps;
            if (z >= StairsDownStart && z < StairsEnd) return Rise * (Steps - 1 - Mathf.Floor((z - StairsDownStart) / Run));
            return 0f;
        }

        public static GameObject Build()
        {
            var root = new GameObject("LocomotionStub");
            var floorMat = Lit("Floor", new Color(0.78f, 0.78f, 0.76f), Grid(new Color(0.62f, 0.62f, 0.6f), new Color(0.3f, 0.3f, 0.3f)), 0.25f);
            var courseMat = Lit("Course", new Color(0.86f, 0.74f, 0.58f), Grid(new Color(0.85f, 0.85f, 0.85f), new Color(0.35f, 0.3f, 0.25f)), 0.3f);

            var floor = Box(root, "Floor", new Vector3(0f, -0.5f, 30f), new Vector3(200f, 1f, 200f), floorMat);
            Tile(floor, 200f, 200f);

            // Ramps: one prism, profile (z, y) up 15 degrees, plateau, down 25 degrees.
            var profile = new List<Vector2>
            {
                new Vector2(SlopeUpStart, 0f), new Vector2(SlopeUpEnd, SlopeTop), new Vector2(PlateauEnd, SlopeTop), new Vector2(SlopeDownEnd, 0f),
            };
            Prism(root, "Ramps", profile, CourseHalfWidth, courseMat);

            for (int k = 0; k < Steps; k++)
            {
                float top = Rise * (k + 1);
                Box(root, $"StepUp{k}", new Vector3(0f, top / 2f, StairsStart + Run * (k + 0.5f)), new Vector3(2 * CourseHalfWidth, top, Run), courseMat);
            }
            Box(root, "Landing", new Vector3(0f, Rise * Steps / 2f, StairsTopStart + Landing / 2f), new Vector3(2 * CourseHalfWidth, Rise * Steps, Landing), courseMat);
            for (int k = 0; k < Steps - 1; k++)
            {
                float top = Rise * (Steps - 1 - k);
                Box(root, $"StepDown{k}", new Vector3(0f, top / 2f, StairsDownStart + Run * (k + 0.5f)), new Vector3(2 * CourseHalfWidth, top, Run), courseMat);
            }

            var sunGo = new GameObject("Sun");
            sunGo.transform.SetParent(root.transform, false);
            sunGo.transform.rotation = Quaternion.Euler(48f, 140f, 0f);
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.4f;
            sun.color = new Color(1f, 0.96f, 0.9f);
            sun.shadows = LightShadows.Soft;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.7f, 0.82f);
            RenderSettings.ambientEquatorColor = new Color(0.5f, 0.52f, 0.55f);
            RenderSettings.ambientGroundColor = new Color(0.3f, 0.28f, 0.26f);
            RenderSettings.fog = false;
            RenderSettings.skybox = null;
            return root;
        }

        static GameObject Box(GameObject parent, string name, Vector3 centre, Vector3 size, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = centre;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = m;
            return go;
        }

        /// <summary>World-space UVs on a cube's top: one grid cell per metre.</summary>
        static void Tile(GameObject box, float sx, float sz)
        {
            var r = box.GetComponent<Renderer>();
            var block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            block.SetVector("_BaseMap_ST", new Vector4(sx, sz, 0f, 0f));
            r.SetPropertyBlock(block);
        }

        /// <summary>A prism from a convex (z, y) profile, extruded over x in [-halfWidth, halfWidth], with a mesh collider.</summary>
        static void Prism(GameObject parent, string name, List<Vector2> profile, float halfWidth, Material m)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            int n = profile.Count;
            // Caps (fans): left at -x, right at +x.
            foreach (float x in new[] { -halfWidth, halfWidth })
            {
                int b = verts.Count;
                foreach (var p in profile) { verts.Add(new Vector3(x, p.y, p.x)); uvs.Add(new Vector2(p.x, p.y)); }
                for (int i = 1; i + 1 < n; i++)
                {
                    if (x < 0) { tris.Add(b); tris.Add(b + i + 1); tris.Add(b + i); }
                    else { tris.Add(b); tris.Add(b + i); tris.Add(b + i + 1); }
                }
            }
            // Sides: each profile edge (including the bottom, closing edge) as a quad.
            for (int i = 0; i < n; i++)
            {
                var a = profile[i];
                var c = profile[(i + 1) % n];
                int b = verts.Count;
                float len = Vector2.Distance(a, c);
                verts.Add(new Vector3(-halfWidth, a.y, a.x)); uvs.Add(new Vector2(0f, 0f));
                verts.Add(new Vector3(halfWidth, a.y, a.x)); uvs.Add(new Vector2(2 * halfWidth, 0f));
                verts.Add(new Vector3(halfWidth, c.y, c.x)); uvs.Add(new Vector2(2 * halfWidth, len));
                verts.Add(new Vector3(-halfWidth, c.y, c.x)); uvs.Add(new Vector2(0f, len));
                tris.AddRange(new[] { b, b + 2, b + 1, b, b + 3, b + 2 });
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            // The order above faces outward for a profile wound clockwise in (z, y); FixWinding flips a counter-clockwise one.
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = FixWinding(mesh, profile);
            go.AddComponent<MeshRenderer>().sharedMaterial = m;
            go.AddComponent<MeshCollider>().sharedMesh = go.GetComponent<MeshFilter>().sharedMesh;
        }

        static Mesh FixWinding(Mesh mesh, List<Vector2> profile)
        {
            // Signed area of the profile in (z, y): negative = clockwise, which the triangle order in Prism assumes.
            float area = 0f;
            for (int i = 0; i < profile.Count; i++)
            {
                var a = profile[i];
                var b = profile[(i + 1) % profile.Count];
                area += a.x * b.y - b.x * a.y;
            }
            bool flip = area > 0f;
            if (!flip) return mesh;
            var t = mesh.triangles;
            for (int i = 0; i < t.Length; i += 3) (t[i + 1], t[i + 2]) = (t[i + 2], t[i + 1]);
            mesh.triangles = t;
            mesh.RecalculateNormals();
            return mesh;
        }

        static Texture2D Grid(Color fill, Color line)
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "Grid", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8 };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    bool edge = x < 2 || y < 2;
                    bool half = x == size / 2 || y == size / 2;
                    px[y * size + x] = edge ? line : half ? Color.Lerp(fill, line, 0.35f) : fill;
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        static Material Lit(string name, Color colour, Texture2D tex, float smoothness)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) return null;
            var m = new Material(shader) { name = name };
            m.SetColor("_BaseColor", colour);
            m.SetTexture("_BaseMap", tex);
            m.SetFloat("_Smoothness", smoothness);
            return m;
        }
    }
}
