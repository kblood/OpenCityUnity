using System;
using System.IO;
using System.Linq;
using System.Reflection;
using OpenCity.Tiers;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OpenCity.EditorTools
{
    /// <summary>
    /// Writes the platform settings U0 owns (docs/SLICE_PLAN.md 4.2 and 4.4): editor and player settings, the four tier
    /// URP Pipeline Assets with their renderers and Volume profiles, the Quality levels, and the bootstrap test scene.
    /// Idempotent: run it again after a Unity upgrade or to undo hand edits. Tier assets are only created when missing,
    /// so U2's later tuning of them is kept; pass --reset-tiers to rebuild them from these defaults.
    /// </summary>
    public static class ProjectSetup
    {
        public const string Root = "Assets/OpenCity";
        public const string TierDir = Root + "/Settings/Tiers";
        public const string ScenePath = Root + "/Scenes/TestScene.unity";
        public const string ArtDir = Root + "/Art/Bootstrap";

        sealed class Tier
        {
            public string Name;
            public float RenderScale;
            public string Upscaler;          // UpscalingFilterSelection name
            public float ShadowDistance;
            public int Cascades;
            public int MainShadowRes;
            public string SoftShadow;        // SoftShadowQuality name
            public bool AdditionalShadows;
            public int AdditionalShadowRes;
            public bool Ssao, SsaoDownsample;
            public string Decals;            // null, "ScreenSpace" or "DBuffer"
            public bool ProbeBlending, ProbeAtlas;
            public string Bloom;             // BloomFilterMode name
            // The bloom prefilter's clamp. LOW: 256 (URP's default 65472 elsewhere). LOW and MINIMAL have no temporal AA; a pixel far
            // over any lit surface's value (a NaN that slipped past Stop NaN, an overflow) must not spread over the screen (lane U6).
            public float BloomClamp = 65472f;
            public string CrossFade;         // LODCrossFadeDitheringType name
            public float SmallMeshPercent;
            public float LodBias;
            public int Aniso;                // 0 off, 1 per texture, 2 forced
            // MsaaQuality name. FSR 1.0 has no anti-aliasing of its own, so the FSR tiers take MSAA (the browser renders every
            // tier with MSAA): without it, a car's sub-pixel panel gaps break into dotted seams. MINIMAL renders at half
            // resolution and needs 4x to keep them whole (2x still left dashes); LOW at 0.67 is whole with 2x.
            // STP is temporal anti-aliasing and does not combine with MSAA.
            public string Msaa = "Disabled";
        }

        // docs/SLICE_PLAN.md 3.1. Stubs: U2 tunes them, U9 measures them.
        static readonly Tier[] Tiers =
        {
            new Tier { Name = "MINIMAL", RenderScale = 0.5f, Upscaler = "FSR", ShadowDistance = 120, Cascades = 2, MainShadowRes = 1024, SoftShadow = "Low",
                AdditionalShadows = false, AdditionalShadowRes = 512, Ssao = false, Decals = null, ProbeBlending = false, ProbeAtlas = false,
                Bloom = "Kawase", CrossFade = "BayerMatrix", SmallMeshPercent = 2.0f, LodBias = 0.6f, Aniso = 0, Msaa = "_4x" },
            new Tier { Name = "LOW", RenderScale = 0.67f, Upscaler = "FSR", ShadowDistance = 200, Cascades = 2, MainShadowRes = 2048, SoftShadow = "Medium",
                AdditionalShadows = false, AdditionalShadowRes = 1024, Ssao = false, Decals = "ScreenSpace", ProbeBlending = false, ProbeAtlas = false,
                Bloom = "Dual", BloomClamp = 256f, CrossFade = "BayerMatrix", SmallMeshPercent = 1.0f, LodBias = 0.8f, Aniso = 1, Msaa = "_2x" },
            new Tier { Name = "MEDIUM", RenderScale = 0.67f, Upscaler = "STP", ShadowDistance = 400, Cascades = 3, MainShadowRes = 2048, SoftShadow = "Medium",
                AdditionalShadows = true, AdditionalShadowRes = 2048, Ssao = true, SsaoDownsample = true, Decals = "DBuffer", ProbeBlending = true, ProbeAtlas = false,
                Bloom = "Gaussian", CrossFade = "BayerMatrix", SmallMeshPercent = 0.5f, LodBias = 1.0f, Aniso = 1 },
            new Tier { Name = "HIGH", RenderScale = 0.83f, Upscaler = "STP", ShadowDistance = 800, Cascades = 4, MainShadowRes = 4096, SoftShadow = "High",
                AdditionalShadows = true, AdditionalShadowRes = 4096, Ssao = true, SsaoDownsample = false, Decals = "DBuffer", ProbeBlending = true, ProbeAtlas = true,
                Bloom = "Gaussian", CrossFade = "BlueNoise", SmallMeshPercent = 0.0f, LodBias = 1.5f, Aniso = 2 },
        };

        public static void Run()
        {
            bool resetTiers = Ci.Args().ContainsKey("reset-tiers");
            Log("start");
            EditorAndPlayer();
            Directory.CreateDirectory(TierDir);
            var assets = Tiers.Select(t => TierAsset(t, resetTiers)).ToArray();
            var profiles = Tiers.Select(t => TierProfile(t, resetTiers)).ToArray();
            QualityLevels(assets);
            GraphicsSettings.defaultRenderPipeline = assets[Array.FindIndex(Tiers, t => t.Name == QualityTiers.Default)];
            Graphics();
            TestScene(profiles);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Log("done");
        }

        static void Log(string message) => Debug.Log($"[setup] {message}");

        // ------------------------------------------------------------ editor + player
        static void EditorAndPlayer()
        {
            EditorSettings.serializationMode = SerializationMode.ForceText;
            VersionControlSettings.mode = "Visible Meta Files";
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
            var enabled = typeof(EditorSettings).GetProperty("enterPlayModeOptionsEnabled", BindingFlags.Public | BindingFlags.Static);
            if (enabled != null && enabled.CanWrite) enabled.SetValue(null, true); // obsolete in newer editors, where the options alone decide
            EditorSettings.asyncShaderCompilation = true;

            PlayerSettings.companyName = "OpenCity";
            PlayerSettings.productName = "OpenCity";
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.runInBackground = true;
            PlayerSettings.visibleInBackground = true;
            PlayerSettings.enableFrameTimingStats = true;
            // Cook the tiles' mesh colliders at build time: a streamed tile then activates without cooking them on the main
            // thread (follow-up 3: the border walk's tile integration, EarlyUpdate.UpdatePreloading).
            PlayerSettings.bakeCollisionMeshes = true;
            PlayerSettings.usePlayerLog = true;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1080;
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D12, GraphicsDeviceType.Direct3D11 });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneLinux64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneLinux64, new[] { GraphicsDeviceType.Vulkan });
            bool msvc = Ci.HasMsvc(out _);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, msvc ? ScriptingImplementation.IL2CPP : ScriptingImplementation.Mono2x);
            Log($"scripting backend {(msvc ? "IL2CPP (MSVC found)" : "Mono (no MSVC C++ tools found)")}");
            PlayerSettings.SetApiCompatibilityLevel(NamedBuildTarget.Standalone, ApiCompatibilityLevel.NET_Standard);

            var player = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            SetInt(player, "activeInputHandler", 1);                  // Input System only
            SetInt(player, "gpuSkinning", 1);
            // Unity 6 reads the skinning mode from meshDeformation (0 CPU, 1 GPU, 2 GPU batched) and rewrites gpuSkinning from
            // it, so gpuSkinning alone left the players skinning on the CPU (U7b: 360 crowd rigs at 1 fps).
            SetInt(player, "meshDeformation", 2);
            player.ApplyModifiedPropertiesWithoutUndo();
            StaticBatching(false);
            RenderingLayers();
            NamedLayers();

            // Fixed timestep stays at the 50 Hz default; U5 picks 100 Hz or sub-stepping by measurement (plan 3, Vehicles).
        }

        /// <summary>
        /// Names the game's rendering layers (<see cref="RenderLayers.Names"/>) in the tag manager. URP masks decal and light
        /// layers with the defined ones (RenderingLayerUtils.ToValidRenderingLayers), so a bit with no name paints nothing:
        /// the street-paint decals drew no markings at all until these were named.
        /// </summary>
        static void RenderingLayers()
        {
            var tags = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tags.FindProperty("m_RenderingLayers");
            if (layers == null) { Log("rendering layers: no m_RenderingLayers in the tag manager"); return; }
            for (int i = 0; i < RenderLayers.Names.Length; i++)
            {
                if (layers.arraySize <= i) layers.arraySize = i + 1;
                var name = layers.GetArrayElementAtIndex(i);
                if (string.IsNullOrEmpty(name.stringValue) || i > 0) name.stringValue = RenderLayers.Names[i];
            }
            tags.ApplyModifiedPropertiesWithoutUndo();
            Log($"rendering layers: {string.Join(", ", RenderLayers.Names)}");
        }

        /// <summary>Names the game's physics layers (<see cref="PhysicsLayers.Names"/>: 8 Vehicle, 9 StreetSolid) in the tag manager.</summary>
        static void NamedLayers()
        {
            var tags = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tags.FindProperty("layers");
            if (layers == null) { Log("layers: no layers in the tag manager"); return; }
            foreach (var (layer, name) in PhysicsLayers.Names)
            {
                if (layers.arraySize <= layer) layers.arraySize = layer + 1;
                layers.GetArrayElementAtIndex(layer).stringValue = name;
            }
            tags.ApplyModifiedPropertiesWithoutUndo();
            Log("layers: 8 Vehicle, 9 StreetSolid");
        }

        static void StaticBatching(bool on)
        {
            // GPU Resident Drawer wants static batching off (plan 3, Draw cost).
            var method = typeof(PlayerSettings).GetMethod("SetStaticBatchingForPlatform", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (method != null)
            {
                method.Invoke(null, new object[] { BuildTarget.StandaloneWindows64, on });
                method.Invoke(null, new object[] { BuildTarget.StandaloneLinux64, on });
                Log($"static batching {(on ? "on" : "off")} (SetStaticBatchingForPlatform)");
                return;
            }
            var batching = typeof(PlayerSettings).GetMethod("SetBatchingForPlatform", BindingFlags.NonPublic | BindingFlags.Static);
            if (batching != null)
            {
                batching.Invoke(null, new object[] { BuildTarget.StandaloneWindows64, on ? 1 : 0, 0 });
                Log($"static batching {(on ? "on" : "off")} (SetBatchingForPlatform)");
            }
            else Debug.LogWarning("[setup] cannot set static batching from code; turn it off by hand in Player Settings");
        }

        static void Graphics()
        {
            // BatchRendererGroup variants: Keep All, or GPU Resident Drawer has no shader variants in a player.
            var graphics = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
            SetInt(graphics, "m_BrgStripping", 2);
            SetInt(graphics, "m_LightsUseLinearIntensity", 1);
            SetInt(graphics, "m_LightsUseColorTemperature", 1);
            graphics.ApplyModifiedPropertiesWithoutUndo();
        }

        // ------------------------------------------------------------ tiers
        static UniversalRenderPipelineAsset TierAsset(Tier t, bool reset)
        {
            string path = $"{TierDir}/{t.Name}_URP.asset";
            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
            if (asset != null && !reset) { Log($"{t.Name}: keeping {path}"); return asset; }
            if (asset != null)
            {
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.DeleteAsset($"{TierDir}/{t.Name}_URP_Renderer.asset");
            }
            var create = typeof(UniversalRenderPipelineAsset).GetMethod("CreateRendererAsset", BindingFlags.NonPublic | BindingFlags.Static);
            var renderer = (UniversalRendererData)create.Invoke(null, new object[] { path, RendererType.UniversalRenderer, true, "Renderer" });
            asset = UniversalRenderPipelineAsset.Create(renderer);
            AssetDatabase.CreateAsset(asset, path);

            var r = new SerializedObject(renderer);
            SetEnum(r, "m_RenderingMode", "ForwardPlus");
            SetEnum(r, "m_DepthPrimingMode", "Disabled");
            r.ApplyModifiedPropertiesWithoutUndo();
            if (t.Ssao) AddFeature(renderer, "ScreenSpaceAmbientOcclusion", "SSAO", so =>
            {
                SetBool(so, "m_Settings.Downsample", t.SsaoDownsample);
                SetEnum(so, "m_Settings.Source", "DepthNormals");
            });
            // Decal layers: road markings paint only the street ground (RenderLayers.StreetPaint), not feet, trousers or tyres.
            if (t.Decals != null) AddFeature(renderer, "DecalRendererFeature", "Decals", so => { SetEnum(so, "m_Settings.technique", t.Decals); SetBool(so, "m_Settings.decalLayers", true); });

            var a = new SerializedObject(asset);
            SetBool(a, "m_SupportsHDR", true);
            SetFloat(a, "m_RenderScale", t.RenderScale);
            SetEnum(a, "m_UpscalingFilter", t.Upscaler);
            SetEnum(a, "m_MSAA", t.Msaa);
            SetBool(a, "m_RequireDepthTexture", true);
            SetBool(a, "m_RequireOpaqueTexture", t.Name == "HIGH" || t.Name == "MEDIUM");
            SetBool(a, "m_MainLightShadowsSupported", true);
            SetInt(a, "m_MainLightShadowmapResolution", t.MainShadowRes);
            SetFloat(a, "m_ShadowDistance", t.ShadowDistance);
            SetInt(a, "m_ShadowCascadeCount", t.Cascades);
            SetBool(a, "m_SoftShadowsSupported", true);
            SetEnum(a, "m_SoftShadowQuality", t.SoftShadow);
            SetEnum(a, "m_AdditionalLightsRenderingMode", "PerPixel");
            SetBool(a, "m_AdditionalLightShadowsSupported", t.AdditionalShadows);
            SetInt(a, "m_AdditionalLightsShadowmapResolution", t.AdditionalShadowRes);
            SetBool(a, "m_ReflectionProbeBlending", t.ProbeBlending);
            SetBool(a, "m_ReflectionProbeBoxProjection", true);
            SetBool(a, "m_ReflectionProbeAtlas", t.ProbeAtlas);
            SetBool(a, "m_UseSRPBatcher", true);
            SetBool(a, "m_SupportsDynamicBatching", false);
            SetEnum(a, "m_GPUResidentDrawerMode", "InstancedDrawing");
            SetFloat(a, "m_SmallMeshScreenPercentage", t.SmallMeshPercent);
            SetBool(a, "m_GPUResidentDrawerEnableOcclusionCullingInCameras", false); // only after an A/B bench (plan 3)
            SetBool(a, "m_EnableLODCrossFade", true);
            SetEnum(a, "m_LODCrossFadeDitheringType", t.CrossFade);
            SetEnum(a, "m_ColorGradingMode", "HighDynamicRange");
            SetEnum(a, "m_LightProbeSystem", "LegacyLightProbes");
            SetBool(a, "m_SupportsLightLayers", true);
            a.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            EditorUtility.SetDirty(renderer);
            Log($"{t.Name}: created {path} (Forward+, GRD instanced, {t.Upscaler} at {t.RenderScale}, {t.Cascades} cascades to {t.ShadowDistance} m)");
            return asset;
        }

        static void AddFeature(UniversalRendererData renderer, string typeName, string name, Action<SerializedObject> configure)
        {
            var type = typeof(UniversalRendererData).Assembly.GetTypes().FirstOrDefault(x => x.Name == typeName && typeof(ScriptableRendererFeature).IsAssignableFrom(x));
            if (type == null) { Debug.LogWarning($"[setup] no renderer feature {typeName}"); return; }
            var feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(type);
            feature.name = name;
            AssetDatabase.AddObjectToAsset(feature, renderer);
            var so = new SerializedObject(feature);
            configure(so);
            so.ApplyModifiedPropertiesWithoutUndo();
            renderer.rendererFeatures.Add(feature);
            AssetDatabase.SaveAssets();
            var map = new SerializedObject(renderer);
            var list = map.FindProperty("m_RendererFeatureMap");
            list.arraySize = renderer.rendererFeatures.Count;
            for (int i = 0; i < renderer.rendererFeatures.Count; i++)
            {
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(renderer.rendererFeatures[i], out _, out long id);
                list.GetArrayElementAtIndex(i).longValue = id;
            }
            map.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(renderer);
        }

        static VolumeProfile TierProfile(Tier t, bool reset)
        {
            string path = $"{TierDir}/{t.Name}_Volume.asset";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile != null && !reset) return profile;
            if (profile != null) AssetDatabase.DeleteAsset(path);
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);
            var tone = profile.Add<Tonemapping>(true);
            tone.mode.value = TonemappingMode.ACES;
            var bloom = profile.Add<Bloom>(true);
            bloom.intensity.value = 0.6f;
            bloom.threshold.value = 1.0f;
            bloom.filter.Override((BloomFilterMode)Enum.Parse(typeof(BloomFilterMode), t.Bloom));
            bloom.clamp.Override(t.BloomClamp);
            var color = profile.Add<ColorAdjustments>(true);
            color.postExposure.value = 0f;
            foreach (var component in profile.components)
            {
                component.name = component.GetType().Name;
                AssetDatabase.AddObjectToAsset(component, profile);
            }
            EditorUtility.SetDirty(profile);
            Log($"{t.Name}: created {path} (ACES, bloom {t.Bloom})");
            return profile;
        }

        static void QualityLevels(UniversalRenderPipelineAsset[] assets)
        {
            var quality = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var levels = quality.FindProperty("m_QualitySettings");
            levels.arraySize = Tiers.Length;
            for (int i = 0; i < Tiers.Length; i++)
            {
                var t = Tiers[i];
                var level = levels.GetArrayElementAtIndex(i);
                level.FindPropertyRelative("name").stringValue = t.Name;
                level.FindPropertyRelative("customRenderPipeline").objectReferenceValue = assets[i];
                SetRel(level, "vSyncCount", 1);
                SetRel(level, "lodBias", t.LodBias);
                SetRel(level, "maximumLODLevel", 0);
                SetRel(level, "anisotropicTextures", t.Aniso);
                SetRel(level, "antiAliasing", 0);
                SetRel(level, "softParticles", t.Name != "MINIMAL" ? 1 : 0);
                SetRel(level, "realtimeReflectionProbes", t.Name != "MINIMAL" ? 1 : 0);
                SetRel(level, "billboardsFaceCameraPosition", 1);
                SetRel(level, "skinWeights", t.Name == "MINIMAL" ? 2 : 4);
                SetRel(level, "globalTextureMipmapLimit", t.Name == "MINIMAL" ? 1 : 0);
                SetRel(level, "streamingMipmapsActive", 1);
                SetRel(level, "streamingMipmapsMemoryBudget", t.Name == "MINIMAL" ? 1024 : t.Name == "LOW" ? 1536 : t.Name == "MEDIUM" ? 2048 : 3072);
                SetRel(level, "asyncUploadBufferSize", 16);
            }
            int defaultIndex = Array.FindIndex(Tiers, t => t.Name == QualityTiers.Default);
            SetInt(quality, "m_CurrentQuality", defaultIndex);
            var perPlatform = quality.FindProperty("m_PerPlatformDefaultQuality");
            if (perPlatform != null)
            {
                for (int i = 0; i < perPlatform.arraySize; i++)
                {
                    var entry = perPlatform.GetArrayElementAtIndex(i);
                    var value = entry.FindPropertyRelative("second");
                    if (value != null) value.intValue = defaultIndex;
                }
            }
            quality.ApplyModifiedPropertiesWithoutUndo();
            QualitySettings.SetQualityLevel(defaultIndex, false);
            Log($"quality levels {string.Join(", ", QualitySettings.names)}; default {QualityTiers.Default}");
        }

        // ------------------------------------------------------------ test scene
        static void TestScene(VolumeProfile[] profiles)
        {
            Directory.CreateDirectory(ArtDir);
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Material Mat(string name, Color color, float smooth)
            {
                string path = $"{ArtDir}/{name}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null) { m = new Material(lit); AssetDatabase.CreateAsset(m, path); }
                m.shader = lit;
                m.SetColor("_BaseColor", color);
                m.SetFloat("_Smoothness", smooth);
                m.enableInstancing = true;
                EditorUtility.SetDirty(m);
                return m;
            }
            var ground = Mat("Ground", new Color(0.32f, 0.33f, 0.34f), 0.2f);
            var cubeMats = new[] { Mat("CubeWarm", new Color(0.78f, 0.45f, 0.28f), 0.4f), Mat("CubeCool", new Color(0.3f, 0.5f, 0.75f), 0.6f), Mat("CubeLight", new Color(0.85f, 0.85f, 0.8f), 0.3f) };

            string skyPath = $"{ArtDir}/Sky.mat";
            var sky = AssetDatabase.LoadAssetAtPath<Material>(skyPath);
            if (sky == null) { sky = new Material(Shader.Find("Skybox/Procedural")); AssetDatabase.CreateAsset(sky, skyPath); }
            sky.SetFloat("_SunSize", 0.04f);
            sky.SetFloat("_AtmosphereThickness", 1.0f);
            sky.SetFloat("_Exposure", 1.3f);
            EditorUtility.SetDirty(sky);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var sun = new GameObject("Sun");
            var light = sun.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 2.0f;
            light.useColorTemperature = true;
            light.colorTemperature = 5600f;
            light.shadows = LightShadows.Soft;
            light.lightmapBakeType = LightmapBakeType.Realtime;
            sun.transform.rotation = Quaternion.Euler(38f, -35f, 0f);
            light.GetUniversalAdditionalLightData();

            RenderSettings.skybox = sky;
            RenderSettings.sun = light;
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 150f;
            RenderSettings.fogEndDistance = 1500f;
            RenderSettings.fogColor = new Color(0.62f, 0.7f, 0.8f);
            Lightmapping.bakedGI = false;
            Lightmapping.realtimeGI = false;

            var plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
            plane.name = "Ground";
            plane.transform.localScale = new Vector3(40f, 1f, 40f); // 400 m x 400 m
            plane.GetComponent<Renderer>().sharedMaterial = ground;

            var blocks = new GameObject("Blocks").transform;
            var rng = new System.Random(1234);
            for (int x = -3; x <= 3; x++)
            {
                for (int z = -3; z <= 3; z++)
                {
                    if ((x + z) % 2 != 0) continue;
                    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cube.name = $"Block_{x}_{z}";
                    float h = 6f + (float)rng.NextDouble() * 40f; // building-ish heights in metres
                    float w = 10f + (float)rng.NextDouble() * 8f;
                    cube.transform.SetParent(blocks);
                    cube.transform.localPosition = new Vector3(x * 28f, h / 2f, z * 28f);
                    cube.transform.localScale = new Vector3(w, h, w);
                    cube.GetComponent<Renderer>().sharedMaterial = cubeMats[rng.Next(cubeMats.Length)];
                }
            }

            var cam = new GameObject("Main Camera");
            cam.tag = "MainCamera";
            var camera = cam.AddComponent<Camera>();
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 3000f;
            camera.fieldOfView = 60f;
            cam.transform.position = new Vector3(-95f, 22f, -110f);
            cam.transform.LookAt(new Vector3(0f, 8f, 0f));
            var camData = camera.GetUniversalAdditionalCameraData();
            camData.renderPostProcessing = true;
            cam.AddComponent<AudioListener>();

            var volumeGo = new GameObject("Global Volume");
            var volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 0;
            volume.sharedProfile = profiles[Array.FindIndex(Tiers, t => t.Name == QualityTiers.Default)];
            var tierVolume = volumeGo.AddComponent<TierVolume>();
            tierVolume.profiles = profiles;

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            Log($"scene {ScenePath} saved and set as the only build scene");
        }

        // ------------------------------------------------------------ SerializedObject helpers (warn on a missing field)
        static SerializedProperty Find(SerializedObject so, string path)
        {
            var p = so.FindProperty(path);
            if (p == null) Debug.LogWarning($"[setup] {so.targetObject.GetType().Name} has no serialized field {path}");
            return p;
        }
        static void SetInt(SerializedObject so, string path, int v) { var p = Find(so, path); if (p != null) p.intValue = v; }
        static void SetFloat(SerializedObject so, string path, float v)
        {
            var p = Find(so, path);
            if (p == null) return;
            if (p.propertyType == SerializedPropertyType.Integer) p.intValue = (int)v; else p.floatValue = v;
        }
        static void SetBool(SerializedObject so, string path, bool v) { var p = Find(so, path); if (p != null) p.boolValue = v; }
        static void SetEnum(SerializedObject so, string path, string name)
        {
            var p = Find(so, path);
            if (p == null) return;
            int index = Array.IndexOf(p.enumNames, name);
            if (index < 0) { Debug.LogWarning($"[setup] {path} has no value {name} (has {string.Join(", ", p.enumNames)})"); return; }
            p.enumValueIndex = index;
        }
        static void SetRel(SerializedProperty parent, string name, float v)
        {
            var p = parent.FindPropertyRelative(name);
            if (p == null) { Debug.LogWarning($"[setup] quality level has no field {name}"); return; }
            if (p.propertyType == SerializedPropertyType.Float) p.floatValue = v;
            else if (p.propertyType == SerializedPropertyType.Boolean) p.boolValue = v != 0;
            else p.intValue = (int)v;
        }
    }
}
