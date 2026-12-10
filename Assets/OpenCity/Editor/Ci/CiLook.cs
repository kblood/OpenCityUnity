using System;
using System.IO;
using System.Linq;
using OpenCity.Look;
using OpenCity.Tiers;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;

namespace OpenCity.EditorTools
{
    /// <summary>
    /// Lane U2 entry points (unity-run allow-list: OpenCity.EditorTools.Ci.*):
    ///   -executeMethod OpenCity.EditorTools.Ci.LookScene                 writes Assets/OpenCity/Scenes/LookStub.unity
    ///   -executeMethod OpenCity.EditorTools.Ci.BuildLook -- --out Builds/look [--mono] [--dev]
    ///                                                                    the scene, then a player with it as the only scene
    /// The scene is written in the slot and copied to test-results/look/copyback/ (same repo paths) for the lane to commit;
    /// the build list in ProjectSettings is left alone (the build passes its scenes explicitly).
    /// </summary>
    public static partial class Ci
    {
        public const string LookScenePath = "Assets/OpenCity/Scenes/LookStub.unity";
        const string LookSkyPath = "Assets/OpenCity/Look/Settings/Sky.mat";

        // The browser's noon light (src/game/time-weather.js, extensions/sky 'realistic' preset) in Unity units: three's
        // diffuse is albedo / pi * E, Unity's albedo * E, so intensities are divided by pi. Hour 12 by default (?hour=).
        public const float BrowserSun = 3.8f, BrowserSky = 1.0f;

        public static void LookScene()
        {
            Debug.Log("[ci] start LookScene");
            try { WriteLookScene(); Exit(0); }
            catch (Exception e) { Debug.LogError($"[ci] LookScene failed: {e}"); Exit(1); }
        }

        public static void BuildLook()
        {
            Debug.Log("[ci] start BuildLook");
            int code = 1;
            try
            {
                WriteLookScene();
                code = DoBuildWindows(new[] { LookScenePath });
            }
            catch (Exception e) { Debug.LogError($"[ci] BuildLook failed: {e}"); code = 1; }
            Exit(code);
        }

        /// <summary>The browser's sun direction (towards the sun, browser frame) at an hour of the day.</summary>
        public static Vector3 BrowserSunDirection(float hour)
        {
            float angle = (hour - 6f) / 24f * Mathf.PI * 2f;
            return new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), -0.39f).normalized;
        }

        static void WriteLookScene()
        {
            var args = Args();
            float hour = args.TryGetValue("hour", out var h) && float.TryParse(h, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float hv) ? hv : 12f;
            var sky = AssetDatabase.LoadAssetAtPath<Material>(LookSkyPath);
            if (sky == null) throw new FileNotFoundException("look sky material missing", LookSkyPath);
            var profiles = QualityTiers.Names.Select(n => AssetDatabase.LoadAssetAtPath<VolumeProfile>($"{ProjectSetup.TierDir}/{n}_Volume.asset")).ToArray();
            if (profiles.Any(p => p == null)) throw new FileNotFoundException("a tier Volume profile is missing; run Ci.SetupProject");

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var sunGo = new GameObject("Sun");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.useColorTemperature = false;
            sun.color = new Color(1f, 0.941f, 0.839f); // #fff0d6
            sun.intensity = BrowserSun / Mathf.PI;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 1f;
            sun.lightmapBakeType = LightmapBakeType.Realtime;
            Vector3 toSun = KitMesh.Mirror(BrowserSunDirection(hour));
            sunGo.transform.rotation = Quaternion.LookRotation(-toSun, Vector3.up);
            sun.GetUniversalAdditionalLightData();

            RenderSettings.skybox = sky;
            RenderSettings.sun = sun;
            // The browser's skylight (hemisphere plus environment, 'realistic' sky 1.0): an up-facing white surface gets
            // sky / pi of the sky colour, a down-facing one the ground's bounce. Colours are given in gamma, as the
            // Lighting window takes them.
            float k = BrowserSky / Mathf.PI;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = (new Color(0.56f, 0.72f, 0.94f) * k).gamma;
            RenderSettings.ambientEquatorColor = (new Color(0.52f, 0.56f, 0.6f) * k).gamma;
            RenderSettings.ambientGroundColor = (new Color(0.27f, 0.22f, 0.16f) * k).gamma;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 1f;
            // Aerial haze like the browser's far field on a clear day (1 - exp(-d / 5200 m)), paler than the sky.
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogDensity = 1f / 5200f;
            RenderSettings.fogColor = new Color(0.74f, 0.83f, 0.89f);
            Lightmapping.bakedGI = false;
            Lightmapping.realtimeGI = false;

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.11f;
            cam.farClipPlane = 6000f;
            cam.fieldOfView = LookRoute.Fov;
            var camData = cam.GetUniversalAdditionalCameraData();
            camData.renderPostProcessing = true;
            camData.renderShadows = true;
            camGo.AddComponent<AudioListener>();
            // A first view down the downtown street (the look route moves the camera to each anchor).
            camGo.transform.SetPositionAndRotation(new Vector3(-295.6f, 1.95f, 272.9f), Quaternion.Euler(4f, 0f, 0f));

            var volumeGo = new GameObject("Global Volume");
            var volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profiles[Array.IndexOf(QualityTiers.Names, QualityTiers.Default)];
            volumeGo.AddComponent<TierVolume>().profiles = profiles;

            var city = new GameObject("LookCity").AddComponent<LookCity>();
            city.BuildOnStart = true;

            Directory.CreateDirectory(Path.GetDirectoryName(LookScenePath));
            if (!EditorSceneManager.SaveScene(scene, LookScenePath)) throw new IOException($"could not save {LookScenePath}");
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            CopyBack(LookScenePath, LookScenePath + ".meta");
            Debug.Log($"[ci] look scene {LookScenePath} written (sun at hour {hour}, {sun.intensity:F2})");
        }

        /// <summary>Copies files the lane commits from the slot to test-results/look/copyback/ (unity-run copies test-results back).</summary>
        static void CopyBack(params string[] repoPaths)
        {
            foreach (var p in repoPaths)
            {
                string from = Abs(p), to = Abs(Path.Combine("test-results", "look", "copyback", p));
                if (!File.Exists(from)) { Debug.LogWarning($"[ci] copy-back: {p} missing"); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(from, to, true);
            }
        }
    }
}
