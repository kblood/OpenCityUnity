using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;

namespace OpenCity.EditorTools
{
    public static partial class Ci
    {
        /// <summary>
        /// Reads the Profiler captures a development player wrote on the streaming walk (<c>--profile-dir</c>, LookRoute) and
        /// writes what the slow frames spent their time on, thread by thread:
        ///   -executeMethod OpenCity.EditorTools.Ci.ProfileReport -- --in DIR --out FILE [--slow MS] [--depth N] [--min MS]
        /// FILE (text): per capture, every frame of --slow MS (default 12) or more and the capture's median frame as a baseline:
        /// the main thread's and the render thread's sample trees (to --depth, default 8, samples of --min MS, default 0.25,
        /// or more), the job workers' samples merged by name and the other busy threads. FILE.csv: every frame's time and
        /// the time of the markers in <see cref="Watched"/> (the main thread's, summed where they nest in other samples), the
        /// render thread's and the workers' busy time. FILE.summary.txt: the main-thread samples by path (to depth 6) with
        /// their mean and worst time over all frames, worst first.
        /// </summary>
        public static void ProfileReport()
        {
            int code = 1;
            try { code = DoProfileReport(); }
            catch (Exception e) { Debug.LogError("[ci] ProfileReport: " + e); }
            Exit(code);
        }

        static readonly string[] Watched =
        {
            "PlayerLoop", "EarlyUpdate.UpdatePreloading", "PostLateUpdate.FinishFrameRendering", "PostLateUpdate.ObjectDispatcherPostLateUpdate",
            "GPUResidentDrawer.PostPostLateUpdate", "Gfx.WaitForPresentOnGfxThread", "Gfx.WaitForRenderThread", "Gfx.WaitForGfxCommandsFromMainThread",
            "WaitForTargetFPS", "Semaphore.WaitForSignal", "JobHandle.Complete", "Loading.AwakeFromLoad", "Application.Integrate Assets in Background",
            "Physics.SyncTransforms", "Camera.Render", "Inl_UniversalRenderPipeline.RenderSingleCameraInternal: Main Camera",
        };

        static int DoProfileReport()
        {
            var args = Args();
            if (!args.TryGetValue("in", out string inDir) || !args.TryGetValue("out", out string outFile)) { Debug.LogError("[ci] ProfileReport: --in DIR --out FILE"); return 2; }
            inDir = Abs(inDir);
            outFile = Abs(outFile);
            float slow = Num(args, "slow", 12f), min = Num(args, "min", 0.25f);
            int depth = (int)Num(args, "depth", 8f);
            var files = Directory.Exists(inDir) ? Directory.GetFiles(inDir, "*.raw").OrderBy(f => f, StringComparer.Ordinal).ToArray()
                : File.Exists(inDir) ? new[] { inDir } : Array.Empty<string>();
            if (files.Length == 0) { Debug.LogError($"[ci] ProfileReport: no .raw files in {inDir}"); return 2; }
            Directory.CreateDirectory(Path.GetDirectoryName(outFile));

            var report = new StringBuilder();
            var csv = new StringBuilder("file,frame,frame_ms," + string.Join(",", Watched.Select(w => Csv(w))) + ",render_thread_busy_ms,workers_busy_ms\n");
            var paths = new Dictionary<string, (int n, double sum, double max)>(StringComparer.Ordinal);
            int framesTotal = 0, slowTotal = 0;
            foreach (string file in files)
            {
                ProfilerDriver.ClearAllFrames();
                if (!ProfilerDriver.LoadProfile(file, false)) { report.AppendLine($"== {Path.GetFileName(file)}: could not load"); continue; }
                int first = ProfilerDriver.firstFrameIndex, last = ProfilerDriver.lastFrameIndex;
                var times = new List<(int frame, float ms)>();
                for (int f = first; f <= last; f++)
                {
                    using var main = ProfilerDriver.GetRawFrameDataView(f, 0);
                    if (main == null || !main.valid) continue;
                    times.Add((f, main.frameTimeMs));
                }
                report.AppendLine($"== {Path.GetFileName(file)}: frames {first}..{last} ({times.Count} with data)");
                if (times.Count == 0) continue;
                var sorted = times.Select(t => t.ms).OrderBy(x => x).ToList();
                float median = sorted[sorted.Count / 2];
                report.AppendLine($"   frame ms p50 {median:F2}, p99 {sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * 0.99))]:F2}, max {sorted[sorted.Count - 1]:F2}");
                int baseline = times.OrderBy(t => Math.Abs(t.ms - median)).First().frame;
                foreach (var (frame, ms) in times)
                {
                    framesTotal++;
                    var row = new StringBuilder().Append(Csv(Path.GetFileName(file))).Append(',').Append(frame).Append(',').Append(F(ms));
                    using (var main = ProfilerDriver.GetHierarchyFrameDataView(frame, 0, HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName, HierarchyFrameDataView.columnTotalTime, false))
                    {
                        var totals = new Dictionary<string, double>(StringComparer.Ordinal);
                        Collect(main, main.GetRootItemID(), "", 0, totals, paths);
                        foreach (string w in Watched) row.Append(',').Append(F(totals.TryGetValue(w, out double v) ? v : 0));
                    }
                    double renderBusy = 0, workersBusy = 0;
                    var threads = ThreadTops(frame);
                    foreach (var t in threads)
                    {
                        if (t.Name.Contains("Render Thread")) renderBusy += t.Busy;
                        else if (t.Name.StartsWith("Job/", StringComparison.Ordinal)) workersBusy += t.Busy;
                    }
                    row.Append(',').Append(F(renderBusy)).Append(',').Append(F(workersBusy)).Append('\n');
                    csv.Append(row);
                    bool isSlow = ms >= slow;
                    if (!isSlow && frame != baseline) continue;
                    if (isSlow) slowTotal++;
                    report.AppendLine();
                    report.AppendLine($"-- frame {frame}: {ms:F2} ms{(isSlow ? "" : " (baseline: the capture's median frame)")}");
                    DumpThread(report, frame, 0, depth, min);
                    foreach (var t in threads.Where(t => t.Name.Contains("Render Thread")))
                        DumpThread(report, frame, t.Index, Math.Min(depth, 7), min);
                    var workers = new Dictionary<string, double>(StringComparer.Ordinal);
                    int workerCount = 0;
                    foreach (var t in threads.Where(t => t.Name.StartsWith("Job/", StringComparison.Ordinal)))
                    {
                        workerCount++;
                        foreach (var kv in t.Tops) workers[kv.Key] = (workers.TryGetValue(kv.Key, out double w) ? w : 0) + kv.Value;
                    }
                    report.AppendLine($"   workers ({workerCount} threads, busy {threads.Where(t => t.Name.StartsWith("Job/", StringComparison.Ordinal)).Sum(t => t.Busy):F2} ms): "
                        + string.Join(", ", workers.OrderByDescending(kv => kv.Value).Take(14).Select(kv => $"{kv.Key} {kv.Value:F2}")));
                    foreach (var t in threads.Where(t => !t.Name.Contains("Render Thread") && !t.Name.StartsWith("Job/", StringComparison.Ordinal) && t.Index != 0 && t.Busy >= 1.0))
                        report.AppendLine($"   {t.Name}: busy {t.Busy:F2} ms: " + string.Join(", ", t.Tops.OrderByDescending(kv => kv.Value).Take(6).Select(kv => $"{kv.Key} {kv.Value:F2}")));
                }
            }
            ProfilerDriver.ClearAllFrames();
            File.WriteAllText(outFile, report.ToString());
            File.WriteAllText(outFile + ".csv", csv.ToString());
            var summary = new StringBuilder($"main-thread samples by path over {framesTotal} frames ({slowTotal} of {slow} ms or more): mean ms, worst ms, frames\n");
            foreach (var kv in paths.OrderByDescending(kv => kv.Value.max).Take(150))
                summary.AppendLine($"{kv.Value.sum / Math.Max(1, framesTotal),8:F3} {kv.Value.max,8:F2} {kv.Value.n,6}  {kv.Key}");
            File.WriteAllText(outFile + ".summary.txt", summary.ToString());
            Debug.Log($"[ci] ProfileReport: {files.Length} captures, {framesTotal} frames, {slowTotal} slow; {outFile}");
            return 0;
        }

        /// <summary>Sums each watched name's total time (outermost only) and records every path to depth 6.</summary>
        static void Collect(HierarchyFrameDataView view, int id, string path, int depth, Dictionary<string, double> totals,
            Dictionary<string, (int n, double sum, double max)> paths)
        {
            var children = new List<int>();
            view.GetItemChildren(id, children);
            foreach (int child in children)
            {
                string name = view.GetItemName(child);
                double ms = view.GetItemColumnDataAsFloat(child, HierarchyFrameDataView.columnTotalTime);
                string p = path.Length == 0 ? name : path + " > " + name;
                if (Array.IndexOf(Watched, name) >= 0 && !path.Contains(name)) totals[name] = (totals.TryGetValue(name, out double t) ? t : 0) + ms;
                if (depth < 6)
                {
                    paths.TryGetValue(p, out var agg);
                    paths[p] = (agg.n + 1, agg.sum + ms, Math.Max(agg.max, ms));
                }
                if (depth < 12) Collect(view, child, p, depth + 1, totals, paths);
            }
        }

        sealed class ThreadTop
        {
            public int Index;
            public string Name;
            public double Busy;
            public readonly Dictionary<string, double> Tops = new Dictionary<string, double>(StringComparer.Ordinal);
        }

        /// <summary>Every thread of the frame with its top-level samples (merged by name) and their sum.</summary>
        static List<ThreadTop> ThreadTops(int frame)
        {
            var list = new List<ThreadTop>();
            for (int t = 0; t < 256; t++)
            {
                using var raw = ProfilerDriver.GetRawFrameDataView(frame, t);
                if (raw == null || !raw.valid) break;
                var top = new ThreadTop { Index = t, Name = raw.threadGroupName + "/" + raw.threadName };
                // Raw samples are in depth-first order: sample 0 is the thread root; its direct children are the top level.
                int count = raw.sampleCount;
                int i = 1;
                while (i < count)
                {
                    string name = raw.GetSampleName(i);
                    double ms = raw.GetSampleTimeMs(i);
                    if (!name.StartsWith("Idle", StringComparison.Ordinal) && !name.StartsWith("Semaphore.WaitForSignal", StringComparison.Ordinal))
                    {
                        top.Busy += ms;
                        top.Tops[name] = (top.Tops.TryGetValue(name, out double v) ? v : 0) + ms;
                    }
                    i = SkipSubtree(raw, i);
                }
                list.Add(top);
            }
            return list;
        }

        /// <summary>The index after sample <paramref name="i"/>'s subtree.</summary>
        static int SkipSubtree(RawFrameDataView raw, int i)
        {
            int pending = raw.GetSampleChildrenCount(i);
            i++;
            while (pending > 0 && i < raw.sampleCount)
            {
                pending += raw.GetSampleChildrenCount(i) - 1;
                i++;
            }
            return i;
        }

        static void DumpThread(StringBuilder report, int frame, int thread, int depth, float min)
        {
            using var view = ProfilerDriver.GetHierarchyFrameDataView(frame, thread, HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName, HierarchyFrameDataView.columnTotalTime, false);
            if (view == null || !view.valid) return;
            report.AppendLine($"   [{view.threadGroupName}/{view.threadName}]");
            Dump(report, view, view.GetRootItemID(), 0, depth, min);
        }

        static void Dump(StringBuilder report, HierarchyFrameDataView view, int id, int level, int depth, float min)
        {
            if (level >= depth) return;
            var children = new List<int>();
            view.GetItemChildren(id, children);
            foreach (int child in children)
            {
                float ms = view.GetItemColumnDataAsFloat(child, HierarchyFrameDataView.columnTotalTime);
                if (ms < min) continue;
                float self = view.GetItemColumnDataAsFloat(child, HierarchyFrameDataView.columnSelfTime);
                int calls = (int)view.GetItemColumnDataAsFloat(child, HierarchyFrameDataView.columnCalls);
                report.Append(' ', 4 + level * 2).Append(view.GetItemName(child)).Append(' ').Append(ms.ToString("F2", CultureInfo.InvariantCulture))
                    .Append(" ms (self ").Append(self.ToString("F2", CultureInfo.InvariantCulture)).Append(calls > 1 ? $", {calls} calls" : "").Append(")\n");
                Dump(report, view, child, level + 1, depth, min);
            }
        }

        static float Num(Dictionary<string, string> args, string name, float fallback) =>
            args.TryGetValue(name, out string text) && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

        static string F(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);

        static string Csv(string s) => s.Contains(',') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
