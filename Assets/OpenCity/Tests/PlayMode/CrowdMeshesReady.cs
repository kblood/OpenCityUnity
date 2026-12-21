using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane polish-4: before PlayMode tests with a crowd, the crowd's readable mesh copies (Generated/Resources/Crowd, CrowdRigBuilder)
    /// are made if missing or stale, as a player build makes them. Generated/ is kept per Unity slot, so without this a slot that never
    /// built a player drew no far figures and a slot that had did; now every slot runs the crowd the way the game does. Up to date it
    /// only compares a stamp. The builder is editor code, reached by name (this assembly also goes into players).
    /// </summary>
    public sealed class CrowdMeshesReady : IPrebuildSetup
    {
        public void Setup()
        {
#if UNITY_EDITOR
            var builder = System.Type.GetType("OpenCity.EditorTools.Crowd.CrowdRigBuilder, OpenCity.Editor");
            var ensure = builder?.GetMethod("Ensure", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (ensure == null) { UnityEngine.Debug.LogWarning("[crowd] CrowdRigBuilder.Ensure not found: the crowd runs without readable copies"); return; }
            UnityEngine.Debug.Log("[crowd] test setup: " + ensure.Invoke(null, null));
#endif
        }
    }
}
