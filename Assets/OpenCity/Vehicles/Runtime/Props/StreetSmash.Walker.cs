using System;
using GameSystems.Smashables;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.Vehicles
{
    public sealed partial class StreetSmash
    {
        // ---- the player on foot (lane polish-4): the props round him are solid to him, wherever he walks ----

        /// <summary>How far round the player on foot props get their collider (m). A sprint (4.55 m/s) covers 0.9 m between two
        /// arming rounds (<see cref="ArmEvery"/>); once armed they are kept out to the tier's arm distance + 2 m, as round a car.</summary>
        public const float WalkMetres = 6f;

        /// <summary>The player while he is on foot (null, or a null answer: in a car, on a bike, getting in or out). The props round
        /// him get the same pooled colliders on <see cref="PropLayer"/> a car's do, so a lamp is solid to him everywhere and not only
        /// beside a car (before, the walking player armed nothing); every camera's mask leaves that layer out, so no post pulls the
        /// boom in.</summary>
        public Func<Transform> Walker;

        /// <summary>Adds the player on foot to this arming round as a stopped car his size (never armed into his capsule) with a
        /// reach of <see cref="WalkMetres"/>. True when he is there.</summary>
        bool ArmWalker()
        {
            var walker = Walker != null ? Walker() : null;
            if (walker == null) return false;
            var at = walker.position;
            double half = PlayerMotor.Radius + 0.05;
            armCars.Add(new CarBox(at.x, at.z, 0, 1, half, half));
            armAt.Add(at);
            armReach.Add(WalkMetres);
            return true;
        }
    }
}
