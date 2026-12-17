using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Weapons
{
    /// <summary>
    /// Lane shooting (BACKLOG 15): ammunition boxes on the street, as the browser's combat/index.js: three near the spawn, each a
    /// magazine for every firearm the player carries, taken by walking over it on foot (not while driving), once; a box is left
    /// lying when every reserve is full. Small olive ammunition cases with a yellow band that turn slowly so they catch the eye,
    /// drawn with two URP Lit material assets (Resources/OpenCityWeapons: a primitive's default material is stripped from URP
    /// builds and drew magenta). One scene root, so the floating origin carries it.
    /// </summary>
    public sealed class AmmoPickups : MonoBehaviour
    {
        /// <summary>The browser's pick-up reach (m, from the player's feet), the height allowance, and the box (m).</summary>
        public const float Reach = 0.85f, ReachUp = 1.2f;
        public static readonly Vector3 BoxSize = new Vector3(0.35f, 0.19f, 0.29f);
        /// <summary>The materials (URP Lit assets under Resources, so they and their shader variants are in every build).</summary>
        public const string BoxMaterial = "OpenCityWeapons/AmmoBox", StripeMaterial = "OpenCityWeapons/AmmoBoxStripe";
        /// <summary>The yellow band round the case: its height and where its middle sits (fractions of the case's height from its middle).</summary>
        public const float StripeHeight = 0.16f, StripeAt = 0.22f;
        static readonly Color Olive = new Color(0.24f, 0.27f, 0.13f), Yellow = new Color(0.93f, 0.74f, 0.12f);

        public PlayerWeapons Weapons;
        /// <summary>Boxes taken, and what the last one gave (weapon id, rounds).</summary>
        public int Collected { get; private set; }
        public readonly Dictionary<string, int> LastRounds = new Dictionary<string, int>();
        public event Action<IReadOnlyDictionary<string, int>> PickedUp;

        readonly List<Transform> boxes = new List<Transform>();
        readonly List<bool> taken = new List<bool>();

        public int Count => boxes.Count;
        public Transform Box(int i) => boxes[i];
        public bool Taken(int i) => taken[i];

        /// <summary>Boxes on the ground at <paramref name="points"/> (engine frame, the ground under each).</summary>
        public static AmmoPickups Create(PlayerWeapons weapons, IEnumerable<Vector3> points)
        {
            var p = new GameObject("Ammo pickups").AddComponent<AmmoPickups>();
            p.Weapons = weapons;
            Material box = Load(BoxMaterial, Olive), stripe = Load(StripeMaterial, Yellow);
            int i = 0;
            foreach (var at in points)
            {
                var go = Cube("Ammo pickup " + i, p.transform, box);
                go.transform.localScale = BoxSize;
                go.transform.SetPositionAndRotation(at + Vector3.up * (BoxSize.y / 2 + 0.03f), Quaternion.Euler(0f, i * 0.71f * Mathf.Rad2Deg, 0f));
                // the band: a thin slab a little proud of the case on every side, in the case's own (scaled) frame
                var band = Cube("Stripe", go.transform, stripe);
                band.transform.localPosition = new Vector3(0f, StripeAt, 0f);
                band.transform.localScale = new Vector3(1.04f, StripeHeight, 1.04f);
                band.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                p.boxes.Add(go.transform);
                p.taken.Add(false);
                i++;
            }
            return p;
        }

        static GameObject Cube(string name, Transform parent, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(parent, false);
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return go;
        }

        /// <summary>The material asset at <paramref name="path"/>, or (missing) a URP Lit one of <paramref name="color"/>.</summary>
        static Material Load(string path, Color color)
        {
            var m = Resources.Load<Material>(path);
            if (m != null) return m;
            Debug.LogWarning("[weapons] ammo box material " + path + " missing: a URP Lit stand-in");
            m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = path };
            m.SetColor("_BaseColor", color);
            return m;
        }

        /// <summary>The case's material and its band's (never the primitive's default, which URP builds strip).</summary>
        public Material BoxMaterialOf(int i) => boxes[i].GetComponent<MeshRenderer>().sharedMaterial;
        public Material StripeMaterialOf(int i) => boxes[i].childCount > 0 ? boxes[i].GetChild(0).GetComponent<MeshRenderer>().sharedMaterial : null;

        void Update()
        {
            float spin = Time.deltaTime * 40f;
            for (int i = 0; i < boxes.Count; i++)
                if (!taken[i] && boxes[i] != null) boxes[i].Rotate(0f, spin, 0f, Space.World);
            if (Weapons == null || !Weapons.IsOnFoot) return;
            Vector3 feet = Weapons.transform.position;
            for (int i = 0; i < boxes.Count; i++)
            {
                if (taken[i] || boxes[i] == null) continue;
                Vector3 d = boxes[i].position - feet;
                if (d.y < -0.5f || d.y > ReachUp || new Vector2(d.x, d.z).magnitude > Reach) continue;
                if (!Give()) continue;
                taken[i] = true;
                boxes[i].gameObject.SetActive(false);
                Collected++;
                PickedUp?.Invoke(LastRounds);
            }
        }

        /// <summary>A magazine for each firearm carried; false when nothing fitted.</summary>
        bool Give()
        {
            LastRounds.Clear();
            foreach (string id in WeaponCatalog.Slots)
            {
                var a = Weapons.Ammo(id);
                if (a == null) continue;
                int got = a.Pickup(a.Capacity);
                if (got > 0) LastRounds[id] = got;
            }
            return LastRounds.Count > 0;
        }
    }
}
