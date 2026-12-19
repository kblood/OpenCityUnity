using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// Lane car-damage: a short camera shake (an explosion near the player). It runs after every camera script (the follow and chase
    /// cameras at 1000, the blends at 1100) and adds a small offset and roll to whatever they set; the next frame takes it off again
    /// first, so a camera nothing drives does not drift. Strength falls off with distance from the source, and the shake decays over
    /// <see cref="Seconds"/>. Nothing shakes while <see cref="ReducedMotion.On"/>.
    /// </summary>
    [DefaultExecutionOrder(1200)]
    public sealed class CameraShake : MonoBehaviour
    {
        public const float Seconds = 0.7f, MaxOffset = 0.22f, MaxRollDeg = 1.6f;

        float strength, started = -10f;
        Vector3 appliedOffset;
        float appliedRoll;
        /// <summary>Shakes started, and the strength of the last one (tests).</summary>
        public int Shakes { get; private set; }
        public float LastStrength { get; private set; }

        /// <summary>The shake on the main camera (made the first time).</summary>
        public static CameraShake On(Camera cam)
        {
            if (cam == null) return null;
            var s = cam.GetComponent<CameraShake>();
            return s != null ? s : cam.gameObject.AddComponent<CameraShake>();
        }

        /// <summary>A shake of <paramref name="amount"/> (0..1; 1 right by the blast). Nothing with reduced motion on.</summary>
        public void Shake(float amount)
        {
            if (ReducedMotion.On || amount <= 0.01f) return;
            float now = Time.time;
            float left = Current(now);
            strength = Mathf.Clamp01(Mathf.Max(left, amount));
            started = now;
            Shakes++;
            LastStrength = strength;
        }

        float Current(float now)
        {
            float t = (now - started) / Seconds;
            return t >= 1f ? 0f : strength * (1f - t) * (1f - t);
        }

        void Update() => Undo();

        void Undo()
        {
            if (appliedOffset == Vector3.zero && appliedRoll == 0f) return;
            transform.position -= appliedOffset;
            transform.rotation = transform.rotation * Quaternion.Euler(0f, 0f, -appliedRoll);
            appliedOffset = Vector3.zero;
            appliedRoll = 0f;
        }

        void LateUpdate()
        {
            float s = ReducedMotion.On ? 0f : Current(Time.time);
            if (s <= 0f) return;
            float t = Time.time * 31f;
            Vector3 local = new Vector3(Mathf.PerlinNoise(t, 0.3f) - 0.5f, Mathf.PerlinNoise(0.7f, t) - 0.5f, 0f) * (2f * MaxOffset * s);
            appliedOffset = transform.rotation * local;
            appliedRoll = (Mathf.PerlinNoise(t * 0.8f, 4.1f) - 0.5f) * 2f * MaxRollDeg * s;
            transform.position += appliedOffset;
            transform.rotation = transform.rotation * Quaternion.Euler(0f, 0f, appliedRoll);
        }

        void OnDisable() => Undo();
    }
}
