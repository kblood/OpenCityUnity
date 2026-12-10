using System;
using System.Collections.Generic;
using System.Diagnostics;
using OpenCity.City;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace OpenCity.Look
{
    /// <summary>
    /// The look kit on U1's imported city (CityBoot). Each core tile is dressed when it loads: its BuildingSite markers get the
    /// site's building from the look stub (by site id, placed by the marker: U1's lot and yaw), and the tile gets its share of
    /// the street layer (ground, roads, slabs, markings, furniture, trees, lamps, structures; <see cref="LookStub.Clip"/>).
    /// The importer's flat-colour mesh is hidden on a dressed tile and its colliders stay. Context tiles (streets only, outside
    /// the stub's area) keep the importer's mesh. The look follows the floating origin: tiles move with their roots, and the
    /// shaders get the origin (<see cref="LookGlobals.SetOrigin"/>) so their patterns stay put across a rebase.
    /// Off with <see cref="CityDressing"/> (U1's city-* routes, --no-look).
    /// </summary>
    public sealed class CityLook : MonoBehaviour
    {
        [Tooltip("The look's sky material (the city importer sets Look/Settings/Sky.mat).")]
        public Material sky;
        [Tooltip("Hour of the browser's sun for the day light.")]
        public float hour = 12f;
        [Range(0f, 1f)] public float Night;
        [Range(0f, 1f)] public float Wetness;
        [Range(0f, 1f)] public float Puddles;
        [Tooltip("Tiles dressed per frame while the city streams in (one takes about 0.1-0.2 s).")]
        public int tilesPerFrame = 1;

        public LookStub Stub { get; private set; }
        public KitReport Report { get; private set; }
        public CityLight Lights { get; private set; }
        public bool Ready { get; private set; }
        public string Problem { get; private set; }
        public bool DecalsOn { get; private set; }
        public int TilesDressed { get; private set; }
        public int SitesPlaced { get; private set; }
        public double DressMs { get; private set; }
        /// <summary>Site markers with no building in the stub.</summary>
        public readonly List<string> SitesMissing = new List<string>();
        /// <summary>Worst distance (mm) and yaw difference (degrees) between a marker and the stub's lot for its site.</summary>
        public float PlacementWorstMm { get; private set; }
        public float PlacementWorstDeg { get; private set; }
        /// <summary>How often the look's textures had to be loaded again (0 while <see cref="LookGlobals"/> holds them).</summary>
        public int TexturesReloaded { get; private set; }

        sealed class Tile
        {
            public TileRoot Root;
            public StreetKit.Markings Markings;
            public TreeKit.Forest Trees;
        }

        readonly List<Tile> tiles = new List<Tile>();
        readonly Queue<TileRoot> pending = new Queue<TileRoot>();
        readonly List<GameObject> rootBuffer = new List<GameObject>();
        Dictionary<string, LookStub.Site> sitesById;
        KitMaterials mats;
        CityManifest manifest;
        FloatingOrigin origin;
        Transform lookRoot;
        ReflectionProbe probe;
        int appliedLevel = -1, tierIndex = 2;
        float appliedNight = -1f, appliedWet = -1f, appliedPuddles = -1f;

        void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;

        void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (origin != null) origin.Shifted -= OnShifted;
        }

        void Start()
        {
            if (!CityDressing.Enabled) { enabled = false; return; }
            Init();
        }

        /// <summary>Loads the stub, materials and look globals, sets the day light and queues the tiles already loaded; false (and <see cref="Problem"/>) on failure.</summary>
        public bool Init()
        {
            if (Ready) return true;
            if (Problem != null) return false;
            try
            {
                Stub = LookStub.LoadDefault();
                if (Stub == null) return Fail("look stub missing from Resources (" + LookStub.ResourcePath + ")");
                if (!LookGlobals.Load(Stub.roomKinds)) return Fail(LookGlobals.Problem);
                mats = KitMaterials.Load();
                if (mats.Problem != null) return Fail(mats.Problem);
                manifest = CityManifest.Load();
                sitesById = new Dictionary<string, LookStub.Site>();
                foreach (var site in Stub.sites) sitesById[site.id] = site;
                Report = new KitReport();

                origin = FloatingOrigin.Active != null ? FloatingOrigin.Active : FindAnyObjectByType<FloatingOrigin>();
                if (origin != null) origin.Shifted += OnShifted;
                SetOrigin();

                // A root of its own (the floating origin moves scene roots, not its own object): the horizon and sky probe.
                lookRoot = new GameObject("City Look").transform;
                SceneManager.MoveGameObjectToScene(lookRoot.gameObject, gameObject.scene);
                lookRoot.position = origin != null ? origin.ToEngine(0, 0, 0) : Vector3.zero;
                var horizon = new KitMesh();
                float cx = (Stub.area[0] + Stub.area[2]) / 2, cz = (Stub.area[1] + Stub.area[3]) / 2;
                StreetKit.Horizon(horizon, cx, cz);
                BuildingKit.Add(lookRoot, "horizon", horizon, mats.Ground, ShadowCastingMode.Off, Report, "ground");

                LookEnvironment.Apply(LookEnvironment.FindSun(), sky, hour);
                // After the day light is set: the light captures it as its day state and swaps in its own sky instance.
                Lights = CityLight.Capture();
                SkyProbe();
                Ready = true;
                for (int s = 0; s < SceneManager.sceneCount; s++) Queue(SceneManager.GetSceneAt(s));
                Apply();
                return true;
            }
            catch (Exception e)
            {
                return Fail(e.ToString());
            }
        }

        bool Fail(string problem)
        {
            Problem = problem;
            Debug.LogError("[look] city: " + problem);
            return false;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (Ready) Queue(scene);
        }

        void Queue(Scene scene)
        {
            if (!scene.isLoaded) return;
            scene.GetRootGameObjects(rootBuffer);
            foreach (var go in rootBuffer)
                if (go.TryGetComponent(out TileRoot root) && !go.TryGetComponent(out LookTile _)) pending.Enqueue(root);
        }

        /// <summary>Dresses up to <paramref name="max"/> queued tiles now; returns how many it dressed.</summary>
        public int DressPending(int max = int.MaxValue)
        {
            int done = 0;
            while (done < max && pending.Count > 0)
            {
                var root = pending.Dequeue();
                if (root == null || root.TryGetComponent(out LookTile _)) continue;
                Dress(root);
                done++;
            }
            return done;
        }

        void Dress(TileRoot root)
        {
            var clock = Stopwatch.StartNew();
            var tag = root.gameObject.AddComponent<LookTile>();
            tag.context = root.context;
            if (root.context) return;

            // The tile's rectangle in the browser frame: the manifest's bounds, else the root (x mirrored) and the tile size.
            var entry = manifest != null ? manifest.Find(root.key) : null;
            double half = (manifest != null ? manifest.tileSize : 192) / 2;
            float x0 = (float)(entry?.minX ?? -root.worldX - half), z0 = (float)(entry?.minZ ?? root.worldZ - half);
            float x1 = (float)(entry?.maxX ?? -root.worldX + half), z1 = (float)(entry?.maxZ ?? root.worldZ + half);
            var sub = Stub.Clip(x0, z0, x1, z1);

            // The kit builds in the Unity world frame; this holder puts that frame at the root's world origin.
            var holder = new GameObject("Look").transform;
            holder.SetParent(root.transform, false);
            holder.localPosition = new Vector3((float)-root.worldX, 0f, (float)-root.worldZ);
            var tile = new Tile { Root = root };
            tile.Trees = TreeKit.Build(sub, mats, holder, Report, out string treeProblem);
            if (tile.Trees == null) Debug.LogWarning($"[look] tile {root.key}: street trees fall back to simple crowns: {treeProblem}");
            tile.Markings = StreetKit.Build(sub, mats, holder, Report, kitTrees: tile.Trees != null, horizon: false);
            if (sub.structures != null && sub.structures.Length > 0)
            {
                var wall = new KitMesh();
                BuildingKit.Boxes(wall, new Rows(sub.structures, Stub.fields.structures));
                BuildingKit.Add(holder, "structures", wall, mats.Wall, ShadowCastingMode.On, Report, "wall");
            }
            Lights.AddLamps(sub, holder);

            // Buildings where U1 placed them: each site's look hangs under its marker, the stub's lot frame mapped onto the
            // marker's (identity when they agree; the worst difference is reported).
            foreach (var marker in root.GetComponentsInChildren<BuildingSite>(true))
            {
                if (!sitesById.TryGetValue(marker.siteId ?? "", out var site) || site.lot == null) { SitesMissing.Add(marker.siteId); continue; }
                var lotAt = KitMesh.Mirror(new Vector3(site.lot.x, site.lot.y, site.lot.z));
                var lotRotation = Quaternion.Euler(0f, -site.lot.yaw * Mathf.Rad2Deg, 0f);
                var inverse = Quaternion.Inverse(lotRotation);
                var look = new GameObject("look").transform;
                look.SetParent(marker.transform, false);
                look.SetLocalPositionAndRotation(-(inverse * lotAt), inverse);
                BuildingKit.Site(Stub, site, mats, look, Report);
                var expected = lotAt - new Vector3((float)root.worldX, 0f, (float)root.worldZ);
                var actual = root.transform.InverseTransformPoint(marker.transform.position);
                PlacementWorstMm = Mathf.Max(PlacementWorstMm, (actual - expected).magnitude * 1000f);
                float yaw = (Quaternion.Inverse(root.transform.rotation) * marker.transform.rotation).eulerAngles.y;
                PlacementWorstDeg = Mathf.Max(PlacementWorstDeg, Mathf.Abs(Mathf.DeltaAngle(yaw, lotRotation.eulerAngles.y)));
                SitesPlaced++;
            }

            var visual = root.transform.Find("Visual");
            if (visual != null && visual.TryGetComponent(out MeshRenderer flat)) flat.enabled = false;
            tag.dressed = true;
            tiles.Add(tile);
            TilesDressed++;
            appliedLevel = -1; // the new tile's trees and markings take the current tier
            DressMs += clock.Elapsed.TotalMilliseconds;
        }

        void SkyProbe()
        {
            var go = new GameObject("sky reflection");
            go.transform.SetParent(lookRoot, false);
            probe = go.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
            probe.cullingMask = 0;
            probe.clearFlags = ReflectionProbeClearFlags.Skybox;
            probe.resolution = 256;
            probe.hdr = true;
            probe.size = new Vector3(20000f, 4000f, 20000f);
            probe.importance = 0;
            RefreshSky();
        }

        /// <summary>Re-renders the sky probe and the ambient probe (after the sky, sun or time of day changes).</summary>
        public void RefreshSky()
        {
            DynamicGI.UpdateEnvironment();
            if (probe != null) probe.RenderProbe();
        }

        void OnShifted(Vector3 delta) => SetOrigin();

        void SetOrigin() => LookGlobals.SetOrigin(origin != null ? origin.OriginX : 0, origin != null ? origin.OriginZ : 0);

        void Update()
        {
            if (!Ready) return;
            if (!LookGlobals.Loaded)
            {
                // Something unloaded the look's textures (LookGlobals holds them; this is the fallback): load them again and
                // push the tier, light and wet state, which a load resets.
                if (!LookGlobals.Load(Stub.roomKinds)) { Fail(LookGlobals.Problem); Ready = false; return; }
                Debug.LogWarning("[look] city: the look's textures were unloaded; loaded them again");
                TexturesReloaded++;
                appliedLevel = -1;
                appliedNight = appliedWet = appliedPuddles = -1f;
                SetOrigin();
                Lights?.Reapply(RefreshSky);
            }
            DressPending(Mathf.Max(1, tilesPerFrame));
            tiles.RemoveAll(t => t.Root == null);
            Apply();
            var cam = Camera.main;
            if (cam != null) Lights?.UpdateLamps(cam.transform.position, tierIndex);
        }

        /// <summary>Pushes tier, light and wet state to the look globals and the dressed tiles when they changed.</summary>
        public void Apply()
        {
            if (!Ready) return;
            int level = QualitySettings.GetQualityLevel();
            if (level != appliedLevel)
            {
                appliedLevel = level;
                int tier = Array.IndexOf(QualityTiers.Names, QualityTiers.Current);
                if (tier < 0) tier = 2;
                tierIndex = tier;
                LookGlobals.SetTier(tier);
                // Decals need the tier's decal renderer feature (LOW, MEDIUM, HIGH); MINIMAL draws the painted mesh.
                DecalsOn = tier >= 1;
                var cam = Camera.main;
                foreach (var t in tiles)
                {
                    t.Markings?.Use(DecalsOn);
                    t.Trees?.SetTier(tier, cam != null ? cam.fieldOfView : TreeKit.VerticalFov);
                }
            }
            if (!Mathf.Approximately(Night, appliedNight))
            {
                appliedNight = Night;
                LookGlobals.SetLight(Night);
                Lights?.SetNight(Night, RefreshSky);
            }
            if (!Mathf.Approximately(Wetness, appliedWet) || !Mathf.Approximately(Puddles, appliedPuddles))
            {
                appliedWet = Wetness;
                appliedPuddles = Puddles;
                LookGlobals.SetWet(Wetness, Puddles);
            }
        }
    }
}
