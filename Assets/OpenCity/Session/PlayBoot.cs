using System;
using System.Collections.Generic;
using OpenCity.Smoke;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Starting OpenCity: a person gets the <see cref="TitleScreen"/> (Continue, New game, Load game), which starts the
    /// <see cref="PlaySession"/>. An automated run (<see cref="Automated"/>) never sees it and goes straight into play as before: a
    /// player without --smoke into a session at once, a smoke run not at all (its route sets the scene up) except "plain-start", which
    /// does nothing but watch the session this very start makes; neither reads or writes the player's saves. In the editor the Play
    /// button stays with the open scene.
    /// </summary>
    public static class PlayBoot
    {
        public const string DesktopVariable = "OPENCITY_DESKTOP";

        public static bool ShouldStart(SmokeArgs args) => !args.Enabled || args.Route == PlainStartRoute.Name;

        /// <summary>
        /// Our tooling started this process, not a person: batch mode (-batchmode, -nographics), -runTests, --smoke (gpu-run's
        /// player smokes), or OPENCITY_DESKTOP set (a private desktop of gpu-run or unity-run). It skips the title screen.
        /// </summary>
        public static bool Automated(IList<string> argv, Func<string, string> env, bool batchMode)
        {
            if (batchMode) return true;
            if (argv != null)
                foreach (string a in argv)
                {
                    if (a == null) continue;
                    if (a.Equals("-batchmode", StringComparison.OrdinalIgnoreCase) || a.Equals("-nographics", StringComparison.OrdinalIgnoreCase)
                        || a.Equals("-runTests", StringComparison.OrdinalIgnoreCase) || a == "--smoke" || a.StartsWith("--smoke=", StringComparison.Ordinal)) return true;
                }
            return !string.IsNullOrEmpty(env?.Invoke(DesktopVariable));
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Application.isEditor) return;
            string[] argv = Environment.GetCommandLineArgs();
            if (!Automated(argv, Environment.GetEnvironmentVariable, Application.isBatchMode)) { TitleScreen.Create(); return; }
            var args = SmokeArgs.Parse(argv);
            if (ShouldStart(args)) PlaySession.Begin(new PlaySession.Options { Unattended = args.Enabled, SaveFolder = GameSaves.AutomationFolder });
        }
    }
}
