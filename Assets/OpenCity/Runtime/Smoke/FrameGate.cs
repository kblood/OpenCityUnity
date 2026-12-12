using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace OpenCity.Smoke
{
    /// <summary>
    /// The frame budget over a whole smoke route and each of its views (lane U7b follow-up 3). Every frame the route plays
    /// goes into the view it is in (a named stretch: a crowd's fill, a look round, a walk, a stop) and into the whole route;
    /// the smoke's own instrumentation frames (a screenshot's read-back and PNG encode, a filmed sequence, a teleport) are
    /// counted apart and left out, as no game frame waits on them. The gate passes when the whole route's p95 and every
    /// view's p95 are at most the budget. Each frame keeps its wall time and, when FrameTimingManager had it, the main
    /// thread's work (less its present wait), the present wait, the render thread and the GPU. Engine-free.
    /// </summary>
    public sealed class FrameGate
    {
        public sealed class View
        {
            public readonly string Name;
            public readonly List<double> Frame = new List<double>(), Main = new List<double>(), PresentWait = new List<double>(),
                Render = new List<double>(), Gpu = new List<double>();
            public View(string name) { Name = name; }
        }

        readonly Dictionary<string, View> views = new Dictionary<string, View>();
        readonly List<string> order = new List<string>();
        readonly List<double> route = new List<double>();
        public double BudgetMs;
        /// <summary>Frames left out as the smoke's own instrumentation.</summary>
        public int Excluded { get; private set; }
        /// <summary>Views with fewer frames than this are reported but not gated (a stretch of a few frames has no p95).</summary>
        public int MinViewFrames = 20;

        public FrameGate(double budgetMs) { BudgetMs = budgetMs; }

        public IReadOnlyList<string> Order => order;
        public IReadOnlyList<double> Route => route;
        public View Get(string name) => views.TryGetValue(name, out var v) ? v : null;

        /// <summary>One frame of view <paramref name="view"/>: wall time (ms) and, where known (NaN otherwise), the threads.</summary>
        public void Add(string view, double frameMs, double mainMs = double.NaN, double presentWaitMs = double.NaN, double renderMs = double.NaN, double gpuMs = double.NaN)
        {
            if (double.IsNaN(frameMs) || double.IsInfinity(frameMs)) return;
            view = string.IsNullOrEmpty(view) ? "route" : view;
            if (!views.TryGetValue(view, out var v)) { v = new View(view); views[view] = v; order.Add(view); }
            v.Frame.Add(frameMs);
            route.Add(frameMs);
            if (!double.IsNaN(mainMs)) v.Main.Add(mainMs);
            if (!double.IsNaN(presentWaitMs)) v.PresentWait.Add(presentWaitMs);
            if (!double.IsNaN(renderMs)) v.Render.Add(renderMs);
            if (!double.IsNaN(gpuMs)) v.Gpu.Add(gpuMs);
        }

        /// <summary>A frame of the smoke's own (a shot, a sequence, a teleport): counted, not gated.</summary>
        public void Exclude() => Excluded++;

        public FrameStats.Summary Whole => FrameStats.Summarize(route);

        /// <summary>The views over budget (p95 &gt; budget with at least <see cref="MinViewFrames"/> frames), in route order.</summary>
        public List<string> FailingViews()
        {
            var bad = new List<string>();
            if (BudgetMs <= 0) return bad;
            foreach (var name in order)
            {
                var v = views[name];
                if (v.Frame.Count < MinViewFrames) continue;
                if (FrameStats.Summarize(v.Frame).P95 > BudgetMs) bad.Add(name);
            }
            return bad;
        }

        /// <summary>Whether the whole route and every gated view are within budget (true when the budget is off).</summary>
        public bool Passes(out string problem)
        {
            problem = null;
            if (BudgetMs <= 0 || route.Count == 0) return true;
            var whole = Whole;
            var bad = FailingViews();
            if (whole.P95 <= BudgetMs && bad.Count == 0) return true;
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            if (whole.P95 > BudgetMs) sb.Append(string.Format(inv, "route frame p95 {0:0.00} ms over the {1:0.0} ms budget", whole.P95, BudgetMs));
            foreach (var name in bad)
            {
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(string.Format(inv, "view {0} p95 {1:0.00} ms", name, FrameStats.Summarize(views[name].Frame).P95));
            }
            problem = sb.ToString();
            return false;
        }

        static string Stat(List<double> l)
        {
            var s = FrameStats.Summarize(l);
            if (s.Count == 0) return "null";
            return string.Format(CultureInfo.InvariantCulture, "{{\"n\":{0},\"mean\":{1:0.000},\"p50\":{2:0.000},\"p95\":{3:0.000},\"p99\":{4:0.000},\"max\":{5:0.000}}}",
                s.Count, s.Mean, s.P50, s.P95, s.P99, s.Max);
        }

        /// <summary>"frameGate": the budget, the whole route, the excluded frames and per view frame / main / present wait /
        /// render / GPU summaries with each view's verdict.</summary>
        public string Json()
        {
            var inv = CultureInfo.InvariantCulture;
            var whole = Whole;
            var bad = FailingViews();
            var sb = new StringBuilder();
            sb.Append(string.Format(inv, "{{\"budgetMs\":{0:0.0},\"ok\":{1},\"route\":{2},\"routeOver33Ms\":{3},\"excludedFrames\":{4},\"minViewFrames\":{5},\"views\":{{",
                BudgetMs, Passes(out _) ? "true" : "false", Stat(route), whole.Over33Ms, Excluded, MinViewFrames));
            bool first = true;
            foreach (var name in order)
            {
                var v = views[name];
                if (!first) sb.Append(',');
                first = false;
                bool gated = v.Frame.Count >= MinViewFrames;
                sb.Append(string.Format(inv, "\"{0}\":{{\"gated\":{1},\"ok\":{2},\"frame\":{3},\"mainWork\":{4},\"presentWait\":{5},\"renderThread\":{6},\"gpu\":{7}}}",
                    name, gated ? "true" : "false", bad.Contains(name) ? "false" : "true", Stat(v.Frame), Stat(v.Main), Stat(v.PresentWait), Stat(v.Render), Stat(v.Gpu)));
            }
            sb.Append("}}");
            return sb.ToString();
        }
    }
}
