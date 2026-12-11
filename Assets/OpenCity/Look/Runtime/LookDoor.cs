using System;
using System.Collections.Generic;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.Look
{
    /// <summary>
    /// A site's glass door leaf that opens as the viewer comes near, after the browser's building runtime
    /// (extensions/buildings/runtime.js stepDoors, game/buildings/view.js placeLeaf): a door opens while the viewer's feet are
    /// within its radius (2.4 m, the grammar's default; a store's sliding doors 2.6 m) and less than 3 m above or below it,
    /// at the browser's speeds (hinge 1.6, slide 1.8 openings a second). A hinged leaf turns about its edge by up to 1.75 rad
    /// (hinge -1, the left edge: the grammar's default); a sliding leaf slides along the door by 0.92 of its width (0.95 for a
    /// single leaf). The look stub carries a door's kind, size, yaw, colour and glass only, so every glass hinged or sliding
    /// door opens like the grammar's default unlocked door; solid doors (staff doors, locked) and roller doors (owners only)
    /// stay shut in the site's mesh. The viewer is <see cref="Viewer"/> when set (the look route: the anchor's player),
    /// else the player's feet. Idle cost: one distance check a frame per door of a loaded tile. Registered in edit mode too
    /// (ExecuteAlways: it has no Update of its own), so the look tools and tests step the same list.
    /// </summary>
    [DisallowMultipleComponent, ExecuteAlways]
    public sealed class LookDoor : MonoBehaviour
    {
        public const int Hinge = 0, Slide = 1;
        public const float HingeRadius = 2.4f, SlideRadius = 2.6f, OpenAngle = 1.75f, HingeSpeed = 1.6f, SlideSpeed = 1.8f;

        /// <summary><see cref="Hinge"/> or <see cref="Slide"/>.</summary>
        public int kind;
        /// <summary>The leaf's width (m).</summary>
        public float width;
        /// <summary>Hinge: the hinge's side (-1 left, 1 right, as the browser's door.hinge). Slide: the leaf's side (-1, 1; 0 a single leaf).</summary>
        public float side = -1f;
        /// <summary>The door's closed centre in the parent's frame (where the viewer's distance is measured from).</summary>
        public Vector3 centre;
        /// <summary>The leaf's closed local position: the hinge's pivot, or the sliding leaf's centre.</summary>
        public Vector3 closed;
        /// <summary>The door's own x axis in the parent's frame (unit; a sliding leaf moves along it).</summary>
        public Vector3 along;
        public float radius = HingeRadius;

        [NonSerialized] public float openness;

        static readonly List<LookDoor> doors = new List<LookDoor>();
        static PlayerMotor player;
        static float nextPlayerLook;

        /// <summary>The viewer's feet in the engine frame, overriding the player's (null: the player's).</summary>
        public static Vector3? Viewer;

        /// <summary>The doors of the loaded tiles.</summary>
        public static IReadOnlyList<LookDoor> All => doors;

        void OnEnable() => doors.Add(this);
        void OnDisable() => doors.Remove(this);

        /// <summary>The viewer's feet (engine frame), or false when there is none.</summary>
        public static bool TryViewer(out Vector3 at)
        {
            if (Viewer.HasValue) { at = Viewer.Value; return true; }
            if (player == null && Time.unscaledTime >= nextPlayerLook)
            {
                nextPlayerLook = Time.unscaledTime + 1f;
                player = FindAnyObjectByType<PlayerMotor>();
            }
            at = player != null ? player.transform.position : default;
            return player != null;
        }

        /// <summary>Moves every door toward open or shut by <paramref name="dt"/> seconds (all the way when <paramref name="snap"/>).</summary>
        public static void StepAll(float dt, bool snap = false)
        {
            bool have = TryViewer(out var viewer);
            for (int i = 0; i < doors.Count; i++) doors[i].Step(have, viewer, dt, snap);
        }

        /// <summary>Whether a viewer at <paramref name="viewer"/> (engine frame) opens this door.</summary>
        public bool Near(Vector3 viewer)
        {
            var at = transform.parent != null ? transform.parent.TransformPoint(centre) : centre;
            float dx = viewer.x - at.x, dz = viewer.z - at.z;
            return dx * dx + dz * dz <= radius * radius && Mathf.Abs(viewer.y - at.y) < 3f;
        }

        void Step(bool have, Vector3 viewer, float dt, bool snap)
        {
            float target = have && Near(viewer) ? 1f : 0f;
            if (openness == target && !snap) return;
            float speed = kind == Slide ? SlideSpeed : HingeSpeed;
            openness = snap ? target : Mathf.MoveTowards(openness, target, speed * dt);
            Place(openness);
        }

        /// <summary>Places the leaf at <paramref name="value"/> open (0 shut .. 1 open), as the browser's placeLeaf.</summary>
        public void Place(float value)
        {
            openness = Mathf.Clamp01(value);
            if (kind == Slide)
            {
                float x = side == 0f ? -width * openness * 0.95f : side * width * openness * 0.92f;
                transform.SetLocalPositionAndRotation(closed + along * x, Quaternion.identity);
            }
            else
            {
                // The browser turns the leaf by -hinge x openness x openAngle about +y; mirrored into Unity's frame the turn's
                // sign flips.
                float angle = -side * openness * OpenAngle;
                transform.SetLocalPositionAndRotation(closed, Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f));
            }
        }
    }
}
