using OpenCity.Tiers;
using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>The player prefab put into a scene, as the game's start and every smoke route do it.</summary>
    public static class PlayerSpawn
    {
        /// <summary>The player at <paramref name="position"/>, on the Ignore Raycast layer, FootIK at the tier's quality; false with the
        /// reason when the build lacks the prefab or its parts.</summary>
        public static bool At(Vector3 position, float yawDegrees, out PlayerMotor motor, out FootIK feet, out string problem)
        {
            motor = null;
            feet = null;
            problem = null;
            var prefab = Resources.Load<GameObject>(PlayerRoute.PrefabResource);
            if (prefab == null) { problem = $"no Resources/{PlayerRoute.PrefabResource} prefab in the build (Ci.BuildPlayerAssets)"; return false; }
            var player = Object.Instantiate(prefab, position, Quaternion.Euler(0f, yawDegrees, 0f));
            player.name = "Player";
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2; // Ignore Raycast
            motor = player.GetComponent<PlayerMotor>();
            feet = player.GetComponentInChildren<FootIK>();
            if (motor == null || feet == null) { problem = "the player prefab lacks PlayerMotor or FootIK"; return false; }
            feet.quality = FootIK.QualityForTier(QualityTiers.Current);
            motor.Teleport(position, yawDegrees);
            return true;
        }

        /// <summary>The city's own camera made the on-foot camera of <paramref name="motor"/>; its URP data, volume and sky stay.</summary>
        public static PlayerCamera Follow(Camera cam, PlayerMotor motor)
        {
            cam.nearClipPlane = 0.05f;
            if (!cam.TryGetComponent(out PlayerCamera follow)) follow = cam.gameObject.AddComponent<PlayerCamera>();
            follow.target = motor;
            return follow;
        }
    }
}
