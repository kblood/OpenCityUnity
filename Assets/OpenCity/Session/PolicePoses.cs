using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>The officers' aim and grip and the cuffed player's hands, posed after the animators, FootIK and the player's own weapon
    /// pose (500) have written the bones (lane police-combat).</summary>
    [DefaultExecutionOrder(550)]
    public sealed class PolicePoses : MonoBehaviour
    {
        public PoliceHost Host;

        void LateUpdate()
        {
            if (Host != null && Host.isActiveAndEnabled) Host.LatePose();
        }
    }
}
