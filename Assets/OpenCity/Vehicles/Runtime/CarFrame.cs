using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// The one place that turns the JS car frame into Unity's (lane U5e). The JS car frame is the glTF/GameSystems/browser frame
    /// (+Z forward, +Y up, ground y = 0, driver door at -X; a yaw θ about +Y faces (sin θ, 0, cos θ)). The Unity car-local frame
    /// is <see cref="PlayerCar.Model"/>'s local frame: GlbImporter mirrors x, so a point is (-x, y, z), a quaternion
    /// (x, -y, -z, w) and a JS yaw θ (rad) is the Unity local Euler Y -θ·Rad2Deg. The driver door is at Unity +X.
    /// All JSON (Resources/CarEntry/*.json, player-vehicles.json) stays in the JS frame; only this converts.
    /// </summary>
    public static class CarFrame
    {
        public static Vector3 Point(float[] js) => new Vector3(-js[0], js[1], js[2]);

        /// <summary>The point at <paramref name="i"/> of a flat x, y, z track.</summary>
        public static Vector3 Point(float[] track, int i) => new Vector3(-track[i], track[i + 1], track[i + 2]);

        /// <summary>A JS-frame vector already read into a Vector3 (x not yet negated).</summary>
        public static Vector3 Point(Vector3 js) => new Vector3(-js.x, js.y, js.z);

        /// <summary>Unity local Euler Y (degrees) of a JS yaw (radians).</summary>
        public static float Yaw(float jsYawRad) => -jsYawRad * Mathf.Rad2Deg;

        public static Quaternion YawRotation(float jsYawRad) => Quaternion.Euler(0f, Yaw(jsYawRad), 0f);

        public static Quaternion Rotation(float[] jsQuaternion) =>
            new Quaternion(jsQuaternion[0], -jsQuaternion[1], -jsQuaternion[2], jsQuaternion[3]);

        /// <summary>A door's local rotation at open fraction <paramref name="f"/>: closed base, then the signed JS open angle
        /// (driver door +1.15/+1.18, passenger negative) about the mirrored hinge axis (0, -1, 0), as DamagePartsBinding turns it.</summary>
        public static Quaternion Door(Quaternion closedBase, float openAngleRad, float f) =>
            closedBase * Quaternion.AngleAxis(-openAngleRad * f * Mathf.Rad2Deg, Vector3.up);

        /// <summary>The open fraction a door rotation shows (its angle about up from the closed base over the open angle),
        /// at least 0; used to read a damage-open door back as a fraction.</summary>
        public static float DoorFraction(Quaternion closedBase, Quaternion rotation, float openAngleRad)
        {
            if (Mathf.Abs(openAngleRad) < 1e-4f) return 0f;
            Quaternion rel = Quaternion.Inverse(closedBase) * rotation;
            float angle = 2f * Mathf.Atan2(rel.y, rel.w); // signed about +Y (rad), assuming a turn about up
            if (angle > Mathf.PI) angle -= 2f * Mathf.PI;
            if (angle < -Mathf.PI) angle += 2f * Mathf.PI;
            return Mathf.Max(0f, -angle / openAngleRad);
        }
    }
}
