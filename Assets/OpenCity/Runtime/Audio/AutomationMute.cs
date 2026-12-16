using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OpenCity.Audio
{
    /// <summary>
    /// Keeps automated runs silent: a test editor (tools/unity-run.mjs), a smoke player (OpenCity's gpu-run) or anything
    /// else our tooling starts never plays game audio into the user's speakers or headset (2026-12-15: a hidden PlayMode
    /// editor was audible). A person who starts the game or the editor normally still hears it.
    ///
    /// A run is automated (<see cref="Decide"/>, first match wins):
    ///   off  -opencity-unmute anywhere on the command line, or OPENCITY_MUTE=0: never muted (a test that must hear audio)
    ///   on   -opencity-mute anywhere on the command line, or OPENCITY_MUTE=1/true/yes (unity-run sets it for every editor)
    ///   on   batch mode (-batchmode, -nographics, -headless): every unity-run editor job
    ///   on   -runTests (a test-runner editor started from a command line, batch or not)
    ///   off  --interactive outside a private desktop (OPENCITY_DESKTOP unset): a person drives the smoke player in a
    ///        window (`-- --smoke --interactive`) and hears it
    ///   on   --smoke (the player smoke harness, <see cref="OpenCity.Smoke.SmokeArgs"/>), wherever gpu-run starts it
    ///   on   OPENCITY_DESKTOP set: the process was started on a private desktop by private-desktop.ps1 (gpu-run's
    ///        OpenCitySmoke-*, unity-run's OpenCityUnityRun-*), which nobody can see or hear
    /// Muted means AudioListener.volume = 0 before the first scene loads and again after every scene load; in the editor
    /// also as scripts load and on every Play Mode entry (OpenCity.EditorTools.AutomationMuteEditor). The editor's master
    /// mute (EditorUtility.audioMasterMute) is never touched: it is one per-user registry value shared by every Unity
    /// editor, so a killed or concurrent test editor would leave the user's own editors muted. AudioListener.pause is
    /// left alone (the pause menu sets it), so sources still play and a test that checks isPlaying or time still sees
    /// them run; nothing reaches the device.
    ///
    /// Game code never writes AudioListener.volume itself: a volume setting goes through <see cref="SetMasterVolume"/>,
    /// which keeps an automated run at 0 (an EditMode test fails on a direct write anywhere under Assets/OpenCity).
    /// </summary>
    public static class AutomationMute
    {
        public const string MuteFlag = "-opencity-mute";
        public const string UnmuteFlag = "-opencity-unmute";
        public const string MuteVariable = "OPENCITY_MUTE";
        /// <summary>Set by private-desktop.ps1 (OpenCity and OpenCityUnity) to the private desktop's name.</summary>
        public const string DesktopVariable = "OPENCITY_DESKTOP";

        /// <summary>The mute decision for one process: muted or not, and why (logged once).</summary>
        public readonly struct Decision
        {
            public readonly bool Muted;
            public readonly string Reason;
            public Decision(bool muted, string reason) { Muted = muted; Reason = reason; }
            public override string ToString() => $"{(Muted ? "muted" : "audible")} ({Reason})";
        }

        /// <summary>
        /// Pure decision on a command line, an environment lookup and the batch-mode flag (see the class summary).
        /// </summary>
        public static Decision Decide(IList<string> argv, Func<string, string> env, bool batchMode)
        {
            argv ??= Array.Empty<string>();
            string mute = env?.Invoke(MuteVariable)?.Trim();
            if (Has(argv, UnmuteFlag)) return new Decision(false, UnmuteFlag);
            if (IsOff(mute)) return new Decision(false, $"{MuteVariable}={mute}");
            if (Has(argv, MuteFlag)) return new Decision(true, MuteFlag);
            if (IsOn(mute)) return new Decision(true, $"{MuteVariable}={mute}");
            if (batchMode) return new Decision(true, "batch mode");
            if (Has(argv, "-runTests")) return new Decision(true, "-runTests");
            string desktop = env?.Invoke(DesktopVariable);
            if (Has(argv, "--interactive") && string.IsNullOrEmpty(desktop)) return new Decision(false, "--interactive");
            if (Has(argv, "--smoke")) return new Decision(true, "--smoke");
            if (!string.IsNullOrEmpty(desktop)) return new Decision(true, $"private desktop {desktop}");
            return new Decision(false, "interactive");
        }

        static bool Has(IList<string> argv, string flag)
        {
            for (int i = 0; i < argv.Count; i++)
                if (string.Equals(argv[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static bool IsOn(string v) => v != null && (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase));
        static bool IsOff(string v) => v != null && (v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase) || v.Equals("no", StringComparison.OrdinalIgnoreCase));

        static bool decided;
        static Decision current;
        static float wantedVolume = 1f;

        /// <summary>This process's decision (read once from its command line and environment).</summary>
        public static Decision Current
        {
            get
            {
                if (!decided)
                {
                    current = Decide(Environment.GetCommandLineArgs(), Environment.GetEnvironmentVariable, Application.isBatchMode);
                    decided = true;
                }
                return current;
            }
        }

        /// <summary>Is this an automated run that must stay silent?</summary>
        public static bool Active => Current.Muted;

        /// <summary>The master volume game code asked for (a settings menu); an automated run stays at 0 whatever it asks.</summary>
        public static float MasterVolume => wantedVolume;

        /// <summary>The one place game code sets the master volume.</summary>
        public static void SetMasterVolume(float volume)
        {
            wantedVolume = Mathf.Clamp01(volume);
            AudioListener.volume = Active ? 0f : wantedVolume;
        }

        /// <summary>Puts an automated run back at volume 0 (idempotent; no-op for a person's run).</summary>
        public static void Apply()
        {
            if (Active && AudioListener.volume != 0f) AudioListener.volume = 0f;
        }

        static bool logged, hooked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot()
        {
            if (!Active) return;
            Apply();
            if (!hooked) { SceneManager.sceneLoaded += (_, _) => Apply(); hooked = true; }
            if (!logged) { Debug.Log($"[AutomationMute] game audio {Current}: AudioListener.volume = 0"); logged = true; }
        }
    }
}
