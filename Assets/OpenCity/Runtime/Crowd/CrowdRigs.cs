using System.Collections.Generic;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.Crowd
{
    /// <summary>
    /// The crowd's rigs: a template made once from the player prefab (Resources/OpenCityPlayer, the CharacterCreator body of
    /// lane U7a) with the motor, the input and the capsule taken off and a <see cref="CrowdBody"/> put on, its meshes swapped for
    /// the crowd copies with Mesh LODs (Generated/Resources/Crowd, CrowdRigBuilder) when the build has them; and a pool of rigs
    /// made from it a few per frame, bound to walkers by slot. Rigs live on the Ignore Raycast layer, so no foot ray, stair
    /// probe or camera ray lands on a passer-by.
    /// </summary>
    public sealed class CrowdRigs
    {
        public const string MeshFolder = "Crowd";
        public const int RigLayer = 2; // Ignore Raycast

        readonly Transform parent;
        readonly GameObject template;
        readonly FootIK.Quality footQuality;
        readonly bool midShadows;
        public readonly List<CrowdBody> All = new List<CrowdBody>();
        readonly Stack<CrowdBody> free = new Stack<CrowdBody>();
        readonly Dictionary<int, CrowdBody> bySlot = new Dictionary<int, CrowdBody>();
        readonly List<int> releaseBuffer = new List<int>();

        public int Capacity { get; set; }
        /// <summary>Rigs made per frame at most (a rig is a prefab instance: ten skinned meshes and their materials).</summary>
        public int MakePerFrame { get; set; } = 6;
        public int MeshesSwapped { get; private set; }
        public GaitTable Gaits { get; private set; }
        public string Problem { get; private set; }
        int madeThisFrame, frame = -1;

        public CrowdRigs(Transform parent, string tier, int capacity, bool midShadows)
        {
            this.parent = parent;
            Capacity = capacity;
            this.midShadows = midShadows;
            footQuality = FootIK.QualityForTier(tier);
            template = MakeTemplate(parent, out var problem);
            Problem = problem;
        }

        public bool Ready => template != null;
        public int Bound => bySlot.Count;

        GameObject MakeTemplate(Transform owner, out string problem)
        {
            problem = null;
            var prefab = Resources.Load<GameObject>(PlayerRoute.PrefabResource);
            if (prefab == null) { problem = $"no Resources/{PlayerRoute.PrefabResource}"; return null; }
            // Made under an inactive holder: no Awake runs (the motor, FootIK) until a rig is made from it.
            var holder = new GameObject("Crowd rig template");
            holder.SetActive(false);
            holder.transform.SetParent(owner, false);
            var rig = Object.Instantiate(prefab, holder.transform);
            rig.name = "Crowd rig";
            var motor = rig.GetComponent<PlayerMotor>();
            Gaits = motor != null ? motor.gaits : new GaitTable();
            // Everything on the root but the transform, last added first (a component is added after the ones it requires:
            // the motor after its capsule).
            var parts = rig.GetComponents<Component>();
            for (int i = parts.Length - 1; i >= 0; i--)
                if (!(parts[i] is Transform)) Object.DestroyImmediate(parts[i]);
            var body = rig.AddComponent<CrowdBody>();
            body.gaits = Gaits;
            var feet = rig.GetComponentInChildren<FootIK>(true);
            if (feet != null)
            {
                feet.quality = footQuality;
                feet.measureClearance = false;
                feet.Segment = "crowd";
            }
            var anim = rig.GetComponentInChildren<Animator>(true);
            if (anim != null) anim.applyRootMotion = false;
            foreach (var smr in rig.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null) continue;
                var lods = Resources.Load<Mesh>($"{MeshFolder}/{smr.sharedMesh.name}");
                if (lods == null || lods.vertexCount != smr.sharedMesh.vertexCount) continue;
                smr.sharedMesh = lods;
                MeshesSwapped++;
            }
            foreach (var t in rig.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = RigLayer;
            return rig;
        }

        /// <summary>A rig made from the template, active, under the crowd (for the far figures' bake too).</summary>
        public CrowdBody Make(string name)
        {
            var go = Object.Instantiate(template, parent);
            go.name = name;
            var body = go.GetComponent<CrowdBody>();
            body.gaits = Gaits;
            return body;
        }

        /// <summary>The rig bound to <paramref name="slot"/>, or a free one (made if the frame's budget allows), or null.</summary>
        public CrowdBody For(int slot)
        {
            if (bySlot.TryGetValue(slot, out var body)) return body;
            if (frame != Time.frameCount) { frame = Time.frameCount; madeThisFrame = 0; }
            if (free.Count == 0)
            {
                if (!Ready || All.Count >= Capacity || madeThisFrame >= MakePerFrame) return null;
                madeThisFrame++;
                var made = Make($"Crowd rig {All.Count}");
                made.Init(midShadows);
                All.Add(made);
                free.Push(made);
            }
            body = free.Pop();
            bySlot[slot] = body;
            return body;
        }

        /// <summary>Frees every rig that was not driven this frame (its walker left the near and mid bands or the crowd).</summary>
        public void ReleaseUndriven()
        {
            releaseBuffer.Clear();
            foreach (var kv in bySlot) if (kv.Value.DrivenFrame != Time.frameCount) releaseBuffer.Add(kv.Key);
            foreach (int slot in releaseBuffer)
            {
                var body = bySlot[slot];
                bySlot.Remove(slot);
                body.Unbind();
                free.Push(body);
            }
        }

        /// <summary>Frees every bound rig (the crowd is paused or hidden).</summary>
        public void ReleaseAll()
        {
            foreach (var body in bySlot.Values) { body.Unbind(); free.Push(body); }
            bySlot.Clear();
        }

        public void Shift(Vector3 delta)
        {
            foreach (var body in bySlot.Values) body.Shift(delta);
        }

        public IEnumerable<CrowdBody> BoundRigs => bySlot.Values;
    }
}
