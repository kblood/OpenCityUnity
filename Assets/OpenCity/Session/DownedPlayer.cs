using System;
using GameSystems.PlayerState;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Zero health until death and the hospital exist (backlog 14), and the debug hit. Development builds (Debug.isDebugBuild,
    /// the editor included): F9 hits the player for <see cref="PlaySession.DebugHit"/> and zero health is put back on full
    /// health after <see cref="PlaySession.ReviveSeconds"/>, as before. Release builds: no F9, and zero health is no instant
    /// heal: the screen fades to black, the player is put back at the spawn (<see cref="Respawn"/>) on full health, and the
    /// screen fades in. <see cref="DevelopmentOverride"/> lets a test (or a smoke) pick either.
    /// </summary>
    public sealed class DownedPlayer
    {
        public const float FadeOutSeconds = 1.2f, BlackSeconds = 0.5f, FadeInSeconds = 0.8f;

        /// <summary>null: the build decides (Debug.isDebugBuild); true or false: as if a development or a release build.</summary>
        public static bool? DevelopmentOverride;
        public static bool DevelopmentBuild => DevelopmentOverride ?? Debug.isDebugBuild;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => DevelopmentOverride = null;

        readonly Vitals vitals;
        /// <summary>Puts the player back at the spawn (release builds, once the screen is black).</summary>
        public Action Respawn;
        /// <summary>How black the screen is (0..1).</summary>
        public float Fade { get; private set; }
        public bool Down { get; private set; }
        public int Respawns { get; private set; }
        public int DebugHits { get; private set; }
        float deadFor;

        public DownedPlayer(Vitals vitals) => this.vitals = vitals ?? throw new ArgumentNullException(nameof(vitals));

        /// <param name="debugKey">F9 was pressed this frame (and the player has the controls).</param>
        public void Tick(bool debugKey, float dt)
        {
            bool dev = DevelopmentBuild;
            if (dev && debugKey && !Down)
            {
                vitals.Damage(PlaySession.DebugHit, "debug");
                DebugHits++;
            }
            if (!Down)
            {
                Fade = Mathf.MoveTowards(Fade, 0f, dt / FadeInSeconds);
                if (!vitals.Dead) { deadFor = 0f; return; }
                deadFor += dt;
                if (dev)
                {
                    if (deadFor < PlaySession.ReviveSeconds) return;
                    Debug.Log("[session] health ran out: restored (development build; no death or hospital yet)");
                    vitals.Restore();
                    deadFor = 0f;
                    return;
                }
                Down = true;
                deadFor = 0f;
                Debug.Log("[session] health ran out: back to the spawn");
            }
            deadFor += dt;
            Fade = Mathf.Clamp01(deadFor / FadeOutSeconds);
            if (deadFor < FadeOutSeconds + BlackSeconds) return;
            Respawn?.Invoke();
            vitals.Restore();
            Respawns++;
            Down = false;
            deadFor = 0f;
        }
    }
}
