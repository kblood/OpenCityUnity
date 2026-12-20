using System.Collections.Generic;
using System.Diagnostics;
using OpenCity.Tiers;
using UnityEngine;

namespace OpenCity.Look
{
    /// <summary>
    /// The street trees' trunks of one tile as static colliders, so cars, bikes, the walking player, ragdolls, bullets and
    /// sight lines meet them. One "Trunks" object per tile carries one vertical <see cref="CapsuleCollider"/> per tree, built
    /// from the same stub rows that draw the trees (<see cref="LookStub.ClipTrees"/>), on every quality tier and whether or
    /// not the tile's look is shown (the look's holder may be inactive; the colliders hang under the tile root's "Colliders"
    /// child, so they stream, unload and shift with the floating origin with the tile). There is no Update: the cost is the
    /// build, once per tile.
    /// <para>
    /// The layer is <see cref="PhysicsLayers.StreetSolid"/>. Cameras and the ground, wheel and foot rays leave
    /// <see cref="PhysicsLayers.StreetSolidMask"/> out of their masks; everything that uses the default raycast layers sees it.
    /// </para>
    /// <para>
    /// Sizes: the drawn bark is about 0.088 m thick at the base per unit of the row's scale and wide (OCTR models), so
    /// <see cref="Radius"/> is that clamped to 0.15 to 0.3 m. The crowd's walkers (CrowdCity) keep 0.28 m off a trunk on their
    /// own and are left as they are. The capsule runs from one radius plus 0.3 m below the pavement (so the player's character
    /// controller never reads the rounded foot as a step) to the stub's trunk height above it.
    /// </para>
    /// </summary>
    [ExecuteAlways]
    public sealed class TileTrunks : MonoBehaviour
    {
        /// <summary>Trunk height above the pavement when the stub has no trunkHeight field.</summary>
        public const float DefaultTrunkHeight = 3.2f;
        /// <summary>How far below the pavement the capsule's bottom reaches, beyond its radius.</summary>
        public const float SinkBeyondRadius = 0.3f;

        static readonly List<TileTrunks> loaded = new List<TileTrunks>();

        /// <summary>The tiles' trunk sets that are alive now.</summary>
        public static IReadOnlyList<TileTrunks> Loaded => loaded;
        /// <summary>Milliseconds spent in <see cref="Build"/> in all, and how many sets it made (the cost report).</summary>
        public static double BuildMs;
        public static int Built;

        /// <summary>The trunks of every loaded tile.</summary>
        public static int Total
        {
            get { int n = 0; foreach (var t in loaded) if (t != null) n += t.Count; return n; }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { loaded.Clear(); BuildMs = 0; Built = 0; }

        Vector3[] feet = System.Array.Empty<Vector3>(); // local, at pavement level
        float[] radii = System.Array.Empty<float>();

        public int Count => feet.Length;

        /// <summary>The foot of trunk <paramref name="i"/> in world space, at pavement level (never cached: the tile moves with the origin).</summary>
        public Vector3 FootWorld(int i) => transform.TransformPoint(feet[i]);

        public float RadiusOf(int i) => radii[i];

        /// <summary>The trunk radius for a tree row's scale and wide fields.</summary>
        public static float Radius(float scale, float wide) => Mathf.Clamp(0.09f * scale * wide, 0.15f, 0.3f);

        /// <summary>
        /// Builds the trunks of one tile. <paramref name="rows"/> are tree rows in <paramref name="fields"/> layout (browser frame,
        /// from <see cref="LookStub.ClipTrees"/>); <paramref name="holder"/> is the look's frame (browser x mirrored) at the tile
        /// root's origin (null: the rows are in <paramref name="tileRoot"/>'s own frame, x mirrored, as in the tests; a city tile always
        /// passes its holder, which sits at the tile's world offset). Returns null when the tile has no trees.
        /// </summary>
        public static TileTrunks Build(Transform tileRoot, Transform holder, float[] rows, string[] fields, float curb)
        {
            if (tileRoot == null || rows == null || fields == null || fields.Length == 0) return null;
            var clock = Stopwatch.StartNew();
            var trees = new Rows(rows, fields);
            if (trees.Count == 0) return null;
            int tx = trees.Field("x"), tz = trees.Field("z"), ts = trees.Field("scale"), twide = trees.Field("wide");
            int tth = trees.Has("trunkHeight") ? trees.Field("trunkHeight") : -1;

            var parent = tileRoot.Find("Colliders");
            if (parent == null)
            {
                var made = new GameObject("Colliders");
                made.transform.SetParent(tileRoot, false);
                parent = made.transform;
            }
            var go = new GameObject("Trunks") { layer = PhysicsLayers.StreetSolid };
            go.isStatic = true;
            go.transform.SetParent(parent, false);

            var set = go.AddComponent<TileTrunks>();
            var footList = new List<Vector3>(trees.Count);
            var radiusList = new List<float>(trees.Count);
            for (int i = 0; i < trees.Count; i++)
            {
                float x = trees[i, tx], z = trees[i, tz];
                if (float.IsNaN(x) || float.IsNaN(z)) continue;
                Vector3 world = holder != null ? holder.TransformPoint(KitMesh.Mirror(new Vector3(x, curb, z)))
                                               : tileRoot.TransformPoint(KitMesh.Mirror(new Vector3(x, curb, z)));
                Vector3 foot = go.transform.InverseTransformPoint(world);
                float r = Radius(trees[i, ts], trees[i, twide]);
                float trunkHeight = tth >= 0 ? trees[i, tth] : DefaultTrunkHeight;
                if (!(trunkHeight > 0.1f)) trunkHeight = DefaultTrunkHeight;
                float bottom = -(r + SinkBeyondRadius), top = trunkHeight;
                var capsule = go.AddComponent<CapsuleCollider>();
                capsule.direction = 1;
                capsule.radius = r;
                capsule.height = top - bottom;
                capsule.center = foot + Vector3.up * ((top + bottom) * 0.5f);
                capsule.isTrigger = false;
                footList.Add(foot);
                radiusList.Add(r);
            }
            set.feet = footList.ToArray();
            set.radii = radiusList.ToArray();
            // OnEnable ran when the component was added, before the feet were known: Count is read on demand, so that is fine.
            Built++;
            BuildMs += clock.Elapsed.TotalMilliseconds;
            return set;
        }

        void OnEnable() { if (!loaded.Contains(this)) loaded.Add(this); }

        void OnDisable() { loaded.Remove(this); }

        /// <summary>The trunk nearest to <paramref name="at"/> by level (x, z) distance between centres, within <paramref name="within"/> m.</summary>
        public static bool Nearest(Vector3 at, float within, out Vector3 foot, out float radius)
        {
            foot = default; radius = 0f;
            float best = within * within;
            bool found = false;
            foreach (var set in loaded)
            {
                if (set == null) continue;
                for (int i = 0; i < set.feet.Length; i++)
                {
                    Vector3 p = set.FootWorld(i);
                    float dx = p.x - at.x, dz = p.z - at.z, d = dx * dx + dz * dz;
                    if (d > best) continue;
                    best = d; foot = p; radius = set.radii[i]; found = true;
                }
            }
            return found;
        }

        /// <summary>Adds every trunk within <paramref name="within"/> m (level distance between centres) of <paramref name="at"/> to <paramref name="into"/>; returns how many.</summary>
        public static int Near(Vector3 at, float within, List<(Vector3 foot, float radius)> into)
        {
            int n = 0;
            float limit = within * within;
            foreach (var set in loaded)
            {
                if (set == null) continue;
                for (int i = 0; i < set.feet.Length; i++)
                {
                    Vector3 p = set.FootWorld(i);
                    float dx = p.x - at.x, dz = p.z - at.z;
                    if (dx * dx + dz * dz > limit) continue;
                    into.Add((p, set.radii[i]));
                    n++;
                }
            }
            return n;
        }
    }
}
