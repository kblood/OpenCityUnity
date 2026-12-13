using System;
using System.Collections.Generic;
using GameSystems.Traffic;

namespace OpenCity.Traffic
{
    /// <summary>One signal face: where it hangs (JS frame), the axis it serves ("x" or "z") and which way it looks (+1 or -1 along that axis).</summary>
    public struct SignalHead
    {
        public string Intersection, Axis;
        public double X, Y, Z;
        public int Facing;
        /// <summary>0 the arm's end over the road, 1 the pedestal at the pole's foot.</summary>
        public int Tier;
    }

    /// <summary>
    /// The signal poles of OpenCity's real-scale city (src/game/city/real-props.js realSignalPoles: one pole at each corner of every signalled
    /// junction, half the widest street's kerb-to-kerb plus 0.7 m out from its centre on both axes) and the faces they carry. The look kit
    /// (U2, LookKit poles) draws the pole, its arm along the diagonal towards the junction and two blank housings; these are the lamps. A
    /// corner pole carries a face for each crossing street: the face looks out along its street towards oncoming traffic, on the arm's end
    /// (5.35 m) and at the foot (2.9 m).
    /// </summary>
    public static class SignalHeadLayout
    {
        /// <summary>Half the kerb-to-kerb width of each street class (layout.json profiles: arterial 21.3, downtown 11.5, collector 14.55, local 8.2).</summary>
        public static double HalfKerb(string cls)
        {
            switch (cls)
            {
                case "arterial": return 10.65;
                case "downtown": return 5.75;
                case "collector": return 7.275;
                case "local": return 4.1;
                default: return 6;
            }
        }

        public static readonly int[][] Corners = { new[] { 1, 1 }, new[] { -1, 1 }, new[] { 1, -1 }, new[] { -1, -1 } };
        public const double ArmLength = 5.6, ArmHeight = 5.35, PedestalHeight = 2.9, PedestalOffset = 0.18, Side = 0.2;

        /// <summary>The pole of corner (sx, sz) at a junction: its foot, in the JS frame.</summary>
        public static void PoleFoot(LaneIntersection junction, IList<string> classes, int sx, int sz, out double x, out double z)
        {
            double half = 0;
            foreach (string c in classes) half = Math.Max(half, HalfKerb(c));
            if (classes.Count == 0) half = HalfKerb("downtown");
            half += 0.7;
            x = junction.X + sx * half;
            z = junction.Z + sz * half;
        }

        /// <summary>
        /// The direction of travel (+1 or -1 along the face's axis) of the cars that see this face: a face looks out along its street
        /// towards the oncoming traffic, so it serves the cars driving against its facing. TrafficGraph names a protected left
        /// "axis:sign" by the entry lane's direction of travel, so this is the sign a face compares with (SignalFaces.For).
        /// </summary>
        public static int Approach(SignalHead head) => -head.Facing;

        /// <summary>What <paramref name="head"/> shows in <paramref name="phase"/>: its own approach's lamp, so a protected left lights only the turning approach.</summary>
        public static SignalLamp Lamp(SignalState phase, SignalHead head) => SignalFaces.For(phase, head.Axis, Approach(head));

        public static List<SignalHead> Heads(LaneIntersection junction, IList<string> classes)
        {
            var heads = new List<SignalHead>(16);
            foreach (var corner in Corners)
            {
                int sx = corner[0], sz = corner[1];
                PoleFoot(junction, classes, sx, sz, out double fx, out double fz);
                // the arm runs along (-sx, -sz) / sqrt 2 towards the junction centre
                double k = 1 / Math.Sqrt(2);
                double armX = fx - sx * k * ArmLength, armZ = fz - sz * k * ArmLength;
                double footX = fx - sx * k * PedestalOffset, footZ = fz - sz * k * PedestalOffset;
                for (int tier = 0; tier < 2; tier++)
                {
                    double cx = tier == 0 ? armX : footX, cz = tier == 0 ? armZ : footZ, y = tier == 0 ? ArmHeight : PedestalHeight;
                    // an x face sits beside the housing on the pole's side of the x axis, looking out along x; a z face likewise
                    heads.Add(new SignalHead { Intersection = junction.Id, Axis = "x", X = cx + sx * Side, Y = y, Z = cz, Facing = sx, Tier = tier });
                    heads.Add(new SignalHead { Intersection = junction.Id, Axis = "z", X = cx, Y = y, Z = cz + sz * Side, Facing = sz, Tier = tier });
                }
            }
            return heads;
        }
    }
}
