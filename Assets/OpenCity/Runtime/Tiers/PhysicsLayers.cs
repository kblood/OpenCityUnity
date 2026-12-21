using UnityEngine;

namespace OpenCity.Tiers
{
    /// <summary>
    /// The game's own physics layers (GameObject.layer), named in the tag manager by ProjectSetup.
    /// <list type="bullet">
    /// <item><see cref="Vehicle"/>: every car's chassis and model (the player's car now, traffic in U6), so traffic and
    /// pedestrians can sense a car with a layer mask (U6, U7b). A car's own wheel and impact rays skip its own body by
    /// collider, not by layer, so they still meet other cars; the chase camera and the drive smoke's rays leave the layer out.</item>
    /// </list>
    /// Unity's built-in layers stay as they are (2 Ignore Raycast is not a vehicle layer: raycasts skip it by default).
    /// </summary>
    public static class PhysicsLayers
    {
        public const int Vehicle = 8;
        public const int VehicleMask = 1 << Vehicle;

        /// <summary>Street trees' trunk colliders (<c>TileTrunks</c>). They block bodies (cars, bikes, the walking player,
        /// ragdolls), bullets, sight lines and the police's nav probes, which all use the default raycast layers, but the cameras
        /// and the ground, wheel and foot rays subtract <see cref="StreetSolidMask"/> so a trunk is never read as ground.</summary>
        public const int StreetSolid = 9;
        public const int StreetSolidMask = 1 << StreetSolid;

        /// <summary>The tag manager's names for the game's layers, by layer index.</summary>
        public static readonly (int layer, string name)[] Names = { (Vehicle, "Vehicle"), (StreetSolid, "StreetSolid") };
    }
}
