using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace OpenCity.EditorTools
{
    /// <summary>
    /// Batchmode entry points for tools/unity-run.mjs. Arguments for a method come after "--" on the Unity command line.
    ///   -executeMethod OpenCity.EditorTools.Ci.BuildWindows -- --out Builds/win64 [--dev [--deep]] [--mono]   (IL2CPP unless --mono)
    ///   -executeMethod OpenCity.EditorTools.Ci.ProfileReport -- --in DIR --out FILE.json [--slow MS] (CiProfile.cs)
    ///   -executeMethod OpenCity.EditorTools.Ci.SetupProject     (re-applies ProjectSetup; idempotent)
    ///   -executeMethod OpenCity.EditorTools.Ci.Info -- --out test-results/info.json
    ///   -executeMethod OpenCity.EditorTools.Ci.ImportCity -- [--force] [--district downtown] [--ring 1] [--out test-results/city-import.json]
    ///   -executeMethod OpenCity.EditorTools.Ci.BuildPlayerAssets   (player materials, Animator controller, prefab; copies
    ///                 Assets/OpenCity/Characters/ to test-results/player-assets/ for the lane to commit)
    ///   (BuildWindows imports the city first when the generated scenes are stale and adds them after the Build Settings scenes)
    /// Every method exits the editor itself: 0 on success, 1 on failure. Feature lanes add their methods in partial files
    /// (CiLook.cs).
    /// </summary>
    public static partial class Ci
    {
        public const string ExeName = "OpenCity.exe";

        public static Dictionary<string, string> Args()
        {
            var argv = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(argv, "--");
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (at < 0) return result;
            for (int i = at + 1; i < argv.Length; i++)
            {
                string word = argv[i];
                if (!word.StartsWith("--", StringComparison.Ordinal)) continue;
                string name = word.Substring(2);
                int eq = name.IndexOf('=');
                if (eq >= 0) { result[name.Substring(0, eq)] = name.Substring(eq + 1); continue; }
                if (i + 1 < argv.Length && !argv[i + 1].StartsWith("--", StringComparison.Ordinal)) result[name] = argv[++i];
                else result[name] = "true";
            }
            return result;
        }

        static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

        static string Abs(string path) => Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(ProjectRoot, path));

        static void Exit(int code)
        {
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        /// <summary>MSVC C++ build tools present (needed by IL2CPP on Windows)? Uses vswhere, like Unity itself.</summary>
        public static bool HasMsvc(out string where)
        {
            where = null;
            string vswhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");
            if (!File.Exists(vswhere)) return false;
            try
            {
                var psi = new ProcessStartInfo(vswhere, "-latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath")
                { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                using var p = Process.Start(psi);
                string output = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(30_000);
                where = output.Split('\n').FirstOrDefault()?.Trim();
                return !string.IsNullOrEmpty(where);
            }
            catch { return false; }
        }

        public static void BuildPlayerAssets()
        {
            Debug.Log("[ci] start BuildPlayerAssets");
            try { Debug.Log("[ci] BuildPlayerAssets: " + Characters.PlayerAssetBuilder.Build(export: true)); Exit(0); }
            catch (Exception e) { Debug.LogError($"[ci] BuildPlayerAssets failed: {e}"); Exit(1); }
        }

        public static void BuildCrowdCasts()
        {
            Debug.Log("[ci] start BuildCrowdCasts");
            try { Debug.Log("[ci] BuildCrowdCasts: " + Characters.CrowdCastBuilder.Build(export: true)); Exit(0); }
            catch (Exception e) { Debug.LogError($"[ci] BuildCrowdCasts failed: {e}"); Exit(1); }
        }

        public static void SetupProject()
        {
            Debug.Log("[ci] start SetupProject");
            try { ProjectSetup.Run(); Exit(0); }
            catch (Exception e) { Debug.LogError($"[ci] SetupProject failed: {e}"); Exit(1); }
        }

        public static void BuildWindows()
        {
            Debug.Log("[ci] start BuildWindows");
            int code = 1;
            try { code = DoBuildWindows(); }
            catch (Exception e) { Debug.LogError($"[ci] BuildWindows failed: {e}"); code = 1; }
            Exit(code);
        }

        /// <summary>Builds the Windows player from the enabled Build Settings scenes, or from <paramref name="scenesOverride"/>.</summary>
        static int DoBuildWindows(string[] scenesOverride = null)
        {
            var args = Args();
            string outDir = Abs(args.TryGetValue("out", out var o) ? o : "Builds/win64");
            bool dev = args.ContainsKey("dev");
            bool msvc = HasMsvc(out string msvcPath);
            // Release builds are always IL2CPP (SLICE_PLAN U0 (6)); only an explicit --mono gives a Mono player. Without the
            // MSVC C++ build tools the build fails instead of quietly falling back to Mono.
            ScriptingImplementation backend = args.ContainsKey("mono") ? ScriptingImplementation.Mono2x : ScriptingImplementation.IL2CPP;
            if (backend == ScriptingImplementation.IL2CPP && !msvc)
            {
                Debug.LogError("[ci] IL2CPP needs the MSVC C++ build tools (Microsoft.VisualStudio.Component.VC.Tools.x86.x64), which vswhere does not find; pass --mono for a Mono player");
                return 1;
            }
            Debug.Log($"[ci] BuildWindows: out {outDir}, {(dev ? "development" : "release")}, {backend}{(msvc ? $" (MSVC at {msvcPath})" : " (no MSVC found: Mono)")}");

            var standalone = NamedBuildTarget.Standalone;
            var previous = PlayerSettings.GetScriptingBackend(standalone);
            PlayerSettings.SetScriptingBackend(standalone, backend);
            WriteBuildInfo(dev, backend);
            CopyCityGraph();

            var scenes = scenesOverride ?? EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length == 0) { Debug.LogError("[ci] no enabled scenes in Build Settings"); return 1; }
            // The imported city (Generated/, gitignored) goes in by path after the Build Settings scenes, so Build Settings
            // itself never lists generated content (SLICE_PLAN 3, Streaming: Build Settings scenes, chosen by measurement).
            // A build with its own scene list (BuildLook) takes no city.
            if (scenesOverride == null && !args.ContainsKey("no-city"))
            {
                var city = CityImport.CityImporter.EnsureImported();
                Debug.Log($"[ci] {city}");
                Debug.Log($"[ci] {Crowd.CrowdStreetBuilder.Ensure()}");
                Debug.Log($"[ci] {Characters.CrowdCastBuilder.Ensure()}");
                Debug.Log($"[ci] {Crowd.CrowdRigBuilder.Ensure()}");
                scenes = scenes.Concat(CityImport.CityImporter.BuildScenes()).ToArray();
                Debug.Log($"[ci] {scenes.Length} scenes in the build");
            }
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
            Directory.CreateDirectory(outDir);
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = Path.Combine(outDir, ExeName),
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                // --deep (with --dev): deep profiling support, switched on at launch with -deepprofiling.
                options = (dev ? BuildOptions.Development : BuildOptions.None) | (dev && args.ContainsKey("deep") ? BuildOptions.EnableDeepProfilingSupport : BuildOptions.None)
                    | BuildOptions.StrictMode,
            };
            var watch = Stopwatch.StartNew();
            BuildReport report = BuildPipeline.BuildPlayer(options);
            watch.Stop();
            if (previous != backend) PlayerSettings.SetScriptingBackend(standalone, previous);

            var summary = report.summary;
            long folderBytes = Directory.Exists(outDir) ? new DirectoryInfo(outDir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
            Debug.Log($"[ci] build {summary.result}: {summary.totalErrors} errors, {summary.totalWarnings} warnings, "
                + $"report size {summary.totalSize} bytes, folder {folderBytes / 1048576.0:F1} MB, {watch.Elapsed.TotalSeconds:F0} s");
            var record = new BuildRecord
            {
                result = summary.result.ToString(),
                backend = backend.ToString(),
                development = dev,
                outputPath = summary.outputPath,
                reportTotalSizeBytes = (long)summary.totalSize,
                folderBytes = folderBytes,
                seconds = Math.Round(watch.Elapsed.TotalSeconds, 1),
                errors = summary.totalErrors,
                warnings = summary.totalWarnings,
                unity = Application.unityVersion,
                commit = GitHead(),
            };
            string recordPath = args.TryGetValue("record", out var r) ? Abs(r) : Path.Combine(outDir, "build-record.json");
            Directory.CreateDirectory(Path.GetDirectoryName(recordPath));
            File.WriteAllText(recordPath, JsonUtility.ToJson(record, true));
            return summary.result == BuildResult.Succeeded ? 0 : 1;
        }

        [Serializable]
        class BuildRecord
        {
            public string result, backend, outputPath, unity, commit;
            public bool development;
            public long reportTotalSizeBytes, folderBytes;
            public double seconds;
            public int errors, warnings;
        }

        static string GitHead()
        {
            try
            {
                var psi = new ProcessStartInfo("git", $"-C \"{ProjectRoot}\" rev-parse HEAD") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                using var p = Process.Start(psi);
                string sha = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(10_000);
                return sha;
            }
            catch { return null; }
        }

        /// <summary>StreamingAssets/build-info.json: the smoke harness copies it into results.json.</summary>
        static void WriteBuildInfo(bool dev, ScriptingImplementation backend)
        {
            string dir = Path.Combine(Application.dataPath, "StreamingAssets");
            Directory.CreateDirectory(dir);
            var info = new BuildInfo { commit = GitHead(), built = DateTime.UtcNow.ToString("o"), development = dev, backend = backend.ToString(), unity = Application.unityVersion };
            File.WriteAllText(Path.Combine(dir, "build-info.json"), JsonUtility.ToJson(info));
            AssetDatabase.Refresh();
        }

        /// <summary>StreamingAssets/Generated/city-graph.json: the export's lane graph, which OpenCity.Traffic reads at run time (lane U6).</summary>
        static void CopyCityGraph()
        {
            string source = Path.Combine(ProjectRoot, "Assets", "OpenCity", "Imported", "CityExport~", "graph.json");
            if (!File.Exists(source)) return;
            string dir = Path.Combine(Application.dataPath, "StreamingAssets", "Generated");
            Directory.CreateDirectory(dir);
            File.Copy(source, Path.Combine(dir, "city-graph.json"), true);
            AssetDatabase.Refresh();
        }

        [Serializable]
        class BuildInfo { public string commit, built, backend, unity; public bool development; }

        /// <summary>Builds the pinned city export into Generated/ (skipped when the import stamp matches, unless --force).</summary>
        public static void ImportCity()
        {
            Debug.Log("[ci] start ImportCity");
            try
            {
                var args = Args();
                var options = new CityImport.CityImporter.Options { Force = args.ContainsKey("force") };
                if (args.TryGetValue("district", out var d)) options.District = d;
                if (args.TryGetValue("ring", out var ring)) options.ContextRing = int.Parse(ring);
                var result = CityImport.CityImporter.EnsureImported(options);
                string outPath = Abs(args.TryGetValue("out", out var o) ? o : "test-results/city-import.json");
                Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                File.WriteAllText(outPath, JsonUtility.ToJson(new ImportRecord
                {
                    skipped = result.Skipped, exportSha256 = result.ExportSha256, importerVersion = CityImport.CityImporter.Version,
                    tiles = result.Tiles, contextTiles = result.ContextTiles, boxes = result.Boxes, vertices = result.Vertices,
                    triangles = result.Triangles, seconds = Math.Round(result.Seconds, 1),
                }, true));
                Debug.Log($"[ci] {result}");
                Exit(0);
            }
            catch (Exception e) { Debug.LogError($"[ci] ImportCity failed: {e}"); Exit(1); }
        }

        [Serializable]
        class ImportRecord
        {
            public bool skipped;
            public string exportSha256;
            public int importerVersion, tiles, contextTiles, boxes, vertices, triangles;
            public double seconds;
        }

        /// <summary>Writes editor and project facts (versions, tiers, settings) for a lane to check.</summary>
        public static void Info()
        {
            Debug.Log("[ci] start Info");
            try
            {
                var args = Args();
                string outPath = Abs(args.TryGetValue("out", out var o) ? o : "test-results/editor-info.json");
                Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                var info = new EditorInfo
                {
                    unity = Application.unityVersion,
                    qualityLevels = QualitySettings.names,
                    defaultQuality = QualitySettings.names[QualitySettings.GetQualityLevel()],
                    serialization = EditorSettings.serializationMode.ToString(),
                    versionControl = VersionControlSettings.mode,
                    enterPlayModeOptions = EditorSettings.enterPlayModeOptions.ToString(),
                    scriptingBackend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone).ToString(),
                    msvc = HasMsvc(out _),
                    scenes = EditorBuildSettings.scenes.Select(s => s.path).ToArray(),
                };
                File.WriteAllText(outPath, JsonUtility.ToJson(info, true));
                Debug.Log($"[ci] info written to {outPath}");
                Exit(0);
            }
            catch (Exception e) { Debug.LogError($"[ci] Info failed: {e}"); Exit(1); }
        }

        [Serializable]
        class EditorInfo
        {
            public string unity, defaultQuality, serialization, versionControl, enterPlayModeOptions, scriptingBackend;
            public string[] qualityLevels, scenes;
            public bool msvc;
        }
    }
}
