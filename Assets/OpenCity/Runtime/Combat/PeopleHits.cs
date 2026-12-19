using System.Collections.Generic;
using GameSystems.HitReact;
using UnityEngine;

namespace OpenCity.Combat
{
    /// <summary>A round meeting a person: where along the ray, on which part of the body, and whose.</summary>
    public struct PersonHit
    {
        public float Distance;
        public Vector3 Point, Normal;
        public Region Region;
        public IPeople Owner;
        /// <summary>The owner's handle of the person (CrowdDamage: the walker's slot) and their generation.</summary>
        public int Id, Generation;
        /// <summary>The person's feet (engine frame).</summary>
        public Vector3 Feet;
    }

    /// <summary>Who can be shot: the crowd, a test's stand-ins (lane npc-damage, BACKLOG 8).</summary>
    public interface IPeople
    {
        /// <summary>The nearest of its people along <paramref name="ray"/> within <paramref name="max"/> m.</summary>
        bool Raycast(Ray ray, float max, out PersonHit hit);
        /// <summary>A hit lands: <paramref name="damage"/> health, pushed along <paramref name="dir"/> with <paramref name="impulse"/>.</summary>
        void Hurt(in PersonHit hit, double damage, Vector3 dir, float impulse, HitCause cause, bool byPlayer);
    }

    /// <summary>
    /// The people bullets hit (BACKLOG 8). Not physics colliders: the walkers on the Ignore Raycast layer stay invisible to the camera,
    /// movement and ground rays, and a round asks every registered <see cref="IPeople"/> for analytic hit capsules (a body capsule and
    /// a head sphere per person, from the feet drawn this frame) besides its physics ray, taking whichever is nearer. So nothing has to
    /// be kept in sync with the physics scene and nothing else can trip over them.
    /// </summary>
    public static class PeopleHits
    {
        /// <summary>The standing hit shape: a body capsule of this radius from the shins to the shoulders, a head sphere above it.</summary>
        public const float BodyRadius = 0.24f, BodyBottom = 0.25f, BodyTop = 1.30f, HeadRadius = 0.13f, HeadHeight = 1.62f, Height = 1.75f;

        static readonly List<IPeople> all = new List<IPeople>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => all.Clear();

        public static void Register(IPeople people) { if (people != null && !all.Contains(people)) all.Add(people); }
        public static void Unregister(IPeople people) => all.Remove(people);
        public static int Registered => all.Count;
        /// <summary>Everyone registered (an explosion asks those that can say who is near: <see cref="PeopleBlast"/>).</summary>
        public static IReadOnlyList<IPeople> All => all;

        /// <summary>The nearest person along <paramref name="ray"/> within <paramref name="max"/> m, of anyone registered.</summary>
        public static bool Raycast(Ray ray, float max, out PersonHit hit)
        {
            hit = default;
            bool any = false;
            float best = max;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] == null) continue;
                if (all[i].Raycast(ray, best, out var h) && h.Distance <= best)
                {
                    best = h.Distance;
                    hit = h;
                    any = true;
                }
            }
            return any;
        }

        /// <summary>
        /// A standing person with feet at <paramref name="feet"/> (scaled to <paramref name="scale"/> of 1.75 m) along the ray: the nearer of
        /// the head sphere and the body capsule. The region is by the hit's height (<see cref="PersonHealth.RegionAt"/>).
        /// </summary>
        public static bool Standing(Ray ray, float max, Vector3 feet, float scale, out float distance, out Vector3 normal, out Region region)
        {
            distance = max;
            normal = -ray.direction;
            region = Region.Chest;
            bool any = false;
            Vector3 a = feet + Vector3.up * (BodyBottom * scale), b = feet + Vector3.up * (BodyTop * scale);
            if (Capsule(ray.origin, ray.direction, a, b, BodyRadius * scale, out float t) && t <= distance)
            {
                distance = t;
                any = true;
            }
            Vector3 head = feet + Vector3.up * (HeadHeight * scale);
            if (Sphere(ray.origin, ray.direction, head, HeadRadius * scale, out float th) && th <= distance)
            {
                distance = th;
                any = true;
            }
            if (!any) return false;
            Vector3 p = ray.origin + ray.direction * distance;
            float h = (p.y - feet.y) / Mathf.Max(0.1f, scale);
            region = PersonHealth.RegionAt(h, Height);
            if (region == Region.Chest)
            {
                // a hit well to the side of the body's middle line (across the ray) is an arm
                Vector3 axis = new Vector3(p.x - feet.x, 0f, p.z - feet.z);
                Vector3 flat = new Vector3(ray.direction.x, 0f, ray.direction.z);
                if (flat.sqrMagnitude > 1e-6f) axis -= flat.normalized * Vector3.Dot(axis, flat.normalized);
                if (axis.magnitude > BodyRadius * scale * 0.7f && h > 0.95f) region = Region.Arm;
            }
            Vector3 c = region == Region.Head ? head : new Vector3(feet.x, Mathf.Clamp(p.y, a.y, b.y), feet.z);
            normal = (p - c).sqrMagnitude > 1e-6f ? (p - c).normalized : -ray.direction;
            return true;
        }

        /// <summary>
        /// A person down (or rising) with feet at <paramref name="feet"/> and the body along <paramref name="up"/> (the rig's up as it
        /// lies): one capsule from the shins to the crown. The region is by the length along it.
        /// </summary>
        public static bool Lying(Ray ray, float max, Vector3 feet, Vector3 up, out float distance, out Vector3 normal, out Region region)
        {
            distance = max;
            normal = -ray.direction;
            region = Region.Chest;
            Vector3 a = feet + up * BodyBottom, b = feet + up * (HeadHeight - 0.05f);
            if (!Capsule(ray.origin, ray.direction, a, b, BodyRadius, out float t) || t > max) return false;
            distance = t;
            Vector3 p = ray.origin + ray.direction * t;
            float along = Vector3.Dot(p - feet, up);
            region = along > HeadHeight - 0.2f ? Region.Head : PersonHealth.RegionAt(along, Height);
            Vector3 c = feet + up * Mathf.Clamp(along, BodyBottom, HeadHeight - 0.05f);
            normal = (p - c).sqrMagnitude > 1e-6f ? (p - c).normalized : -ray.direction;
            return true;
        }

        /// <summary>Ray (unit <paramref name="d"/>) against the capsule <paramref name="a"/>-<paramref name="b"/> of radius <paramref name="r"/>: the entry distance.</summary>
        public static bool Capsule(Vector3 o, Vector3 d, Vector3 a, Vector3 b, float r, out float t)
        {
            // the cylinder's side (Inigo Quilez's capsule intersection), else the nearer cap
            t = 0f;
            Vector3 ba = b - a, oa = o - a;
            float baba = Vector3.Dot(ba, ba), bard = Vector3.Dot(ba, d), baoa = Vector3.Dot(ba, oa), rdoa = Vector3.Dot(d, oa), oaoa = Vector3.Dot(oa, oa);
            float qa = baba - bard * bard, qb = baba * rdoa - baoa * bard, qc = baba * oaoa - baoa * baoa - r * r * baba;
            float h = qb * qb - qa * qc;
            if (qa > 1e-8f && h >= 0f)
            {
                t = (-qb - Mathf.Sqrt(h)) / qa;
                float y = baoa + t * bard;
                if (y > 0f && y < baba) return t >= 0f;
            }
            bool hitA = Sphere(o, d, a, r, out float ta), hitB = Sphere(o, d, b, r, out float tb);
            if (!hitA && !hitB) return false;
            t = hitA && hitB ? Mathf.Min(ta, tb) : hitA ? ta : tb;
            return true;
        }

        /// <summary>Ray (unit <paramref name="d"/>) against a sphere: the entry distance (not from inside).</summary>
        public static bool Sphere(Vector3 o, Vector3 d, Vector3 c, float r, out float t)
        {
            Vector3 oc = o - c;
            float b = Vector3.Dot(oc, d), cc = Vector3.Dot(oc, oc) - r * r, h = b * b - cc;
            t = 0f;
            if (h < 0f || cc < 0f) return false;
            t = -b - Mathf.Sqrt(h);
            return t >= 0f;
        }
    }
}
