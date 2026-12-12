using System;
using System.Collections.Generic;
using System.Globalization;

namespace OpenCity.Smoke
{
    /// <summary>
    /// Command-line options of the player smoke harness. Everything after the first "--" (or the whole command line when
    /// there is none) is read; "--smoke" turns the harness on. Both "--tier HIGH" and "--tier=HIGH" work; use the "="
    /// form on the farm so the broker can route the job by tier.
    ///   --smoke [route]  --tier NAME  --warmup N  --frames N  --out DIR  --shot NAME  --vsync  --timeout S
    ///   --offscreen      every camera renders into an off-screen "screen" of -screen-width x -screen-height
    ///                    (SmokeDisplay), so the player's window can stay hidden: gpu-run adds it on this PC and starts
    ///                    the player hidden (SW_HIDE); no window shows and the desktop's focus never moves
    ///   --windowed       a normal, shown window (the harness default); perf benches that measure present and frame
    ///                    pacing ask for it, and gpu-run then starts the player shown
    ///   --capture-fps N  Time.captureFramerate: every frame advances game time by 1/N s, whatever the real frame took
    ///   --frame-p95-budget MS  fail (exit 11) when the measured frames' p95 is over MS; 0 turns the check off. The
    ///                    player-crowd route checks 16.6 ms (the §3.1 budget on every tier) unless told otherwise, over its
    ///                    whole route and each of its views (Player.PlayerRoute.Gate), not the first --frames frames
    /// The player's own -screen-width/-screen-height (before "--") are read too: they size the off-screen screen.
    /// Not "--headless": the Unity player reads -headless/--headless anywhere on its command line (after "--" too) as
    /// batch mode on the Null graphics device, so nothing would render.
    /// </summary>
    public sealed class SmokeArgs
    {
        public bool Enabled;
        public string Route = "test-scene";
        public string Tier = null;
        public int Warmup = 300;
        public int Frames = 1200;
        public string Out = "test-results/smoke";
        public string Shot = "shot";
        public bool VSync;
        public float TimeoutSeconds = 600f;
        public bool Offscreen, Windowed;
        public int CaptureFps;
        /// <summary>--frame-p95-budget: the measured frames' p95 limit in ms (0 off; -1 the route's default).</summary>
        public float FrameP95BudgetMs = -1f;
        /// <summary>-screen-width / -screen-height from the player's command line, or the project's default 1920x1080.</summary>
        public int Width = 1920, Height = 1080;
        public readonly List<string> Problems = new List<string>();

        public static SmokeArgs Parse(IList<string> argv)
        {
            var args = new SmokeArgs();
            if (argv == null) return args;
            int start = 0;
            for (int i = 0; i < argv.Count; i++)
            {
                if (argv[i] == "--") { start = i + 1; break; }
            }
            // Unity's -screen-width/-screen-height (before "--"): the size of the window, or of the headless screen.
            for (int i = 0; i + 1 < (start > 0 ? start - 1 : argv.Count); i++)
            {
                if (argv[i] == "-screen-width") args.Width = Int(argv[i + 1], args.Width, "-screen-width", args.Problems, 64);
                else if (argv[i] == "-screen-height") args.Height = Int(argv[i + 1], args.Height, "-screen-height", args.Problems, 64);
            }
            // Unity's own options come before "--"; with no "--" we scan everything, which still only matches our names.
            for (int i = start; i < argv.Count; i++)
            {
                string word = argv[i] ?? string.Empty;
                if (!word.StartsWith("--", StringComparison.Ordinal) || word == "--") continue;
                string name = word.Substring(2);
                string value = null;
                int eq = name.IndexOf('=');
                if (eq >= 0) { value = name.Substring(eq + 1); name = name.Substring(0, eq); }
                bool NextValue(out string v)
                {
                    if (value != null) { v = value; return true; }
                    if (i + 1 < argv.Count && !(argv[i + 1] ?? "").StartsWith("--", StringComparison.Ordinal)) { v = argv[++i]; return true; }
                    v = null; return false;
                }
                switch (name)
                {
                    case "smoke":
                        args.Enabled = true;
                        if (value != null) args.Route = value;
                        else if (i + 1 < argv.Count && !(argv[i + 1] ?? "").StartsWith("-", StringComparison.Ordinal)) args.Route = argv[++i];
                        break;
                    case "tier":
                        if (NextValue(out var tier)) args.Tier = tier.ToUpperInvariant(); else args.Problems.Add("--tier needs a value");
                        break;
                    case "warmup": args.Warmup = Int(NextValue(out var w) ? w : null, args.Warmup, "--warmup", args.Problems, 0); break;
                    case "frames": args.Frames = Int(NextValue(out var f) ? f : null, args.Frames, "--frames", args.Problems, 1); break;
                    case "out": if (NextValue(out var o)) args.Out = o; else args.Problems.Add("--out needs a value"); break;
                    case "shot": if (NextValue(out var s)) args.Shot = s; else args.Problems.Add("--shot needs a value"); break;
                    case "vsync": args.VSync = true; break;
                    case "offscreen": args.Offscreen = true; break;
                    case "windowed": args.Windowed = true; break;
                    case "capture-fps": args.CaptureFps = Int(NextValue(out var cf) ? cf : null, 0, "--capture-fps", args.Problems, 1); break;
                    case "frame-p95-budget":
                        if (NextValue(out var fb) && float.TryParse(fb, NumberStyles.Float, CultureInfo.InvariantCulture, out float budget) && budget >= 0f) args.FrameP95BudgetMs = budget;
                        else args.Problems.Add("--frame-p95-budget needs a number of ms >= 0");
                        break;
                    case "timeout":
                        args.TimeoutSeconds = Int(NextValue(out var t) ? t : null, (int)args.TimeoutSeconds, "--timeout", args.Problems, 10);
                        break;
                }
            }
            if (args.Offscreen && args.Windowed) args.Problems.Add("--offscreen and --windowed exclude each other");
            foreach (char c in args.Shot)
            {
                if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')) { args.Problems.Add("--shot may only use letters, digits, - _ ."); break; }
            }
            return args;
        }

        static int Int(string text, int fallback, string name, List<string> problems, int min)
        {
            if (text != null && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= min) return value;
            problems.Add($"{name} needs an integer >= {min}");
            return fallback;
        }
    }
}
