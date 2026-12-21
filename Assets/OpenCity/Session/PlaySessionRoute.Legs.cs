using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane test-diet: one leg at a time, and no waiting that proves nothing.
    /// The end-to-end smokes run once per game version (tools/version-run.mjs). A lane that changed something a player sees may look at its own leg:
    /// <c>node tools/play-smoke.mjs --legs=dealer</c>, which starts this route with <c>--legs=</c> and <c>--via=play-smoke</c>. Without
    /// <c>--via</c> the route refuses to run (exit 2), so nobody starts a whole group by an old command line.
    /// </summary>
    public static partial class PlaySessionRoute
    {
        /// <summary>The exit code of a run that did not come through tools/play-smoke.mjs.</summary>
        public const int RefusedCode = 2;

        /// <summary>The legs that only run after another (they use its car, its street or its star): --legs brings those along.</summary>
        public static readonly Dictionary<string, string[]> Needs = new Dictionary<string, string[]>
        {
            ["settings"] = new[] { "walk" },
            ["harm"] = new[] { "weapons" },
            ["map"] = new[] { "car" },
            ["upright"] = new[] { "car" },
            ["mission"] = new[] { "car" },
            ["mission-save"] = new[] { "mission" },
            ["rotor"] = new[] { "escalate" },
            ["jackmove"] = new[] { "jack" },
        };

        /// <summary>What a run started past tools/play-smoke.mjs is told; null when it came through it.</summary>
        public static string Refusal(string via) => via == "play-smoke" ? null
            : "play-session runs only through tools/play-smoke.mjs (end-to-end smokes run once per game version): "
              + "node tools/play-smoke.mjs --legs=<your leg> looks at one leg on HIGH, node tools/version-run.mjs is the whole run for a new version";

        /// <summary>The leg keys to leave out so that only <paramref name="legs"/> (comma list) and the legs they need run; null when one is unknown.</summary>
        public static HashSet<string> SkipForLegs(string legs, out string[] chosen)
        {
            chosen = legs.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(k => k.Trim().ToLowerInvariant()).Distinct().ToArray();
            var all = new HashSet<string>(Groups.SelectMany(g => g.Keys));
            if (chosen.Length == 0 || chosen.Any(k => !all.Contains(k))) return null;
            var keep = new HashSet<string>();
            void Keep(string key)
            {
                if (!keep.Add(key) || !Needs.TryGetValue(key, out var before)) return;
                foreach (string b in before) Keep(b);
            }
            foreach (string key in chosen) Keep(key);
            all.ExceptWith(keep);
            return all;
        }

        sealed partial class Play
        {
            /// <summary>How much faster the game runs while the player's vehicle only waits (a red, a queue): a physics step stays 1/50 s,
            /// so there are more of them in a frame; the traffic, its signals and the walkers go at the same rate.</summary>
            const float HurryScale = 4f;
            /// <summary>The vehicle stands this long (s) at normal speed first: that it stops and stays is what the wait can show.</summary>
            const float HurryAfter = 2f;
            float stoodSince = -1f;

            /// <summary>Once a frame while a pilot drives: fast while it stands in its wait, normal the frame it may go.</summary>
            void HurryWait(bool waiting)
            {
                if (!waiting) { stoodSince = -1f; Hurry(false); return; }
                if (stoodSince < 0f) stoodSince = Time.time;
                if (Time.time - stoodSince > HurryAfter) Hurry(true);
            }

            void Hurry(bool on)
            {
                if (meter.Fast == on || Time.timeScale <= 0f) return; // paused: the menu sets the clock
                meter.Fast = on;
                Time.timeScale = on ? HurryScale : 1f;
                s.Runner.TimeScale = on ? HurryScale : 1f;
            }

            /// <summary>
            /// Harm and the deaths where there are walkers to hit. After the weapons leg every walker near runs or cowers: both legs then looked for
            /// one for 27 s and 46 s, found none and checked nothing, in every run looked at. They go to a calm street first, as the mugging does,
            /// and back.
            /// </summary>
            IEnumerator<object> AmongCalmWalkers(Func<System.Collections.IEnumerator> leg)
            {
                Vector3 home = s.Motor.transform.position;
                float homeYaw = s.Motor.transform.eulerAngles.y;
                yield return CalmStreet(home);
                if (!Failed) yield return leg();
                if (Failed || Vector3.Distance(s.Motor.transform.position, home) <= 2f) yield break;
                s.Motor.Teleport(home + Vector3.up * 0.05f, homeYaw);
                yield return rig.Seconds(0.5f);
            }
        }
    }
}
