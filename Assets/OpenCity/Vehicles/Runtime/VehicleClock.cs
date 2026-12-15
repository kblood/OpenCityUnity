using System;
using System.Collections.Generic;
using GameSystems.Vehicles;
using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// The one physics clock of everything the player can drive or ride. Physics runs in <see cref="SimulationMode.Script"/> while
    /// anything uses it (every enabled <see cref="PlayerCar"/>, a ridden bike), and the mode from before comes back after the last.
    ///
    /// Exactly one of them runs a frame's 120 Hz ticks: the cars together (the first to update steps them all), or, while there is an
    /// <see cref="Owner"/> (a ridden bike), the owner. Each tick is one <see cref="Simulate"/>; under an owner that also runs the
    /// solver of every standing car, braked, so the cars are solid, can be hit and dented, and are never stepped twice or left out.
    /// </summary>
    public static class VehicleClock
    {
        public const double Step = VehicleDynamics.Step;

        static readonly List<object> users = new List<object>();
        static SimulationMode before;

        /// <summary>Who runs the ticks instead of the cars (a ridden bike), or null.</summary>
        public static object Owner { get; private set; }
        /// <summary>Every physics step this clock ran.</summary>
        public static long Steps { get; private set; }
        /// <summary>How far the frame is past its last tick, in ticks: what the cars' models are interpolated by. Whoever runs the ticks sets it.</summary>
        public static float Alpha { get; set; }
        /// <summary>Before every physics step, whoever runs it: forces on bodies that have no clock of their own (a fallen bike).</summary>
        public static event Action Stepping;

        /// <summary>Somebody who does not share this clock steps physics from a script.</summary>
        public static bool Foreign => users.Count == 0 && Physics.simulationMode == SimulationMode.Script;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            users.Clear();
            Owner = null;
            Steps = 0;
            Alpha = 0f;
            Stepping = null;
        }

        public static void Join(object user)
        {
            if (users.Contains(user)) return;
            if (users.Count == 0)
            {
                before = Physics.simulationMode;
                Physics.simulationMode = SimulationMode.Script;
            }
            users.Add(user);
        }

        public static void Leave(object user)
        {
            if (users.Remove(user) && users.Count == 0) Physics.simulationMode = before;
        }

        /// <summary>Makes <paramref name="owner"/> the one who runs the ticks (false: somebody else does).</summary>
        public static bool Take(object owner)
        {
            if (Owner != null && Owner != owner) return false;
            Join(owner);
            Owner = owner;
            return true;
        }

        /// <summary>The cars run their own ticks again, from this frame on when the owner has run none in it.</summary>
        public static void Release(object owner, bool steppedThisFrame)
        {
            if (Owner != owner) return;
            Owner = null;
            Leave(owner);
            if (!steppedThisFrame) PlayerCar.StepFrame();
        }

        /// <summary>One physics step. The caller's solver has run; it reads its own body back after this.</summary>
        public static void Simulate()
        {
            bool standing = Owner != null;
            if (standing) PlayerCar.SolveStanding();
            Stepping?.Invoke();
            Physics.Simulate((float)Step);
            Steps++;
            if (standing) PlayerCar.ReadStanding();
        }
    }
}
