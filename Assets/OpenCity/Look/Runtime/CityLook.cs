using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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
    /// the street layer (ground, roads, slabs, markings, furniture, trees, lamps, structures, bus stop panes;
    /// <see cref="LookStub.Clip"/>). A context tile (the ring round the core, streets only) gets its street layer the same way.
    /// The importer's flat-colour mesh is hidden on a dressed tile and its colliders stay. The look follows the floating
    /// origin: tiles move with their roots, and the shaders get the origin (<see cref="LookGlobals.SetOrigin"/>) so their
    /// patterns stay put across a rebase. Light groups follow <see cref="Night"/> and <see cref="ClockHour"/>.
    ///
    /// Dressing is spread over frames: a tile is built in steps (its trees, its streets, its structures and lamps, then one
    /// site at a time) under an inactive holder, at most <see cref="dressBudgetMs"/> of steps a frame, and switched on in one
    /// go when its last step is done (the importer's mesh shows until then). <see cref="DressPending"/> dresses at once.
    /// Off with <see cref="CityDressing"/> (U1's city-* routes, --no-look).
    /// </summary>
    public sealed class CityLook : MonoBehaviour
    {
        [Tooltip("The look's sky material (the city importer sets Look/Settings/Sky.mat).")]
        public Material sky;
        [Tooltip("Hour of the browser's sun for the day light.")]
        public float hour = 12f;
        [Range(0f, 1f)] public float Night;
        [Tooltip("Clock hour (0-24) for the light groups' business hours: shops light by their trading hours.")]
        [Range(0f, 24f)] public float ClockHour = 12f;
        [Range(0f, 1f)] public float Wetness;
        [Range(0f, 1f)] public float Puddles;
        [Tooltip("Milliseconds of tile dressing per frame while the city streams in (a whole tile takes about 0.1-0.2 s).")]
        public float dressBudgetMs = 6f;
        [Tooltip("Dress the context ring round the core (its street layer); off leaves the importer's flat mesh there.")]
        public bool dressContext = true;

        public LookStub Stub { get; private set; }
        public KitReport Report { get; private set; }
        public CityLight Lights { get; private set; }
        public bool Ready { get; private set; }
        public string Problem { get; private set; }
        public bool DecalsOn { get; private set; }
        public int TilesDressed { get; private set; }
        public int SitesPlaced { get; private set; }
        public double DressMs { get; private set; }
        /// <summary>Dressing time in the last frame (ms) and the longest single step so far (a site, a tile's streets).</summary>
        public double LastFrameDressMs { get; private set; }
        public double WorstStepMs { get; private set; }
        public string WorstStep { get; private set; }
        /// <summary>The light groups' levels (null until <see cref="Init"/>).</summary>
        public LightGroups Groups { get; private set; }
        /// <summary>Tiles queued or being dressed.</summary>
        public int TilesPending => pending.Count + (current != null ? 1 : 0);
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
        IEnumerator<string> current;
        readonly Stopwatch stepClock = new Stopwatch();
        readonly Dictionary<string, double> stepMax = new Dictionary<string, double>();
        double lastStepMs;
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
                Groups = new LightGroups(Stub);
                LookGlobals.SetGroups(Groups);
                sitesById = new Dictionary<string, LookStub.Site>();
                foreach (var site in Stub.sites) sitesById[site.id] = site;
                Report = new KitReport();
                // The tree models parse here, with the load, rather than in the first tile's dressing (about 50 ms).
                for (int species = 0; species < TreeKit.Species.Length; species++) TreeKit.Load(species, out _);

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

        /// <summary>Dresses the tile in progress and up to <paramref name="max"/> queued tiles now; returns how many it dressed.</summary>
        public int DressPending(int max = int.MaxValue)
        {
            int done = 0;
            if (current != null) { while (Step()) { } done++; }
            while (done < max && Next()) { while (Step()) { } done++; }
            return done;
        }

        /// <summary>
        /// Runs dressing steps for up to <paramref name="budgetMs"/>: always one when work is queued, then another only while
        /// the last step's time still fits the budget left. Returns the time spent (0 when nothing was queued).
        /// </summary>
        public double DressFor(double budgetMs)
        {
            var clock = Stopwatch.StartNew();
            bool ran = false;
            while (current != null || Next())
            {
                Step();
                ran = true;
                double spent = clock.Elapsed.TotalMilliseconds;
                if (spent + lastStepMs > budgetMs) break;
            }
            return ran ? clock.Elapsed.TotalMilliseconds : 0.0;
        }

        /// <summary>Forgets the step times so far (the walk measures from its start, after the first tiles settled).</summary>
        public void ResetStepStats()
        {
            stepMax.Clear();
            WorstStepMs = 0;
            WorstStep = null;
        }

        /// <summary>The slowest steps by kind (the step's label: "trees", "streets ground", "site tower-real glass", ...).</summary>
        public IEnumerable<KeyValuePair<string, double>> SlowestSteps(int count) =>
            stepMax.OrderByDescending(kv => kv.Value).Take(count);

        /// <summary>Starts the next queued tile; false when none is left.</summary>
        bool Next()
        {
            while (pending.Count > 0)
            {
                var root = pending.Dequeue();
                if (root == null || root.TryGetComponent(out LookTile _)) continue;
                current = Dress(root);
                return true;
            }
            return false;
        }

        /// <summary>One step of the tile in progress; false when the tile is done (or failed, or was unloaded).</summary>
        bool Step()
        {
            if (current == null) return false;
            stepClock.Restart();
            bool more;
            try { more = current.MoveNext(); }
            catch (Exception e) { Debug.LogException(e); more = false; }
            double ms = stepClock.Elapsed.TotalMilliseconds;
            DressMs += ms;
            lastStepMs = ms;
            string label = more ? current.Current : "finish";
            if (ms > WorstStepMs) { WorstStepMs = ms; WorstStep = label; }
            if (!stepMax.TryGetValue(label, out double max) || ms > max) stepMax[label] = ms;
            if (!more) current = null;
            return more;
        }

        IEnumerator<string> Dress(TileRoot root)
        {
            var tag = root.gameObject.AddComponent<LookTile>();
            tag.context = root.context;
            if (root.context && !dressContext) yield break;

            // The tile's rectangle in the browser frame: the manifest's bounds, else the root (x mirrored) and the tile size.
            var entry = manifest != null ? manifest.Find(root.key) : null;
            double half = (manifest != null ? manifest.tileSize : 192) / 2;
            float x0 = (float)(entry?.minX ?? -root.worldX - half), z0 = (float)(entry?.minZ ?? root.worldZ - half);
            float x1 = (float)(entry?.maxX ?? -root.worldX + half), z1 = (float)(entry?.maxZ ?? root.worldZ + half);
            var sub = Stub.Clip(x0, z0, x1, z1);

            // The kit builds in the Unity world frame; this holder puts that frame at the root's world origin. It stays off
            // (and so does each site's look) until the tile is complete.
            var holder = new GameObject("Look").transform;
            holder.gameObject.SetActive(false);
            holder.SetParent(root.transform, false);
            holder.localPosition = new Vector3((float)-root.worldX, 0f, (float)-root.worldZ);
            var tile = new Tile { Root = root };
            var looks = new List<GameObject>();
            yield return "clip";
            if (root == null) yield break;

            var forest = TreeKit.Begin(sub, out string treeProblem);
            if (forest == null) Debug.LogWarning($"[look] tile {root.key}: street trees fall back to simple crowns: {treeProblem}");
            else
            {
                foreach (var part in TreeKit.Plant(forest, sub, mats, holder, Report))
                {
                    yield return part;
                    if (root == null) yield break;
                }
                tile.Trees = forest;
            }
            if (root == null) yield break;
            tile.Markings = new StreetKit.Markings();
            foreach (var part in StreetKit.BuildSteps(sub, mats, holder, Report, tile.Markings, kitTrees: forest != null, horizon: false))
            {
                yield return "streets " + part;
                if (root == null) yield break;
            }
            if (sub.structures != null && sub.structures.Length > 0)
            {
                var wall = new KitMesh();
                BuildingKit.Boxes(wall, new Rows(sub.structures, Stub.fields.structures));
                BuildingKit.Add(holder, "structures", wall, mats.Wall, ShadowCastingMode.On, Report, "wall");
            }
            Lights.AddLamps(sub, holder);
            yield return "structures";

            // Buildings where U1 placed them: each site's look hangs under its marker, the stub's lot frame mapped onto the
            // marker's (identity when they agree; the worst difference is reported). A context tile has no markers.
            var markers = root == null ? Array.Empty<BuildingSite>() : root.GetComponentsInChildren<BuildingSite>(true);
            foreach (var marker in markers)
            {
                if (root == null) yield break;
                if (marker == null) continue;
                if (!sitesById.TryGetValue(marker.siteId ?? "", out var site) || site.lot == null) { SitesMissing.Add(marker.siteId); continue; }
                var lotAt = KitMesh.Mirror(new Vector3(site.lot.x, site.lot.y, site.lot.z));
                var lotRotation = Quaternion.Euler(0f, -site.lot.yaw * Mathf.Rad2Deg, 0f);
                var inverse = Quaternion.Inverse(lotRotation);
                var look = new GameObject("look");
                look.SetActive(false);
                looks.Add(look);
                look.transform.SetParent(marker.transform, false);
                look.transform.SetLocalPositionAndRotation(-(inverse * lotAt), inverse);
                foreach (var part in BuildingKit.SiteSteps(Stub, site, mats, look.transform, Report))
                {
                    yield return $"site {site.archetype} {part}";
                    if (root == null) yield break;
                }
                var expected = lotAt - new Vector3((float)root.worldX, 0f, (float)root.worldZ);
                var actual = root.transform.InverseTransformPoint(marker.transform.position);
                PlacementWorstMm = Mathf.Max(PlacementWorstMm, (actual - expected).magnitude * 1000f);
                float yaw = (Quaternion.Inverse(root.transform.rotation) * marker.transform.rotation).eulerAngles.y;
                PlacementWorstDeg = Mathf.Max(PlacementWorstDeg, Mathf.Abs(Mathf.DeltaAngle(yaw, lotRotation.eulerAngles.y)));
                SitesPlaced++;
                yield return $"site {site.archetype} meshes";
            }
            if (root == null) yield break;

            // Complete: the look on, the importer's flat mesh off, in the same frame.
            holder.gameObject.SetActive(true);
            foreach (var look in looks) if (look != null) look.SetActive(true);
            var visual = root.transform.Find("Visual");
            if (visual != null && visual.TryGetComponent(out MeshRenderer flat)) flat.enabled = false;
            tag.dressed = true;
            tiles.Add(tile);
            TilesDressed++;
            appliedLevel = -1; // the new tile's trees and markings take the current tier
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
            LastFrameDressMs = DressFor(dressBudgetMs);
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
            Groups?.Update(Night, ClockHour);
            if (!Mathf.Approximately(Wetness, appliedWet) || !Mathf.Approximately(Puddles, appliedPuddles))
            {
                appliedWet = Wetness;
                appliedPuddles = Puddles;
                LookGlobals.SetWet(Wetness, Puddles);
            }
        }
    }
}
