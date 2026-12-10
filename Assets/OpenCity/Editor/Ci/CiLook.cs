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
        public const string LookSkyPath = "Assets/OpenCity/Look/Settings/Sky.mat";

        // The browser's noon light in Unity units (see LookEnvironment). Hour 12 by default (?hour=).
        public const float BrowserSun = LookEnvironment.BrowserSun, BrowserSky = LookEnvironment.BrowserSky;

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
        public static Vector3 BrowserSunDirection(float hour) => LookEnvironment.BrowserSunDirection(hour);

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
            sun.lightmapBakeType = LightmapBakeType.Realtime;
            LookEnvironment.Apply(sun, sky, hour);
            sun.GetUniversalAdditionalLightData();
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
