using OpenCity.City;
using UnityEngine;

namespace OpenCity.Look
{
    /// <summary>
    /// The doors the look draws shut (staff doors, a roller door) as static box colliders of their tile. The export has no box for
    /// them: the browser's building runtime owned its doors, so the opening behind a shut door was open to cars and walkers. Glass
    /// doors get none: they open for whoever comes near (<see cref="LookDoor"/>). Under the tile root's "Colliders", as
    /// <see cref="TileTrunks"/>: they stream, unload and shift with the tile, on every tier.
    /// </summary>
    public static class TileDoors
    {
        public const string Name = "Shut door";
        /// <summary>A door leaf is 5 cm; its body is at least this thick (m).</summary>
        public const float MinThick = 0.12f;

        /// <summary>Builds the colliders of the doors of <paramref name="tileRoot"/>'s building sites; returns how many.</summary>
        public static int Build(Transform tileRoot, Transform holder, LookStub stub)
        {
            int made = 0;
            Transform parent = null;
            foreach (var marker in tileRoot.GetComponentsInChildren<BuildingSite>(true))
            {
                var site = System.Array.Find(stub.sites, s => s.id == marker.siteId);
                if (site == null || site.doors == null || site.doors.Length == 0) continue;
                var d = new Rows(site.doors, stub.fields.doors);
                int x = d.Field("x"), w = d.Field("width"), yaw = d.Field("yaw"), glass = d.Field("glass");
                for (int i = 0; i < d.Count; i++)
                {
                    if (d[i, glass] > 0.5f) continue;
                    if (parent == null)
                    {
                        parent = tileRoot.Find("Colliders");
                        if (parent == null) { parent = new GameObject("Colliders").transform; parent.SetParent(tileRoot, false); }
                    }
                    var go = new GameObject(Name) { isStatic = true };
                    go.transform.SetParent(parent, false);
                    go.transform.SetPositionAndRotation(holder.TransformPoint(KitMesh.Mirror(new Vector3(d[i, x], d[i, x + 1], d[i, x + 2]))),
                        holder.rotation * Quaternion.Euler(0f, -d[i, yaw] * Mathf.Rad2Deg, 0f));
                    go.AddComponent<BoxCollider>().size = new Vector3(d[i, w], d[i, w + 1], Mathf.Max(MinThick, d[i, w + 2]));
                    made++;
                }
            }
            return made;
        }
    }
}
