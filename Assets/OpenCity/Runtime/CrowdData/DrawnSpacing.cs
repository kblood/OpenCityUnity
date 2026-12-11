using System;
using GameSystems.Crowd;

namespace OpenCity.CrowdData
{
    /// <summary>
    /// Body spacing where the walkers are drawn (lane U7b). The crowd simulation keeps its walkers' capsules apart, but a near
    /// rig is drawn where its own feet carried it (<see cref="GaitFollower"/>), up to <see cref="GaitFollower.MaxError"/> from
    /// the simulation's position, so two near rigs (or a rig and the player) could still meet. Each frame the director puts the
    /// drawn walkers in here (the near rigs movable, the figures round them fixed), and <see cref="Separate"/> pushes the
    /// movable ones apart until no two capsules overlap and none overlaps the player's: the rendered roots never interpenetrate.
    /// The planted feet stay on their pins (FootIK); a push only bends the legs a little, and the next stance plants where the
    /// body was pushed to. <see cref="ClipPlayer"/> cuts the player's step against the same drawn positions (it slides round
    /// them). With <see cref="Solids"/> a movable walker is also pushed out of the solids (a pole, a bin, a wall: the capsule
    /// from <see cref="Bottom"/> to <see cref="Top"/> above its feet). Positions in any flat frame (x, z in metres); the
    /// solids' frame when there are solids.
    /// </summary>
    public sealed class DrawnSpacing
    {
        /// <summary>The capsule radius of a walker and of the player (m), and the extra gap a push leaves.</summary>
        public double Radius = CrowdCity.BodyRadius, PlayerRadius = 0.34, Margin = 0.01;
        public int Iterations = 10;
        /// <summary>Solids the movable walkers are kept out of (null: none), and the capsule's height range above the feet.</summary>
        public IObstacleClearance Solids;
        public double Bottom = 0.1, Top = 1.75;

        public double[] X = new double[64], Z = new double[64], Y = new double[64], DX = new double[64], DZ = new double[64];
        public bool[] Fixed = new bool[64];
        public int Count;

        /// <summary>Pushes this frame and in all, the total and largest push (m).</summary>
        public int FramePushes;
        public long Pushes;
        public double PushSum, PushMax;

        public void Clear() => Count = 0;

        /// <summary>Adds a drawn walker (its feet at height <paramref name="y"/>); its index. A fixed one is never pushed (a
        /// figure, a walker without a rig).</summary>
        public int Add(double x, double z, bool isFixed, double y = 0)
        {
            if (Count == X.Length)
            {
                int n = X.Length * 2;
                Array.Resize(ref X, n); Array.Resize(ref Z, n); Array.Resize(ref Y, n); Array.Resize(ref DX, n); Array.Resize(ref DZ, n);
                Array.Resize(ref Fixed, n);
            }
            X[Count] = x; Z[Count] = z; Y[Count] = y; DX[Count] = DZ[Count] = 0; Fixed[Count] = isFixed;
            return Count++;
        }

        /// <summary>
        /// Pushes the movable walkers apart (each pair by half the overlap, a movable one off a fixed one and off the player by
        /// all of it) until every pair is at least two radii plus the margin apart. Each pass parts the pairs first and then
        /// the player and the solids, so those two win where the rules disagree. <see cref="DX"/>/<see cref="DZ"/> say how far
        /// each moved.
        /// </summary>
        public void Separate(bool player, double px, double pz)
        {
            double need = 2 * Radius + Margin, need2 = need * need, needP = Radius + PlayerRadius + Margin;
            FramePushes = 0;
            for (int iter = 0; iter < Iterations; iter++)
            {
                bool moved = false;
                for (int i = 0; i < Count; i++)
                {
                    bool fi = Fixed[i];
                    for (int j = i + 1; j < Count; j++)
                    {
                        if (fi && Fixed[j]) continue;
                        double ex = X[j] - X[i], ez = Z[j] - Z[i], d2 = ex * ex + ez * ez;
                        if (d2 >= need2) continue;
                        double d = Math.Sqrt(d2);
                        double ux = d < 1e-6 ? 1 : ex / d, uz = d < 1e-6 ? 0 : ez / d, gap = need - d; // on top of each other: apart along x
                        double wi = fi ? 0 : Fixed[j] ? 1 : 0.5, wj = 1 - wi;
                        Move(i, -ux * gap * wi, -uz * gap * wi);
                        Move(j, ux * gap * wj, uz * gap * wj);
                        moved = true;
                    }
                }
                if (player)
                    for (int i = 0; i < Count; i++)
                    {
                        if (Fixed[i]) continue;
                        double ex = X[i] - px, ez = Z[i] - pz, d2 = ex * ex + ez * ez;
                        if (d2 < needP * needP)
                        {
                            double d = Math.Sqrt(d2), gap = needP - d;
                            if (d < 1e-6) Move(i, gap, 0);
                            else Move(i, ex / d * gap, ez / d * gap);
                            moved = true;
                        }
                    }
                // Out of the solids last, so a push never leaves a capsule in a pole (a walker pressed between the two keeps the
                // solid's side: the next pass parts the pair again along it).
                if (Solids != null)
                    for (int i = 0; i < Count; i++)
                    {
                        if (Fixed[i]) continue;
                        double need1 = Radius + Margin;
                        double c = Solids.Clearance(X[i], Z[i], Y[i] + Bottom, Y[i] + Top, need1 + 0.05, out double gx, out double gz);
                        if (c >= need1 || gx == 0 && gz == 0) continue;
                        Move(i, gx * (need1 - c), gz * (need1 - c));
                        moved = true;
                    }
                if (!moved) break;
            }
            for (int i = 0; i < Count; i++)
            {
                double m = Math.Sqrt(DX[i] * DX[i] + DZ[i] * DZ[i]);
                if (m < 1e-9) continue;
                FramePushes++;
                Pushes++;
                PushSum += m;
                PushMax = Math.Max(PushMax, m);
            }
        }

        private void Move(int i, double dx, double dz)
        {
            if (dx == 0 && dz == 0) return;
            X[i] += dx; Z[i] += dz; DX[i] += dx; DZ[i] += dz;
        }

        /// <summary>
        /// The player's step (<paramref name="dx"/>, <paramref name="dz"/>) from (<paramref name="x"/>, <paramref name="z"/>) cut
        /// so its capsule never runs into a drawn walker's: it slides round them (as the crowd's Bodies.ClipPlayer does against
        /// the simulation's walkers), and a step it cannot slide is not taken. A walker already that close only stops the
        /// player coming closer. <paramref name="extra"/>: how far a walker may move before the next frame's check (m).
        /// </summary>
        public void ClipPlayer(double x, double z, ref double dx, ref double dz, double extra = 0.02)
        {
            double step = Math.Sqrt(dx * dx + dz * dz);
            if (step < 1e-9 || Count == 0) return;
            double need = PlayerRadius + Radius + extra, reach = need + step + 0.05;
            double nx = x + dx, nz = z + dz;
            for (int iter = 0; iter < 3; iter++)
            {
                bool moved = false;
                for (int k = 0; k < Count; k++)
                {
                    double wx = X[k], wz = Z[k];
                    if (Math.Abs(wx - x) > reach || Math.Abs(wz - z) > reach) continue;
                    double d1 = Flat(nx, nz, wx, wz), d0 = Flat(x, z, wx, wz);
                    if (d1 >= need || d0 < 1e-6) continue;
                    double ux = (x - wx) / d0, uz = (z - wz) / d0, mx = nx - x, mz = nz - z, inward = -(mx * ux + mz * uz);
                    if (inward > 0) { mx += inward * ux; mz += inward * uz; }
                    nx = x + mx; nz = z + mz;
                    double ex = nx - wx, ez = nz - wz, d = Math.Sqrt(ex * ex + ez * ez), keep = Math.Min(need, d0);
                    if (d < keep && d > 1e-6) { nx = wx + ex / d * keep; nz = wz + ez / d * keep; }
                    moved = true;
                }
                if (!moved) break;
            }
            for (int k = 0; k < Count; k++)
            {
                double d1 = Flat(nx, nz, X[k], Z[k]);
                if (d1 < need - 1e-6 && d1 < Flat(x, z, X[k], Z[k]) - 1e-6) { dx = 0; dz = 0; return; }
            }
            double got = Flat(nx, nz, x, z);
            if (got > step) { nx = x + (nx - x) * step / got; nz = z + (nz - z) * step / got; }
            dx = nx - x; dz = nz - z;
        }

        /// <summary>
        /// The capsule audit of the drawn walkers: pairs closer than two <paramref name="radius"/> (overlaps) and closer than
        /// <paramref name="brush"/>, walkers within <paramref name="radius"/> plus the player's radius of the player, and the
        /// smallest gaps. Only pairs with a movable (rig) walker in them count when <paramref name="rigsOnly"/>.
        /// </summary>
        public void Audit(double radius, double brush, bool player, double px, double pz, bool rigsOnly,
            ref int overlaps, ref int brushes, ref int playerOverlaps, ref double minGap, ref double minPlayerGap)
        {
            double o2 = 4 * radius * radius, b2 = brush * brush, p = radius + PlayerRadius;
            for (int i = 0; i < Count; i++)
            {
                for (int j = i + 1; j < Count; j++)
                {
                    if (rigsOnly && Fixed[i] && Fixed[j]) continue;
                    double ex = X[j] - X[i], ez = Z[j] - Z[i], d2 = ex * ex + ez * ez;
                    if (d2 >= b2) continue;
                    double d = Math.Sqrt(d2);
                    minGap = Math.Min(minGap, d);
                    if (d2 < o2) overlaps++; else brushes++;
                }
                if (player && !(rigsOnly && Fixed[i]))
                {
                    double d = Flat(X[i], Z[i], px, pz);
                    minPlayerGap = Math.Min(minPlayerGap, d);
                    if (d < p) playerOverlaps++;
                }
            }
        }

        private static double Flat(double ax, double az, double bx, double bz)
        {
            double ex = ax - bx, ez = az - bz;
            return Math.Sqrt(ex * ex + ez * ez);
        }
    }
}
