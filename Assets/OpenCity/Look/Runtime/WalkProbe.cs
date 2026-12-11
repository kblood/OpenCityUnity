using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Profiling;

namespace OpenCity.Look
{
    /// <summary>
    /// What the streaming walk (<c>--walk</c>) records besides <see cref="FramePhases"/>, so a slow frame can be told apart
    /// from a slow machine:
    /// <list type="bullet">
    /// <item>every frame FrameTimingManager gives (CPU frame, main thread, its wait for the present, render thread, GPU), on
    /// the Stopwatch clock (walk-ftm.csv; join on <see cref="FramePhases.LastStartTicks"/>);</item>
    /// <item>the machine's CPU load and this process's share of it every 250 ms (Windows: GetSystemTimes, GetProcessTimes;
    /// walk-cpu.csv), so a walk says what else ran beside it;</item>
    /// <item>in a development player, with <c>--profile-dir DIR</c>, a Profiler capture of the walk in chunks of
    /// <c>--profile-chunk N</c> frames (default 300), keeping only the chunks with a frame of <c>--profile-keep MS</c> or more
    /// (default 12) and the first (a baseline): DIR/walk-NNN.raw, read by the editor's <c>Ci.ProfileReport</c>.</item>
    /// </list>
    /// </summary>
    public sealed class WalkProbe
    {
        // ---- FrameTimingManager -------------------------------------------------------------------------------------------

        readonly FrameTiming[] timings = new FrameTiming[16];
        readonly StringBuilder ftm = new StringBuilder("start_ticks,cpu_frame_ms,cpu_main_ms,present_wait_ms,render_thread_ms,gpu_ms\n");
        ulong lastTimingStamp;
        readonly double ftmToStopwatch;
        public int FtmFrames { get; private set; }

        // ---- CPU load -----------------------------------------------------------------------------------------------------

        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly StringBuilder cpu = new StringBuilder("t_s,system_pct,process_pct\n");
        readonly List<double> systemPct = new List<double>(), processPct = new List<double>();
        long lastIdle, lastKernel, lastUser, lastProcKernel, lastProcUser;
        double nextCpuSample;
        bool cpuReady;
        /// <summary>The last sample: the machine's busy share and this process's share of the machine, percent (-1: none yet).</summary>
        public double SystemPct { get; private set; } = -1;
        public double ProcessPct { get; private set; } = -1;

        // ---- Profiler chunks ----------------------------------------------------------------------------------------------

        string profileDir;
        int chunkFrames, chunkIndex, framesInChunk;
        double keepMs, chunkMaxMs;
        string chunkFile;
        readonly List<string> dropped = new List<string>();
        public readonly List<string> ProfileKept = new List<string>();
        public string ProfileProblem { get; private set; }
        public bool Profiling { get; private set; }

        // ---- Profiler markers ---------------------------------------------------------------------------------------------

        const int MaxMarkers = 64;
        /// <summary>
        /// <c>--markers default</c>: where a frame's main thread and render thread wait (for the present, each other, the job
        /// workers), what the render loop, culling and the GPU Resident Drawer cost, and the one-off work (shader and pipeline
        /// state creation, uploads, scene integration, garbage collection).
        /// </summary>
        public const string DefaultMarkers = "Main Thread,Render Thread,PostLateUpdate.FinishFrameRendering,PostLateUpdate.PresentAfterDraw," +
            "EarlyUpdate.PresentBeforeUpdate,EarlyUpdate.UpdatePreloading,PostLateUpdate.ObjectDispatcherPostLateUpdate,ObjectDispatcher.*," +
            "GPUResidentDrawer,BatchRendererGroup.*,Gfx.Wait*,Gfx.PresentFrame,WaitForJobGroupID,Semaphore.WaitForSignal,CullScriptable," +
            "Camera.Render,Camera.RenderToCubemap,Shader.CreateGPUProgram,Shader.CompileGPUProgram,CreatePSO.Job,Gfx.UploadTexture," +
            "Gfx.UploadTextureData,AsyncUploadManager.AsyncResourceUploadBlocking,Application.Integrate Assets in Background," +
            "Loading.AwakeFromLoad,Mesh.AwakeFromLoad,Texture.AwakeFromLoad,TextureStreamingManager.AddRenderer,GC.Collect," +
            "main:Semaphore.WaitForSignal,main:WaitForJobGroupID,main:Gfx.Wait*";
        readonly List<ProfilerRecorder> markers = new List<ProfilerRecorder>();
        public readonly List<string> MarkerNames = new List<string>();
        StringBuilder markerCsv;
        string markersAvailable;

        public WalkProbe()
        {
            long freq = (long)FrameTimingManager.GetCpuTimerFrequency();
            ftmToStopwatch = freq > 0 ? (double)Stopwatch.Frequency / freq : 1.0;
            SampleCpu(true);
        }

        /// <summary>Starts the chunked Profiler capture (development players only; otherwise <see cref="ProfileProblem"/>).</summary>
        public void StartProfile(string dir, int chunk, double keep)
        {
            if (!Profiler.supported) { ProfileProblem = "the Profiler is not supported in this player (build with --dev)"; return; }
            try { Directory.CreateDirectory(dir); }
            catch (Exception e) { ProfileProblem = e.Message; return; }
            profileDir = dir;
            chunkFrames = Math.Max(30, chunk);
            keepMs = keep;
            Profiler.maxUsedMemory = 256 * 1024 * 1024;
            OpenChunk();
            Profiling = true;
        }

        /// <summary>
        /// Records the markers matching <paramref name="spec"/> (comma separated names; <c>*</c> matches any run of
        /// characters) each frame from now on: the time-valued markers and counters the player has registered so far.
        /// A name written <c>main:NAME</c> is recorded on the main thread only (its column is <c>main:NAME</c>): a wait
        /// marker summed over all threads also counts the idle job workers.
        /// </summary>
        public void StartMarkers(string spec)
        {
            const string MainOnly = "main:";
            var patterns = new List<string>();
            foreach (string p in spec.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                if (p.Trim().Length > 0) patterns.Add(p.Trim());
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            var available = new List<string>();
            var seen = new HashSet<string>();
            foreach (var h in handles)
            {
                var d = ProfilerRecorderHandle.GetDescription(h);
                available.Add(d.Category.Name + "\t" + d.Name + "\t" + d.UnitType);
                if (d.UnitType != ProfilerMarkerDataUnit.TimeNanoseconds) continue;
                foreach (bool mainOnly in new[] { false, true })
                {
                    string column = mainOnly ? MainOnly + d.Name : d.Name;
                    if (markers.Count >= MaxMarkers || seen.Contains(column)) continue;
                    if (!patterns.Exists(p => mainOnly == p.StartsWith(MainOnly, StringComparison.Ordinal) &&
                                              Matches(mainOnly ? p.Substring(MainOnly.Length) : p, d.Name))) continue;
                    var options = ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately;
                    if (mainOnly) options |= ProfilerRecorderOptions.CollectOnlyOnCurrentThread;
                    markers.Add(new ProfilerRecorder(h, 1, options));
                    MarkerNames.Add(column);
                    seen.Add(column);
                }
            }
            available.Sort(StringComparer.Ordinal);
            markersAvailable = string.Join("\n", available) + "\n";
            markerCsv = new StringBuilder("row");
            foreach (string n in MarkerNames) markerCsv.Append(',').Append(n.Replace(',', ';'));
            markerCsv.Append('\n');
        }

        static bool Matches(string pattern, string name)
        {
            if (pattern.IndexOf('*') < 0) return string.Equals(pattern, name, StringComparison.Ordinal);
            string[] parts = pattern.Split('*');
            int at = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 0) continue;
                int found = name.IndexOf(parts[i], at, StringComparison.Ordinal);
                if (found < 0 || (i == 0 && found != 0)) return false;
                at = found + parts[i].Length;
            }
            return parts[parts.Length - 1].Length == 0 || name.EndsWith(parts[parts.Length - 1], StringComparison.Ordinal);
        }

        void RecordMarkers()
        {
            if (markerCsv == null) return;
            markerCsv.Append(++markerRows);
            foreach (var r in markers) markerCsv.Append(',').Append((r.Valid ? r.LastValue / 1e6 : -1).ToString("0.000", CultureInfo.InvariantCulture));
            markerCsv.Append('\n');
        }

        int markerRows;

        /// <summary>Stops the marker recorders.</summary>
        public void StopMarkers()
        {
            foreach (var r in markers) r.Dispose();
            markers.Clear();
        }

        void OpenChunk()
        {
            chunkFile = Path.Combine(profileDir, $"walk-{chunkIndex:000}.raw");
            framesInChunk = 0;
            chunkMaxMs = 0;
            Profiler.logFile = chunkFile;
            Profiler.enableBinaryLog = true;
            Profiler.enabled = true;
        }

        void CloseChunk()
        {
            Profiler.enabled = false;
            Profiler.enableBinaryLog = false;
            Profiler.logFile = "";
            if (chunkIndex == 0 || chunkMaxMs >= keepMs) ProfileKept.Add(Path.GetFileName(chunkFile) + " max " + chunkMaxMs.ToString("F1", CultureInfo.InvariantCulture));
            else dropped.Add(chunkFile);
        }

        /// <summary>Stops the capture and deletes the chunks with no slow frame.</summary>
        public void StopProfile()
        {
            if (!Profiling) return;
            CloseChunk();
            Profiling = false;
            foreach (string file in dropped)
            {
                try { if (File.Exists(file)) File.Delete(file); }
                catch (Exception) { /* still held by the profiler's writer: left for the caller to sweep */ }
            }
        }

        /// <summary>Once a frame, with the last frame's time (ms).</summary>
        public void Frame(double frameMs)
        {
            CaptureTimings();
            SampleCpu(false);
            RecordMarkers();
            if (!Profiling) return;
            chunkMaxMs = Math.Max(chunkMaxMs, frameMs);
            if (++framesInChunk < chunkFrames) return;
            CloseChunk();
            chunkIndex++;
            OpenChunk();
        }

        void CaptureTimings()
        {
            FrameTimingManager.CaptureFrameTimings();
            uint n = FrameTimingManager.GetLatestTimings((uint)timings.Length, timings);
            // timings[0] is the newest: write the unseen ones oldest first.
            for (int i = (int)n - 1; i >= 0; i--)
            {
                var t = timings[i];
                if (t.frameStartTimestamp <= lastTimingStamp) continue;
                lastTimingStamp = t.frameStartTimestamp;
                long start = (long)(t.frameStartTimestamp * ftmToStopwatch);
                ftm.Append(start.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(t.cpuFrameTime.ToString("0.000", CultureInfo.InvariantCulture)).Append(',')
                    .Append(t.cpuMainThreadFrameTime.ToString("0.000", CultureInfo.InvariantCulture)).Append(',')
                    .Append(t.cpuMainThreadPresentWaitTime.ToString("0.000", CultureInfo.InvariantCulture)).Append(',')
                    .Append(t.cpuRenderThreadFrameTime.ToString("0.000", CultureInfo.InvariantCulture)).Append(',')
                    .Append(t.gpuFrameTime.ToString("0.000", CultureInfo.InvariantCulture)).Append('\n');
                FtmFrames++;
            }
        }

        void SampleCpu(bool first)
        {
            double now = clock.Elapsed.TotalSeconds;
            if (!first && now < nextCpuSample) return;
            nextCpuSample = now + 0.25;
            if (!ReadCpu(out long idle, out long kernel, out long user, out long procKernel, out long procUser)) return;
            if (cpuReady)
            {
                double total = (kernel - lastKernel) + (user - lastUser); // kernel time includes idle time
                if (total > 0)
                {
                    SystemPct = Math.Max(0, 100.0 * (1.0 - (idle - lastIdle) / total));
                    ProcessPct = Math.Max(0, 100.0 * ((procKernel - lastProcKernel) + (procUser - lastProcUser)) / total);
                    systemPct.Add(SystemPct);
                    processPct.Add(ProcessPct);
                    cpu.Append(now.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                        .Append(SystemPct.ToString("0.0", CultureInfo.InvariantCulture)).Append(',')
                        .Append(ProcessPct.ToString("0.0", CultureInfo.InvariantCulture)).Append('\n');
                }
            }
            lastIdle = idle; lastKernel = kernel; lastUser = user; lastProcKernel = procKernel; lastProcUser = procUser;
            cpuReady = true;
        }

        /// <summary>Mean and highest machine load and this process's share over the walk, percent (NaN without samples).</summary>
        public void CpuSummary(out double systemMean, out double systemMax, out double processMean, out double processMax)
        {
            systemMean = Mean(systemPct); systemMax = Max(systemPct);
            processMean = Mean(processPct); processMax = Max(processPct);
        }

        static double Mean(List<double> v) { if (v.Count == 0) return double.NaN; double s = 0; foreach (double x in v) s += x; return s / v.Count; }
        static double Max(List<double> v) { if (v.Count == 0) return double.NaN; double m = double.MinValue; foreach (double x in v) m = Math.Max(m, x); return m; }

        /// <summary>Writes walk-ftm.csv, walk-cpu.csv (and with markers walk-markers.csv, walk-markers-available.txt) into <paramref name="dir"/>.</summary>
        public void Write(string dir)
        {
            File.WriteAllText(Path.Combine(dir, "walk-ftm.csv"), ftm.ToString());
            File.WriteAllText(Path.Combine(dir, "walk-cpu.csv"), cpu.ToString());
            if (markerCsv != null)
            {
                File.WriteAllText(Path.Combine(dir, "walk-markers.csv"), markerCsv.ToString());
                File.WriteAllText(Path.Combine(dir, "walk-markers-available.txt"), markersAvailable);
            }
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);

        static bool ReadCpu(out long idle, out long kernel, out long user, out long procKernel, out long procUser)
        {
            procKernel = procUser = 0;
            try
            {
                if (!GetSystemTimes(out idle, out kernel, out user)) return false;
                return GetProcessTimes(GetCurrentProcess(), out _, out _, out procKernel, out procUser);
            }
            catch (Exception)
            {
                idle = kernel = user = 0;
                return false;
            }
        }
#else
        static bool ReadCpu(out long idle, out long kernel, out long user, out long procKernel, out long procUser)
        {
            idle = kernel = user = procKernel = procUser = 0;
            return false;
        }
#endif
    }
}
