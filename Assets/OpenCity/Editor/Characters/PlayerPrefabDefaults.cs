using UnityEditor;
using UnityEngine;

namespace OpenCity.EditorTools.Characters
{
    /// <summary>
    /// Reimports the player prefab whenever the runtime code is rebuilt. The prefab leaves most FootIK and PlayerMotor fields
    /// out (their defaults in code are the tuning), and Unity bakes those defaults into the prefab's import result in the
    /// Library. A change that only moves a default keeps the scripts' serialized layout, so it never reimported the prefab: in
    /// a warm editor slot uphillSwingClear 0.04 to 0.07 and slopeDownSlow 0.3 to 0.8 moved no bone in the tests (and a build
    /// would have shipped the old values). The version follows the runtime assembly (a rebuild of it has a new module id),
    /// which Unity reads again after each domain reload, so the prefab is imported again with the new code's defaults. The
    /// project has this one prefab, so the reimport is cheap.
    /// </summary>
    public sealed class PlayerPrefabDefaults : AssetPostprocessor
    {
        public override uint GetVersion() =>
            unchecked((uint)typeof(OpenCity.Player.FootIK).Assembly.ManifestModule.ModuleVersionId.GetHashCode());

        void OnPostprocessPrefab(GameObject root) { }
    }
}
