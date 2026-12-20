using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GameSystems.Vehicles;
using OpenCity.CityData;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.EditorTools.Vehicles
{
    /// <summary>
    /// A small glTF 2.0 binary (.glb) importer for the GameSystems carkit cars (lane U5): the project has no glTF package (adding
    /// one is a Packages/manifest.json change, which only the platform lane makes), and the cars use a narrow subset. Builds a
    /// prefab: one GameObject per node (names kept: Body, Steer_FL, Wheel_FL, Lamp_Head_L, ...), one Unity mesh per glTF mesh
    /// with one submesh per primitive (each primitive keeps its own vertex range, so a damage system can treat it as the browser's
    /// separate three.js mesh), URP Lit materials and the embedded textures.
    /// Frames: glTF is right-handed, Unity left-handed: x is mirrored (positions, normals, node translations; rotations become
    /// (x, -y, -z, w)) and the triangle winding is reversed, as the browser's frame maps to Unity's everywhere in OpenCity Unity.
    /// UVs flip v (Unity textures start at the bottom row). Tangents are recalculated from the flipped UVs.
    /// Materials: baseColor (factor, texture), metallic/roughness factors (a metallicRoughness texture is ignored: the carkit uses
    /// factors only), normal map and scale, KHR_texture_transform (as the material's tiling), transmission or a
    /// Glass name (transparent glass; a Mirror one is no window and stays opaque), alphaMode BLEND (transparent at the base colour's
    /// alpha: the carkit lamp lenses), double-sided, and the carkit lamp extras: a lamp material keeps its
    /// lamp_emission colour in _EmissionColor (intensity 1; the game multiplies it when the lamp is lit and zeroes it when dark).
    /// Occlusion on the second UV set and clearcoat are not used (URP Lit has neither). Meshes stay readable (the crumple
    /// deformer reads and writes them). Helper meshes whose material starts with "__" (the carkit cargo volume) get no renderer.
    /// Double-sided opaque materials: URP Lit with Cull Off lights a back face with its front's normal (three.js flips it), so a
    /// panel seen from behind (inside a dent, through a seam) read white. Their primitives instead get a back-face twin appended
    /// to their own vertex range (the same vertices with negated normals, the winding reversed) and cull back faces; the dent
    /// binding crushes the front half once and writes both. Glass keeps Cull Off.
    /// Vertex layout: stream 0 holds position and normal only (Float32 x3 each), stream 1 tangent and uv, so the dent binding
    /// uploads a crushed part's range straight into stream 0.
    /// Car paint (lane U5 polish 2): every wear material (GameSystems.Vehicles.WearMaterial, the browser's wear.js names: paint,
    /// plastic, trim, ...) is SG_CarPaint instead of URP Lit, the same base colour, metallic, smoothness and tiled normal map plus
    /// the browser's crash marks; a mesh that draws one gets a mark stream (TexCoord3, UNorm8 x4, all zero, alone in the last
    /// stream) the dent binding writes crumple.js markCrumple's bytes into, as vehicle-materials adds its `crumple` attribute.
    /// </summary>
    [ScriptedImporter(6, "glb")]
    public sealed class GlbImporter : ScriptedImporter
    {
        const uint Magic = 0x46546C67, JsonChunk = 0x4E4F534A, BinChunk = 0x004E4942;
        /// <summary>The car paint graph (tools/look/make-assets.mjs SG_CarPaint).</summary>
        public const string CarPaintGraph = "Assets/OpenCity/Look/Shaders/SG_CarPaint.shadergraph";

        public override void OnImportAsset(AssetImportContext ctx)
        {
            byte[] file = File.ReadAllBytes(ctx.assetPath);
            var gltf = new Gltf(file);
            var textures = new Dictionary<(int, bool), Texture2D>();
            var materials = new Material[gltf.Count("materials")];
            var twinned = new bool[materials.Length];
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) throw new Exception("URP Lit shader not found");
            ctx.DependsOnArtifact(CarPaintGraph);
            Shader carPaint = AssetDatabase.LoadAssetAtPath<Shader>(CarPaintGraph);
            if (carPaint == null) throw new Exception($"{CarPaintGraph} not found");

            Texture2D Texture(int textureIndex, bool linear)
            {
                if (textures.TryGetValue((textureIndex, linear), out var made)) return made;
                var t = Jn.Obj(gltf.List("textures")[textureIndex]);
                int source = (int)Jn.Num(t, "source");
                var image = Jn.Obj(gltf.List("images")[source]);
                byte[] bytes = gltf.View((int)Jn.Num(image, "bufferView"));
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
                if (!tex.LoadImage(bytes, false)) throw new Exception($"image {source} does not decode");
                tex.name = (Jn.Opt(image, "name") as string ?? $"image{source}") + (linear ? "_linear" : "");
                tex.wrapMode = TextureWrapMode.Repeat;
                tex.filterMode = FilterMode.Trilinear;
                tex.anisoLevel = 4;
                tex.Apply(true, false);
                tex.Compress(true);
                ctx.AddObjectToAsset($"tex{textureIndex}{(linear ? "L" : "S")}", tex);
                textures[(textureIndex, linear)] = tex;
                return tex;
            }

            var marked = new bool[materials.Length];
            for (int i = 0; i < materials.Length; i++) materials[i] = MakeMaterial(ctx, gltf, i, lit, carPaint, Texture, out twinned[i], out marked[i]);

            var meshes = new Mesh[gltf.Count("meshes")];
            var meshMaterials = new Material[meshes.Length][];
            for (int i = 0; i < meshes.Length; i++)
            {
                meshes[i] = MakeMesh(gltf, i, materials, twinned, marked, out meshMaterials[i]);
                ctx.AddObjectToAsset($"mesh{i}", meshes[i]);
            }

            var scenes = gltf.List("scenes");
            int sceneIndex = gltf.Root.TryGetValue("scene", out object s) ? (int)(double)s : 0;
            var roots = Jn.Arr(Jn.Get(Jn.Obj(scenes[sceneIndex]), "nodes"));
            GameObject root;
            if (roots.Count == 1) root = MakeNode(gltf, (int)(double)roots[0], null, meshes, meshMaterials);
            else
            {
                root = new GameObject(Path.GetFileNameWithoutExtension(ctx.assetPath));
                foreach (object n in roots) MakeNode(gltf, (int)(double)n, root.transform, meshes, meshMaterials);
            }
            ctx.AddObjectToAsset("root", root);
            ctx.SetMainObject(root);
        }

        /// <summary>A weapon model (Assets/OpenCity/Weapons, lane aim-weapons): plain URP Lit materials, no car paint.</summary>
        public static bool IsWeapon(string assetPath) => assetPath.Replace('\\', '/').Contains("/Weapons/Resources/WeaponModels/");

        static GameObject MakeNode(Gltf gltf, int index, Transform parent, Mesh[] meshes, Material[][] meshMaterials)
        {
            var node = Jn.Obj(gltf.List("nodes")[index]);
            var go = new GameObject(Jn.Opt(node, "name") as string ?? $"node{index}");
            if (parent != null) go.transform.SetParent(parent, false);
            if (Jn.Opt(node, "matrix") != null) throw new Exception($"node {go.name}: matrix transforms are not supported");
            if (Jn.Opt(node, "translation") is List<object> t) go.transform.localPosition = new Vector3(-F(t[0]), F(t[1]), F(t[2]));
            if (Jn.Opt(node, "rotation") is List<object> r) go.transform.localRotation = new Quaternion(F(r[0]), -F(r[1]), -F(r[2]), F(r[3]));
            if (Jn.Opt(node, "scale") is List<object> sc) go.transform.localScale = new Vector3(F(sc[0]), F(sc[1]), F(sc[2]));
            if (Jn.Opt(node, "mesh") is double m)
            {
                int mi = (int)m;
                Material[] mats = meshMaterials[mi];
                bool helper = Array.TrueForAll(mats, x => x != null && x.name.StartsWith("__"));
                if (!helper)
                {
                    go.AddComponent<MeshFilter>().sharedMesh = meshes[mi];
                    var renderer = go.AddComponent<MeshRenderer>();
                    renderer.sharedMaterials = mats;
                    renderer.shadowCastingMode = ShadowCastingMode.On;
                }
            }
            if (Jn.Opt(node, "children") is List<object> children)
                foreach (object c in children) MakeNode(gltf, (int)(double)c, go.transform, meshes, meshMaterials);
            return go;
        }

        static float F(object o) => (float)(double)o;

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct PosNormal { public Vector3 P, N; }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct TangentUv { public Vector4 T; public Vector2 Uv; }

        static Mesh MakeMesh(Gltf gltf, int index, Material[] materials, bool[] twinned, bool[] marked, out Material[] used)
        {
            var def = Jn.Obj(gltf.List("meshes")[index]);
            var prims = Jn.Arr(Jn.Get(def, "primitives"));
            var positions = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var submeshes = new List<int[]>();
            var mats = new List<Material>();
            bool anyNormals = true, anyUv = false, anyMarks = false;
            foreach (object p in prims)
            {
                var prim = Jn.Obj(p);
                if (Jn.Opt(prim, "mode") is double mode && (int)mode != 4) continue;
                var attrs = Jn.Obj(Jn.Get(prim, "attributes"));
                int start = positions.Count;
                float[] pos = gltf.Floats((int)Jn.Num(attrs, "POSITION"), out int count, out _);
                for (int i = 0; i < count; i++) positions.Add(new Vector3(-pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]));
                if (attrs.TryGetValue("NORMAL", out object na))
                {
                    float[] n = gltf.Floats((int)(double)na, out _, out _);
                    for (int i = 0; i < count; i++) normals.Add(new Vector3(-n[i * 3], n[i * 3 + 1], n[i * 3 + 2]));
                }
                else { anyNormals = false; for (int i = 0; i < count; i++) normals.Add(Vector3.up); }
                if (attrs.TryGetValue("TEXCOORD_0", out object ta))
                {
                    anyUv = true;
                    float[] uv = gltf.Floats((int)(double)ta, out _, out _);
                    for (int i = 0; i < count; i++) uvs.Add(new Vector2(uv[i * 2], 1f - uv[i * 2 + 1]));
                }
                else for (int i = 0; i < count; i++) uvs.Add(Vector2.zero);
                int[] tri;
                if (Jn.Opt(prim, "indices") is double ia) tri = gltf.Ints((int)ia);
                else { tri = new int[count]; for (int i = 0; i < count; i++) tri[i] = i; }
                int materialIndex = Jn.Opt(prim, "material") is double mi ? (int)mi : -1;
                bool twin = materialIndex >= 0 && twinned[materialIndex];
                if (materialIndex >= 0 && marked[materialIndex]) anyMarks = true;
                var flipped = new int[twin ? tri.Length * 2 : tri.Length];
                for (int i = 0; i + 2 < tri.Length; i += 3)
                {
                    flipped[i] = tri[i] + start; flipped[i + 1] = tri[i + 2] + start; flipped[i + 2] = tri[i + 1] + start;
                    // the back-face twin: the same corners count vertices on, in the glTF winding (reversed again)
                    if (twin) { int t = tri.Length + i; flipped[t] = tri[i] + start + count; flipped[t + 1] = tri[i + 1] + start + count; flipped[t + 2] = tri[i + 2] + start + count; }
                }
                if (twin)
                {
                    for (int i = 0; i < count; i++)
                    {
                        positions.Add(positions[start + i]);
                        normals.Add(-normals[start + i]);
                        uvs.Add(uvs[start + i]);
                    }
                }
                submeshes.Add(flipped);
                mats.Add(materialIndex >= 0 ? materials[materialIndex] : null);
            }
            var mesh = new Mesh { name = Jn.Opt(def, "name") as string ?? $"mesh{index}" };
            mesh.indexFormat = positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            int vertexCount = positions.Count;
            var layout = new List<VertexAttributeDescriptor>
            {
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3, 0),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3, 0),
            };
            if (anyUv)
            {
                layout.Add(new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.Float32, 4, 1));
                layout.Add(new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2, 1));
            }
            int markStream = anyUv ? 2 : 1;
            if (anyMarks) layout.Add(new VertexAttributeDescriptor(VertexAttribute.TexCoord3, VertexAttributeFormat.UNorm8, 4, markStream));
            mesh.SetVertexBufferParams(vertexCount, layout.ToArray());
            var stream0 = new PosNormal[vertexCount];
            for (int i = 0; i < vertexCount; i++) stream0[i] = new PosNormal { P = positions[i], N = normals[i] };
            mesh.SetVertexBufferData(stream0, 0, 0, vertexCount, 0);
            if (anyUv)
            {
                var stream1 = new TangentUv[vertexCount];
                for (int i = 0; i < vertexCount; i++) stream1[i] = new TangentUv { T = new Vector4(1, 0, 0, 1), Uv = uvs[i] };
                mesh.SetVertexBufferData(stream1, 0, 0, vertexCount, 1);
            }
            if (anyMarks) mesh.SetVertexBufferData(new uint[vertexCount], 0, 0, vertexCount, markStream);
            mesh.subMeshCount = submeshes.Count;
            for (int i = 0; i < submeshes.Count; i++) mesh.SetTriangles(submeshes[i], i, false);
            if (!anyNormals) mesh.RecalculateNormals();
            if (anyUv) mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            used = mats.ToArray();
            return mesh;
        }

        static Material MakeMaterial(AssetImportContext ctx, Gltf gltf, int index, Shader lit, Shader carPaint, Func<int, bool, Texture2D> texture,
            out bool twinned, out bool marked)
        {
            var def = Jn.Obj(gltf.List("materials")[index]);
            string name = Jn.Opt(def, "name") as string ?? $"material{index}";
            // (SG_CarPaint has no base colour map: a textured wear material stays URP Lit, unmarked; the weapons'
            // Paint_* finishes are no car paint and take no crash marks)
            marked = !IsWeapon(ctx.assetPath) && WearMaterial.Is(name) && !(Jn.Opt(Jn.Opt(def, "pbrMetallicRoughness") as Dictionary<string, object> ?? new Dictionary<string, object>(), "baseColorTexture") is Dictionary<string, object>);
            if (marked) return MakePaint(ctx, def, name, index, carPaint, texture, out twinned);
            var m = new Material(lit) { name = name };
            var pbr = Jn.Opt(def, "pbrMetallicRoughness") as Dictionary<string, object> ?? new Dictionary<string, object>();
            var ext = Jn.Opt(def, "extensions") as Dictionary<string, object> ?? new Dictionary<string, object>();
            var extras = Jn.Opt(def, "extras") as Dictionary<string, object>;
            Color baseColor = Jn.Opt(pbr, "baseColorFactor") is List<object> bc ? new Color(F(bc[0]), F(bc[1]), F(bc[2]), F(bc[3])) : Color.white;
            float metallic = (float)Jn.Num(pbr, "metallicFactor", 1), roughness = (float)Jn.Num(pbr, "roughnessFactor", 1);
            // BACKLOG 24 (carkit Linden, Skarv): Mirror_Glass is an opaque metal mirror, not a pane; the lamp covers (Lamp_Lens_*,
            // Lamp_Projector_Lens) are alphaMode BLEND without transmission, opaque they hid the LEDs behind them. The older cars have
            // no Mirror material and no BLEND one but the rendererless __cargo_volume, so they import as before.
            bool glass = ext.ContainsKey("KHR_materials_transmission")
                || (name.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0 && name.IndexOf("mirror", StringComparison.OrdinalIgnoreCase) < 0);
            bool blend = !glass && !name.StartsWith("__") && (Jn.Opt(def, "alphaMode") as string) == "BLEND";
            Dictionary<string, object> transform = null;

            if (Jn.Opt(pbr, "baseColorTexture") is Dictionary<string, object> bt)
            {
                m.SetTexture("_BaseMap", texture((int)Jn.Num(bt, "index"), false));
                transform = TextureTransform(bt);
            }
            // metallicRoughness textures are not used by the carkit cars (factors only); the factors apply to the whole material
            if (Jn.Opt(def, "normalTexture") is Dictionary<string, object> nt)
            {
                m.SetTexture("_BumpMap", texture((int)Jn.Num(nt, "index"), true));
                m.SetFloat("_BumpScale", (float)Jn.Num(nt, "scale", 1));
                m.EnableKeyword("_NORMALMAP");
                transform ??= TextureTransform(nt);
            }
            if (transform != null)
            {
                // glTF: uv' = offset + scale * uv with v down; Unity samples (u, 1 - v): tiling = scale, offset.y = 1 - offset.y - scale.y
                var scale = Jn.Opt(transform, "scale") is List<object> sc ? new Vector2(F(sc[0]), F(sc[1])) : Vector2.one;
                var offset = Jn.Opt(transform, "offset") is List<object> of ? new Vector2(F(of[0]), F(of[1])) : Vector2.zero;
                m.SetTextureScale("_BaseMap", scale);
                m.SetTextureOffset("_BaseMap", new Vector2(offset.x, 1f - offset.y - scale.y));
            }
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", 1f - roughness);
            bool doubleSided = Jn.Opt(def, "doubleSided") is bool ds && ds;
            // double-sided opaque: back-face twins in the mesh (MakeMesh), so the faces cull; double-sided glass and lenses draw both sides
            twinned = doubleSided && !glass && !blend;
            m.SetFloat("_Cull", doubleSided && (glass || blend) ? (float)CullMode.Off : (float)CullMode.Back);

            if (glass || blend)
            {
                // glass at a fixed 22 % (its transmission or name says pane, not its alpha); a BLEND lens at its own base alpha
                if (glass) baseColor.a = 0.22f;
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (int)RenderQueue.Transparent;
                if (glass) m.SetFloat("_Smoothness", 0.96f);
            }
            // glTF factors are linear; Material.SetColor takes gamma-space colours in a linear project.
            m.SetColor("_BaseColor", new Color(baseColor.r, baseColor.g, baseColor.b).gamma * new Color(1, 1, 1, 0) + new Color(0, 0, 0, baseColor.a));

            Color emission = Color.black;
            if (extras != null && Jn.Opt(extras, "lamp_emission") is List<object> le) emission = new Color(F(le[0]), F(le[1]), F(le[2]));
            else if (Jn.Opt(def, "emissiveFactor") is List<object> ef)
            {
                float strength = ext.TryGetValue("KHR_materials_emissive_strength", out object es) ? (float)Jn.Num(Jn.Obj(es), "emissiveStrength", 1) : 1f;
                emission = new Color(F(ef[0]), F(ef[1]), F(ef[2])) * strength;
            }
            if (emission.maxColorComponent > 0f || name.StartsWith("Lamp_"))
            {
                m.SetColor("_EmissionColor", emission.gamma);
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            ctx.AddObjectToAsset($"mat{index}", m);
            return m;
        }

        // A wear material: SG_CarPaint with what URP Lit would draw (base colour, metallic, smoothness, the normal map at the
        // material's tiling and scale) in _BaseColor, _Finish (metallic, smoothness, plastic kind, normal scale) and _BumpMap.
        static Material MakePaint(AssetImportContext ctx, Dictionary<string, object> def, string name, int index, Shader carPaint,
            Func<int, bool, Texture2D> texture, out bool twinned)
        {
            var m = new Material(carPaint) { name = name };
            var pbr = Jn.Opt(def, "pbrMetallicRoughness") as Dictionary<string, object> ?? new Dictionary<string, object>();
            Color baseColor = Jn.Opt(pbr, "baseColorFactor") is List<object> bc ? new Color(F(bc[0]), F(bc[1]), F(bc[2]), F(bc[3])) : Color.white;
            float metallic = (float)Jn.Num(pbr, "metallicFactor", 1), roughness = (float)Jn.Num(pbr, "roughnessFactor", 1);
            float bumpScale = 0f;
            if (Jn.Opt(def, "normalTexture") is Dictionary<string, object> nt)
            {
                m.SetTexture("_BumpMap", texture((int)Jn.Num(nt, "index"), true));
                bumpScale = (float)Jn.Num(nt, "scale", 1);
                if (TextureTransform(nt) is Dictionary<string, object> transform)
                {
                    var scale = Jn.Opt(transform, "scale") is List<object> sc ? new Vector2(F(sc[0]), F(sc[1])) : Vector2.one;
                    var offset = Jn.Opt(transform, "offset") is List<object> of ? new Vector2(F(of[0]), F(of[1])) : Vector2.zero;
                    m.SetTextureScale("_BumpMap", scale);
                    m.SetTextureOffset("_BumpMap", new Vector2(offset.x, 1f - offset.y - scale.y));
                }
            }
            m.SetVector("_Finish", new Vector4(metallic, 1f - roughness, WearMaterial.IsPlastic(name) ? 1f : 0f, bumpScale));
            m.SetColor("_BaseColor", new Color(baseColor.r, baseColor.g, baseColor.b).gamma * new Color(1, 1, 1, 0) + new Color(0, 0, 0, baseColor.a));
            twinned = Jn.Opt(def, "doubleSided") is bool ds && ds;
            ctx.AddObjectToAsset($"mat{index}", m);
            return m;
        }

        static Dictionary<string, object> TextureTransform(Dictionary<string, object> info) =>
            Jn.Opt(info, "extensions") is Dictionary<string, object> e && Jn.Opt(e, "KHR_texture_transform") is Dictionary<string, object> t ? t : null;

        /// <summary>The GLB container: the JSON tree (MiniJson) and the binary chunk, with accessor reads.</summary>
        sealed class Gltf
        {
            public readonly Dictionary<string, object> Root;
            readonly byte[] file;
            readonly int binStart, binLength;

            public Gltf(byte[] bytes)
            {
                file = bytes;
                if (BitConverter.ToUInt32(bytes, 0) != Magic) throw new Exception("not a GLB file");
                int offset = 12;
                while (offset + 8 <= bytes.Length)
                {
                    int length = BitConverter.ToInt32(bytes, offset);
                    uint type = BitConverter.ToUInt32(bytes, offset + 4);
                    if (type == JsonChunk) Root = Jn.Obj(MiniJson.Parse(Encoding.UTF8.GetString(bytes, offset + 8, length)), "glTF");
                    else if (type == BinChunk) { binStart = offset + 8; binLength = length; }
                    offset += 8 + length;
                }
                if (Root == null) throw new Exception("GLB has no JSON chunk");
            }

            public List<object> List(string key) => Jn.Opt(Root, key) as List<object> ?? new List<object>();
            public int Count(string key) => List(key).Count;

            public byte[] View(int index)
            {
                var v = Jn.Obj(List("bufferViews")[index]);
                int start = binStart + (int)Jn.Num(v, "byteOffset", 0), length = (int)Jn.Num(v, "byteLength");
                var copy = new byte[length];
                Buffer.BlockCopy(file, start, copy, 0, length);
                return copy;
            }

            static int Components(string type) => type == "SCALAR" ? 1 : type == "VEC2" ? 2 : type == "VEC3" ? 3 : type == "VEC4" ? 4 : type == "MAT4" ? 16 : throw new Exception($"accessor type {type}");
            static int Size(int componentType) => componentType == 5126 || componentType == 5125 ? 4 : componentType == 5123 || componentType == 5122 ? 2 : 1;

            (int start, int stride, int count, int comps, int ctype, bool normalized) Layout(int accessor)
            {
                var a = Jn.Obj(List("accessors")[accessor]);
                if (Jn.Opt(a, "sparse") != null) throw new Exception("sparse accessors are not supported");
                int comps = Components(Jn.Str(a, "type")), ctype = (int)Jn.Num(a, "componentType"), count = (int)Jn.Num(a, "count");
                var v = Jn.Obj(List("bufferViews")[(int)Jn.Num(a, "bufferView")]);
                int start = binStart + (int)Jn.Num(v, "byteOffset", 0) + (int)Jn.Num(a, "byteOffset", 0);
                int stride = (int)Jn.Num(v, "byteStride", 0);
                if (stride == 0) stride = comps * Size(ctype);
                bool normalized = Jn.Opt(a, "normalized") is bool b && b;
                if (start + (count - 1) * stride + comps * Size(ctype) > binStart + binLength) throw new Exception($"accessor {accessor} runs past the buffer");
                return (start, stride, count, comps, ctype, normalized);
            }

            public float[] Floats(int accessor, out int count, out int comps)
            {
                var l = Layout(accessor);
                count = l.count;
                comps = l.comps;
                var out_ = new float[l.count * l.comps];
                for (int i = 0; i < l.count; i++)
                    for (int c = 0; c < l.comps; c++)
                    {
                        int at = l.start + i * l.stride + c * Size(l.ctype);
                        float value;
                        switch (l.ctype)
                        {
                            case 5126: value = BitConverter.ToSingle(file, at); break;
                            case 5123: value = BitConverter.ToUInt16(file, at); if (l.normalized) value /= 65535f; break;
                            case 5122: value = BitConverter.ToInt16(file, at); if (l.normalized) value = Mathf.Max(value / 32767f, -1f); break;
                            case 5121: value = file[at]; if (l.normalized) value /= 255f; break;
                            case 5120: value = (sbyte)file[at]; if (l.normalized) value = Mathf.Max(value / 127f, -1f); break;
                            default: throw new Exception($"component type {l.ctype}");
                        }
                        out_[i * l.comps + c] = value;
                    }
                return out_;
            }

            public int[] Ints(int accessor)
            {
                var l = Layout(accessor);
                var out_ = new int[l.count];
                for (int i = 0; i < l.count; i++)
                {
                    int at = l.start + i * l.stride;
                    out_[i] = l.ctype == 5125 ? (int)BitConverter.ToUInt32(file, at) : l.ctype == 5123 ? BitConverter.ToUInt16(file, at) : file[at];
                }
                return out_;
            }
        }
    }
}
