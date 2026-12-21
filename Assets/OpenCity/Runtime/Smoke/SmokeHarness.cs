using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using OpenCity.Tiers;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace OpenCity.Smoke
{
    /// <summary>
    /// Player smoke harness (docs/SLICE_PLAN.md 4.3). Off unless the command line has --smoke:
    ///   OpenCity.exe -screen-fullscreen 0 -screen-width 2560 -screen-height 1440 -force-d3d12 -logFile out/player.log
    ///     -- --smoke --offscreen --tier=HIGH --warmup 300 --frames 1200 --out out --shot high
    /// It switches to the tier, warms up, records FrameTimingManager (CPU main, render thread, GPU) and ProfilerRecorder
    /// counters for N frames, writes out/results.json and out/NAME.png, then quits: 0 = pass, 2 = bad arguments,
    /// 3 = black screenshot, 4 = too few frames measured, 5 = timeout, 6 = nothing drawn (hidden window), 7 = no GPU frame time,
    /// 8 = city route check failed (rebase jump), 9 = city or player missing from the build, 10 = player route check failed
    /// (foot drift, course), 1 = exception. Routes: test-scene (default), the city routes of OpenCity.City.CityRoute (city-street,
    /// city-topdown [--ppm N], city-rebase) and the player routes of OpenCity.Player.PlayerRoute (player-walk, player-city).
    /// Two display modes, named in results.json ("display.mode"):
    ///   headless  --offscreen: no window on the user's screen and the user's focus never moves. gpu-run starts smokes
    ///             this way on its own PC unless a step says --windowed, on a private desktop (SmokeDesktop,
    ///             "display.desktop" OpenCitySmoke-<pid>): the player there renders exactly as windowed, to its own shown
    ///             window and back buffer, so shots, GPU times and frame pacing are the windowed ones. Started on the
    ///             user's desktop instead (a farm runner on older code), the process starts hidden (SW_HIDE),
    ///             SmokeWindowGuard stops the show the player does after its first frame and refuses activation, and every
    ///             camera renders into an off-screen screen of -screen-width x -screen-height (SmokeDisplay) that shots
    ///             read back ("display.renderedBy" manual); that fallback can still blank the user's foreground on an idle
    ///             desktop (see SmokeWindowGuard).
    ///   windowed  a normal, shown window (--windowed, or no mode flag outside gpu-run): the back buffer is presented, so
    ///             frame pacing and present cost are real. Perf benches use it. Started hidden, it draws nothing (exit 6).
    /// Never -batchmode, -nographics or -headless/--headless (Unity reads that one even after "--"): a Unity 6 player in
    /// batch mode forces the Null graphics device (exit 2).
    /// Input: the harness keeps Input System devices live without focus (backgroundBehavior IgnoreFocus), so the device
    /// events a route queues are processed in both modes, whatever window has the focus.
    /// </summary>
    public sealed class SmokeHarness : MonoBehaviour
    {
        static SmokeHarness instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { instance = null; ShotFrame = -1000; } // Enter Play Mode runs without a domain reload

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (instance != null) return;
            var args = SmokeArgs.Parse(Environment.GetCommandLineArgs());
            if (!args.Enabled) return;
            // A smoke never has the focus when headless, and may lose it when windowed (another job, the desktop's user). By
            // default the Input System then disables the keyboard and drops the events a route queues; keep devices live.
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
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
        readonly List<double> gfxLocal = new List<double>(), gfxNonLocal = new List<double>(); // DXGI, bytes
        long gfxBudget = -1;
        readonly Dictionary<string, Counter> counters = new Dictionary<string, Counter>();
        readonly FrameTiming[] timing = new FrameTiming[1];
        ulong lastTimingStamp;
        float startedAt;
        bool finished, headless, privateDesktop;
        int unfocusedFrames, windowVisibleSamples, windowSamples;
        string routeJson;
        SmokeRouteContext route;

        sealed class Counter
        {
            public string Name, Unit;
            public ProfilerRecorder Recorder;
            public readonly List<double> Values = new List<double>();
        }

        void Start()
        {
            // a frozen player is logged (its last breadcrumbs) and, in a build, ended instead of holding the GPU lock
            StallWatch.Start(kill: !Application.isEditor);
            StartCoroutine(Run());
        }

        void Update()
        {
            StallWatch.Beat();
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
            // Measured 2026-12-10: a -batchmode player logs "Forcing GfxDevice: Null", so it would draw nothing at all.
            if (Application.isBatchMode) { Finish(2, $"batch mode (-batchmode, -nographics or -headless/--headless) gives the Null graphics device ({SystemInfo.graphicsDeviceType}): nothing renders; use --offscreen"); yield break; }
            headless = args.Offscreen;
            // On gpu-run's private desktop the player keeps its own shown window and back buffer, as windowed: nothing
            // there reaches the user's screen or focus. Elsewhere (the user's desktop) the cameras render off screen.
            privateDesktop = headless && SmokeDesktop.RenderToWindow;
            if (headless && !privateDesktop) SmokeDisplay.Create(gameObject, args.Width, args.Height);
            if (args.CaptureFps > 0) Time.captureFramerate = args.CaptureFps;
            Log($"display: {(privateDesktop ? $"headless on private desktop {SmokeDesktop.Name}, window {Screen.width}x{Screen.height}" : headless ? $"headless, off-screen {args.Width}x{args.Height}" : $"windowed {Screen.width}x{Screen.height}")}");
            if (args.Tier != null && !QualityTiers.Apply(args.Tier))
            {
                Finish(2, $"no quality level named {args.Tier} (have {string.Join(", ", QualitySettings.names)})");
                yield break;
            }
            if (QualitySettings.renderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset tierAsset)
                Log($"tier {QualityTiers.Current}: render scale {tierAsset.renderScale:0.###}, MSAA {tierAsset.msaaSampleCount}x");
            QualitySettings.vSyncCount = args.VSync ? 1 : 0;
            Application.targetFrameRate = args.VSync ? -1 : 1000;

            City.CityRoute city = null;
            // A registered route (SmokeRoutes) sets its scene up and takes its own shots before the warm-up.
            if (SmokeRoutes.TryGet(args.Route, out var routeStart))
            {
                route = new SmokeRouteContext(outDir, Environment.GetCommandLineArgs(), RouteShot);
                IEnumerator steps;
                try { steps = routeStart(route); }
                catch (Exception e) { Finish(1, $"route {args.Route}: {e}"); yield break; }
                while (true)
                {
                    object current;
                    try { if (!steps.MoveNext()) break; current = steps.Current; }
                    catch (Exception e) { Finish(1, $"route {args.Route}: {e}"); yield break; }
                    yield return current;
                    if (finished) yield break;
                }
                if (route.Problem != null) { Finish(route.FailCode != 0 ? route.FailCode : 1, route.Problem); yield break; }
                Log($"route {args.Route}: {route.Shots.Count} shots");
            }
            // City routes (city-street, city-topdown, city-rebase) load the imported city before the warm-up.
            else if (City.CityRoute.Handles(args.Route))
            {
                city = gameObject.AddComponent<City.CityRoute>();
                yield return city.Prepare(args.Route, outDir, Environment.GetCommandLineArgs());
                if (city.Code != 0) { Finish(city.Code, city.Problem); yield break; }
            }
            // The player routes build the locomotion stub (player-walk) or load the city (player-city) and spawn the player before the warm-up.
            Player.PlayerRoute player = null;
            if (Player.PlayerRoute.Handles(args.Route))
            {
                player = gameObject.AddComponent<Player.PlayerRoute>();
                yield return player.Prepare(args.Route, outDir, args.Shot);
                if (player.Code != 0) { Finish(player.Code, player.Problem); yield break; }
            }

            for (int i = 0; i < args.Warmup; i++) { FrameTimingManager.CaptureFrameTimings(); yield return null; }

            StartCounters();
            city?.BeginMeasure();
            if (player != null) player.FrameP95BudgetMs = FrameP95Budget();
            player?.BeginMeasure();
            Log($"measuring {args.Frames} frames at {ViewWidth}x{ViewHeight} on {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), tier {QualityTiers.Current}");
            lastTimingStamp = 0;
            int measured = 0;
            while (measured < args.Frames)
            {
                yield return null;
                if (finished) yield break;
                measured++;
                if (!Application.isFocused) unfocusedFrames++;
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
                if (measured % 30 == 1 || measured == args.Frames)
                {
                    SampleGpuMemory();
                    var shown = SmokeDisplay.OwnWindowVisible(); // the player's own view of its window (window-watch samples it from outside)
                    if (shown != null) { windowSamples++; if (shown.Value) windowVisibleSamples++; }
                }
            }

            // The player route runs its input script to the end (it takes longer than the frame count at high frame rates).
            while (player != null && !player.Done && !finished) yield return null;
            if (finished) yield break;

            yield return new WaitForEndOfFrame();
            Texture2D shot = null;
            ShotInfo info;
            try
            {
                shot = Capture(out string method, out string tried);
                if (shot == null) { Finish(1, $"screenshot failed: no capture method gave an image ({tried})"); yield break; }
                info = Inspect(shot);
                info.Method = method;
                info.Tried = tried;
                File.WriteAllBytes(Path.Combine(outDir, args.Shot + ".png"), shot.EncodeToPNG());
            }
            catch (Exception e) { Finish(1, $"screenshot failed: {e}"); yield break; }
            finally { if (shot != null) Destroy(shot); }

            int code = 0;
            string problem = null;
            if (info.NonBlackFraction < 0.05) { code = 3; problem = $"screenshot is black ({info.NonBlackFraction:P1} of pixels lit)"; }
            else if (delta.Count < Math.Min(args.Frames, 1000)) { code = 4; problem = $"only {delta.Count} frames measured"; }
            // A player whose window is hidden or minimized keeps its loop running but draws nothing; its timings are void.
            else if (NothingDrawn()) { code = 6; problem = "nothing was drawn while measuring (0 draw calls): the player window is hidden or minimized, so the timings are void"; }
            else if ((!headless || privateDesktop) && gpu.Count > 0 && gpu.TrueForAll(ms => ms <= 0)) { code = 7; problem = "no GPU frame time while measuring (FrameTimingManager gave 0 ms for every frame)"; }
            if (city != null)
            {
                yield return city.Finish(args.Shot);
                if (code == 0 && city.Code != 0) { code = city.Code; problem = city.Problem; }
            }
            if (player != null)
            {
                yield return player.Finish(args.Shot);
                routeJson = player.ResultJson;
                if (code == 0 && player.Code != 0) { code = player.Code; problem = player.Problem; }
            }
            // The frame budget (§3.1: frame p95 <= 16.6 ms on every tier): a route that passes its own checks still fails on it.
            // A route that gates its own frames (player-crowd: the whole route and each view, Player.PlayerRoute.Gate) has done
            // so in Finish; the others are gated here on the measured frames.
            float budget = FrameP95Budget();
            if (code == 0 && budget > 0f && delta.Count > 0 && !(player != null && player.GatesFrames))
            {
                double p95 = FrameStats.Summarize(delta).P95;
                if (p95 > budget) { code = FrameBudgetCode; problem = FormattableString.Invariant($"frame p95 {p95:0.00} ms over the {budget:0.0} ms budget (tier {QualityTiers.Current})"); }
            }
            WriteResults(info, code, problem);
            Finish(code, problem);
        }

        /// <summary>Exit code of a run whose measured frames' p95 is over <see cref="FrameP95Budget"/>.</summary>
        public const int FrameBudgetCode = 11;
        /// <summary>The §3.1 frame budget: frame p95 at most this on every tier (60 fps).</summary>
        public const float DefaultFrameP95BudgetMs = 16.6f;

        /// <summary>--frame-p95-budget, or the route's default: 16.6 ms on player-crowd, off elsewhere.</summary>
        float FrameP95Budget() => args.FrameP95BudgetMs >= 0f ? args.FrameP95BudgetMs : args.Route == "player-crowd" ? DefaultFrameP95BudgetMs : 0f;

        /// <summary>A route's shot: OUT/NAME.png from the frame on screen (call after WaitForEndOfFrame).</summary>
        /// <summary>The frame a route's last screenshot was read back and written in: the next frame's time holds that work, not the game's.</summary>
        public static int ShotFrame { get; private set; } = -1000;

        ShotResult RouteShot(string name)
        {
            ShotFrame = Time.frameCount;
            var r = new ShotResult { Name = name, File = name + ".png" };
            Texture2D tex = null;
            try
            {
                tex = Capture(out string method, out string tried);
                r.Method = method;
                if (tex == null) { r.Problem = $"no capture method gave an image ({tried})"; return r; }
                var info = Inspect(tex);
                r.Width = info.Width; r.Height = info.Height; r.MeanLuma = info.MeanLuma; r.NonBlackFraction = info.NonBlackFraction;
                File.WriteAllBytes(Path.Combine(outDir, r.File), tex.EncodeToPNG());
            }
            catch (Exception e) { r.Problem = $"{e.GetType().Name}: {e.Message}"; }
            finally { if (tex != null) Destroy(tex); }
            return r;
        }

        void SampleGpuMemory()
        {
            var m = GpuMemory.Read();
            if (m.LocalBytes < 0) return;
            gfxLocal.Add(m.LocalBytes);
            gfxNonLocal.Add(Math.Max(0, m.NonLocalBytes));
            gfxBudget = m.BudgetBytes;
        }

        /// <summary>True when the draw-call counter ran and stayed at 0 for every measured frame.</summary>
        bool NothingDrawn() =>
            counters.TryGetValue("Draw Calls Count", out var draws) && draws.Values.Count > 0 && draws.Values.TrueForAll(v => v <= 0);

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

        struct ShotInfo { public int Width, Height; public double MeanLuma, NonBlackFraction; public string Method, Tried; }

        /// <summary>The size of what the cameras draw: the headless screen, else the window.</summary>
        static int ViewWidth => SmokeDisplay.Active != null ? SmokeDisplay.Active.Width : Screen.width;
        static int ViewHeight => SmokeDisplay.Active != null ? SmokeDisplay.Active.Height : Screen.height;

        /// <summary>The current frame (call after WaitForEndOfFrame), for routes that take shots mid-run or read pixels back; the caller destroys it.</summary>
        public static Texture2D CaptureFrame(out string method)
        {
            var tex = Capture(out method, out string tried);
            if (tex == null) method = tried;
            return tex;
        }

        /// <summary>
        /// The frame as a texture, call after WaitForEndOfFrame. Tries the back buffer first (what the player saw), then a
        /// copy of the back buffer into a render texture, then the main camera rendered into a screen-sized render texture.
        /// ScreenCapture.CaptureScreenshotAsTexture returns null on some machines ("called before the end of frame", seen
        /// on the RTX 5090 runner with D3D12 on 2026-12-10), so the smoke never depends on it alone. `method` names the one
        /// that worked; `tried` lists the ones that failed and why. A headless smoke has no back buffer: it reads its
        /// off-screen screen ("headless-rt").
        /// </summary>
        static Texture2D Capture(out string method, out string tried)
        {
            var display = SmokeDisplay.Active;
            if (display != null)
            {
                method = "headless-rt";
                tried = "";
                display.EnsureRendered();
                return ReadBack(display.ReadTarget(), display.Width, display.Height, false);
            }
            var failed = new List<string>();
            int w = Screen.width, h = Screen.height;
            method = "backbuffer";
            try
            {
                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                if (tex != null && tex.width > 0) { tried = string.Join("; ", failed); return tex; }
                failed.Add("backbuffer: null");
            }
            catch (Exception e) { failed.Add($"backbuffer: {e.GetType().Name}"); }

            method = "backbuffer-rt";
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
            try
            {
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                var tex = ReadBack(rt, w, h, SystemInfo.graphicsUVStartsAtTop);
                if (tex != null && Inspect(tex).NonBlackFraction > 0) { tried = string.Join("; ", failed); return tex; }
                if (tex != null) Destroy(tex);
                failed.Add("backbuffer-rt: black");
            }
            catch (Exception e) { failed.Add($"backbuffer-rt: {e.GetType().Name}"); }
            finally { rt.Release(); Destroy(rt); }

            method = "camera-rt";
            Camera cam = Camera.main;
            if (cam == null) { failed.Add("camera-rt: no main camera"); tried = string.Join("; ", failed); method = null; return null; }
            var target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            RenderTexture previous = cam.targetTexture;
            try
            {
                var request = new RenderPipeline.StandardRequest { destination = target };
                if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
                else { cam.targetTexture = target; cam.Render(); }
                var tex = ReadBack(target, w, h, false);
                tried = string.Join("; ", failed);
                return tex;
            }
            catch (Exception e) { failed.Add($"camera-rt: {e.GetType().Name}: {e.Message}"); tried = string.Join("; ", failed); method = null; return null; }
            finally { cam.targetTexture = previous; target.Release(); Destroy(target); }
        }

        static Texture2D ReadBack(RenderTexture rt, int w, int h, bool flip)
        {
            RenderTexture active = RenderTexture.active;
            try
            {
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                if (flip)
                {
                    Color32[] px = tex.GetPixels32();
                    var row = new Color32[w];
                    for (int y = 0; y < h / 2; y++)
                    {
                        Array.Copy(px, y * w, row, 0, w);
                        Array.Copy(px, (h - 1 - y) * w, px, y * w, w);
                        Array.Copy(row, 0, px, (h - 1 - y) * w, w);
                    }
                    tex.SetPixels32(px);
                }
                tex.Apply(false);
                return tex;
            }
            finally { RenderTexture.active = active; }
        }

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
            j.Prop("frameP95BudgetMs", Math.Round((double)FrameP95Budget(), 2));
            j.Prop("route", args.Route);
            j.Prop("tier", QualityTiers.Current);
            j.Prop("renderPipeline", GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.name : null);
            j.Prop("warmupFrames", args.Warmup);
            j.Prop("frames", delta.Count);
            j.Prop("timedFrames", gpu.Count);
            j.Prop("vsync", args.VSync);
            j.Prop("frameTimingStats", FrameTimingManager.IsFeatureEnabled());
            j.Key("screen"); j.Begin(); j.Prop("width", Screen.width); j.Prop("height", Screen.height); j.Prop("fullScreenMode", Screen.fullScreenMode.ToString()); j.End();
            WriteDisplay(j);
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
            // The two memory figures the smoke must report. Gfx: Unity's counter where the player has it (development
            // builds), else this process's dedicated video memory from DXGI (release players have no Gfx counter).
            j.Key("memory"); j.Begin();
            j.Prop("systemUsedMaxMb", MaxMb("System Used Memory"));
            double unityGfx = MaxMb("Gfx Used Memory");
            double dxgiGfx = gfxLocal.Count > 0 ? Math.Round(FrameStats.Summarize(gfxLocal).Max / 1048576.0, 1) : -1;
            j.Prop("gfxUsedMaxMb", unityGfx >= 0 ? unityGfx : dxgiGfx);
            j.Prop("gfxSource", unityGfx >= 0 ? "Gfx Used Memory" : dxgiGfx >= 0 ? "dxgi-process-local" : null);
            j.Prop("gfxDxgiLocalMaxMb", dxgiGfx);
            j.Prop("gfxDxgiNonLocalMaxMb", gfxNonLocal.Count > 0 ? Math.Round(FrameStats.Summarize(gfxNonLocal).Max / 1048576.0, 1) : -1);
            j.Prop("gfxDxgiBudgetMb", gfxBudget >= 0 ? Math.Round(gfxBudget / 1048576.0, 1) : -1);
            j.Prop("gfxDxgiSamples", gfxLocal.Count);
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
            j.Prop("method", shot.Method);
            j.Prop("failedMethods", string.IsNullOrEmpty(shot.Tried) ? null : shot.Tried);
            j.End();
            if (routeJson != null) j.RawProp("player", routeJson);
            if (route != null)
            {
                j.Key("routeShots"); j.Begin();
                foreach (var r in route.Shots)
                {
                    j.Key(r.Name); j.Begin();
                    j.Prop("file", r.File);
                    j.Prop("width", r.Width);
                    j.Prop("height", r.Height);
                    j.Prop("meanLuma", Math.Round(r.MeanLuma, 2));
                    j.Prop("nonBlackFraction", Math.Round(r.NonBlackFraction, 4));
                    j.Prop("method", r.Method);
                    j.Prop("problem", r.Problem);
                    j.End();
                }
                j.End();
                j.Key("routeNotes"); j.Begin();
                foreach (var note in route.Notes) j.Prop(note.Key, note.Value);
                j.End();
                if (route.Json != null) j.RawProp("route", route.Json);
            }
            j.Prop("durationS", Math.Round(Time.realtimeSinceStartup - startedAt, 1));
            j.End();
            File.WriteAllText(Path.Combine(outDir, "results.json"), j.ToString());
        }

        /// <summary>
        /// Which display ran (headless or windowed) and how: a headless run's off-screen size, whether the render loop drew the
        /// off-screen cameras on its own, and the input focus. In headless mode "ms.gpu" may be empty (nothing is presented):
        /// measure GPU time and frame pacing with --windowed.
        /// </summary>
        void WriteDisplay(Json j)
        {
            var d = SmokeDisplay.Active;
            j.Key("display"); j.Begin();
            j.Prop("mode", headless ? "headless" : "windowed");
            // The desktop the player ran on ("Default" is the user's; OpenCitySmoke-<pid> is gpu-run's private one, where the
            // window* counts below are of a window that is shown there and never on the screen).
            j.Prop("desktop", SmokeDesktop.Name);
            if (privateDesktop) j.Prop("renderedBy", "window");
            var visible = SmokeDisplay.OwnWindowVisible();
            j.RawProp("windowVisibleAtEnd", visible == null ? "null" : visible.Value ? "true" : "false");
            j.Prop("windowVisibleSamples", windowVisibleSamples);
            j.Prop("windowSamples", windowSamples);
            j.Prop("width", ViewWidth);
            j.Prop("height", ViewHeight);
            j.Prop("captureFps", args.CaptureFps);
            if (d != null)
            {
                j.Prop("renderedBy", d.ManualRender ? "manual" : "render-loop");
                j.Prop("loopFrames", d.LoopFrames);
                j.Prop("manualFrames", d.ManualFrames);
                j.Prop("camerasRedirected", d.CamerasRedirected);
                j.Prop("overlayCanvasesMoved", d.CanvasesMoved);
            }
            if (SmokeWindowGuard.Used)
            {
                // What it took to keep the window hidden and unfocused (SmokeWindowGuard).
                j.Key("guard"); j.Begin();
                j.Prop("hookedWindows", SmokeWindowGuard.HookedWindows);
                j.Prop("blockedShows", SmokeWindowGuard.BlockedShows);
                j.Prop("blockedActivations", SmokeWindowGuard.BlockedActivations);
                j.Prop("hiddenAfterShow", SmokeWindowGuard.HiddenAfterShow);
                j.End();
            }
            j.End();
            j.Key("input"); j.Begin();
            j.Prop("backgroundBehavior", InputSystem.settings.backgroundBehavior.ToString());
            j.Prop("focusedAtEnd", Application.isFocused);
            j.Prop("unfocusedFrames", unfocusedFrames);
            j.End();
        }

        /// <summary>A byte counter's maximum in MB, or -1 when its recorder never gave a value.</summary>
        double MaxMb(string name) =>
            counters.TryGetValue(name, out var c) && c.Recorder.Valid && c.Values.Count > 0 ? Math.Round(FrameStats.Summarize(c.Values).Max / 1048576.0, 1) : -1;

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
                try { File.WriteAllText(Path.Combine(outDir, "results.json"), $"{{\"schema\":\"opencity-unity-smoke/1\",\"ok\":false,\"exitCode\":{code},\"problem\":{Json.Quote(problem)},\"frames\":{delta.Count},\"display\":{{\"mode\":\"{(headless ? "headless" : "windowed")}\"}}}}"); }
                catch { /* the log still says why */ }
            }
            Log(code == 0 ? $"pass: {delta.Count} frames, results in {outDir}" : $"FAIL ({code}): {problem}");
            SmokeWindowGuard.Release(); // before the managed runtime goes: the window's teardown must not call into it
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
