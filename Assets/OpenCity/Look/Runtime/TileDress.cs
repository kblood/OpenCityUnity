using System;
using System.Collections.Generic;
using OpenCity.City;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Look
{
    /// <summary>
    /// One imported tile's look: the steps that build it on the tile root and what they made. <see cref="CityLook"/> runs the
    /// steps over frames at runtime; the city importer runs them at import and saves the result into the tile scene
    /// (<see cref="LookTile.baked"/>), so a baked tile streams in dressed and costs the main thread nothing to dress.
    /// </summary>
    public sealed class TileDress
    {
        /// <summary>What every tile's dressing reads: the look stub, its sites by id, the kit materials.</summary>
        public sealed class Kit
        {
            public LookStub Stub;
            public Dictionary<string, LookStub.Site> Sites;
            public KitMaterials Mats;

            public static Kit Load(out string problem)
            {
                problem = null;
                var stub = LookStub.LoadDefault();
                if (stub == null) { problem = "look stub missing from Resources (" + LookStub.ResourcePath + ")"; return null; }
                var mats = KitMaterials.Load();
                if (mats.Problem != null) { problem = mats.Problem; return null; }
                return From(stub, mats);
            }

            public static Kit From(LookStub stub, KitMaterials mats)
            {
                var sites = new Dictionary<string, LookStub.Site>();
                foreach (var site in stub.sites) sites[site.id] = site;
                return new Kit { Stub = stub, Sites = sites, Mats = mats };
            }
        }

        /// <summary>The tile's look, under the root: built inactive, switched on with the last step.</summary>
        public Transform Holder;
        public readonly List<GameObject> Looks = new List<GameObject>();
        public StreetKit.Markings Markings;
        public TreeKit.Forest Trees;
        public List<Light> Lamps = new List<Light>();
        public readonly List<string> SitesMissing = new List<string>();
        public int SitesPlaced;
        public float PlacementWorstMm, PlacementWorstDeg;
        /// <summary>True once the last step ran (false when the tile was unloaded on the way).</summary>
        public bool Complete;

        /// <summary>
        /// The steps of one tile (its trees, its streets, its structures and lamps, then one site at a time), each labelled for
        /// the step timing. <paramref name="x0"/>..<paramref name="z1"/> is the tile's rectangle in the browser frame (the stub
        /// is clipped to it). The look switches on, and the importer's flat mesh off, with the last step.
        /// </summary>
        public static IEnumerable<string> Steps(Kit kit, TileRoot root, float x0, float z0, float x1, float z1, KitReport report, TileDress dress)
        {
            var sub = kit.Stub.Clip(x0, z0, x1, z1);
            var mats = kit.Mats;

            // The kit builds in the Unity world frame; this holder puts that frame at the root's world origin. It stays off
            // (and so does each site's look) until the tile is complete.
            var holder = new GameObject("Look").transform;
            holder.gameObject.SetActive(false);
            holder.SetParent(root.transform, false);
            holder.localPosition = new Vector3((float)-root.worldX, 0f, (float)-root.worldZ);
            dress.Holder = holder;
            yield return "clip";
            if (root == null) yield break;

            var forest = TreeKit.Begin(sub, out string treeProblem);
            if (forest == null) Debug.LogWarning($"[look] tile {root.key}: street trees fall back to simple crowns: {treeProblem}");
            else
            {
                foreach (var part in TreeKit.Plant(forest, sub, mats, holder, report))
                {
                    yield return part;
                    if (root == null) yield break;
                }
                dress.Trees = forest;
            }
            if (root == null) yield break;
            dress.Markings = new StreetKit.Markings();
            foreach (var part in StreetKit.BuildSteps(sub, mats, holder, report, dress.Markings, kitTrees: forest != null, horizon: false))
            {
                yield return "streets " + part;
                if (root == null) yield break;
            }
            if (sub.structures != null && sub.structures.Length > 0)
            {
                var wall = new KitMesh();
                BuildingKit.Boxes(wall, new Rows(sub.structures, kit.Stub.fields.structures));
                BuildingKit.Add(holder, "structures", wall, mats.Wall, ShadowCastingMode.On, report, "wall");
            }
            dress.Lamps = CityLight.MakeLamps(sub, holder);
            yield return "structures";

            // Buildings where U1 placed them: each site's look hangs under its marker, the stub's lot frame mapped onto the
            // marker's (identity when they agree; the worst difference is reported).
            var markers = root == null ? Array.Empty<BuildingSite>() : root.GetComponentsInChildren<BuildingSite>(true);
            foreach (var marker in markers)
            {
                if (root == null) yield break;
                if (marker == null) continue;
                if (!dress.Check(kit, root, marker, out var site)) continue;
                var lotAt = KitMesh.Mirror(new Vector3(site.lot.x, site.lot.y, site.lot.z));
                var inverse = Quaternion.Inverse(LotRotation(site));
                var look = new GameObject("look");
                look.SetActive(false);
                dress.Looks.Add(look);
                look.transform.SetParent(marker.transform, false);
                look.transform.SetLocalPositionAndRotation(-(inverse * lotAt), inverse);
                foreach (var part in BuildingKit.SiteSteps(kit.Stub, site, mats, look.transform, report))
                {
                    yield return $"site {site.archetype} {part}";
                    if (root == null) yield break;
                }
                yield return $"site {site.archetype} meshes";
            }
            if (root == null) yield break;

            // Complete: the look on, the importer's flat mesh off, in the same frame.
            holder.gameObject.SetActive(true);
            foreach (var look in dress.Looks) if (look != null) look.SetActive(true);
            var visual = root.transform.Find("Visual");
            if (visual != null && visual.TryGetComponent(out MeshRenderer flat)) flat.enabled = false;
            dress.Complete = true;
        }

        static Quaternion LotRotation(LookStub.Site site) => Quaternion.Euler(0f, -site.lot.yaw * Mathf.Rad2Deg, 0f);

        /// <summary>
        /// One site marker against the stub: false (and the id in <see cref="SitesMissing"/>) when the stub has no building for
        /// it; else counts it placed and folds the marker's distance and yaw from the stub's lot into the worst so far.
        /// </summary>
        public bool Check(Kit kit, TileRoot root, BuildingSite marker, out LookStub.Site site)
        {
            if (!kit.Sites.TryGetValue(marker.siteId ?? "", out site) || site.lot == null) { SitesMissing.Add(marker.siteId); return false; }
            var lotAt = KitMesh.Mirror(new Vector3(site.lot.x, site.lot.y, site.lot.z));
            var expected = lotAt - new Vector3((float)root.worldX, 0f, (float)root.worldZ);
            var actual = root.transform.InverseTransformPoint(marker.transform.position);
            PlacementWorstMm = Mathf.Max(PlacementWorstMm, (actual - expected).magnitude * 1000f);
            float yaw = (Quaternion.Inverse(root.transform.rotation) * marker.transform.rotation).eulerAngles.y;
            PlacementWorstDeg = Mathf.Max(PlacementWorstDeg, Mathf.Abs(Mathf.DeltaAngle(yaw, LotRotation(site).eulerAngles.y)));
            SitesPlaced++;
            return true;
        }

        /// <summary>
        /// Dresses <paramref name="root"/> in one go and records the result on its <see cref="LookTile"/> for the tile scene
        /// (the importer then saves the meshes and the scene). Returns the tag; null (and <paramref name="problem"/>) on failure.
        /// </summary>
        public static LookTile Bake(Kit kit, TileRoot root, float x0, float z0, float x1, float z1, out string problem)
        {
            problem = null;
            var report = new KitReport();
            var dress = new TileDress();
            foreach (var _ in Steps(kit, root, x0, z0, x1, z1, report, dress)) { }
            if (!dress.Complete) { problem = $"tile {root.key}: the dressing did not complete"; return null; }
            if (!root.TryGetComponent(out LookTile tag)) tag = root.gameObject.AddComponent<LookTile>();
            tag.context = root.context;
            tag.dressed = true;
            tag.baked = true;
            tag.Record(dress, report);
            return tag;
        }
    }
}
