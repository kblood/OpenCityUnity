using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace OpenCity.Crowd
{
    /// <summary>
    /// One skinned mesh per rig for its clothes and body (U7b, the crowd's main-thread cost on HIGH). A crowd body is a
    /// CharacterCreator export of about ten skinned meshes on one armature (body, garments, hair, eyes, teeth ...), and every
    /// skinned renderer costs the main thread its skinning, culling and submission each frame. The template's meshes are merged
    /// once into a body mesh and a face-parts mesh (eyes, brows, lashes, teeth, tongue: the parts a mid rig hides), with one
    /// sub-mesh and material per source sub-mesh and every source Mesh LOD level kept; each rig made from the merged template
    /// draws two skinned renderers on its own bones instead of ten. The far and mid figures bake from the unmerged template.
    /// </summary>
    public static class CrowdMerge
    {
        /// <summary>
        /// A copy of <paramref name="template"/> under the same (inactive) parent with its skinned meshes merged, or null with
        /// the reason in <paramref name="problem"/>: a mesh that is not readable, a blend shape in use, a sub-mesh that is not
        /// triangles, or two meshes that bind one bone differently.
        /// </summary>
        public static GameObject Merge(GameObject template, string body, out string problem, out int before, out int after)
        {
            problem = null;
            before = after = 0;
            var copy = Object.Instantiate(template, template.transform.parent);
            copy.name = template.name + " (merged)";
            var parts = new List<SkinnedMeshRenderer>();
            var faces = new List<SkinnedMeshRenderer>();
            foreach (var s in copy.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (s.sharedMesh == null) continue;
                (CrowdBody.IsFacePart(s.name, s.sharedMaterials) ? faces : parts).Add(s);
            }
            before = parts.Count + faces.Count;
            try
            {
                var groups = new List<(Group group, List<SkinnedMeshRenderer> sources)>();
                foreach (var (sources, label) in new[] { (parts, "body"), (faces, "face") })
                    if (sources.Count > 1) groups.Add((Build(sources, body, label), sources));
                if (groups.Count == 0) throw new InvalidOperationException("nothing to merge");
                foreach (var (group, sources) in groups)
                {
                    var main = group.Main;
                    var go = new GameObject($"{group.Label} (merged)") { layer = main.gameObject.layer };
                    go.transform.SetParent(main.transform.parent, false);
                    var smr = go.AddComponent<SkinnedMeshRenderer>();
                    smr.sharedMesh = group.Mesh;
                    smr.bones = group.Bones;
                    smr.rootBone = main.rootBone;
                    smr.sharedMaterials = group.Materials;
                    smr.localBounds = group.Bounds;
                    smr.updateWhenOffscreen = false;
                    smr.quality = main.quality;
                    smr.shadowCastingMode = main.shadowCastingMode;
                    smr.receiveShadows = main.receiveShadows;
                    smr.lightProbeUsage = main.lightProbeUsage;
                    smr.reflectionProbeUsage = main.reflectionProbeUsage;
                    smr.motionVectorGenerationMode = main.motionVectorGenerationMode;
                    smr.skinnedMotionVectors = main.skinnedMotionVectors;
                    smr.renderingLayerMask = main.renderingLayerMask;
                    smr.allowOcclusionWhenDynamic = main.allowOcclusionWhenDynamic;
                    foreach (var s in sources) Object.DestroyImmediate(s);
                }
                after = copy.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length;
                return copy;
            }
            catch (Exception e)
            {
                problem = e.Message;
                Object.DestroyImmediate(copy);
                return null;
            }
        }

        sealed class Group
        {
            public string Label;
            public SkinnedMeshRenderer Main;
            public Mesh Mesh;
            public Transform[] Bones;
            public Material[] Materials;
            public Bounds Bounds;
        }

        /// <summary>One source sub-mesh in the merged index buffer: its indices (all its Mesh LOD levels, as the source lays them
        /// out) and its level ranges relative to the sub-mesh.</summary>
        sealed class Sub
        {
            public int[] Indices;
            public int Count;          // the source sub-mesh descriptor's index count
            public MeshLodRange[] Levels;
        }

        static Group Build(List<SkinnedMeshRenderer> sources, string body, string label)
        {
            var main = sources[0];
            foreach (var s in sources) if (s.sharedMesh.vertexCount > main.sharedMesh.vertexCount) main = s;
            int levels = 1;
            bool tangents = false, colors = false;
            var uv = new bool[4];
            foreach (var s in sources)
            {
                var m = s.sharedMesh;
                if (!m.isReadable) throw new InvalidOperationException($"{m.name} is not readable");
                for (int b = 0; b < m.blendShapeCount; b++)
                    if (Mathf.Abs(s.GetBlendShapeWeight(b)) > 1e-4f) throw new InvalidOperationException($"{m.name} shows blend shape {m.GetBlendShapeName(b)}");
                levels = Math.Max(levels, m.lodCount);
                tangents |= m.HasVertexAttribute(VertexAttribute.Tangent);
                colors |= m.HasVertexAttribute(VertexAttribute.Color);
                for (int c = 0; c < 4; c++) uv[c] |= m.HasVertexAttribute(VertexAttribute.TexCoord0 + c);
            }

            var bones = new List<Transform>();
            var boneOf = new Dictionary<Transform, int>();
            var binds = new List<Matrix4x4>();
            var positions = new List<Vector3>();
            var normals = new List<Vector3>();
            var tangentList = new List<Vector4>();
            var colorList = new List<Color>();
            var uvs = new List<Vector4>[4];
            for (int c = 0; c < 4; c++) uvs[c] = new List<Vector4>();
            var perVertex = new List<byte>();
            var weights = new List<BoneWeight1>();
            var subs = new List<Sub>();
            var materials = new List<Material>();
            var v3 = new List<Vector3>();
            var v4 = new List<Vector4>();
            var cl = new List<Color>();
            Mesh.LodSelectionCurve? curve = null;

            foreach (var s in sources)
            {
                var mesh = s.sharedMesh;
                var sourceBones = s.bones;
                var bindposes = mesh.bindposes;
                if (sourceBones.Length == 0 || sourceBones.Length != bindposes.Length)
                    throw new InvalidOperationException($"{mesh.name}: {sourceBones.Length} bones, {bindposes.Length} bind poses");
                var remap = new int[sourceBones.Length];
                for (int j = 0; j < sourceBones.Length; j++)
                {
                    var t = sourceBones[j];
                    if (t == null) throw new InvalidOperationException($"{mesh.name}: bone {j} is missing");
                    if (boneOf.TryGetValue(t, out int k))
                    {
                        if (!Same(binds[k], bindposes[j])) throw new InvalidOperationException($"{mesh.name} binds {t.name} unlike the other meshes");
                    }
                    else
                    {
                        k = bones.Count;
                        bones.Add(t);
                        binds.Add(bindposes[j]);
                        boneOf[t] = k;
                    }
                    remap[j] = k;
                }

                int n = mesh.vertexCount, first = positions.Count;
                mesh.GetVertices(v3);
                positions.AddRange(v3);
                if (mesh.HasVertexAttribute(VertexAttribute.Normal)) { mesh.GetNormals(v3); normals.AddRange(v3); }
                else Fill(normals, Vector3.up, n);
                if (tangents)
                {
                    if (mesh.HasVertexAttribute(VertexAttribute.Tangent)) { mesh.GetTangents(v4); tangentList.AddRange(v4); }
                    else Fill(tangentList, new Vector4(1f, 0f, 0f, 1f), n);
                }
                if (colors)
                {
                    if (mesh.HasVertexAttribute(VertexAttribute.Color)) { mesh.GetColors(cl); colorList.AddRange(cl); }
                    else Fill(colorList, Color.white, n);
                }
                for (int c = 0; c < 4; c++)
                {
                    if (!uv[c]) continue;
                    if (mesh.HasVertexAttribute(VertexAttribute.TexCoord0 + c)) { mesh.GetUVs(c, v4); uvs[c].AddRange(v4); }
                    else Fill(uvs[c], Vector4.zero, n);
                }
                var counts = mesh.GetBonesPerVertex();
                var all = mesh.GetAllBoneWeights();
                if (counts.Length != n) throw new InvalidOperationException($"{mesh.name} has no skin weights");
                for (int i = 0; i < n; i++) perVertex.Add(counts[i]);
                for (int i = 0; i < all.Length; i++) weights.Add(new BoneWeight1 { boneIndex = remap[all[i].boneIndex], weight = all[i].weight });
                if (curve == null && mesh.lodCount > 1) curve = mesh.lodSelectionCurve;

                var shared = s.sharedMaterials;
                int[] index;
                using (var data = Mesh.AcquireReadOnlyMeshData(mesh))
                {
                    var md = data[0];
                    if (md.indexFormat == IndexFormat.UInt16)
                    {
                        var ix = md.GetIndexData<ushort>();
                        index = new int[ix.Length];
                        for (int i = 0; i < ix.Length; i++) index[i] = ix[i];
                    }
                    else
                    {
                        var ix = md.GetIndexData<uint>();
                        index = new int[ix.Length];
                        for (int i = 0; i < ix.Length; i++) index[i] = (int)ix[i];
                    }
                }
                for (int k = 0; k < mesh.subMeshCount; k++)
                {
                    var sub = mesh.GetSubMesh(k);
                    if (sub.topology != MeshTopology.Triangles) throw new InvalidOperationException($"{mesh.name} sub-mesh {k} is {sub.topology}");
                    // The source's levels relative to its sub-mesh (one level, the whole sub-mesh, without Mesh LODs); a source
                    // with fewer levels than the merged mesh repeats its coarsest.
                    var ranges = new MeshLodRange[levels];
                    int span = sub.indexCount;
                    for (int l = 0; l < levels; l++)
                    {
                        ranges[l] = mesh.lodCount > 1 ? mesh.GetLod(k, Math.Min(l, mesh.lodCount - 1)) : new MeshLodRange(0u, (uint)sub.indexCount);
                        span = Math.Max(span, (int)(ranges[l].indexStart + ranges[l].indexCount));
                    }
                    if (sub.indexStart + span > index.Length) throw new InvalidOperationException($"{mesh.name} sub-mesh {k}: levels past its index buffer");
                    var indices = new int[span];
                    for (int i = 0; i < span; i++) indices[i] = index[sub.indexStart + i] + sub.baseVertex + first;
                    subs.Add(new Sub { Indices = indices, Count = sub.indexCount, Levels = ranges });
                    materials.Add(shared.Length == 0 ? null : shared[Math.Min(k, shared.Length - 1)]);
                }
            }

            var merged = new Mesh { name = $"{body} {label} (merged)", indexFormat = positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            merged.SetVertices(positions);
            merged.SetNormals(normals);
            if (tangents) merged.SetTangents(tangentList);
            if (colors) merged.SetColors(colorList);
            for (int c = 0; c < 4; c++) if (uv[c]) merged.SetUVs(c, uvs[c]);
            using (var counts = new NativeArray<byte>(perVertex.ToArray(), Allocator.Temp))
            using (var all = new NativeArray<BoneWeight1>(weights.ToArray(), Allocator.Temp))
                merged.SetBoneWeights(counts, all);
            merged.bindposes = binds.ToArray();
            try
            {
                Indices(merged, subs, levels);
                if (levels > 1 && curve.HasValue) merged.lodSelectionCurve = curve.Value;
            }
            catch (Exception) when (levels > 1)
            {
                // Without the Mesh LOD levels: the finest level of each sub-mesh only.
                Indices(merged, subs, 1);
            }
            merged.RecalculateBounds();

            // The renderer's bounds round its root bone, from every source's own (in the pose the template stands in).
            var root = main.rootBone != null ? main.rootBone : main.transform;
            var bounds = new Bounds();
            bool any = false;
            foreach (var s in sources)
            {
                var from = s.rootBone != null ? s.rootBone : s.transform;
                var b = s.localBounds;
                for (int c = 0; c < 8; c++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((c & 1) != 0 ? 1 : -1, (c & 2) != 0 ? 1 : -1, (c & 4) != 0 ? 1 : -1));
                    var p = root.InverseTransformPoint(from.TransformPoint(corner));
                    if (!any) { bounds = new Bounds(p, Vector3.zero); any = true; }
                    else bounds.Encapsulate(p);
                }
            }
            return new Group { Label = label, Main = main, Mesh = merged, Bones = bones.ToArray(), Materials = materials.ToArray(), Bounds = bounds };
        }

        /// <summary>The index buffer: each sub-mesh's indices in turn, with its <paramref name="levels"/> Mesh LOD levels (1: the
        /// finest only, no Mesh LODs).</summary>
        static void Indices(Mesh mesh, List<Sub> subs, int levels)
        {
            var all = new List<int>();
            var descriptors = new List<SubMeshDescriptor>();
            foreach (var s in subs)
            {
                int start = all.Count;
                if (levels > 1)
                {
                    all.AddRange(s.Indices);
                    descriptors.Add(new SubMeshDescriptor(start, s.Count, MeshTopology.Triangles));
                }
                else
                {
                    var finest = s.Levels[0];
                    for (int i = 0; i < (int)finest.indexCount; i++) all.Add(s.Indices[(int)finest.indexStart + i]);
                    descriptors.Add(new SubMeshDescriptor(start, (int)finest.indexCount, MeshTopology.Triangles));
                }
            }
            const MeshUpdateFlags quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
            if (mesh.lodCount > 1) mesh.lodCount = 1;
            mesh.SetIndexBufferParams(all.Count, mesh.indexFormat);
            if (mesh.indexFormat == IndexFormat.UInt16)
            {
                var data = new ushort[all.Count];
                for (int i = 0; i < data.Length; i++) data[i] = (ushort)all[i];
                mesh.SetIndexBufferData(data, 0, 0, data.Length, quiet);
            }
            else mesh.SetIndexBufferData(all, 0, 0, all.Count, quiet);
            mesh.subMeshCount = descriptors.Count;
            for (int i = 0; i < descriptors.Count; i++) mesh.SetSubMesh(i, descriptors[i], MeshUpdateFlags.DontRecalculateBounds);
            if (levels <= 1) return;
            mesh.lodCount = levels;
            for (int i = 0; i < subs.Count; i++) mesh.SetLods(subs[i].Levels, i, MeshUpdateFlags.Default);
        }

        static bool Same(Matrix4x4 a, Matrix4x4 b)
        {
            for (int i = 0; i < 16; i++) if (Mathf.Abs(a[i] - b[i]) > 1e-4f) return false;
            return true;
        }

        static void Fill<T>(List<T> list, T value, int n)
        {
            for (int i = 0; i < n; i++) list.Add(value);
        }
    }
}
