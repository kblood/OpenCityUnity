using System;
using System.Diagnostics;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace OpenCity.Look
{
    /// <summary>
    /// Builds the look stub street scene (every site of the slice's archetypes plus streets and furniture) under this object
    /// and keeps the look's globals in step with the quality tier, the light and the wet state. Until U1's importer lands
    /// the placement comes from the stub; the kit's builders take the same descriptors from either source.
    /// </summary>
    public sealed class LookCity : MonoBehaviour
    {
        [Tooltip("Build on Start (off when a test or tool calls Build itself).")]
        public bool BuildOnStart = true;
        [Range(0f, 1f)] public float Night;
        [Range(0f, 1f)] public float Wetness;
        [Range(0f, 1f)] public float Puddles;

        public LookStub Stub { get; private set; }
        public KitReport Report { get; private set; }
        public bool Built { get; private set; }
        public string Problem { get; private set; }
        public double BuildMs { get; private set; }
        public bool DecalsOn { get; private set; }
        public TreeKit.Forest Trees { get; private set; }
        /// <summary>Day/night light and the street lamps (null until built).</summary>
        public CityLight Lights { get; private set; }

        StreetKit.Markings markings;
        int appliedLevel = -1, tierIndex = 2;
        float appliedNight = -1f, appliedWet = -1f, appliedPuddles = -1f;
        ReflectionProbe sky;

        void Start()
        {
            if (BuildOnStart && !Built) Build();
        }

        /// <summary>Builds the scene once; false (and <see cref="Problem"/>) when the stub, textures or materials are missing.</summary>
        public bool Build()
        {
            if (Built) return true;
            var clock = Stopwatch.StartNew();
            try
            {
                Stub = LookStub.LoadDefault();
                if (Stub == null) return Fail("look stub missing from Resources (" + LookStub.ResourcePath + ")");
                if (!LookGlobals.Load(Stub.roomKinds)) return Fail(LookGlobals.Problem);
                var mats = KitMaterials.Load();
                if (mats.Problem != null) return Fail(mats.Problem);

                Report = new KitReport();
                var sites = new GameObject("sites").transform;
                sites.SetParent(transform, false);
                foreach (var site in Stub.sites) BuildingKit.Site(Stub, site, mats, sites, Report);
                if (Stub.structures != null && Stub.structures.Length > 0)
                {
                    var wall = new KitMesh();
                    BuildingKit.Boxes(wall, new Rows(Stub.structures, Stub.fields.structures));
                    BuildingKit.Add(sites, "structures", wall, mats.Wall, ShadowCastingMode.On, Report, "wall");
                }
                Trees = TreeKit.Build(Stub, mats, transform, Report, out string treeProblem);
                if (Trees == null) Debug.LogWarning("[look] street trees fall back to simple crowns: " + treeProblem);
                markings = StreetKit.Build(Stub, mats, transform, Report, kitTrees: Trees != null);
                // Before the sky probe: the light swaps in its own sky material instance, which the probe then renders.
                Lights = CityLight.Build(Stub, transform);
                SkyProbe();
                Built = true;
                appliedLevel = -1;
                Apply();
                BuildMs = clock.Elapsed.TotalMilliseconds;
                Debug.Log($"[look] built {Stub.sites.Length} sites, {Report.Renderers} renderers, {Report.Vertices} vertices, {Report.Decals} decals in {BuildMs:F0} ms");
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
            Debug.LogError("[look] " + problem);
            return false;
        }

        /// <summary>
        /// A sky-only reflection probe (culling mask 0) refreshed by script: glass and wet ground reflect the sky the scene
        /// actually has without a lighting bake, and the ambient probe follows the skybox the same way.
        /// </summary>
        void SkyProbe()
        {
            var go = new GameObject("sky reflection");
            go.transform.SetParent(transform, false);
            sky = go.AddComponent<ReflectionProbe>();
            sky.mode = ReflectionProbeMode.Realtime;
            sky.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            sky.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
            sky.cullingMask = 0;
            sky.clearFlags = ReflectionProbeClearFlags.Skybox;
            sky.resolution = 256;
            sky.hdr = true;
            sky.size = new Vector3(20000f, 4000f, 20000f);
            sky.importance = 0;
            RefreshSky();
        }

        /// <summary>Re-renders the sky probe and the ambient probe (after the sky, sun or time of day changes).</summary>
        public void RefreshSky()
        {
            DynamicGI.UpdateEnvironment();
            if (sky != null) sky.RenderProbe();
        }

        void Update()
        {
            if (!Built) return;
            Apply();
            var cam = Camera.main;
            if (cam != null) Lights?.UpdateLamps(cam.transform.position, tierIndex);
        }

        /// <summary>Pushes tier, light and wet state to the look globals when they changed.</summary>
        public void Apply()
        {
            int level = QualitySettings.GetQualityLevel();
            if (level != appliedLevel)
            {
                appliedLevel = level;
                int tier = Array.IndexOf(QualityTiers.Names, QualityTiers.Current);
                if (tier < 0) tier = 2;
                tierIndex = tier;
                LookGlobals.SetTier(tier);
                // Decals need the tier's decal renderer feature: LOW (screen space), MEDIUM and HIGH (DBuffer); MINIMAL has
                // none and draws the markings as a painted mesh just above the road instead.
                DecalsOn = tier >= 1;
                markings?.Use(DecalsOn);
                var cam = Camera.main;
                Trees?.SetTier(tier, cam != null ? cam.fieldOfView : TreeKit.VerticalFov);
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
