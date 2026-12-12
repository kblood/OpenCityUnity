using System;
using System.Collections;
using System.Collections.Generic;

namespace OpenCity.Smoke
{
    /// <summary>
    /// Named smoke routes (the "route" in <c>--smoke ROUTE</c>). A feature registers its route from a
    /// <c>[RuntimeInitializeOnLoadMethod]</c>; the harness runs it after the tier is applied and before the warm-up, so the
    /// route sets the scene up (builds, places the camera, takes its shots) and leaves the camera where the frame-time
    /// measurement should happen. A route that is not registered (the default "test-scene") measures the scene as loaded.
    /// </summary>
    public static class SmokeRoutes
    {
        static readonly Dictionary<string, Func<SmokeRouteContext, IEnumerator>> routes = new Dictionary<string, Func<SmokeRouteContext, IEnumerator>>();

        public static void Register(string name, Func<SmokeRouteContext, IEnumerator> route) => routes[name] = route;

        public static bool TryGet(string name, out Func<SmokeRouteContext, IEnumerator> route) => routes.TryGetValue(name ?? "", out route);

        public static IEnumerable<string> Names => routes.Keys;
    }

    /// <summary>What a route can use: the output folder, its own command-line options, shots, notes and a failure.</summary>
    public sealed class SmokeRouteContext
    {
        public readonly string OutDir;
        public readonly IList<string> CommandLine;
        readonly Func<string, ShotResult> shot;

        public readonly List<ShotResult> Shots = new List<ShotResult>();
        public readonly List<KeyValuePair<string, string>> Notes = new List<KeyValuePair<string, string>>();
        public int FailCode;
        public string Problem;
        /// <summary>The route's own numbers as a raw JSON value (an object); the harness writes it to results.json as "route".</summary>
        public string Json;

        public SmokeRouteContext(string outDir, IList<string> commandLine, Func<string, ShotResult> shot)
        {
            OutDir = outDir;
            CommandLine = commandLine;
            this.shot = shot;
        }

        /// <summary>Writes OUT/NAME.png from the frame on screen; yield a <c>WaitForEndOfFrame</c> right before calling it.</summary>
        public ShotResult Shot(string name)
        {
            var result = shot(name);
            Shots.Add(result);
            return result;
        }

        public void Note(string key, string value) => Notes.Add(new KeyValuePair<string, string>(key, value));

        public void Fail(int code, string problem)
        {
            if (Problem != null) return;
            FailCode = code;
            Problem = problem;
        }

        /// <summary>A route option, <c>--name value</c> or <c>--name=value</c> after the first "--" (null when absent).</summary>
        public string Option(string name)
        {
            int start = 0;
            for (int i = 0; i < CommandLine.Count; i++) if (CommandLine[i] == "--") { start = i + 1; break; }
            for (int i = start; i < CommandLine.Count; i++)
            {
                string word = CommandLine[i] ?? "";
                if (word == "--" + name) return i + 1 < CommandLine.Count && !(CommandLine[i + 1] ?? "").StartsWith("--", StringComparison.Ordinal) ? CommandLine[i + 1] : "";
                if (word.StartsWith("--" + name + "=", StringComparison.Ordinal)) return word.Substring(name.Length + 3);
            }
            return null;
        }

        public bool Flag(string name) => Option(name) != null;
    }

    public struct ShotResult
    {
        public string Name, File, Method, Problem;
        public int Width, Height;
        public double MeanLuma, NonBlackFraction;
    }
}
