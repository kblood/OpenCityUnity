using System.Collections.Generic;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Session
{
    /// <summary>
    /// One of the player's lock-up garages as the street shows it (BACKLOG 28, 69): a plain block of one or two bays, rendered
    /// walls, a flat roof, an orange name board over the door and a roll-up door of slats that rises into the head of the opening.
    /// The root stands on the pavement at the middle of the door, its +z the way a car drives in. Walls and the closed door are
    /// solid (layer 0, so cars and the camera stop at them); the roof and the band over the door have no collider, so the city's
    /// ground ray (from 30 m up) still finds the floor inside. About a dozen boxes: cheap on every tier.
    /// </summary>
    public sealed class GarageBuilding : MonoBehaviour
    {
        /// <summary>A bay's width, the depth inside, the height to the roof, the door opening's height and the walls' thickness (m).</summary>
        public const float BayWidth = 3.9f, Depth = 7.2f, Height = 3.0f, Opening = 2.45f, Wall = 0.22f;
        /// <summary>A stored car stands this far right of its bay's middle (m): room at the driver's door to get in.</summary>
        public const float DriverRoom = 0.3f;
        /// <summary>The slats of the door.</summary>
        public const int Slats = 11;

        public int Bays { get; private set; }
        /// <summary>0 shut, 1 open (the door rolled up into the head).</summary>
        public float Open { get; private set; } = 1f;
        public float Width => Bays * BayWidth + 2f * Wall;

        readonly List<Transform> slats = new List<Transform>();
        BoxCollider doorCollider;
        Transform curtain;

        static readonly Color WallColour = new Color(0.62f, 0.60f, 0.56f), RoofColour = new Color(0.30f, 0.30f, 0.31f),
            DoorColour = new Color(0.55f, 0.58f, 0.60f), BandColour = new Color(0.93f, 0.55f, 0.16f), FloorColour = new Color(0.36f, 0.36f, 0.37f);

        /// <summary>The orange name board over the door (a scaled cube; its outward face is local -z).</summary>
        public Transform NameBoard { get; private set; }

        /// <summary>Builds a garage of <paramref name="bays"/> bays at <paramref name="at"/> (engine), turned to <paramref name="facing"/>.</summary>
        public static GarageBuilding Create(string name, int bays, Vector3 at, Quaternion facing)
        {
            var go = new GameObject(name);
            go.transform.SetPositionAndRotation(at, facing);
            var g = go.AddComponent<GarageBuilding>();
            g.Bays = Mathf.Max(1, bays);
            g.Build();
            g.SetOpen(1f);
            return g;
        }

        void Build()
        {
            float w = Width, inner = w - 2f * Wall;
            // the side walls and the back
            Box("wall left", new Vector3(-w / 2f + Wall / 2f, Height / 2f, Depth / 2f), new Vector3(Wall, Height, Depth), WallColour, true);
            Box("wall right", new Vector3(w / 2f - Wall / 2f, Height / 2f, Depth / 2f), new Vector3(Wall, Height, Depth), WallColour, true);
            Box("wall back", new Vector3(0f, Height / 2f, Depth - Wall / 2f), new Vector3(w, Height, Wall), WallColour, true);
            // the head over the door, the roof (no colliders: the ground ray from above must reach the floor), the floor's paint
            Box("head", new Vector3(0f, (Opening + Height) / 2f, Wall / 2f), new Vector3(w, Height - Opening, Wall), WallColour, false);
            // the name board over the door (lane world-signs: was a 0.18 m band; the session letters the garage's name on it)
            NameBoard = Box("band", new Vector3(0f, Opening + 0.26f, -0.022f), new Vector3(w + 0.02f, 0.42f, 0.04f), BandColour, false);
            Box("roof", new Vector3(0f, Height + 0.06f, Depth / 2f), new Vector3(w + 0.3f, 0.12f, Depth + 0.3f), RoofColour, false);
            Box("floor", new Vector3(0f, 0.012f, Depth / 2f), new Vector3(inner, 0.02f, Depth - Wall), FloorColour, false);
            // a post between two bays, set back so one wide door covers both
            if (Bays > 1)
                for (int i = 1; i < Bays; i++)
                    Box("divider", new Vector3(-inner / 2f + i * BayWidth, 0.06f, Depth / 2f), new Vector3(0.12f, 0.1f, Depth - 1.6f), BandColour, false);
            // the door: a curtain of slats under the head; its collider is on while it is (nearly) shut
            curtain = new GameObject("door").transform;
            curtain.SetParent(transform, false);
            curtain.localPosition = new Vector3(0f, 0f, Wall * 0.5f);
            float slat = Opening / Slats;
            for (int i = 0; i < Slats; i++)
            {
                // each slat a little taller than its pitch and every other one a touch further in: they overlap like a real shutter's,
                // so the ribs read without a gap to see the car through
                var s = Box("slat", Vector3.zero, new Vector3(inner, slat * 1.08f, 0.06f), DoorColour, false, curtain);
                slats.Add(s);
            }
            doorCollider = curtain.gameObject.AddComponent<BoxCollider>();
            doorCollider.center = new Vector3(0f, Opening / 2f, 0f);
            doorCollider.size = new Vector3(inner, Opening, 0.12f);
        }

        /// <summary>Sets the door: 0 shut, 1 rolled up. The slats rise together from the bottom; those above the opening are hidden
        /// in the head.</summary>
        public void SetOpen(float open)
        {
            Open = Mathf.Clamp01(open);
            float slat = Opening / Slats, bottom = Open * Opening;
            for (int i = 0; i < slats.Count; i++)
            {
                float y = bottom + (i + 0.5f) * slat;
                bool shown = y + slat * 0.5f <= Opening + 0.01f;
                slats[i].gameObject.SetActive(shown);
                if (shown) slats[i].localPosition = new Vector3(0f, y, (i & 1) * 0.025f);
            }
            if (doorCollider != null) doorCollider.enabled = Open < 0.05f;
        }

        Transform Box(string name, Vector3 at, Vector3 size, Color colour, bool solid, Transform parent = null)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name;
            if (!solid) Destroy(part.GetComponent<Collider>());
            part.layer = 0;
            part.transform.SetParent(parent != null ? parent : transform, false);
            part.transform.localPosition = at;
            part.transform.localScale = size;
            var r = part.GetComponent<MeshRenderer>();
            r.sharedMaterial = PoliceHost.Paint(colour, 0.25f);
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return part.transform;
        }

        /// <summary>Whether a car body stands in the doorway (the door does not come down on it).</summary>
        public bool DoorwayBlocked()
        {
            Vector3 centre = transform.TransformPoint(new Vector3(0f, Opening / 2f, Wall * 0.5f));
            var half = new Vector3((Width - 2f * Wall) / 2f, Opening / 2f - 0.15f, 0.7f);
            return Physics.CheckBox(centre, half, transform.rotation, PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore);
        }
    }
}
