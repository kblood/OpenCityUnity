using System.Collections.Generic;
using System.Linq;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.Crowd
{
    /// <summary>
    /// The crowd's rigs: one template per browser cast (Resources/CrowdCast&lt;n&gt;, the eight ambient PEDESTRIAN_CAST rigs
    /// exported from CharacterCreator by CrowdCastBuilder) or, for a cast the build lacks, the stand-in made from the player
    /// prefab (Resources/OpenCityPlayer, lane U7a) with the motor, the input and the capsule taken off. Each template gets a
    /// <see cref="CrowdBody"/>, its meshes swapped for the crowd copies with Mesh LODs (Generated/Resources/Crowd,
    /// CrowdRigBuilder) when the build has them; rigs are made from it a few per frame and bound to walkers by slot. Rigs
    /// live on the Ignore Raycast layer, so no foot ray, stair probe or camera ray lands on a passer-by.
    /// </summary>
    public sealed class CrowdRigs
    {
        public const string MeshFolder = "Crowd";
        public const int RigLayer = 2; // Ignore Raycast
        public const int Casts = 8;
        public const string StandInName = "StandIn";

        /// <summary>The Resources name of cast <paramref name="cast"/>'s prefab.</summary>
        public static string CastResource(int cast) => "CrowdCast" + cast;

        /// <summary>The Resources name (under <see cref="MeshFolder"/>) of the crowd copy of a mesh of a template.</summary>
        public static string MeshResource(string template, string mesh) => $"{template}_{mesh}";

        sealed class Template
        {
            /// <summary>What rigs are made of: <see cref="Parts"/> with its skinned meshes merged (<see cref="CrowdMerge"/>), or
            /// <see cref="Parts"/> itself.</summary>
            public GameObject Rig;
            /// <summary>The export's own skinned meshes, one per part (the far and mid figures bake from these).</summary>
            public GameObject Parts;
            public int Cast;
            public string Name;
            public float Stride = 1f;
            public readonly Stack<CrowdBody> Free = new Stack<CrowdBody>();
        }

        readonly Transform parent;
        readonly Template standIn;
        readonly Template[] casts = new Template[Casts];
        readonly FootIK.Quality footQuality;
        /// <summary>The near rigs' standing step triggers (FootIK.stepTrigger, m, and stepYawTrigger, degrees); 0: FootIK's own.</summary>
        public static float StandStepTrigger, StandStepYaw;
        /// <summary>The near rigs' FootIK.uprightReach (0: off).</summary>
        public static float UprightReach;
        readonly bool midShadows;
        readonly bool merge;
        readonly GameObject holder;
        readonly List<string> mergeNotes = new List<string>();
        public readonly List<CrowdBody> All = new List<CrowdBody>();
        readonly Dictionary<int, CrowdBody> bySlot = new Dictionary<int, CrowdBody>();
        readonly Dictionary<CrowdBody, Template> templateOf = new Dictionary<CrowdBody, Template>();
        readonly List<int> releaseBuffer = new List<int>();

        public int Capacity { get; set; }
        /// <summary>Rigs made per frame at most (a rig is a prefab instance: two merged skinned meshes, or the export's ten, and
        /// their materials).</summary>
        public int MakePerFrame { get; set; } = 6;
        /// <summary>The mid rigs' pose rate (<see cref="CrowdBody.MidPoseHz"/>; 0: every frame).</summary>
        public float MidPoseHz { get; set; }
        /// <summary>Near rigs cast shadows (<see cref="CrowdBody.NearShadows"/>).</summary>
        public bool NearShadows { get; set; } = true;
        /// <summary>Near rigs off screen skip their pose and foot IK (<see cref="CrowdBody.NearCull"/>).</summary>
        public bool NearCull { get; set; } = true;
        /// <summary>Rigs sample light and reflection probes, and write skinned motion vectors (<see cref="CrowdBody.RenderOptions"/>).</summary>
        public bool LightProbes { get; set; } = true;
        public bool SkinnedMotionVectors { get; set; } = true;
        /// <summary>Rigs drop their bone GameObjects but the leg bones the foot IK reads (<see cref="CrowdBody.OptimizeSkeleton"/>),
        /// and how many rigs were made so. Off by default (--crowd-optimize-bones=on for an A/B smoke): with it the merged skinned
        /// meshes were drawn nowhere a camera looked (U7b build 6 drew no near walker at all) and FinishFrameRendering cost
        /// 2.4 ms more on HIGH.</summary>
        public bool OptimizeSkeletons { get; set; }
        public int Optimized { get; private set; }
        public int MeshesSwapped { get; private set; }
        /// <summary>Long garments whose hems were eased toward a skirt's weights (<see cref="CrowdCloth"/>), and what was done.</summary>
        public int HemsSoftened { get; private set; }
        readonly List<string> clothNotes = new List<string>();
        public string ClothReport() => HemsSoftened == 0 ? "no long garment" : $"{HemsSoftened} long garment hems eased ({string.Join("; ", clothNotes.Distinct())})";
        /// <summary>Templates whose skinned meshes were merged, and the skinned renderers per rig before and after.</summary>
        public int Merged { get; private set; }
        public int SkinsBefore { get; private set; }
        public int SkinsAfter { get; private set; }
        public int CastTemplates { get; private set; }
        public GaitTable Gaits { get; private set; }
        public string Problem { get; private set; }
        int madeThisFrame, frame = -1;

        public CrowdRigs(Transform parent, string tier, int capacity, bool midShadows, bool merge = true)
        {
            this.parent = parent;
            Capacity = capacity;
            this.midShadows = midShadows;
            this.merge = merge;
            footQuality = FootIK.QualityForTier(tier);
            // Templates are made under an inactive holder: no Awake runs (the motor, FootIK) until a rig is made from one.
            holder = new GameObject("Crowd rig templates");
            holder.SetActive(false);
            holder.transform.SetParent(parent, false);
            var player = Resources.Load<GameObject>(PlayerRoute.PrefabResource);
            if (player == null) { Problem = $"no Resources/{PlayerRoute.PrefabResource}"; return; }
            var motor = player.GetComponent<PlayerMotor>();
            Gaits = motor != null ? motor.gaits : new GaitTable();
            standIn = Templated(player, StandInName, -1);
            for (int i = 0; i < Casts; i++)
            {
                var prefab = Resources.Load<GameObject>(CastResource(i));
                if (prefab == null) continue;
                casts[i] = Templated(prefab, CastResource(i), i);
                CastTemplates++;
            }
            float reference = HumanScale(standIn);
            foreach (var t in casts)
                if (t != null && reference > 0f) t.Stride = HumanScale(t) / reference;
        }

        public bool Ready => standIn?.Rig != null;
        public int Bound => bySlot.Count;

        /// <summary>Each cast's stride over the player's (1 for a cast the build lacks), for the record.</summary>
        public string StrideReport()
        {
            var parts = new List<string>();
            for (int i = 0; i < Casts; i++) parts.Add(casts[i] != null ? casts[i].Stride.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "-");
            return string.Join(" ", parts);
        }

        /// <summary>How the rigs' skinned meshes were merged, for the record.</summary>
        public string MergeReport()
        {
            if (!merge) return "skinned meshes not merged (--crowd-merge=off)";
            string s = $"skinned meshes merged on {Merged} of {CastTemplates + 1} bodies, {SkinsBefore} to {SkinsAfter} renderers per rig";
            return mergeNotes.Count == 0 ? s : s + " (" + string.Join("; ", mergeNotes) + ")";
        }

        Template Templated(GameObject prefab, string name, int cast)
        {
            var parts = MakeTemplate(prefab, name);
            var t = new Template { Rig = parts, Parts = parts, Cast = cast, Name = name };
            if (!merge) return t;
            var merged = CrowdMerge.Merge(parts, name, out string problem, out int before, out int after);
            if (merged == null) { mergeNotes.Add($"{name}: {problem}"); return t; }
            t.Rig = merged;
            Merged++;
            SkinsBefore = Mathf.Max(SkinsBefore, before);
            SkinsAfter = Mathf.Max(SkinsAfter, after);
            return t;
        }

        GameObject MakeTemplate(GameObject prefab, string name)
        {
            var rig = Object.Instantiate(prefab, holder.transform);
            rig.name = "Crowd rig " + name;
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
                if (StandStepTrigger > 0f) feet.stepTrigger = StandStepTrigger;
                if (StandStepYaw > 0f) feet.stepYawTrigger = StandStepYaw;
                feet.uprightReach = UprightReach;
                feet.Segment = "crowd";
            }
            var anim = rig.GetComponentInChildren<Animator>(true);
            if (anim != null) anim.applyRootMotion = false;
            foreach (var smr in rig.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null) continue;
                var lods = Resources.Load<Mesh>($"{MeshFolder}/{MeshResource(name, smr.sharedMesh.name)}");
                if (lods == null || lods.vertexCount != smr.sharedMesh.vertexCount) continue;
                smr.sharedMesh = lods;
                MeshesSwapped++;
            }
            // Long garments' hems hang from the hips instead of swinging with one leg (cast 7's trenchcoat).
            int softened = CrowdCloth.SoftenHems(rig, anim, clothNotes);
            if (softened > 0) HemsSoftened += softened;
            foreach (var t in rig.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = RigLayer;
            return rig;
        }

        /// <summary>The Humanoid scale of a template's body (an active copy, made and dropped at once).</summary>
        float HumanScale(Template t)
        {
            if (t?.Rig == null) return 0f;
            var go = Object.Instantiate(t.Rig, parent);
            try
            {
                var anim = go.GetComponentInChildren<Animator>(true);
                return anim != null && anim.isHuman ? anim.humanScale : 0f;
            }
            finally { Object.DestroyImmediate(go); }
        }

        Template TemplateFor(int cast) => cast >= 0 && cast < Casts && casts[cast] != null ? casts[cast] : standIn;

        /// <summary>Whether the build has cast <paramref name="cast"/>'s own rig (else its walkers wear the stand-in).</summary>
        public bool HasCast(int cast) => cast >= 0 && cast < Casts && casts[cast] != null;

        /// <summary>The stride of the rig cast <paramref name="cast"/> is drawn with, over the player's.</summary>
        public float StrideOf(int cast) => TemplateFor(cast)?.Stride ?? 1f;

        /// <summary>A rig of cast <paramref name="cast"/> (the stand-in when the build lacks it), active, under the crowd; with
        /// <paramref name="parts"/>, one with the export's own skinned meshes (unmerged).</summary>
        public CrowdBody Make(string name, int cast = -1, bool parts = false)
        {
            var t = TemplateFor(cast);
            var go = Object.Instantiate(parts ? t.Parts : t.Rig, parent);
            go.name = name;
            var body = go.GetComponent<CrowdBody>();
            body.gaits = Gaits;
            return body;
        }

        /// <summary>
        /// The rig bound to <paramref name="slot"/>, or a free one of the walker's cast (made if the frame's budget allows), or
        /// null.
        /// </summary>
        public CrowdBody For(int slot, int cast)
        {
            var t = TemplateFor(cast);
            if (bySlot.TryGetValue(slot, out var body))
            {
                if (templateOf[body] == t) return body;
                Release(slot, body); // the slot holds another person now, of another cast
            }
            if (frame != Time.frameCount) { frame = Time.frameCount; madeThisFrame = 0; }
            if (t.Free.Count == 0)
            {
                if (!Ready || madeThisFrame >= MakePerFrame) return null;
                // At capacity: a free rig of another cast is dropped to make room for one of this cast.
                if (All.Count >= Capacity && !Reclaim()) return null;
                madeThisFrame++;
                var made = Make($"Crowd rig {All.Count} ({t.Name})", t.Cast);
                if (OptimizeSkeletons && made.OptimizeSkeleton()) Optimized++;
                made.Init(midShadows, t.Cast, t.Cast >= 0 ? CrowdBody.CastColors : CrowdBody.StandInColors, t.Stride);
                made.NearShadows = NearShadows;
                made.NearCull = NearCull;
                if (!LightProbes || !SkinnedMotionVectors) made.RenderOptions(LightProbes, SkinnedMotionVectors);
                made.MidPoseHz = MidPoseHz;
                All.Add(made);
                templateOf[made] = t;
                t.Free.Push(made);
            }
            body = t.Free.Pop();
            bySlot[slot] = body;
            return body;
        }

        bool Reclaim()
        {
            Template richest = standIn;
            foreach (var t in casts) if (t != null && t.Free.Count > richest.Free.Count) richest = t;
            if (richest.Free.Count == 0) return false;
            var body = richest.Free.Pop();
            All.Remove(body);
            templateOf.Remove(body);
            Object.Destroy(body.gameObject);
            return true;
        }

        void Release(int slot, CrowdBody body)
        {
            bySlot.Remove(slot);
            body.Unbind();
            templateOf[body].Free.Push(body);
        }

        /// <summary>Frees every rig that was not driven this frame (its walker left the near and mid bands or the crowd).</summary>
        public void ReleaseUndriven()
        {
            releaseBuffer.Clear();
            foreach (var kv in bySlot) if (kv.Value.DrivenFrame != Time.frameCount) releaseBuffer.Add(kv.Key);
            foreach (int slot in releaseBuffer) Release(slot, bySlot[slot]);
        }

        /// <summary>Frees every bound rig (the crowd is paused or hidden).</summary>
        public void ReleaseAll()
        {
            releaseBuffer.Clear();
            releaseBuffer.AddRange(bySlot.Keys);
            foreach (int slot in releaseBuffer) Release(slot, bySlot[slot]);
        }

        public void Shift(Vector3 delta)
        {
            foreach (var body in bySlot.Values) body.Shift(delta);
        }

        /// <summary>
        /// Takes the rig drawing <paramref name="slot"/> out of the pool as it stands (lane npc-damage: a walker knocked down or killed
        /// keeps the rig it was drawn with). The caller owns it: <see cref="Adopt"/> gives it back, or the caller destroys it.
        /// </summary>
        public CrowdBody Detach(int slot)
        {
            if (!bySlot.TryGetValue(slot, out var body)) return null;
            bySlot.Remove(slot);
            All.Remove(body);
            templateOf.Remove(body);
            return body;
        }

        /// <summary>A rig of cast <paramref name="cast"/> back into the pool, bound to <paramref name="slot"/> (it draws that walker on).</summary>
        public void Adopt(int slot, CrowdBody body, int cast)
        {
            if (body == null) return;
            if (bySlot.TryGetValue(slot, out var other) && other != body) Release(slot, other);
            templateOf[body] = TemplateFor(cast);
            if (!All.Contains(body)) All.Add(body);
            bySlot[slot] = body;
        }

        public IEnumerable<CrowdBody> BoundRigs => bySlot.Values;
        /// <summary>The rig drawing the walker in <paramref name="slot"/> now, if one does.</summary>
        public bool TryBound(int slot, out CrowdBody body) => bySlot.TryGetValue(slot, out body);
    }
}
