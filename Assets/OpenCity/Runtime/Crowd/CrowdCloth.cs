using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace OpenCity.Crowd
{
    /// <summary>
    /// Long garments' hems (lane U7b follow-up: cast 7's trenchcoat). CharacterCreator skins a coat's skirt to the leg under
    /// it, as it skins trousers, so at full stride each panel swings with its thigh and shin like a rigid flap. Cloth hanging
    /// from the hips follows a leg only part of the way: below the hip joints this blends each vertex's weights toward a
    /// skirt's (the hips, the near thigh, a little of the far one), from none at the hip joints to <see cref="Strength"/> at
    /// the knees and below. Done once per template, on its own copy of the mesh, before the merge and the figure bakes.
    /// </summary>
    public static class CrowdCloth
    {
        /// <summary>The share of a skirt's weights at the knees and below (0.65 in build 3: the hem below the knee still swung
        /// a third of the way with the shin, a flap the leg kicked out at full stride).</summary>
        public const float Strength = 0.85f;
        /// <summary>The skirt's weights: the hips, the thigh on the vertex's side, the other thigh. Half on the hips (build 8)
        /// held the coat a stiff tube the back leg stepped out of at full stride; the near thigh's half carries the panel
        /// with that leg's swing (the shin's share, under <see cref="Strength"/>, stays too small to kick it out).</summary>
        const float HipsShare = 0.35f, NearThigh = 0.5f, FarThigh = 0.15f;
        /// <summary>The skirt's share at the knees and below behind the legs (build 9: at <see cref="Strength"/> all round the
        /// back panel hung still while a trailing leg's bent shin stepped out through it; build 10, at 0.45, the panel went
        /// half the calf's way and the calf still came out through it). Behind a leg the panel keeps most of that leg's own
        /// weights, so the calf carries it back as it lifts, as a calf pushes a long coat's back.</summary>
        public const float BackStrength = 0.15f;

        /// <summary>A garment that hangs past the hips: a coat, a dress, a robe (by its materials' or renderer's name).</summary>
        public static bool IsLong(SkinnedMeshRenderer smr)
        {
            if (Long(smr.name)) return true;
            foreach (var m in smr.sharedMaterials) if (m != null && Long(m.name)) return true;
            return false;
        }

        static bool Long(string name)
        {
            string n = name.ToLowerInvariant();
            return n.Contains("coat") || n.Contains("dress") || n.Contains("robe") || n.Contains("gown");
        }

        /// <summary>Softens the hems of every long garment on <paramref name="rig"/>; how many meshes changed, and what it did.</summary>
        public static int SoftenHems(GameObject rig, Animator anim, List<string> notes)
        {
            if (anim == null || !anim.isHuman || anim.avatar == null) return 0;
            Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips), lu = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg),
                ru = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg), ll = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg),
                rl = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            if (hips == null || lu == null || ru == null || ll == null || rl == null) return 0;
            int changed = 0;
            foreach (var smr in rig.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null || !IsLong(smr)) continue;
                if (!mesh.isReadable) { notes?.Add($"{smr.name}: mesh not readable, hem left as exported"); continue; }
                var bones = smr.bones;
                int iH = System.Array.IndexOf(bones, hips), iLU = System.Array.IndexOf(bones, lu), iRU = System.Array.IndexOf(bones, ru),
                    iLL = System.Array.IndexOf(bones, ll), iRL = System.Array.IndexOf(bones, rl);
                if (iH < 0 || iLU < 0 || iRU < 0 || iLL < 0 || iRL < 0) { notes?.Add($"{smr.name}: not skinned to the hips and legs"); continue; }
                var bind = mesh.bindposes;
                Vector3 At(int i) => bind[i].inverse.MultiplyPoint3x4(Vector3.zero); // the joint in mesh space
                Vector3 hipL = At(iLU), hipR = At(iRU), kneeL = At(iLL), kneeR = At(iRL);
                Vector3 hipMid = (hipL + hipR) * 0.5f, kneeMid = (kneeL + kneeR) * 0.5f, up = hipMid - kneeMid, side = hipL - hipR;
                float thigh = up.magnitude, half = side.magnitude * 0.5f;
                if (thigh < 1e-4f || half < 1e-4f) continue;
                up /= thigh;
                side /= half * 2f;
                // The body's forward in mesh space, level: the back panel is what lies behind the legs.
                Vector3 fwd = smr.transform.InverseTransformDirection(anim.transform.forward);
                fwd -= up * Vector3.Dot(fwd, up);
                bool hasFwd = fwd.sqrMagnitude > 1e-6f;
                if (hasFwd) fwd.Normalize();
                var copy = Object.Instantiate(mesh);
                copy.name = mesh.name;
                var vertices = copy.vertices;
                var perVertex = copy.GetBonesPerVertex();
                var weights = copy.GetAllBoneWeights();
                var counts = new byte[perVertex.Length];
                var outWeights = new List<BoneWeight1>(weights.Length + perVertex.Length * 3);
                var mix = new Dictionary<int, float>(8);
                int at = 0, softened = 0;
                for (int v = 0; v < perVertex.Length; v++)
                {
                    int n = perVertex[v];
                    // 1 at the hip joints, 0 at the knees: the skirt's share grows downward from the hips.
                    float h = Vector3.Dot(vertices[v] - kneeMid, up) / thigh;
                    // 0 on the legs' line or in front of it, 1 a hip's half-width behind it.
                    float back = hasFwd ? Mathf.SmoothStep(0f, 1f, -Vector3.Dot(vertices[v] - kneeMid, fwd) / half) : 0f;
                    float t = Mathf.Clamp01(1f - h) * Mathf.Lerp(Strength, BackStrength, back);
                    if (t <= 0f)
                    {
                        for (int k = 0; k < n; k++) outWeights.Add(weights[at + k]);
                        counts[v] = (byte)n;
                        at += n;
                        continue;
                    }
                    mix.Clear();
                    for (int k = 0; k < n; k++) { var w = weights[at + k]; Add(mix, w.boneIndex, w.weight * (1f - t)); }
                    at += n;
                    float s = Mathf.Clamp(Vector3.Dot(vertices[v] - hipMid, side) / half, -1f, 1f) * 0.5f + 0.5f; // 1 left, 0 right
                    Add(mix, iH, t * HipsShare);
                    Add(mix, iLU, t * Mathf.Lerp(FarThigh, NearThigh, s));
                    Add(mix, iRU, t * Mathf.Lerp(NearThigh, FarThigh, s));
                    // The four largest, normalised, largest first (Unity's order).
                    var top = new List<KeyValuePair<int, float>>(mix);
                    top.Sort((a, b) => b.Value.CompareTo(a.Value));
                    int keep = Mathf.Min(4, top.Count);
                    float sum = 0f;
                    for (int k = 0; k < keep; k++) sum += top[k].Value;
                    for (int k = 0; k < keep; k++) outWeights.Add(new BoneWeight1 { boneIndex = top[k].Key, weight = top[k].Value / sum });
                    counts[v] = (byte)keep;
                    softened++;
                }
                using (var c = new NativeArray<byte>(counts, Allocator.Temp))
                using (var w = new NativeArray<BoneWeight1>(outWeights.ToArray(), Allocator.Temp))
                    copy.SetBoneWeights(c, w);
                smr.sharedMesh = copy;
                changed++;
                notes?.Add($"{smr.name}: {softened} of {perVertex.Length} vertices below the hips eased toward a skirt's weights");
            }
            return changed;
        }

        static void Add(Dictionary<int, float> mix, int bone, float w)
        {
            if (w <= 0f) return;
            mix[bone] = mix.TryGetValue(bone, out float o) ? o + w : w;
        }
    }
}
