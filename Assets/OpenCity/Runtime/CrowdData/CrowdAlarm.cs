using System;
using System.Collections.Generic;
using GameSystems.Crowd;

namespace OpenCity.CrowdData
{
    /// <summary>
    /// Lane shooting (BACKLOG 10): a danger the crowd hears, a gunshot (or later an explosion): every walker within the radius
    /// runs along the sidewalks away from it (GameSystems.Crowd's flee, 5.2 s, renewed by each shot), and about one in four
    /// cowers where they stand instead (the sim's "cower" mode, held for <see cref="CowerSeconds"/>; poses are BACKLOG 9).
    /// A walker on a crossing always runs (to the far kerb first). Browser frame, the sim's clock; engine-free, so the crowd
    /// worker applies it on its own thread and dotnet tests run it on the real export.
    /// </summary>
    public sealed class CrowdAlarm
    {
        /// <summary>How long a cowering walker stays down after the last shot it heard (s).</summary>
        public const double CowerSeconds = 4.5;
        /// <summary>The sim's cower window: a flee with less than 1.4 s left is a crouch in place (CrowdSim.Step).</summary>
        const double CowerWindow = 1.35;

        readonly Dictionary<CrowdActor, double> cowering = new Dictionary<CrowdActor, double>();
        int alarms;

        /// <summary>Walkers sent running and cowering in total.</summary>
        public int Fled { get; private set; }
        public int Cowered { get; private set; }
        public int Cowering => cowering.Count;

        /// <summary>One in four walkers cowers (by slot and the alarm's count, so the same people do not always drop).</summary>
        public static bool Cowers(CrowdActor a, int alarm) => ((a.Index * 7 + alarm * 3) & 3) == 0;

        /// <summary>The danger at (<paramref name="x"/>, <paramref name="z"/>) heard within <paramref name="radius"/> metres.
        /// Returns how many walkers reacted.</summary>
        public int Hear(CrowdSim sim, double x, double z, double radius, double now)
        {
            if (sim == null || radius <= 0) return 0;
            alarms++;
            int reacted = 0;
            double r2 = radius * radius;
            foreach (var a in sim.Ambient)
            {
                if (a.Dead || a.Expired) continue;
                double dx = a.X - x, dz = a.Z - z;
                if (dx * dx + dz * dz > r2) continue;
                reacted++;
                // the choice is made once, when the walker first hears it: a runner keeps running, a cowering one stays down
                bool cower = (cowering.ContainsKey(a) || (a.FleeUntil <= now && Cowers(a, alarms))) && !a.OnCrossing;
                if (cower)
                {
                    if (!cowering.ContainsKey(a)) Cowered++;
                    sim.Flee(a, x, z, now);
                    a.FleeUntil = now + CowerWindow;
                    cowering[a] = now + CowerSeconds;
                }
                else
                {
                    if (a.FleeUntil <= now) Fled++;
                    sim.Flee(a, x, z, now);
                }
            }
            return reacted;
        }

        readonly List<CrowdActor> done = new List<CrowdActor>();

        /// <summary>Each tick, before the sim's: keeps the cowering walkers down until their time is up.</summary>
        public void Hold(double now)
        {
            if (cowering.Count == 0) return;
            done.Clear();
            foreach (var kv in cowering)
            {
                var a = kv.Key;
                if (a.Dead || a.Expired || kv.Value <= now) { done.Add(a); continue; }
                if (a.FleeUntil < now + CowerWindow) a.FleeUntil = now + CowerWindow;
            }
            foreach (var a in done) cowering.Remove(a);
        }

        /// <summary>A walker is cowering now.</summary>
        public bool IsCowering(CrowdActor a, double now) => cowering.TryGetValue(a, out double until) && until > now;
    }
}
