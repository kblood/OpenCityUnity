using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using OpenCity.Tiers;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Smoke
{
    /// <summary>
    /// Player smoke harness (docs/SLICE_PLAN.md 4.3). Off unless the command line has --smoke:
    ///   OpenCity.exe -screen-fullscreen 0 -screen-width 2560 -screen-height 1440 -force-d3d12 -logFile out/player.log
    ///     -- --smoke --tier=HIGH --warmup 300 --frames 1200 --out out --shot high
    /// It switches to the tier, warms up, records FrameTimingManager (CPU main, render thread, GPU) and ProfilerRecorder
    /// counters for N frames, writes out/results.json and out/NAME.png, then quits: 0 = pass, 2 = bad arguments,
    /// 3 = black screenshot, 4 = too few frames measured, 5 = timeout, 1 = exception.
    /// Never run with -batchmode: nothing renders there.
    /// </summary>
    public sealed class SmokeHarness : MonoBehaviour
    {
        static SmokeHarness instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => instance = null; // Enter Play Mode runs without a domain reload

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (instance != null) return;
            var args = SmokeArgs.Parse(Environment.GetCommandLineArgs());
            if (!args.Enabled) return;
            var go = new GameObject("[SmokeHarness]");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<SmokeHarness>();
            instance.args = args;
        }

        SmokeArgs args;
        string outDir;
        readonly List<double> cpuFrame = new List<double>();
        readonly List<double> cpuMain = new List<double>();
        readonly List<double> cpuRender = new List<double>();
        readonly List<double> gpu = new List<double>();
        readonly List<double> delta = new List<double>();
        readonly Dictionary<string, Counter> counters = new Dictionary<string, Counter>();
        readonly FrameTiming[] timing = new FrameTiming[1];
        ulong lastTimingStamp;
        float startedAt;
        bool finished;

        sealed class Counter
        {
            public string Name, Unit;
            public ProfilerRecorder Recorder;
            public readonly List<double> Values = new List<double>();
        }

        void Start() => StartCoroutine(Run());

        void Update()
        {
            if (!finished && Time.realtimeSinceStartup - startedAt > args.TimeoutSeconds)
            {
                Finish(5, $"timeout after {args.TimeoutSeconds} s");
            }
        }

        IEnumerator Run()
        {
            startedAt = Time.realtimeSinceStartup;
            Log($"start: route {args.Route}, tier {args.Tier ?? "(project default)"}, warmup {args.Warmup}, frames {args.Frames}");
            outDir = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, args.Out));
            try { Directory.CreateDirectory(outDir); }
            catch (Exception e) { Finish(2, $"cannot create --out {outDir}: {e.Message}"); yield break; }
            if (args.Problems.Count > 0) { Finish(2, string.Join("; ", args.Problems)); yield break; }
            if (args.Tier != null && !QualityTiers.Apply(args.Tier))
            {
                Finish(2, $"no quality level named {args.Tier} (have {string.Join(", ", QualitySettings.names)})");
                yield break;
            }
            QualitySettings.vSyncCount = args.VSync ? 1 : 0;
            Application.targetFrameRate = args.VSync ? -1 : 1000;

            for (int i = 0; i < args.Warmup; i++) { FrameTimingManager.CaptureFrameTimings(); yield return null; }

            StartCounters();
            Log($"measuring {args.Frames} frames at {Screen.width}x{Screen.height} on {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), tier {QualityTiers.Current}");
            lastTimingStamp = 0;
            int measured = 0;
            while (measured < args.Frames)
            {
                yield return null;
                if (finished) yield break;
                measured++;
                delta.Add(Time.unscaledDeltaTime * 1000.0);
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].frameStartTimestamp != lastTimingStamp)
                {
                    lastTimingStamp = timing[0].frameStartTimestamp;
                    cpuFrame.Add(timing[0].cpuFrameTime);
                    cpuMain.Add(timing[0].cpuMainThreadFrameTime);
                    cpuRender.Add(timing[0].cpuRenderThreadFrameTime);
                    gpu.Add(timing[0].gpuFrameTime);
                }
                foreach (var counter in counters.Values) if (counter.Recorder.Valid) counter.Values.Add(counter.Recorder.LastValue);
            }

            yield return new WaitForEndOfFrame();
            Texture2D shot = null;
            ShotInfo info;
            try
            {
                shot = ScreenCapture.CaptureScreenshotAsTexture();
                info = Inspect(shot);
                File.WriteAllBytes(Path.Combine(outDir, args.Shot + ".png"), shot.EncodeToPNG());
            }
            catch (Exception e) { Finish(1, $"screenshot failed: {e}"); yield break; }
            finally { if (shot != null) Destroy(shot); }

            int code = 0;
            string problem = null;
            if (info.NonBlackFraction < 0.05) { code = 3; problem = $"screenshot is black ({info.NonBlackFraction:P1} of pixels lit)"; }
            else if (delta.Count < Math.Min(args.Frames, 1000)) { code = 4; problem = $"only {delta.Count} frames measured"; }
            WriteResults(info, code, problem);
            Finish(code, problem);
        }

        void StartCounters()
        {
            void Add(ProfilerCategory category, string name, string unit)
            {
                var counter = new Counter { Name = name, Unit = unit, Recorder = ProfilerRecorder.StartNew(category, name) };
                counters[name] = counter;
            }
            Add(ProfilerCategory.Memory, "System Used Memory", "bytes");
            Add(ProfilerCategory.Memory, "Total Used Memory", "bytes");
            Add(ProfilerCategory.Memory, "GC Reserved Memory", "bytes");
            Add(ProfilerCategory.Memory, "Gfx Used Memory", "bytes");
            Add(ProfilerCategory.Render, "Draw Calls Count", "count");
            Add(ProfilerCategory.Render, "Batches Count", "count");
            Add(ProfilerCategory.Render, "SetPass Calls Count", "count");
            Add(ProfilerCategory.Render, "Triangles Count", "count");
            Add(ProfilerCategory.Render, "Vertices Count", "count");
        }

        struct ShotInfo { public int Width, Height; public double MeanLuma, NonBlackFraction; }

        static ShotInfo Inspect(Texture2D tex)
        {
            Color32[] pixels = tex.GetPixels32();
            double sum = 0;
            long lit = 0;
            int step = Math.Max(1, pixels.Length / 200_000);
            long n = 0;
            for (int i = 0; i < pixels.Length; i += step)
            {
                var p = pixels[i];
                double luma = 0.2126 * p.r + 0.7152 * p.g + 0.0722 * p.b;
                sum += luma;
                if (luma > 8) lit++;
                n++;
            }
            return new ShotInfo { Width = tex.width, Height = tex.height, MeanLuma = n > 0 ? sum / n : 0, NonBlackFraction = n > 0 ? (double)lit / n : 0 };
        }

        void WriteResults(ShotInfo shot, int code, string problem)
        {
            var j = new Json();
            j.Begin();
            j.Prop("schema", "opencity-unity-smoke/1");
            j.Prop("ok", code == 0);
            j.Prop("exitCode", code);
            j.Prop("problem", problem);
            j.Prop("route", args.Route);
            j.Prop("tier", QualityTiers.Current);
            j.Prop("renderPipeline", GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.name : null);
            j.Prop("warmupFrames", args.Warmup);
            j.Prop("frames", delta.Count);
            j.Prop("timedFrames", gpu.Count);
            j.Prop("vsync", args.VSync);
            j.Prop("frameTimingStats", FrameTimingManager.IsFeatureEnabled());
            j.Key("screen"); j.Begin(); j.Prop("width", Screen.width); j.Prop("height", Screen.height); j.Prop("fullScreenMode", Screen.fullScreenMode.ToString()); j.End();
            j.Key("device"); j.Begin();
            j.Prop("gpu", SystemInfo.graphicsDeviceName);
            j.Prop("api", SystemInfo.graphicsDeviceType.ToString());
            j.Prop("apiVersion", SystemInfo.graphicsDeviceVersion);
            j.Prop("vramMb", SystemInfo.graphicsMemorySize);
            j.Prop("cpu", SystemInfo.processorType);
            j.Prop("cpuCores", SystemInfo.processorCount);
            j.Prop("ramMb", SystemInfo.systemMemorySize);
            j.Prop("os", SystemInfo.operatingSystem);
            j.End();
            j.Key("build"); j.Begin();
            j.Prop("unity", Application.unityVersion);
            j.Prop("development", Debug.isDebugBuild);
#if ENABLE_IL2CPP
            j.Prop("scriptingBackend", "IL2CPP");
#else
            j.Prop("scriptingBackend", "Mono");
#endif
            j.RawProp("info", BuildInfoJson());
            j.End();
            j.Key("ms"); j.Begin();
            Summary(j, "frame", delta);
            Summary(j, "cpuFrame", cpuFrame);
            Summary(j, "cpuMain", cpuMain);
            Summary(j, "cpuRender", cpuRender);
            Summary(j, "gpu", gpu);
            j.End();
            j.Key("counters"); j.Begin();
            foreach (var c in counters.Values)
            {
                j.Key(c.Name); j.Begin();
                j.Prop("valid", c.Recorder.Valid);
                j.Prop("unit", c.Unit);
                if (c.Values.Count > 0)
                {
                    var s = FrameStats.Summarize(c.Values);
                    j.Prop("last", c.Values[c.Values.Count - 1]);
                    j.Prop("p50", s.P50);
                    j.Prop("max", s.Max);
                    if (c.Unit == "bytes") j.Prop("maxMb", Math.Round(s.Max / 1048576.0, 1));
                }
                j.End();
                c.Recorder.Dispose();
            }
            j.End();
            j.Key("screenshot"); j.Begin();
            j.Prop("file", args.Shot + ".png");
            j.Prop("width", shot.Width);
            j.Prop("height", shot.Height);
            j.Prop("meanLuma", Math.Round(shot.MeanLuma, 2));
            j.Prop("nonBlackFraction", Math.Round(shot.NonBlackFraction, 4));
            j.End();
            j.Prop("durationS", Math.Round(Time.realtimeSinceStartup - startedAt, 1));
            j.End();
            File.WriteAllText(Path.Combine(outDir, "results.json"), j.ToString());
        }

        static string BuildInfoJson()
        {
            try
            {
                string file = Path.Combine(Application.streamingAssetsPath, "build-info.json");
                return File.Exists(file) ? File.ReadAllText(file).Trim() : "null";
            }
            catch { return "null"; }
        }

        static void Summary(Json j, string name, List<double> values)
        {
            var s = FrameStats.Summarize(values);
            j.Key(name); j.Begin();
            j.Prop("count", s.Count);
            j.Prop("p50", s.P50); j.Prop("p95", s.P95); j.Prop("p99", s.P99); j.Prop("max", s.Max); j.Prop("mean", s.Mean);
            j.Prop("over33ms", s.Over33Ms); j.Prop("over50ms", s.Over50Ms); j.Prop("over100ms", s.Over100Ms);
            j.End();
        }

        void Finish(int code, string problem)
        {
            if (finished) return;
            finished = true;
            if (code != 0 && outDir != null && !File.Exists(Path.Combine(outDir, "results.json")))
            {
                try { File.WriteAllText(Path.Combine(outDir, "results.json"), $"{{\"schema\":\"opencity-unity-smoke/1\",\"ok\":false,\"exitCode\":{code},\"problem\":{Json.Quote(problem)},\"frames\":{delta.Count}}}"); }
                catch { /* the log still says why */ }
            }
            Log(code == 0 ? $"pass: {delta.Count} frames, results in {outDir}" : $"FAIL ({code}): {problem}");
            Application.Quit(code);
        }

        static void Log(string message) => Debug.Log($"[smoke] {message}");

        /// <summary>A tiny invariant-culture JSON writer (JsonUtility cannot write dictionaries or nulls).</summary>
        sealed class Json
        {
            readonly StringBuilder sb = new StringBuilder();
            readonly Stack<bool> needComma = new Stack<bool>();
            public void Begin() { sb.Append('{'); needComma.Push(false); }
            public void End() { sb.Append('}'); needComma.Pop(); }
            public void Key(string key)
            {
                if (needComma.Pop()) sb.Append(',');
                needComma.Push(true);
                sb.Append(Quote(key)).Append(':');
            }
            void Value(string raw) => sb.Append(raw);
            public void Prop(string key, string value) { Key(key); Value(value == null ? "null" : Quote(value)); }
            public void Prop(string key, bool value) { Key(key); Value(value ? "true" : "false"); }
            public void Prop(string key, int value) { Key(key); Value(value.ToString(CultureInfo.InvariantCulture)); }
            public void Prop(string key, double value) { Key(key); Value(double.IsNaN(value) || double.IsInfinity(value) ? "null" : value.ToString("R", CultureInfo.InvariantCulture)); }
            public void RawProp(string key, string raw) { Key(key); Value(string.IsNullOrEmpty(raw) ? "null" : raw); }
            public static string Quote(string s)
            {
                if (s == null) return "null";
                var q = new StringBuilder("\"");
                foreach (char c in s)
                {
                    switch (c)
                    {
                        case '"': q.Append("\\\""); break;
                        case '\\': q.Append("\\\\"); break;
                        case '\n': q.Append("\\n"); break;
                        case '\r': q.Append("\\r"); break;
                        case '\t': q.Append("\\t"); break;
                        default: if (c < 0x20) q.Append("\\u").Append(((int)c).ToString("x4")); else q.Append(c); break;
                    }
                }
                return q.Append('"').ToString();
            }
            public override string ToString() => sb.ToString();
        }
    }
}
