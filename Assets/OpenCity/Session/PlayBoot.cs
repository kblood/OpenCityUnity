using System;
using System.Collections;
using OpenCity.Smoke;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Starting OpenCity starts the game: a player without --smoke goes straight into a <see cref="PlaySession"/>. A smoke run does not (its
    /// route sets the scene up), except "plain-start", which does nothing but watch the session this very start makes. In the editor the Play
    /// button stays with the open scene.
    /// </summary>
    public static class PlayBoot
    {
        public static bool ShouldStart(SmokeArgs args) => !args.Enabled || args.Route == PlainStartRoute.Name;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Application.isEditor) return;
            var args = SmokeArgs.Parse(Environment.GetCommandLineArgs());
            if (ShouldStart(args)) PlaySession.Begin(new PlaySession.Options { Unattended = args.Enabled });
        }
    }
}
