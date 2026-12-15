using System;
using System.Collections;
using OpenCity.Smoke;
using OpenCity.TwoWheel.Ride;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    /// <summary>
    /// Smoke route plain-start: proves that starting the game reaches the session. The route starts nothing: <see cref="PlayBoot"/> has made
    /// the session as it does for a player who starts the exe (the headless guard wants a --smoke on every player of ours, so the
    /// one difference is that this run has it; PlayBootTests has the case without). It waits until the session hands over the controls,
    /// checks that everything is there, walks with W, opens the pause menu and closes it, and leaves the player standing for the measured frames.
    /// </summary>
    public static class PlainStartRoute
    {
        public const string Name = "plain-start";
        const int FailCode = 10;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => SmokeRoutes.Register(Name, ctx => PlaySession.Flat(Run(ctx)));

        static IEnumerator Run(SmokeRouteContext ctx)
        {
            var session = PlaySession.Active;
            if (session == null) { ctx.Fail(FailCode, "starting the game made no session"); yield break; }
            var rig = new BikeRouteRig(ctx) { Tag = "session" };
            rig.LiveInput();
            yield return rig.Shot("plain-01-loading");
            for (float until = Time.realtimeSinceStartup + 180f; !session.Ready && session.Problem == null && Time.realtimeSinceStartup < until;) yield return null;
            if (!session.Ready) { ctx.Fail(session.Code != 0 ? session.Code : FailCode, session.Problem ?? "the session was not ready in 180 s"); yield break; }
            rig.Motor = session.Motor;
            rig.Cam = session.City.Cam;
            var meter = SessionMeter.Create(session);
            yield return rig.Seconds(0.5f);
            foreach (string missing in PlaySessionRoute.Missing(session)) ctx.Fail(FailCode, missing);
            yield return rig.Shot("plain-02-ready");
            Vector3 from = session.Motor.transform.position;
            rig.Keys(Key.W);
            yield return rig.Seconds(2f);
            rig.Keys();
            float walked = Vector3.Distance(from, session.Motor.transform.position);
            if (walked < 2f) ctx.Fail(FailCode, FormattableString.Invariant($"W for 2 s moved the player {walked:0.00} m"));
            yield return PlaySessionRoute.Pause(session, rig, ctx, "plain-03-paused");
            yield return rig.Seconds(1f);
            yield return rig.Shot("plain-04-playing");
            if (meter.ExceptionCount + meter.ErrorCount > 0) ctx.Fail(1, string.Join("; ", meter.Errors));
            ctx.Note("walkedM", walked.ToString("0.00", BikeRouteRig.Inv));
            ctx.Note("startSeconds", session.StartSeconds.ToString("0.0", BikeRouteRig.Inv));
            ctx.Json = meter.Json();
            Debug.Log("[session] " + ctx.Json);
        }
    }
}
