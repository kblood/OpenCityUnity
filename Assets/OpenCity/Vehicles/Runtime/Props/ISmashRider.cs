using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// A ridden two-wheeler that knocks street furniture as a car does (lane tree-colliders): <see cref="StreetSmash"/> treats it
    /// as a machine of its mass and size. The bike assembly (OpenCity.TwoWheel.Ride) references this one, so the bike implements
    /// this and registers in <see cref="StreetSmash.Riders"/> while it is enabled.
    /// </summary>
    public interface ISmashRider
    {
        /// <summary>Ridden and upright: only then does it knock props (a crashed or parked bike does not).</summary>
        bool SmashActive { get; }
        Rigidbody SmashBody { get; }
        /// <summary>The footprint's centre (at the ground) and heading.</summary>
        Transform SmashModel { get; }
        /// <summary>Width, height and length (m).</summary>
        Vector3 SmashSize { get; }
        /// <summary>Bike and rider (kg).</summary>
        double SmashMassKg { get; }
        float SmashThrottle { get; }
        /// <summary>A jolt of <paramref name="deltaVMps"/> head on, which throws the rider when it is over the bike's crash limit.</summary>
        void SmashJolt(double deltaVMps);
        /// <summary>Adds the bike's solid colliders to <paramref name="into"/> (the loose pieces ignore them).</summary>
        void CollidersInto(List<Collider> into);
    }
}
