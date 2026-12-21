using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Rendering.Universal.ShaderGUI;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace OpenCity.EditorTools
{
    /// <summary>
    /// The U8 assets only the editor can write (a lane that never opens Unity cannot hand-write their YAML): the five transparent
    /// URP Unlit materials of the mission markers (gold, teal, corona, and the target and enemy pointers), and the HUD's PanelSettings with the default runtime theme. Existing assets are
    /// kept. <c>Ci.BuildMissionAssets</c> runs it and copies what it made, with the .meta files, to test-results/mission-assets/ for
    /// the lane to commit (the same route as BuildPlayerAssets).
    /// </summary>
    public static class MissionAssetBuilder
    {
        public const string MaterialFolder = "Assets/OpenCity/Missions/Resources/OpenCityMissions/Materials";
        public const string PanelPath = "Assets/OpenCity/Hud/Resources/OpenCityHudPanel.asset";

        public static string Build()
        {
            var log = new StringBuilder();
            Directory.CreateDirectory(MaterialFolder);
            Directory.CreateDirectory(Path.GetDirectoryName(PanelPath));
            var unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? throw new Exception("URP Unlit shader not found");
            Marker("MarkerGold", new Color32(0xf0, 0xc8, 0x79, 255), 0.8f, unlit, log);
            Marker("MarkerTeal", new Color32(0x55, 0xdf, 0xcd, 255), 0.8f, unlit, log);
            Marker("MarkerCorona", new Color32(0xf0, 0xc8, 0x79, 255), 0.14f, unlit, log);
            // the pointer over a mission's target person or car (yellow) and over its rival (red): MissionMarkers.ApplyTarget
            Marker("MarkerTarget", new Color32(0xfa, 0xe0, 0x8a, 255), 0.85f, unlit, log);
            Marker("MarkerEnemy", new Color32(0xfc, 0x69, 0x72, 255), 0.85f, unlit, log);
            Panel(log);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Export(log);
            return log.ToString();
        }

        static void Marker(string name, Color color, float alpha, Shader shader, StringBuilder log)
        {
            string path = $"{MaterialFolder}/{name}.mat";
            if (AssetDatabase.LoadAssetAtPath<Material>(path) != null) { log.AppendLine($"kept {path}"); return; }
            var m = new Material(shader) { name = name };
            color.a = alpha;
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Surface", 1f);       // transparent
            m.SetFloat("_Blend", 0f);          // alpha
            m.SetFloat("_Cull", 0f);           // both sides
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)RenderQueue.Transparent;
            BaseShaderGUI.SetMaterialKeywords(m);
            AssetDatabase.CreateAsset(m, path);
            log.AppendLine($"created {path}");
        }

        static void Panel(StringBuilder log)
        {
            if (AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath) != null) { log.AppendLine($"kept {PanelPath}"); return; }
            const string theme = "Assets/OpenCity/Hud/Resources/OpenCityHudTheme.tss";
            if (!File.Exists(theme)) { File.WriteAllText(theme, "@import url(\"unity-theme://default\");\n"); AssetDatabase.ImportAsset(theme); }
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.name = "OpenCityHudPanel";
            settings.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(theme);
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1920, 1080);
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 0.5f;
            settings.clearColor = false;
            AssetDatabase.CreateAsset(settings, PanelPath);
            log.AppendLine($"created {PanelPath} (theme {theme})");
        }

        static void Export(StringBuilder log)
        {
            string dest = Path.GetFullPath("test-results/mission-assets");
            if (Directory.Exists(dest)) Directory.Delete(dest, true);
            int n = 0;
            foreach (var root in new[] { MaterialFolder, PanelPath, "Assets/OpenCity/Hud/Resources/OpenCityHudTheme.tss" })
            {
                var files = Directory.Exists(root) ? Directory.GetFiles(root, "*", SearchOption.AllDirectories) : new[] { root, root + ".meta" };
                foreach (var file in files)
                {
                    string rel = file.Replace('\\', '/');
                    string cwd = Path.GetFullPath(".").Replace('\\', '/');
                    if (rel.StartsWith(cwd)) rel = rel.Substring(cwd.Length).TrimStart('/');
                    string to = Path.Combine(dest, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    File.Copy(file, to, true);
                    n++;
                }
            }
            File.WriteAllText(Path.Combine(dest, "build-log.txt"), log.ToString());
            log.AppendLine($"exported {n} files to {dest}");
        }
    }

    public static partial class Ci
    {
        public static void BuildMissionAssets()
        {
            Debug.Log("[ci] start BuildMissionAssets");
            try { Debug.Log("[ci] BuildMissionAssets: " + MissionAssetBuilder.Build()); Exit(0); }
            catch (Exception e) { Debug.LogError($"[ci] BuildMissionAssets failed: {e}"); Exit(1); }
        }
    }
}
