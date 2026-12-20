using System;
using System.Collections.Generic;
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
            walkerAnchor = -1;
            var walker = Walker != null ? Walker() : null;
            if (walker == null) return false;
            var at = walker.position;
            walkerAnchor = armAt.Count;
            double half = PlayerMotor.Radius + 0.05;
            armCars.Add(new CarBox(at.x, at.z, 0, 1, half, half));
            armAt.Add(at);
            armReach.Add(WalkMetres);
            return true;
        }

        /// <summary>The props armed for the player on foot alone (no moving car near): they lose their collider as soon as he is off
        /// his feet (walking to a car door, riding), so CarEntry's walk to the door, which does not see them, is never held on a bench
        /// or a bin beside a parked car.</summary>
        readonly HashSet<Prop> byWalker = new HashSet<Prop>();
        /// <summary>The walker's entry in this round's anchors, or -1 when he is not on foot.</summary>
        int walkerAnchor = -1;

        bool LeftByWalker(Prop p) => walkerAnchor < 0 && byWalker.Contains(p) && !NearMovingCar(p);

        /// <summary>Notes whether <paramref name="p"/>, just armed, was armed for the walker alone.</summary>
        void NoteArmed(Prop p)
        {
            if (walkerAnchor >= 0 && !NearMovingCar(p)) byWalker.Add(p);
            else byWalker.Remove(p);
        }

        /// <summary>Is <paramref name="p"/> within the arm reach of a moving car this round (not the walker)?</summary>
        bool NearMovingCar(Prop p)
        {
            for (int c = 0; c < armAt.Count; c++)
            {
                if (c == walkerAnchor || armReach[c] <= 0f) continue;
                float dx = p.World.x - armAt[c].x, dz = p.World.z - armAt[c].z, reach = armReach[c] + 2f;
                if (dx * dx + dz * dz <= reach * reach) return true;
            }
            return false;
        }
    }
}
