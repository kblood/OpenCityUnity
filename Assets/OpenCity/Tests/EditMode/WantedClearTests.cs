using System;
using System.Collections.Generic;
using GameSystems.Wanted;
using NUnit.Framework;
using OpenCity.Wanted;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane polish-4: clearing the wanted level (the stars cooled to nothing, a respray out of sight, busted, the hospital, a load) also
    /// stops the witness calls still in progress, so a call about a crime before the clear never lands after it and gives a star again;
    /// a call taken after the clear, for a new crime, goes through. The session's own level (<see cref="CrimeReporter.NewLevel"/>),
    /// engine-free, stepped by hand every 0.1 s with the player standing far from everything.
    /// </summary>
    public class WantedClearTests
    {
        static readonly WantedPoint Scene = new WantedPoint(0, 0, 0), FarAway = new WantedPoint(1000, 0, 1000);
        static readonly WantedObservation Seen = new WantedObservation { HasPosition = true, Position = FarAway };

        sealed class Log
        {
            public readonly List<(string id, CallStop why)> Stopped = new List<(string, CallStop)>();
            public readonly List<WantedReport> Reports = new List<WantedReport>();
            public int Escapes;
            public double EscapedAt = double.NaN;
        }

        static Log Watch(WantedLevel level)
        {
            var log = new Log();
            level.CallStopped += (w, kind, why) => log.Stopped.Add((w.Id, why));
            level.Reported += r => log.Reports.Add(r);
            level.Escaped += () => { log.Escapes++; log.EscapedAt = level.Time; };
            return log;
        }

        /// <summary>Steps <paramref name="level"/> from <paramref name="from"/> s (exclusive) to <paramref name="to"/> s, 0.1 s a step.</summary>
        static void Run(WantedLevel level, double from, double to)
        {
            for (int i = (int)Math.Round(from * 10) + 1; i <= (int)Math.Round(to * 10); i++) level.Tick(i / 10.0, Seen);
        }

        static Witness Walker(string id, double react, double dial, double talk) => new Witness(id, new CallTimeline(react, dial, talk));

        [Test]
        public void EscapingStopsTheCallsStillInProgressButACrimeAfterIsCalledIn()
        {
            var level = CrimeReporter.NewLevel();
            var log = Watch(level);
            level.Witnessed(Crimes.Carjack, Scene, 0); // an officer saw it: a star at once
            Assert.AreEqual(1, level.Stars);
            Run(level, 0, 5);
            Assert.AreEqual(1, level.Stars, "still wanted 5 s on");

            // a new crime while searched for: the walker reacts 4 s, dials 2 s, talks 8 s, so the call would land at 19 s
            Assert.IsTrue(level.Crime(Crimes.Assault, FarAway, new[] { Walker("walker:2#1", 4, 2, 8) }, 5, null, null, null, true));
            Assert.AreEqual(1, level.PendingCount);
            Run(level, 5, 25);
            Assert.AreEqual(1, log.Escapes, "unseen and far away for 12 s, the stars cooled to nothing");
            Assert.Less(log.EscapedAt, 19, "the escape came while the walker was still on the phone");
            CollectionAssert.AreEqual(new[] { ("walker:2#1", CallStop.Other) }, log.Stopped, "the escape stopped the call in progress");
            Assert.AreEqual(0, level.PendingCount);
            Assert.AreEqual(0, level.Stars, "the call about the crime before the escape never landed");
            Assert.AreEqual(WantedState.Clear, level.State);
            Assert.AreEqual(1, log.Reports.Count, "only the officer's report");

            // a crime after the escape is a new one: the same walker takes it in and the call goes through
            Assert.IsTrue(level.Crime(Crimes.Assault, FarAway, new[] { Walker("walker:2#1", 1, 1, 2) }, 25, null, null, null, true), "the walker takes the new crime in");
            Run(level, 25, 30);
            Assert.AreEqual(2, log.Reports.Count, "the call after the clear went through");
            Assert.AreEqual(1, level.Stars, "a star for the new crime");
            Assert.AreEqual(1, log.Stopped.Count, "nothing more stopped");
        }

        [Test]
        public void ClearingTheWantedLevelStopsTheCallsInProgressAndTellsTheCallers()
        {
            var level = CrimeReporter.NewLevel();
            var log = Watch(level);
            level.Witnessed(Crimes.Carjack, Scene, 0);
            Assert.IsTrue(level.Crime(Crimes.Assault, Scene, new[] { Walker("walker:3#1", 2, 2, 4), Walker("walker:4#1", 3, 2, 4) }, 1, null, null, null, true));
            Assert.AreEqual(CrimeReporter.Callers, level.PendingCount, "both callers on it");
            Run(level, 0, 2);

            CrimeReporter.ClearWanted(level); // a respray out of sight, busted, the hospital, a load
            CollectionAssert.AreEquivalent(new[] { ("walker:3#1", CallStop.Other), ("walker:4#1", CallStop.Other) }, log.Stopped,
                "each caller is told (the crowd puts the phone away), not dropped without a word");
            Assert.AreEqual(0, level.PendingCount);
            Assert.AreEqual(0, level.Stars);
            Assert.AreEqual(WantedState.Clear, level.State);
            Run(level, 2, 12);
            Assert.AreEqual(0, level.Stars, "nothing landed after the clear");
            Assert.AreEqual(1, log.Reports.Count, "only the officer's report");

            // a crime after the clear is called in as usual
            Assert.IsTrue(level.Crime(Crimes.Assault, Scene, new[] { Walker("walker:3#1", 1, 1, 2) }, 12, null, null, null, true));
            Run(level, 12, 17);
            Assert.AreEqual(1, level.Stars, "a crime after the clear gives a star");
            Assert.AreEqual(2, log.Reports.Count);
            Assert.AreEqual(2, log.Stopped.Count, "nothing more stopped");
        }
    }
}
