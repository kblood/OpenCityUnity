using System;
using GameSystems.Police;
using GameSystems.Wanted;
using NUnit.Framework;
using OpenCity.Session;
using OpenCity.Wanted;

namespace OpenCity.Tests
{
    /// <summary>
    /// Polish-4 issue 5: a unit searching the wanted area drives past the player standing still on the pavement. The engine-free
    /// <see cref="Sighting"/> with the session's rules and the knowledge-mode <see cref="WantedLevel"/>, fed as
    /// <see cref="PolicePerception"/> feeds them (<see cref="PolicePerception.Fits"/>, an identification handed to
    /// <see cref="WantedLevel.Identify"/>): he is identified when he matches the description and also when nothing is known of him
    /// (an unseen shooting, a first star an officer witnessed); a description he broke unseen still needs a close look, which a
    /// drive-past at search pace does not give.
    /// </summary>
    public class PoliceDrivePastTests
    {
        const string Tan = "tan-jacket", Blue = "blue-jacket";
        const double Dt = 1.0 / 60;
        /// <summary>Search pace on a 50 km/h street (m/s), and the player this far off the car's line (m).</summary>
        static readonly double Speed = PoliceRules.SearchPace * 13.9;
        const double Lateral = 5;

        static readonly WantedPoint Me = new WantedPoint(0, 0, 0);
        double now;

        /// <summary>The session's wanted level in knowledge mode, searching round the player (the report done, a unit on scene).</summary>
        WantedLevel Searching(Action<WantedLevel> start, string wears)
        {
            now = 0;
            var level = new WantedLevel(rangeScale: CrimeReporter.RealCityRangeScale) { Knowledge = true };
            start(level);
            var seen = new WantedObservation { HasPosition = true, Position = Me, Look = wears };
            for (int i = 0; i < 120; i++) { now += Dt; level.Tick(now, seen); }
            level.OnScene(now);
            for (int i = 0; i < 120; i++) { now += Dt; level.Tick(now, seen); }
            Assert.AreEqual(WantedState.Search, level.State, "searching the area");
            Assert.IsTrue(level.InArea(Me), "he stands in the area");
            return level;
        }

        /// <summary>A police car drives along +z from 80 m before him to 40 m past, eyes clear; true when it identified him (the
        /// identification handed to the wanted level as <see cref="PolicePerception"/> does, on foot with his clothes).</summary>
        bool DrivePast(WantedLevel level, string wears, out double closeLook)
        {
            var rules = PerceptionRules.Default;
            var eye = new Sighting("unit-1", ObserverKind.Car);
            var seen = new WantedObservation { HasPosition = true, Position = Me, Look = wears };
            closeLook = 0;
            for (double z = -80; z < 40; z += Speed * Dt)
            {
                now += Dt;
                double dx = Me.X - Lateral, dz = Me.Z - z, distance = Math.Sqrt(dx * dx + dz * dz);
                var s = new Suspicion { Matches = PolicePerception.Fits(level, null, wears), InArea = level.InArea(Me) };
                eye.Step(rules, now, Dt, distance, PerceptionRules.OffAxis(0, dx, dz), true, 0, s);
                closeLook = Math.Max(closeLook, eye.CloseLook);
                if (eye.Identified)
                {
                    if (eye.Sees) level.Identify(eye.Id, Me, null, wears, null, now);
                    return true;
                }
                level.Tick(now, seen);
            }
            return false;
        }

        [Test]
        public void AUnitDrivingPastIdentifiesAStillSuspectWhoMatchesTheDescription()
        {
            var level = Searching(l => l.Crime(Crimes.Carjack, Me, new[] { new Witness("w", 0.1, official: true) }, 0, null, null, Tan, true), Tan);
            Assert.IsTrue(PolicePerception.Fits(level, null, Tan));
            Assert.IsTrue(DrivePast(level, Tan, out _), "identified driving past");
            Assert.IsTrue(level.Identified, "the wanted level knows where he is");
        }

        [Test]
        public void AUnitDrivingPastIdentifiesHimWhenNothingIsKnownOfHim()
        {
            // a shooting nobody saw him do: the report says nothing of his car or clothes
            var level = Searching(l => l.Crime(Crimes.Killing, Me, new[] { new Witness("w", 0.1, official: true) }, 0, null, null, null, false), Tan);
            Assert.IsNull(level.Look);
            Assert.IsNull(level.Description);
            Assert.IsFalse(level.ChangedDescription, "nothing known is not a broken description");
            Assert.IsFalse(level.Matches(null, Tan), "the kit's Matches: nothing known matches nothing");
            Assert.IsTrue(PolicePerception.Fits(level, null, Tan), "but he fits");
            Assert.IsTrue(DrivePast(level, Tan, out double closeLook), FormattableString.Invariant($"identified driving past (close look only {closeLook:0.00} s)"));
            Assert.AreEqual(Tan, level.Look, "his clothes are known from now on");
            Assert.IsTrue(level.Identified);
        }

        [Test]
        public void AUnitDrivingPastIdentifiesHimAfterAnOfficerWitnessedTheFirstStar()
        {
            // a gun aimed at an officer at no stars: Witnessed identifies with what the level had observed, which is nothing yet
            var level = Searching(l => l.Witnessed(Crimes.Menacing, Me, 0, atLeastStars: 2, officer: "officer-1"), Tan);
            Assert.IsNull(level.Look);
            Assert.IsTrue(DrivePast(level, Tan, out double closeLook), FormattableString.Invariant($"identified driving past (close look only {closeLook:0.00} s)"));
            Assert.AreEqual(Tan, level.Look, "his clothes are known from now on");
        }

        [Test]
        public void ClothesChangedUnseenAreStillNotRecognisedFromAPassingCar()
        {
            var level = Searching(l => l.Crime(Crimes.Carjack, Me, new[] { new Witness("w", 0.1, official: true) }, 0, null, null, Tan, true), Blue);
            Assert.IsTrue(level.ChangedDescription, "Description broken");
            Assert.IsFalse(PolicePerception.Fits(level, null, Blue));
            Assert.IsFalse(DrivePast(level, Blue, out double closeLook), "not recognised in other clothes");
            Assert.Less(closeLook, PerceptionRules.Default.CloseLook, "a drive-past at search pace is no close look");
        }
    }
}
