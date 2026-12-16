using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Weapons
{
    /// <summary>
    /// Lane shooting (BACKLOG 15): ammunition boxes on the street, as the browser's combat/index.js: three near the spawn, each a
    /// magazine for every firearm the player carries, taken by walking over it on foot (not while driving), once; a box is left
    /// lying when every reserve is full. Small brass-coloured cases that turn slowly so they catch the eye. One scene root, so the
    /// floating origin carries it.
    /// </summary>
    public sealed class AmmoPickups : MonoBehaviour
    {
        /// <summary>The browser's pick-up reach (m, from the player's feet), the height allowance, and the box (m).</summary>
        public const float Reach = 0.85f, ReachUp = 1.2f;
        public static readonly Vector3 BoxSize = new Vector3(0.35f, 0.19f, 0.29f);
        static readonly Color Brass = new Color(0.72f, 0.57f, 0.25f);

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
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", Brass);
            block.SetColor("_Color", Brass);
            int i = 0;
            foreach (var at in points)
            {
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.name = "Ammo pickup " + i;
                var col = box.GetComponent<Collider>();
                if (col != null) Destroy(col);
                box.transform.SetParent(p.transform, false);
                box.transform.localScale = BoxSize;
                box.transform.SetPositionAndRotation(at + Vector3.up * (BoxSize.y / 2 + 0.03f), Quaternion.Euler(0f, i * 0.71f * Mathf.Rad2Deg, 0f));
                var r = box.GetComponent<MeshRenderer>();
                r.SetPropertyBlock(block);
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                p.boxes.Add(box.transform);
                p.taken.Add(false);
                i++;
            }
            return p;
        }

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
