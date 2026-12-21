using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using GameSystems.Weather;
using GameSystems.Weather.Unity;
using OpenCity.City;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace OpenCity.Look
{
    /// <summary>
    /// The look kit on U1's imported city (CityBoot). Each tile is dressed when it loads: its BuildingSite markers get the
    /// site's building from the look stub (by site id, placed by the marker: U1's lot and yaw), and the tile gets its share of
    /// the street layer (ground, roads, slabs, markings, furniture, trees, lamps, structures, bus stop panes;
    /// <see cref="LookStub.Clip"/>). A context tile (the ring round the core) is dressed the same way.
    /// The importer's flat-colour mesh is hidden on a dressed tile and its colliders stay. The look follows the floating
    /// origin: tiles move with their roots, and the shaders get the origin (<see cref="LookGlobals.SetOrigin"/>) so their
    /// patterns stay put across a rebase. Light groups follow <see cref="Night"/> and <see cref="ClockHour"/>.
    ///
    /// The city importer bakes the look into the tile scenes (<see cref="TileDress.Bake"/>): a baked tile streams in dressed
    /// and is only taken over here (its sites checked, its lamps and tier switches registered), so dressing costs the main
    /// thread nothing. A tile without a baked look is dressed here over frames: built in steps (<see cref="TileDress.Steps"/>:
    /// its trees, its streets, its structures and lamps, then one site at a time) under an inactive holder, at most
    /// <see cref="dressBudgetMs"/> of steps a frame, and switched on in one go when its last step is done (the importer's
    /// mesh shows until then). <see cref="DressPending"/> dresses at once.
    /// Off with <see cref="CityDressing"/> (U1's city-* routes, --no-look); a baked tile then shows its flat mesh.
    /// </summary>
    public sealed partial class CityLook : MonoBehaviour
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
        [Tooltip("The cloud layer's weather kind (GameSystems weather: clear, cloudy, overcast, rain, storm, fog, snow); empty: rain when Wetness is over 0.5, else clear.")]
        public string weather = "";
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
        /// <summary>How often <see cref="RefreshSky"/> re-rendered the sky probe and the ambient (a walk notes it: tiles that stream in must not).</summary>
        public int SkyRefreshes { get; private set; }
        /// <summary>Of <see cref="TilesDressed"/>, the tiles that came dressed from the import (nothing built at runtime).</summary>
        public int TilesBaked { get; private set; }
        public int SitesPlaced { get; private set; }
        public double DressMs { get; private set; }
        /// <summary>Dressing time in the last frame (ms) and the longest single step so far (a site, a tile's streets).</summary>
        public double LastFrameDressMs { get; private set; }
        public double WorstStepMs { get; private set; }
        public string WorstStep { get; private set; }
        /// <summary>The light groups' levels (null until <see cref="Init"/>).</summary>
        public LightGroups Groups { get; private set; }
        /// <summary>The sky's cloud layer (com.gamesystems.weather's cloud cover); null before <see cref="Init"/>.</summary>
        public CloudLayer Clouds { get; private set; }
        /// <summary>
        /// The rain streaks round the camera: the weather kit's PrecipitationLayer (com.gamesystems.weather, SG_Precipitation),
        /// the kit's budget for the tier (none on MINIMAL) scaled by the rain, in the browser's mirrored frame.
        /// </summary>
        public PrecipitationLayer Rain { get; private set; }
        /// <summary>The streaks' brightness against the browser's frames (0.6: its downtown street at night); a smoke may override it (--rain-gain).</summary>
        public static float RainGain = DefaultRainGain;
        public const float DefaultRainGain = 0.6f;
        /// <summary>
        /// Lane weather: the rain streaks on MINIMAL while the weather is live (a play session). The kit draws none there (the
        /// browser's MINIMAL); a few hundred thin quads are one draw, and rain the player cannot see is no rain. Look routes keep
        /// the browser's none.
        /// </summary>
        public static int MinimalRain = 260;
        /// <summary>
        /// Lane weather (BACKLOG 39): the lamps' switch (GameSystems LampSwitch), on at the night or at the weather's gloom
        /// (overcast and rain), off again with a margin. Its level lights the street lamps, their lenses and the car lamps by day.
        /// </summary>
        public LampSwitch Lamps { get; } = new LampSwitch();
        /// <summary>The weather runs live (<see cref="StartWeather"/>): the seeded schedule changes it during play and the wet street follows it.</summary>
        public bool LiveWeather => Clouds != null && Clouds.IsLive;
        /// <summary>The sky's blend weights this frame (GameSystems PlayWeather.Sky): gloom, rain and the sun's share.</summary>
        public SkyBlend SkyWeights { get; private set; } = new SkyBlend(0, 0, 1);
        bool lampsSet;
        /// <summary>The browser's horizon past the imported tiles (null when the far-field stub is missing: the flat horizon then).</summary>
        public FarField Far { get; private set; }
        Light sun;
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
            public AdoptedTile Adopted;
        }

        readonly List<Tile> tiles = new List<Tile>();
        readonly Queue<TileRoot> pending = new Queue<TileRoot>();
        readonly List<GameObject> rootBuffer = new List<GameObject>();
        IEnumerator<string> current;
        readonly Stopwatch stepClock = new Stopwatch();
        readonly Dictionary<string, double> stepMax = new Dictionary<string, double>();
        double lastStepMs, adoptMs;
        TileDress.Kit kit;
        KitMaterials mats;
        CityManifest manifest;
        FloatingOrigin origin;
        Transform lookRoot;
        ReflectionProbe probe;
        int appliedLevel = -1, tierIndex = 2;
        float appliedNight = -1f, appliedWet = -1f, appliedPuddles = -1f;
        Vector2 appliedPools = new Vector2(-1f, -1f);

        void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;

        void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (origin != null) origin.Shifted -= OnShifted;
            LookGlobals.SetSpread(false);
            CityWeather.Reset(); // no city, no weather: dry, clear, unlit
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
                kit = TileDress.Kit.From(Stub, mats);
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
                // The horizon: the browser's far field (land, sea, masses, lights) when its stub ships, else a flat ground.
                var farData = FarData.LoadDefault();
                if (farData != null)
                {
                    Far = new FarField(farData, mats, lookRoot);
                    StreetKit.SetWater(farData); // tiles dressed at run time stop their ground at the same quay
                }
                else
                {
                    var horizon = new KitMesh();
                    float cx = (Stub.area[0] + Stub.area[2]) / 2, cz = (Stub.area[1] + Stub.area[3]) / 2;
                    StreetKit.Horizon(horizon, cx, cz);
                    BuildingKit.Add(lookRoot, "horizon", horizon, mats.Ground, ShadowCastingMode.Off, Report, "ground");
                }

                sun = LookEnvironment.FindSun();
                LookEnvironment.Apply(sun, sky, hour);
                // After the day light is set: the light captures it as its day state and swaps in its own sky instance.
                Lights = CityLight.Capture();
                Lights.PoolMaterial = mats.Pool; // the car headlight pools (CityLight.UpdatePools)
                Clouds = new CloudLayer(mats.Clouds, lookRoot, WeatherKind, ClockHour);
                if (mats.Rain != null) Rain = new PrecipitationLayer(mats.Rain, lookRoot, "rain") { MirrorX = true, Gain = RainGain };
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
            {
                if (!go.TryGetComponent(out TileRoot root)) continue;
                if (!go.TryGetComponent(out LookTile tag)) pending.Enqueue(root);
                else if (tag.baked && !tag.adopted) AdoptBaked(root, tag);
            }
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

            Rect(root, out float x0, out float z0, out float x1, out float z1);
            var dress = new TileDress();
            foreach (var step in TileDress.Steps(kit, root, x0, z0, x1, z1, Report, dress)) yield return step;
            if (root == null || !dress.Complete) yield break;
            tag.dressed = true;
            Adopt(root, dress);
        }

        /// <summary>The tile's rectangle in the browser frame: the manifest's bounds, else the root (x mirrored) and the tile size.</summary>
        void Rect(TileRoot root, out float x0, out float z0, out float x1, out float z1)
        {
            var entry = manifest != null ? manifest.Find(root.key) : null;
            double half = (manifest != null ? manifest.tileSize : 192) / 2;
            x0 = (float)(entry?.minX ?? -root.worldX - half); z0 = (float)(entry?.minZ ?? root.worldZ - half);
            x1 = (float)(entry?.maxX ?? -root.worldX + half); z1 = (float)(entry?.maxZ ?? root.worldZ + half);
        }

        /// <summary>A tile whose look is in (dressed here or baked by the importer): what the street props need (lane smash-props).</summary>
        public sealed class AdoptedTile
        {
            public TileRoot Root;
            /// <summary>The look's holder: the kit's frame (browser x mirrored) at the root's world origin.</summary>
            public Transform Holder;
            /// <summary>The tile's lamp lights, by lamp row of <see cref="Furniture"/>.</summary>
            public IReadOnlyList<Light> Lamps;
            /// <summary>The tile's rectangle in the browser frame.</summary>
            public float X0, Z0, X1, Z1;
            /// <summary>The stub's lamps, signal poles and props of the tile (<see cref="LookStub.ClipFurniture"/>), as dressed.</summary>
            public LookStub Furniture;
            /// <summary>The tile's street-tree trunk colliders (null when it has no trees or there is no stub).</summary>
            public TileTrunks Trunks;
        }

        /// <summary>Raised once a tile's look is in; <see cref="Adopted"/> lists the tiles in now (lane smash-props).</summary>
        public event Action<AdoptedTile> TileAdopted;

        /// <summary>The tiles whose look is in, still loaded.</summary>
        public IEnumerable<AdoptedTile> Adopted
        {
            get { foreach (var t in tiles) if (t.Root != null && t.Adopted != null) yield return t.Adopted; }
        }

        /// <summary>
        /// Takes over a tile the importer dressed (<see cref="LookTile.baked"/>): nothing is built; its sites are checked
        /// against the stub as a dressed tile's are, its lamps join the lamp lights and its tier switches the tile list.
        /// </summary>
        void AdoptBaked(TileRoot root, LookTile tag)
        {
            tag.adopted = true;
            if (root.context && !dressContext) { tag.ShowLook(false); return; }
            var clock = Stopwatch.StartNew();
            var dress = tag.Restore(Report);
            foreach (var marker in root.GetComponentsInChildren<BuildingSite>(true))
                if (marker != null) dress.Check(kit, root, marker, out _);
            Adopt(root, dress);
            TilesBaked++;
            double ms = clock.Elapsed.TotalMilliseconds;
            DressMs += ms;
            adoptMs += ms;
            if (ms > WorstStepMs) { WorstStepMs = ms; WorstStep = "baked"; }
            if (!stepMax.TryGetValue("baked", out double max) || ms > max) stepMax["baked"] = ms;
        }

        void Adopt(TileRoot root, TileDress dress)
        {
            SitesMissing.AddRange(dress.SitesMissing);
            SitesPlaced += dress.SitesPlaced;
            PlacementWorstMm = Mathf.Max(PlacementWorstMm, dress.PlacementWorstMm);
            PlacementWorstDeg = Mathf.Max(PlacementWorstDeg, dress.PlacementWorstDeg);
            Lights?.Register(dress.Lamps);
            Rect(root, out float x0, out float z0, out float x1, out float z1);
            var adopted = new AdoptedTile
            {
                Root = root, Holder = dress.Holder, Lamps = dress.Lamps, X0 = x0, Z0 = z0, X1 = x1, Z1 = z1,
                Furniture = Stub != null ? Stub.ClipFurniture(x0, z0, x1, z1) : null,
            };
            if (Stub != null && dress.Holder != null) // the trunks stand in the look's frame (the holder)
                try { adopted.Trunks = TileTrunks.Build(root.transform, dress.Holder, Stub.ClipTrees(x0, z0, x1, z1), Stub.fields.trees, Stub.curb); }
                catch (Exception e) { Debug.LogException(e); }
            var tile = new Tile { Root = root, Markings = dress.Markings, Trees = dress.Trees, Adopted = adopted };
            tiles.Add(tile);
            TilesDressed++;
            // The new tile's trees and markings take the tier in force. Only the tile: re-applying the whole tier here (as
            // before the perf lane) re-rendered the sky probe and the ambient (RefreshSky) for every tile that streamed in,
            // the stall in the frame after each tile activation on the 3080 Ti walk.
            if (appliedLevel >= 0) UseTier(tile, Camera.main);
            if (TileAdopted != null)
                try { TileAdopted(adopted); }
                catch (Exception e) { Debug.LogException(e); }
        }

        void UseTier(Tile t, Camera cam)
        {
            t.Markings?.Use(DecalsOn);
            t.Trees?.SetTier(tierIndex, cam != null ? cam.fieldOfView : TreeKit.VerticalFov);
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
            SkyRefreshes++;
            Lights?.SkyRendered();
            skyRender = -1;
            DynamicGI.UpdateEnvironment();
            if (probe == null) return;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
            // The night sky is shown brighter than it lights (CityLight.NightSkyDisplay): the probe gives it back at its level.
            probe.intensity = 1f / (Lights != null ? Lights.SkyDisplay : 1f);
            probe.RenderProbe();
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
                appliedPools = new Vector2(-1f, -1f);
                SetOrigin();
                Lights?.Reapply(RefreshSky);
            }
            // Baked tiles taken over since the last frame (on scene load) count as this frame's dressing.
            LastFrameDressMs = DressFor(dressBudgetMs) + adoptMs;
            adoptMs = 0;
            tiles.RemoveAll(t => t.Root == null);
            Apply();
            var cam = Camera.main;
            if (cam != null) Lights?.UpdateLamps(cam.transform.position, tierIndex);
            if (cam != null) Lights?.UpdateBeams(cam.transform.position, tierIndex);
            LookDoor.StepAll(Time.deltaTime);
        }

        /// <summary>
        /// Lane weather (BACKLOG 36): the weather from now on is GameSystems PlayWeather's (clear, overcast, rain) with
        /// <paramref name="seed"/>, starting as <paramref name="kind"/>; with <paramref name="scheduled"/> its seeded schedule
        /// changes it during play, without it stays until <see cref="WeatherSystem.SetWeather"/> or SetAuto. The street's wetness
        /// and puddles follow it. Returns the weather (null before <see cref="Init"/>).
        /// </summary>
        public WeatherSystem StartWeather(double seed, string kind = "clear", bool scheduled = true)
        {
            if (Clouds == null) return null;
            var live = new WeatherSystem(PlayWeather.Options(seed, kind, ClockHour));
            if (!scheduled) live.SetAuto(false);
            Clouds.Live(live);
            weather = "";
            Wetness = (float)live.Wetness;
            Puddles = (float)live.Puddles;
            lampsSet = false;
            return live;
        }

        /// <summary>The weather kind the clouds follow: <see cref="weather"/>, else rain on a wet street, else clear.</summary>
        public string WeatherKind => !string.IsNullOrEmpty(weather) ? weather : Wetness > 0.5f ? "rain" : "clear";

        // After the camera has moved (the dome sits on it).
        void LateUpdate()
        {
            if (!Ready || Clouds == null) return;
            var cam = Camera.main;
            var zenith = Lights != null ? Lights.CloudSky : new Color(0.18f, 0.32f, 0.62f);
            Clouds.SetWeather(WeatherKind);
            float step = Mathf.Min(Time.deltaTime, 1f); // a hitch never becomes a jump in the weather
            Clouds.Weather.Step(step);
            StepWeather(step);
            Clouds.Update(cam, tierIndex, Night, (float)Hour, Time.time, zenith, RenderSettings.fogColor.linear);
            if (Rain != null)
            {
                Rain.Gain = RainGain;
                var w = Clouds.Weather;
                int budget = tierIndex <= 0 && Clouds.IsLive ? MinimalRain : PrecipitationLayer.BudgetForTier(tierIndex);
                Rain.Update(cam, budget, (float)w.RainIntensity, new Vector2((float)w.WindX, (float)w.WindZ), Night, Time.time, Time.deltaTime);
            }
            Lights?.SetCover(Clouds.Cover, RefreshSky);
            if (Far != null)
            {
                // The haze follows the weather's fog and the camera's height (the browser's applyFarFog, once a frame).
                float density = FarField.HazeDensity(Far.Aerial, (float)Clouds.Weather.FogDensity, cam != null ? cam.transform.position.y : 2f,
                    FarField.ViewDistance[Mathf.Clamp(tierIndex, 0, FarField.ViewDistance.Length - 1)], out float share);
                Far.Weather = share;
                if (Mathf.Abs(density - RenderSettings.fogDensity) > 0.002f * density) RenderSettings.fogDensity = density;
                // The far sea's light as the game's water gets it (main.js setSeaLighting): the sun's share of its noon.
                float noon = LookEnvironment.BrowserSun / Mathf.PI;
                float strength = sun != null && sun.isActiveAndEnabled ? sun.intensity / noon : 0f;
                var toSun = sun != null ? -sun.transform.forward : Vector3.up;
                var sunColour = sun != null ? sun.color.linear : Color.white;
                Far.Update(cam, Night, Time.time, zenith, RenderSettings.fogColor.linear, toSun, sunColour, strength);
            }
        }

        /// <summary>
        /// Lane weather: what the weather does this frame past the clouds and the rain. A live weather wets the street; the sky's
        /// gloom greys and dims the day (<see cref="CityLight.SetWeather"/>); the lamp switch follows the night and the gloom
        /// (street lamps, lenses and car lamps by day: _OC_Lamps.z); <see cref="CityWeather"/> gets the road's grip.
        /// </summary>
        void StepWeather(float dt)
        {
            var w = Clouds.Weather;
            if (Clouds.IsLive)
            {
                Wetness = (float)w.Wetness;
                Puddles = (float)w.Puddles;
            }
            var sky = PlayWeather.Sky(w);
            SkyWeights = sky;
            double dark = LampSwitch.Darkness(Night, sky.Gloom);
            if (!lampsSet) { Lamps.Reset(dark); lampsSet = true; }
            else Lamps.Step(dt, dark);
            float lamps = (float)Lamps.Level;
            LookGlobals.SetLampLevel(lamps);
            Lights?.SetWeather((float)sky.Gloom, (float)sky.Sun, lamps, RefreshSky);
            CityWeather.Grip = (float)WetRoad.Grip(Wetness, Puddles, sky.Rain);
            CityWeather.LampsOn = Lamps.On;
            CityWeather.LampLevel = lamps;
            CityWeather.Sky = sky;
            CityWeather.Kind = w.Kind;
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
                Far?.SetTier(tier);
                Lights?.SetDaySkylight(tier, RefreshSky);
                // Decals need the tier's decal renderer feature (LOW, MEDIUM, HIGH); MINIMAL draws the painted mesh.
                DecalsOn = tier >= 1;
                var cam = Camera.main;
                foreach (var t in tiles) UseTier(t, cam);
            }
            if (FollowClock) StepClock();
            else if (!Mathf.Approximately(Night, appliedNight))
            {
                appliedNight = Night;
                LookGlobals.SetLight(Night);
                Lights?.SetNight(Night, RefreshSky);
            }
            if (FollowClock) Groups?.Follow(Night, ClockHour);
            else Groups?.Update(Night, ClockHour);
            if (!Mathf.Approximately(Wetness, appliedWet) || !Mathf.Approximately(Puddles, appliedPuddles))
            {
                appliedWet = Wetness;
                appliedPuddles = Puddles;
                LookGlobals.SetWet(Wetness, Puddles);
            }
            // MINIMAL and LOW light no lamps: their near pools take a share of their own (LookGlobals.UnlitNearPoolShare).
            float spot = CityLight.RadiusAt(tierIndex);
            // The pools follow the lamps' own level (the night, or the weather's gloom by day), as the spot lights do, so the
            // spot-to-pool handoff at the spot radius matches and MINIMAL/LOW light the street in the gloom too.
            // With the clock running each lamp has its own share of the switch (the shader's OCLampAt): the level is a lit lamp's.
            float weatherLamps = Lights != null ? Lights.WeatherLamps : 0f;
            float poolDark = FollowClock ? (weatherLamps > 0f ? 1f : 0f) : Mathf.Max(Night, weatherLamps);
            var pools = new Vector2(LookGlobals.StreetPoolLevel(poolDark, Wetness, tierIndex),
                Lights != null && Lights.LampCount > 0 ? (spot > 0f ? spot : LookGlobals.UnlitPoolRadius) : 0f);
            if (pools != appliedPools)
            {
                appliedPools = pools;
                LookGlobals.SetLamps(pools.x, pools.y, spot > 0f ? -1f : LookGlobals.UnlitNearPoolShare);
            }
        }
    }
}
