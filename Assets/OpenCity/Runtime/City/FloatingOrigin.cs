using System;
using System.Collections.Generic;
using GameSystems.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OpenCity.City
{
    /// <summary>
    /// Floating origin (plan 3, Precision) on GameSystems.Core OriginShift: the engine works near (0, 0, 0) while the city
    /// spans kilometres. When the focus is more than half a 768 m cell plus 64 m from the origin, the origin jumps to the
    /// nearest whole cell and every root object of every loaded scene moves by the opposite amount at once. The shift runs in
    /// FixedUpdate (last), just before a physics step: there every interpolated body's transform sits on its physics pose,
    /// and the step that follows records both interpolation poses in the new frame, so an interpolated body shows no step.
    /// (Shifting in LateUpdate jumps interpolated bodies by their lag, up to one fixed step of travel: 0.45 m at 40 m/s.)
    /// Physics poses are shifted from the bodies' own poses, not synced back from transforms. Velocities are untouched.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public sealed class FloatingOrigin : MonoBehaviour
    {
        public static FloatingOrigin Active { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Active = null;

        [Tooltip("What the origin follows: the player or the camera.")]
        public Transform focus;
        public double cellSize = 768;
        public double hysteresis = 64;

        OriginShift shift;
        readonly List<GameObject> rootBuffer = new List<GameObject>();
        readonly List<(Rigidbody body, Vector3 position)> bodyBuffer = new List<(Rigidbody, Vector3)>();

        public double OriginX => shift?.OriginX ?? 0;
        public double OriginZ => shift?.OriginZ ?? 0;
        public int ShiftCount { get; private set; }

        /// <summary>Raised after a shift with the engine-space offset every position received (minus the origin's move).</summary>
        public event Action<Vector3> Shifted;

        void Awake() => Ensure();

        void OnEnable()
        {
            Ensure();
            Active = this;
        }

        void OnDisable()
        {
            if (Active == this) Active = null;
        }

        void Ensure()
        {
            if (shift == null) shift = new OriginShift(cellSize, hysteresis);
        }

        /// <summary>An engine-space position as Unity world doubles (origin added back).</summary>
        public void ToWorld(Vector3 p, out double x, out double y, out double z)
        {
            x = p.x + OriginX;
            y = p.y;
            z = p.z + OriginZ;
        }

        /// <summary>Unity world doubles to engine space for the current origin.</summary>
        public Vector3 ToEngine(double x, double y, double z) => new Vector3((float)(x - OriginX), (float)y, (float)(z - OriginZ));

        void FixedUpdate()
        {
            if (focus != null) Check(focus.position);
        }

        /// <summary>Rebases when <paramref name="enginePosition"/> (the focus, engine space) is too far out. Returns true on a shift.</summary>
        public bool Check(Vector3 enginePosition)
        {
            Ensure();
            double wx = enginePosition.x + shift.OriginX, wz = enginePosition.z + shift.OriginZ;
            if (!shift.Update(wx, wz, out double sx, out double sz)) return false;
            var delta = new Vector3((float)-sx, 0f, (float)-sz);
            // Rebases are rare (one per 768 m), so a scene-wide search here costs nothing per frame.
            bodyBuffer.Clear();
            foreach (var rb in FindObjectsByType<Rigidbody>(FindObjectsSortMode.None)) bodyBuffer.Add((rb, rb.position));
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                var scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                scene.GetRootGameObjects(rootBuffer);
                foreach (var go in rootBuffer) Move(go.transform, delta);
            }
            // DontDestroyOnLoad objects (a persistent player, the smoke harness) live in their own scene.
            if (gameObject.scene.name == "DontDestroyOnLoad")
            {
                gameObject.scene.GetRootGameObjects(rootBuffer);
                foreach (var go in rootBuffer) Move(go.transform, delta);
            }
            Physics.SyncTransforms();
            foreach (var (rb, position) in bodyBuffer) if (rb != null) rb.position = position + delta;
            bodyBuffer.Clear();
            ShiftCount++;
            Shifted?.Invoke(delta);
            return true;
        }

        void Move(Transform t, Vector3 delta)
        {
            if (t == transform && !moveSelf) return;
            t.position += delta;
        }

        [Tooltip("Move this object too (off: the origin object stays put; it holds no world content).")]
        public bool moveSelf;
    }
}
