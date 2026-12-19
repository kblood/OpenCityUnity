using System.Collections.Generic;
using GameSystems.HitReact;
using UnityEngine;

namespace OpenCity.Combat
{
    /// <summary>People an explosion can reach: those of an <see cref="IPeople"/> standing or lying within a radius (lane car-damage).</summary>
    public interface IPeopleNear
    {
        /// <summary>Everyone alive within <paramref name="radius"/> m of <paramref name="at"/> (engine frame), their feet and a chest point.</summary>
        void Near(Vector3 at, float radius, List<PersonHit> into);
    }

    /// <summary>
    /// An explosion among people (lane car-damage, BACKLOG 41): everyone registered with <see cref="PeopleHits"/> who can be found near
    /// (<see cref="IPeopleNear"/>) and is not behind a wall from the blast takes its damage by distance, a blast hit pushed away from it.
    /// No gore: the crowd's and the officers' own hit reactions and ragdolls play it.
    /// </summary>
    public static class PeopleBlast
    {
        /// <summary>A wall must stand this far short of the target to shelter it (m): the target's own body is no wall.</summary>
        public const float ShelterClear = 0.6f;

        /// <summary>A static collider on <paramref name="cover"/> stands between the blast at <paramref name="at"/> and <paramref name="target"/>,
        /// well short of the target.</summary>
        public static bool Sheltered(Vector3 at, Vector3 target, int cover)
        {
            Vector3 from = at + Vector3.up * 0.4f;
            Vector3 to = target - from;
            float d = to.magnitude;
            if (d < 1f) return false;
            return Physics.Raycast(from, to / d, out var wall, d - ShelterClear, cover, QueryTriggerInteraction.Ignore) && wall.rigidbody == null;
        }

        static readonly List<PersonHit> near = new List<PersonHit>();

        /// <summary>
        /// Hurts the people within <paramref name="radius"/> of <paramref name="at"/> by <paramref name="damageAt"/>(distance) health,
        /// pushed by <paramref name="impulseAt"/>(distance); a wall (a static collider on <paramref name="cover"/>) between the blast and a
        /// person's chest shelters them. Returns how many were hurt.
        /// </summary>
        public static int Blast(Vector3 at, float radius, System.Func<float, double> damageAt, System.Func<float, float> impulseAt, bool byPlayer, int cover)
        {
            int hurt = 0;
            foreach (var people in PeopleHits.All)
            {
                if (!(people is IPeopleNear finder)) continue;
                near.Clear();
                finder.Near(at, radius, near);
                foreach (var h in near)
                {
                    Vector3 to = h.Point - at;
                    float d = to.magnitude;
                    double damage = damageAt(d);
                    if (!(damage > 0)) continue;
                    if (Sheltered(at, h.Point, cover)) continue;
                    Vector3 dir = new Vector3(to.x, 0f, to.z);
                    dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward;
                    var hit = h;
                    hit.Normal = -dir;
                    people.Hurt(hit, damage, (dir + Vector3.up * 0.35f).normalized, impulseAt(d), HitCause.Blast, byPlayer);
                    hurt++;
                }
            }
            return hurt;
        }
    }
}
