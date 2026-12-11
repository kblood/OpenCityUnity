using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace OpenCity.Look
{
    /// <summary>
    /// Times the player loop for the streaming walk, so a slow frame names where its time went. A marker runs before every
    /// system of the top-level phases (Initialization, EarlyUpdate, FixedUpdate, PreUpdate, Update, PreLateUpdate,
    /// PostLateUpdate): a phase's time runs from its first marker to the next phase's, and a system's from its marker to the
    /// next one, so each frame also names its two slowest systems (EarlyUpdate.UpdatePreloading holds the scene loads'
    /// integration and activation, FixedUpdate.PhysicsFixedUpdate the physics, PostLateUpdate.FinishFrameRendering the
    /// rendering). PostLateUpdate's last system runs on to the next frame's first marker (the wait for the present lands
    /// there). A phase that did not run (no fixed step) reads 0; a fixed system that ran several steps adds them up.
    /// Also the frame's garbage collections and the managed heap after it. Works in a release player (no profiler needed).
    /// </summary>
    public static class FramePhases
    {
        public static readonly string[] Names = { "init", "early", "fixed", "pre", "update", "prelate", "postlate" };
        static readonly Type[] Phases =
            { typeof(Initialization), typeof(EarlyUpdate), typeof(FixedUpdate), typeof(PreUpdate), typeof(Update), typeof(PreLateUpdate), typeof(PostLateUpdate) };

        static readonly long[] marks = new long[Phases.Length];
        static readonly double[] last = new double[Phases.Length];
        static readonly List<string> systemNames = new List<string>();
        static double[] systemMs = Array.Empty<double>();
        static long previous;
        static int previousSystem = -1;
        static int gcAtFrame;
        static PlayerLoopSystem saved;

        public static bool Installed { get; private set; }
        /// <summary>The last whole frame's phase times, ms, in <see cref="Names"/>' order.</summary>
        public static double[] Last => last;
        /// <summary>The last whole frame's slowest player loop system ("Phase.System") and its time, ms.</summary>
        public static string LastWorst { get; private set; } = "";
        public static double LastWorstMs { get; private set; }
        /// <summary>The last whole frame's second slowest system and its time, ms.</summary>
        public static string LastSecond { get; private set; } = "";
        public static double LastSecondMs { get; private set; }
        /// <summary>Gen-0 collections in the last whole frame.</summary>
        public static int LastGc { get; private set; }
        /// <summary>The managed heap in use at the start of this frame, MB.</summary>
        public static double HeapMb { get; private set; }

        public static void Install()
        {
            if (Installed) return;
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            saved = loop;
            var subs = loop.subSystemList;
            if (subs == null) return;
            systemNames.Clear();
            var next = new PlayerLoopSystem[subs.Length];
            for (int i = 0; i < subs.Length; i++)
            {
                next[i] = subs[i];
                int phase = Array.IndexOf(Phases, subs[i].type);
                if (phase < 0) continue;
                var inner = subs[i].subSystemList ?? Array.Empty<PlayerLoopSystem>();
                var withMarkers = new List<PlayerLoopSystem>(inner.Length * 2 + 1);
                if (inner.Length == 0)
                {
                    int k = systemNames.Count, p = phase;
                    systemNames.Add(subs[i].type.Name);
                    withMarkers.Add(new PlayerLoopSystem { type = typeof(FramePhases), updateDelegate = () => Mark(p, k) });
                }
                for (int j = 0; j < inner.Length; j++)
                {
                    int k = systemNames.Count, p = j == 0 ? phase : -1;
                    systemNames.Add(subs[i].type.Name + "." + (inner[j].type != null ? inner[j].type.Name : "?"));
                    withMarkers.Add(new PlayerLoopSystem { type = typeof(FramePhases), updateDelegate = () => Mark(p, k) });
                    withMarkers.Add(inner[j]);
                }
                next[i].subSystemList = withMarkers.ToArray();
            }
            loop.subSystemList = next;
            systemMs = new double[systemNames.Count];
            Array.Clear(marks, 0, marks.Length);
            previous = 0;
            previousSystem = -1;
            gcAtFrame = GC.CollectionCount(0);
            PlayerLoop.SetPlayerLoop(loop);
            Installed = true;
        }

        public static void Uninstall()
        {
            if (!Installed) return;
            PlayerLoop.SetPlayerLoop(saved);
            Installed = false;
        }

        /// <summary>The marker before system <paramref name="system"/>; <paramref name="phase"/> is its phase when it is the phase's first, else -1.</summary>
        static void Mark(int phase, int system)
        {
            long now = Stopwatch.GetTimestamp();
            double toMs = 1000.0 / Stopwatch.Frequency;
            if (previousSystem >= 0) systemMs[previousSystem] += (now - previous) * toMs;
            previous = now;
            previousSystem = system;
            if (phase == 0)
            {
                // A new frame: the last one is whole. Each phase that ran ends where the next one to run began.
                for (int p = 0; p < marks.Length; p++)
                {
                    if (marks[p] == 0) { last[p] = 0; continue; }
                    long end = now;
                    for (int q = p + 1; q < marks.Length; q++) if (marks[q] != 0) { end = marks[q]; break; }
                    last[p] = (end - marks[p]) * toMs;
                }
                int worst = -1, second = -1;
                for (int s = 0; s < systemMs.Length; s++)
                {
                    if (worst < 0 || systemMs[s] > systemMs[worst]) { second = worst; worst = s; }
                    else if (second < 0 || systemMs[s] > systemMs[second]) second = s;
                }
                LastWorst = worst >= 0 ? systemNames[worst] : "";
                LastWorstMs = worst >= 0 ? systemMs[worst] : 0;
                LastSecond = second >= 0 ? systemNames[second] : "";
                LastSecondMs = second >= 0 ? systemMs[second] : 0;
                Array.Clear(systemMs, 0, systemMs.Length);
                int gc = GC.CollectionCount(0);
                LastGc = gc - gcAtFrame;
                gcAtFrame = gc;
                HeapMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
                Array.Clear(marks, 0, marks.Length);
                marks[0] = now;
                return;
            }
            // FixedUpdate may run several steps a frame: its time starts at the first.
            if (phase > 0 && marks[phase] == 0) marks[phase] = now;
        }
    }
}
