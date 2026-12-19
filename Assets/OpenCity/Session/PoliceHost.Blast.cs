using System.Collections.Generic;
using OpenCity.Combat;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>Lane car-damage: the officers an explosion reaches (<see cref="PeopleBlast"/>), and the shot-up cars' smoke handed to the car damage.</summary>
    public sealed partial class PoliceHost : IPeopleNear
    {
        /// <summary>The session's car damage (<see cref="CarWrecks"/>) smokes the shot-up police cars with its stages: no puffs of the police's own.</summary>
        public bool SmokeByDamage;

        public void Near(Vector3 at, float radius, List<PersonHit> into)
        {
            float r2 = radius * radius;
            foreach (var o in Officers)
            {
                if (o.Dead || o.Body == null) continue;
                Vector3 chest = o.At + Vector3.up * 1.1f;
                if ((chest - at).sqrMagnitude > r2) continue;
                into.Add(new PersonHit { Distance = Vector3.Distance(chest, at), Point = chest, Normal = Vector3.up, Region = GameSystems.HitReact.Region.Chest, Owner = this, Id = o.Id, Generation = 0, Feet = o.At });
            }
        }
    }
}
