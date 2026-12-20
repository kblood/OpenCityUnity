using System;
using System.Collections.Generic;

namespace OpenCity.Hud
{
    /// <summary>
    /// BACKLOG 59: where a crime was just reported (a witness's call went through, or the police saw it), a red diamond
    /// (<see cref="BlipKind.Crime"/>) blinks on the minimap and the pause map for <see cref="Seconds"/> s, then goes. A small fixed
    /// list: a report near one still blinking starts that one again, and past <see cref="Capacity"/> the oldest gives way. Plain
    /// values, no engine calls, so it costs nothing on any tier and an EditMode test can drive it.
    /// </summary>
    public sealed class CrimeBlips
    {
        /// <summary>How long a reported crime blinks (s, game time: it waits while the game is paused).</summary>
        public const float Seconds = 7f;
        /// <summary>Blinks per second, and the share of each blink the blip is lit.</summary>
        public const float BlinkHz = 2f, LitShare = 0.6f;
        /// <summary>Crime blips at once.</summary>
        public const int Capacity = 4;
        /// <summary>A report this close (m) to a crime still blinking is the same place (a burst of shots, a second caller).</summary>
        public const double SamePlace = 20;

        struct Entry { public double X, Z; public float At; }

        readonly Entry[] entries = new Entry[Capacity];
        int count;

        /// <summary>Crimes still blinking (after the last <see cref="Expire"/> or <see cref="Fill"/>).</summary>
        public int Count => count;

        /// <summary>A crime reported at JS-frame <paramref name="x"/>, <paramref name="z"/> at game time <paramref name="now"/>.</summary>
        public void Add(double x, double z, float now)
        {
            int slot = -1;
            for (int i = 0; i < count; i++)
            {
                double dx = entries[i].X - x, dz = entries[i].Z - z;
                if (dx * dx + dz * dz <= SamePlace * SamePlace) { slot = i; break; }
            }
            if (slot < 0 && count < Capacity) slot = count++;
            if (slot < 0)
            {
                slot = 0;
                for (int i = 1; i < count; i++) if (entries[i].At < entries[slot].At) slot = i;
            }
            entries[slot] = new Entry { X = x, Z = z, At = now };
        }

        /// <summary>Drops the crimes reported <see cref="Seconds"/> or more before <paramref name="now"/> (or after it: a clock gone back).</summary>
        public void Expire(float now)
        {
            for (int i = count - 1; i >= 0; i--)
            {
                float age = now - entries[i].At;
                if (age >= 0f && age < Seconds) continue;
                entries[i] = entries[count - 1];
                count--;
            }
        }

        /// <summary>Whether a blip <paramref name="age"/> s old is lit at <paramref name="clock"/> (unscaled s, so it blinks on the paused map too).</summary>
        public static bool Lit(float age, float clock)
        {
            if (age < 0f || age >= Seconds) return false;
            double phase = clock * (double)BlinkHz;
            return phase - Math.Floor(phase) < LitShare;
        }

        /// <summary>Expires the old ones and adds a <see cref="BlipKind.Crime"/> blip for each one lit now.</summary>
        public void Fill(List<MapBlip> into, float now, float clock)
        {
            Expire(now);
            for (int i = 0; i < count; i++)
                if (Lit(now - entries[i].At, clock)) into.Add(new MapBlip { X = entries[i].X, Z = entries[i].Z, Kind = BlipKind.Crime });
        }

        public void Clear() => count = 0;
    }
}
