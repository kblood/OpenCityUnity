using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// What <see cref="FootIK"/> reads off the body it plants feet for: the player's <see cref="PlayerMotor"/>, or a crowd
    /// walker's body (OpenCity.Crowd.CrowdBody), which walks the sidewalk graph with no capsule and no stairs.
    /// </summary>
    public interface ILocomotionBody
    {
        Transform transform { get; }
        bool Grounded { get; }
        /// <summary>Planar ground speed, m/s.</summary>
        float PlanarSpeed { get; }
        bool TurningInPlace { get; }
        /// <summary>Heading in degrees about +y.</summary>
        float Yaw { get; }
        /// <summary>The planar velocity the animation and the step planning read.</summary>
        Vector3 WalkVelocity { get; }
        /// <summary>The Animator's Speed and LocoRate.</summary>
        float AnimSpeed { get; }
        float LocoRate { get; }
        GaitTable Gaits { get; }
        /// <summary>Steps in the ground on the way; an empty sense (no flight) for a body that never takes stairs.</summary>
        StairSense Stairs { get; }
        float StairWeight { get; }
        /// <summary>Going down a flight one tread per footfall, the trailing foot stepping to the leading one's tread.</summary>
        bool StairStepTo { get; }
        /// <summary>The walk's steps as a share of the clip's (shorter on a slope, the clip played faster to match); 1 on the flat.</summary>
        float StrideScale { get; }
        /// <summary>Grade of the ground along the way (rise over run, positive uphill), eased; 0 for a body on the flat.</summary>
        float Grade { get; }
    }
}
