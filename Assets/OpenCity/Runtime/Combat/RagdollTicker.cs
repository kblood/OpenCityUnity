using UnityEngine;

namespace OpenCity.Combat
{
    /// <summary>
    /// Lane polish-3: ticks the ragdolls once a frame (<see cref="Ragdoll"/>: the tone that folds a falling body for its first second,
    /// and the cap once a ragdoll over it has had its fall). One hidden object made with the first ragdoll and kept across scenes; a
    /// few dozen sums a frame while a body falls, nothing otherwise.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class RagdollTicker : MonoBehaviour
    {
        static RagdollTicker one;

        /// <summary>The ticker, made if there is none (play mode only).</summary>
        internal static void Ensure()
        {
            if (one != null || !Application.isPlaying) return;
            var go = new GameObject("Ragdoll ticker") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            one = go.AddComponent<RagdollTicker>();
        }

        void Update() => Ragdoll.Tick(Time.deltaTime);

        void OnDestroy()
        {
            if (one == this) one = null;
        }
    }
}
