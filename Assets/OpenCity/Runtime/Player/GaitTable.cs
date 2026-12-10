using System;
using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// The locomotion clips of the 1D blend tree (threshold = the ground speed the clip was made for), with the numbers that turn
    /// a ground speed into the playback rate that keeps planted feet still: Unity blends the poses (stride) and the cycle
    /// durations of the two neighbouring clips with the same weights, so the blended animation travels
    /// lerp(stride) / lerp(duration) per second; the state's speed multiplier is the actual speed over that.
    /// Filled by the editor builder from player-locomotion.json (tools/character/bake-clips.mjs).
    /// </summary>
    [Serializable]
    public sealed class GaitTable
    {
        [Serializable]
        public struct Gait
        {
            public string clip;
            public float speed;    // m/s, the blend threshold
            public float duration; // s per cycle
            public float stride;   // m per cycle
        }

        public Gait[] gaits = Array.Empty<Gait>();
        /// <summary>Lowest and highest playback rate the motor asks for (a start from rest, a speed past the last clip).</summary>
        public float minRate = 0.35f, maxRate = 1.6f;

        public bool Valid => gaits != null && gaits.Length > 0;

        /// <summary>Ground speed of the blended locomotion animation at blend parameter <paramref name="speed"/> (rate 1).</summary>
        public float AnimatedSpeed(float speed)
        {
            if (!Valid) return speed;
            if (speed <= gaits[0].speed) return gaits[0].stride / gaits[0].duration;
            for (int i = 0; i + 1 < gaits.Length; i++)
            {
                var a = gaits[i];
                var b = gaits[i + 1];
                if (speed <= b.speed)
                {
                    float w = (speed - a.speed) / Mathf.Max(1e-4f, b.speed - a.speed);
                    return Mathf.Lerp(a.stride, b.stride, w) / Mathf.Lerp(a.duration, b.duration, w);
                }
            }
            var last = gaits[gaits.Length - 1];
            return last.stride / last.duration;
        }

        /// <summary>Cycle length (s, rate 1) of the blended locomotion animation at blend parameter <paramref name="speed"/>.</summary>
        public float Duration(float speed)
        {
            if (!Valid) return 1f;
            if (speed <= gaits[0].speed) return gaits[0].duration;
            for (int i = 0; i + 1 < gaits.Length; i++)
            {
                var a = gaits[i];
                var b = gaits[i + 1];
                if (speed <= b.speed) return Mathf.Lerp(a.duration, b.duration, (speed - a.speed) / Mathf.Max(1e-4f, b.speed - a.speed));
            }
            return gaits[gaits.Length - 1].duration;
        }

        /// <summary>Playback rate for the locomotion state so the animated feet travel at <paramref name="speed"/>.</summary>
        public float Rate(float speed)
        {
            float animated = AnimatedSpeed(speed);
            return animated > 1e-4f ? Mathf.Clamp(speed / animated, minRate, maxRate) : 1f;
        }
    }
}
