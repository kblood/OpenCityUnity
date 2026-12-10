using System;
using GameSystems.Core;

namespace OpenCity.CityData
{
    /// <summary>
    /// Where imported city content sits in Unity. World space is the export's JS frame mirrored in x (GameSystems JsFrame:
    /// Unity x = -JS x, yaw = -JS yaw), kept in doubles. Each 192 m tile scene has one root at its tile centre; everything in
    /// the tile is stored relative to that root in floats, so float error stays at the size of a tile (about 1e-5 m), not of
    /// the city. The floating origin (FloatingOrigin, OriginShift) then moves the roots, never the tile-local content.
    /// </summary>
    public static class CityPlacement
    {
        /// <summary>The Unity world position (doubles) of a tile root: the tile centre at y 0.</summary>
        public static void TileRoot(CityGrid grid, int i, int j, out double x, out double z)
        {
            var b = grid.TileBounds(i, j);
            JsFrame.ToUnity(b.CentreX, 0, b.CentreZ, out x, out _, out z);
        }

        /// <summary>A JS-frame point as a float position under the root of tile (i, j).</summary>
        public static void ToTileLocal(CityGrid grid, int i, int j, double jsX, double jsY, double jsZ, out float x, out float y, out float z)
        {
            TileRoot(grid, i, j, out double rx, out double rz);
            JsFrame.ToUnity(jsX, jsY, jsZ, out double ux, out double uy, out double uz);
            x = (float)(ux - rx);
            y = (float)uy;
            z = (float)(uz - rz);
        }

        /// <summary>A float position under the root of tile (i, j) back to the JS frame.</summary>
        public static void FromTileLocal(CityGrid grid, int i, int j, float x, float y, float z, out double jsX, out double jsY, out double jsZ)
        {
            TileRoot(grid, i, j, out double rx, out double rz);
            JsFrame.FromUnity(rx + x, y, rz + z, out jsX, out jsY, out jsZ);
        }

        /// <summary>A JS yaw (radians, atan2(x, z)) as a Unity Y rotation in degrees, wrapped to [-180, 180).</summary>
        public static float YawDegrees(double jsYaw) => (float)JsFrame.YawToUnityDegrees(jsYaw);

        /// <summary>A Unity Y rotation in degrees back to a JS yaw in radians, wrapped to [-pi, pi).</summary>
        public static double JsYawFromDegrees(double unityDegrees) => JsFrame.YawFromUnity(unityDegrees / JsFrame.RadToDeg);

        /// <summary>
        /// A box's rotation as Unity Euler angles in degrees (apply as Quaternion.Euler(pitch, yaw, 0)). three.js boxes turn in
        /// order YXZ (Ry * Rx); mirroring x keeps a rotation about x and negates one about y.
        /// </summary>
        public static void BoxEuler(double jsYaw, double jsPitch, out float pitchDegrees, out float yawDegrees)
        {
            pitchDegrees = (float)(jsPitch * JsFrame.RadToDeg);
            yawDegrees = YawDegrees(jsYaw);
        }

        /// <summary>Absolute angle difference in degrees, wrapped.</summary>
        public static double AngleErrorDegrees(double aRadians, double bRadians) => Math.Abs(JsFrame.AngleDelta(aRadians, bRadians)) * JsFrame.RadToDeg;
    }
}
