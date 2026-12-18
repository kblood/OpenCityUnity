using System;
using GameSystems.PlayerState;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// The player at zero health (BACKLOG 14), in every build: the "DOWN" screen (<see cref="Screen"/>) for the browser's
    /// <see cref="HospitalRules.DownSeconds"/> (1.8 s, DEATH_DELAY), a fade to black, then <see cref="Respawn"/> (the host puts him at
    /// the nearest hospital, takes the bill and clears the wanted level), full health, black a little longer and a fade back in.
    /// <see cref="Downed"/> when he goes down (the host takes the controls), <see cref="Revived"/> once the screen is clear (it gives
    /// them back). The debug hit stays development-only: F8 hits for <see cref="PlaySession.DebugHit"/> in development builds
    /// (Debug.isDebugBuild, the editor included); <see cref="DevelopmentOverride"/> lets a test or a smoke pick either.
    /// </summary>
    public sealed class DownedPlayer
    {
        public static readonly float DownSeconds = (float)HospitalRules.DownSeconds;
        public const float ScreenIn = 0.35f, FadeOutSeconds = 0.8f, BlackSeconds = 0.5f, FadeInSeconds = 0.8f;

        /// <summary>null: the build decides (Debug.isDebugBuild); true or false: as if a development or a release build.</summary>
        public static bool? DevelopmentOverride;
        public static bool DevelopmentBuild => DevelopmentOverride ?? Debug.isDebugBuild;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => DevelopmentOverride = null;

        public enum Phase { Up, Screen, FadeOut, Black, FadeIn }

        readonly Vitals vitals;
        /// <summary>The player has gone down (the host takes his controls).</summary>
        public Action Downed;
        /// <summary>The screen is black: the host moves him to the hospital (and bills him). Full health follows.</summary>
        public Action Respawn;
        /// <summary>The screen is clear again (the host gives the controls back).</summary>
        public Action Revived;
        public Phase State { get; private set; }
        /// <summary>How black the screen is (0..1).</summary>
        public float Fade { get; private set; }
        /// <summary>How much of the DOWN screen shows (0..1): the title and the tint, on top of the black until the respawn.</summary>
        public float Screen { get; private set; }
        public bool Down => State != Phase.Up;
        public int Deaths { get; private set; }
        public int Respawns { get; private set; }
        public int DebugHits { get; private set; }
        float t;

        public DownedPlayer(Vitals vitals) => this.vitals = vitals ?? throw new ArgumentNullException(nameof(vitals));

        /// <param name="debugKey">F8 was pressed this frame (and the player has the controls).</param>
        public void Tick(bool debugKey, float dt)
        {
            if (DevelopmentBuild && debugKey && State == Phase.Up)
            {
                vitals.Damage(PlaySession.DebugHit, "debug");
                DebugHits++;
            }
            t += dt;
            switch (State)
            {
                case Phase.Up:
                    Fade = 0f;
                    Screen = 0f;
                    if (!vitals.Dead) return;
                    Go(Phase.Screen);
                    Deaths++;
                    Debug.Log("[session] health ran out: DOWN, to the hospital");
                    Downed?.Invoke();
                    break;
                case Phase.Screen:
                    Screen = Mathf.Clamp01(t / ScreenIn);
                    if (t >= DownSeconds) Go(Phase.FadeOut);
                    break;
                case Phase.FadeOut:
                    Screen = 1f;
                    Fade = Mathf.Clamp01(t / FadeOutSeconds);
                    if (t < FadeOutSeconds) break;
                    Fade = 1f;
                    Go(Phase.Black);
                    Respawn?.Invoke();
                    vitals.Restore();
                    Respawns++;
                    break;
                case Phase.Black:
                    Fade = 1f;
                    Screen = 1f - Mathf.Clamp01(t / BlackSeconds);
                    if (t >= BlackSeconds) Go(Phase.FadeIn);
                    break;
                case Phase.FadeIn:
                    Screen = 0f;
                    Fade = 1f - Mathf.Clamp01(t / FadeInSeconds);
                    if (t < FadeInSeconds) break;
                    Fade = 0f;
                    Go(Phase.Up);
                    Revived?.Invoke();
                    break;
            }
        }

        void Go(Phase next)
        {
            State = next;
            t = 0f;
        }
    }
}
