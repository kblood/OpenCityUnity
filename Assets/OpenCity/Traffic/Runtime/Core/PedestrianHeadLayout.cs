using System;
using System.Collections.Generic;
using GameSystems.Traffic;

namespace OpenCity.Traffic
{
    /// <summary>One crossing of a signalled junction as the crowd's walk graph has it (JS frame): its two ends and the strip's width.</summary>
    public struct SignalCrossing
    {
        public string Junction;
        public double JunctionX, JunctionZ;
        public double FromX, FromZ, ToX, ToZ, Width;
    }

    /// <summary>A pedestrian signal head on its pole: the pole's foot (JS frame), the way the head looks, its junction and the axis its crossing is walked along.</summary>
    public struct PedestrianHead
    {
        public string Junction, Axis;
        public double X, Z;
        /// <summary>The way the head looks (unit, JS frame): along its crossing towards the far kerb, where the people waiting see it.</summary>
        public double LookX, LookZ;
    }

    /// <summary>
    /// Where the pedestrian signal heads of the signalled junctions stand: a pole at each end of every crossing, on the pavement
    /// <see cref="Kerbward"/> on from the walk line's node towards the kerb (the node is about 1.9 m back from it) and beside the
    /// crossing on the side away from the junction (out of the turning cars' way), its head looking across at the people waiting
    /// on the far kerb. A crossing more than <see cref="MaxSkewDegrees"/> off the street grid (an unmarked
    /// crossing the crowd made over a bend) gets none.
    /// </summary>
    public static class PedestrianHeadLayout
    {
        public const double Kerbward = 0.8, Beside = 0.6, MaxSkewDegrees = 20;

        public static List<PedestrianHead> Heads(IEnumerable<SignalCrossing> crossings)
        {
            var heads = new List<PedestrianHead>();
            double maxSkew = Math.Tan(MaxSkewDegrees * Math.PI / 180);
            foreach (var c in crossings)
            {
                double dx = c.ToX - c.FromX, dz = c.ToZ - c.FromZ, length = Math.Sqrt(dx * dx + dz * dz);
                if (!(length > 1)) continue;
                double major = Math.Max(Math.Abs(dx), Math.Abs(dz)), minor = Math.Min(Math.Abs(dx), Math.Abs(dz));
                if (minor > major * maxSkew) continue;
                double ux = dx / length, uz = dz / length;
                string axis = SignalFaces.WalkAxis(dx, dz);
                // the side away from the junction: the crossing's normal that points from its middle away from the junction's centre
                double nx = -uz, nz = ux;
                double mx = (c.FromX + c.ToX) / 2 - c.JunctionX, mz = (c.FromZ + c.ToZ) / 2 - c.JunctionZ;
                if (nx * mx + nz * mz < 0) { nx = -nx; nz = -nz; }
                double side = Math.Max(0, c.Width) / 2 + Beside;
                for (int end = 0; end < 2; end++)
                {
                    // out of the crossing at this end (onto the pavement), and looking back across it
                    double ox = end == 0 ? -ux : ux, oz = end == 0 ? -uz : uz;
                    double ex = end == 0 ? c.FromX : c.ToX, ez = end == 0 ? c.FromZ : c.ToZ;
                    heads.Add(new PedestrianHead
                    {
                        Junction = c.Junction, Axis = axis, X = ex - ox * Kerbward + nx * side, Z = ez - oz * Kerbward + nz * side, LookX = -ox, LookZ = -oz,
                    });
                }
            }
            return heads;
        }
    }
}
