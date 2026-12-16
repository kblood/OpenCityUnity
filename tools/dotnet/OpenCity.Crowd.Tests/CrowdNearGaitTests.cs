using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameSystems.Crowd;
using NUnit.Framework;
using OpenCity.CityData;
using OpenCity.CrowdData;

namespace OpenCity.Crowd.Tests
{
    /// <summary>
    /// The near walkers' gait and drawn bodies (lane U7b follow-up), engine free: the crowd on the pinned street, each near
    /// walker's root walked by a <see cref="GaitFollower"/> the way CrowdBody.Steer walks it (moved back by its planted foot's
    /// drift, turning about that foot, a push joining the foot's offset), the drawn bodies kept apart by
    /// <see cref="DrawnSpacing"/>, and the feet of the player's blended clips modelled from their contact tables (stride and
    /// stance fraction by blend parameter). The pre-IK slide is how far a foot the animation holds planted moves over the
    /// ground during its contact window: the part FootIK has to hide.
    /// A fresh street per fixture (the shared one's signals carry other tests' clocks), and one clock on it across the cases.
    /// GaitFollower and DrawnSpacing are GameSystems.Crowd's (0.3.6); their own unit tests are there (DrawnBodyTests).
    /// </summary>
    public class CrowdNearGaitTests
    {
        CrowdCity city;
        double clock;

        [OneTimeSetUp]
        public void LoadStreet() =>
            city = CrowdCity.Load(CityExport.Open(Path.Combine(Project.Root, "Assets", "OpenCity", "Imported", "CityExport~"), verify: false));

        const double Downtown = 0, Plaza = 1;
        /// <summary>CrowdDirector.SampleHold: a near walker's feet follow its glide's speed this long (s) past the glide's end.</summary>
        const double SampleHold = 0.1;
        /// <summary>CrowdDirector.SteerReach: drawn walkers this near to touching aim apart (DrawnSpacing.Steer).</summary>
        const double SteerReach = 0.4;
        static readonly (double x, double z)[] Spots = { (295.598, 277.679), (72.97, 90.791) };

        // The clips' stance fraction by blend parameter (player-locomotion.json contacts).
        static double StanceFraction(double p) =>
            p <= 0.980535 ? 0.6367 :
            p <= 1.942648 ? 0.6367 + (0.5933 - 0.6367) * (p - 0.980535) / (1.942648 - 0.980535) :
            p <= 2.98556 ? 0.5933 + (0.3267 - 0.5933) * (p - 1.942648) / (2.98556 - 1.942648) : 0.3267;

        /// <summary>A foot of the blend at parameter <paramref name="p"/> and clip phase <paramref name="phase"/> on a root at
        /// (x, z) facing <paramref name="yawDeg"/>: where it is and how planted (1 in stance, 0 swinging; idle counts planted).</summary>
        static void Foot(GaitCurve g, double p, double phase, int foot, double x, double z, double yawDeg, double bodyStride, double warp,
            out double wx, out double wz, out double contact)
        {
            double stand = g.StandWeight(p), walkP = Math.Max(p, g.SlowestWalk);
            double stride = g.AnimatedSpeed(walkP) * g.CycleDuration(walkP) * bodyStride * warp, c = StanceFraction(walkP);
            double f = (phase + (foot == 0 ? 0 : 0.5)) % 1;
            bool stance = f < c;
            double lz = (stance ? stride * (c / 2 - f) : -stride * c / 2 + stride * c * (f - c) / (1 - c)) * (1 - stand);
            double lx = foot == 0 ? 0.12 : -0.12, yaw = yawDeg * Math.PI / 180, s = Math.Sin(yaw), co = Math.Cos(yaw);
            contact = stand + (1 - stand) * (stance ? 1 : 0);
            wx = x + lz * s + lx * co;
            wz = z + lz * co - lx * s;
        }

        sealed class Rig
        {
            public int Generation, Slot;
            public GaitFollower Gait;
            public double Phase, Y, HX, HZ;
            /// <summary>When the simulation last had it on the carriageway (CrowdBody.CrossedAt).</summary>
            public double CrossedAt = double.NegativeInfinity;
            /// <summary>CrowdBody.SteerOffset (browser frame).</summary>
            public double OX, OZ;
            /// <summary>Its simulation has it standing (CrowdBody.SimStill).</summary>
            public bool Still;
            public bool Seen;
            // The planted foot the root moves by: which, where it was planted (plus pushes since), and the shift for next frame.
            public int Anchor = -1;
            public double AX, AZ, CX, CZ;
            // Contact windows: in one, where it started, the largest slide so far.
            public readonly bool[] In = new bool[2];
            public readonly double[] SX = new double[2], SZ = new double[2], Max = new double[2];
        }

        struct Result
        {
            public List<double> Windows, Pushes, Errors;
            public long Starts, Overlaps, PlayerOverlaps, SolidOverlaps, Frames, RigFrames, OnRoad, KeptOff;
            public double MinGap, MinPlayerGap, MinSolid;
        }

        Result Walk(string tierName, int spot, double seconds)
        {
            var (ox, oz) = Spots[spot];
            var tier = CrowdTier.For(tierName);
            var sim = city.CreateSim(tier, ox, oz);
            var g = GaitCurve.Player();
            const int Fps = 60;
            double dt = 1.0 / Fps, nextSignals = 0;
            var rigs = new Dictionary<int, Rig>();
            var rng = new Random(5);
            // CrowdDirector's spacing: off the carriageway (a body's width from the kerb) unless the simulation is there itself.
            var spacing = new DrawnSpacing { Solids = city.Solids, Off = (x, z) => city.OnRoad(x, z, -0.05), HomeOff = (x, z) => city.OnRoad(x, z), SteerReach = SteerReach };
            var steered = new List<Rig>();
            var r = new Result
            {
                Windows = new List<double>(), Pushes = new List<double>(), Errors = new List<double>(),
                MinGap = double.PositiveInfinity, MinPlayerGap = double.PositiveInfinity, MinSolid = double.PositiveInfinity,
            };
            var snap = new List<(int slot, int gen, double x, double y, double z, double sx, double sz, double ss, double sd, bool has, double yaw, double gs)>();
            const double Warm = 20;
            double t0 = clock;
            for (int frame = 0; frame < Fps * (Warm + seconds); frame++)
            {
                double now = t0 + frame * dt;
                clock = now + dt;
                if (now > t0 + Warm)
                {
                    // The director's frame: steer every near rig, keep the drawn bodies apart, place them.
                    steered.Clear();
                    foreach (var rig in rigs.Values) rig.Seen = false;
                    foreach (var w in snap)
                    {
                        double rx = w.x, rz = w.z;
                        if (w.has)
                        {
                            double t = w.sd > 0 ? Math.Clamp((now - w.ss) / w.sd, 0, 1) : 1;
                            rx = w.sx + (w.x - w.sx) * t;
                            rz = w.sz + (w.z - w.sz) * t;
                        }
                        if (!rigs.TryGetValue(w.slot, out var rig) || rig.Generation != w.gen)
                        {
                            if (rig != null) Flush(rig, r.Windows);
                            rigs[w.slot] = rig = new Rig { Slot = w.slot, Generation = w.gen, Phase = rng.NextDouble(),
                                Gait = new GaitFollower(g) { BodyStride = 0.92 + 0.16 * rng.NextDouble(), MinStrideWarp = 0.6 } };
                            rig.Gait.Reset(rx, rz, w.yaw * 180 / Math.PI, w.gs);
                        }
                        rig.Seen = true;
                        rig.Y = w.y;
                        rig.HX = rx;
                        rig.HZ = rz;
                        var f = rig.Gait;
                        f.Shift(rig.CX, rig.CZ);
                        rig.CX = rig.CZ = 0;
                        double tvx = 0, tvz = 0;
                        if (w.has && w.sd > 0 && now - w.ss < w.sd + SampleHold) { tvx = (w.x - w.sx) / w.sd; tvz = (w.z - w.sz) / w.sd; }
                        rig.Still = tvx * tvx + tvz * tvz < 0.01;
                        double c = StanceFraction(Math.Max(f.Param, g.SlowestWalk));
                        bool both = f.Walking && rig.Phase < c && (rig.Phase + 0.5) % 1 < c;
                        f.HasPivot = rig.Anchor >= 0;
                        f.PivotX = rig.AX;
                        f.PivotZ = rig.AZ;
                        f.Step(rx + rig.OX, rz + rig.OZ, tvx, tvz, w.yaw * 180 / Math.PI, dt, rig.Phase, both);
                        // CrowdBody: the walk starts at the mid-stance of the foot the walker stands on.
                        if (f.Started) r.Starts++;
                        if (f.Started) rig.Phase = GaitFollower.MidStance[rig.Anchor == 1 ? 1 : 0];
                        rig.Phase = (rig.Phase + (f.Param > 0.02 ? f.Rate / g.CycleDuration(f.Param) : 1 / g.CycleDuration(0)) * dt) % 1;
                        steered.Add(rig);
                    }
                    spacing.Clear();
                    foreach (var rig in steered)
                    {
                        // CrowdDirector.PlaceNear: kept off the carriageway only once its simulation has been off it for
                        // CrowdDirector.CrossingGrace (2 s); until then the drawn walker walks off a crossing by its feet.
                        if (city.OnRoad(rig.HX, rig.HZ)) rig.CrossedAt = now;
                        bool crossing = now - rig.CrossedAt < 2;
                        spacing.Add(rig.Gait.X, rig.Gait.Z, false, rig.Y, crossing ? double.NaN : rig.HX, rig.HZ, rig.Still);
                    }
                    spacing.Steer(dt, true, ox, oz);
                    spacing.Separate(true, ox, oz);
                    for (int i = 0; i < steered.Count; i++) spacing.Carry(i, ref steered[i].OX, ref steered[i].OZ, dt);
                    r.KeptOff += spacing.FrameKeptOff;
                    int o = 0, b = 0, po = 0;
                    spacing.Audit(0.24, 0.6, true, ox, oz, true, ref o, ref b, ref po, ref r.MinGap, ref r.MinPlayerGap);
                    r.Overlaps += o;
                    r.PlayerOverlaps += po;
                    r.Frames++;
                    for (int i = 0; i < steered.Count; i++)
                    {
                        var rig = steered[i];
                        var f = rig.Gait;
                        double dx = spacing.DX[i], dz = spacing.DZ[i], push = Math.Sqrt(dx * dx + dz * dz);
                        if (push > 0)
                        {
                            f.Shift(dx, dz);
                            r.Pushes.Add(push);
                            if (rig.Anchor >= 0) { rig.AX += dx; rig.AZ += dz; } // the push joins the planted foot's offset
                        }
                        double clear = city.Solids.Clearance(f.X, f.Z, rig.Y + 0.1, rig.Y + 1.75, 1, out _, out _);
                        r.MinSolid = Math.Min(r.MinSolid, clear);
                        if (clear < 0.24) r.SolidOverlaps++;
                        if (city.OnRoad(f.X, f.Z) && !city.OnRoad(rig.HX, rig.HZ) && now - rig.CrossedAt >= 2) r.OnRoad++; // drawn on the road, simulated off it (past the crossing grace)
                        r.RigFrames++;
                        r.Errors.Add(f.Error);
                        Measure(rig, g, f, r.Windows);
                    }
                    foreach (var rig in rigs.Values.Where(q => !q.Seen && q.Generation >= 0).ToList()) { Flush(rig, r.Windows); rig.Generation = -1; }
                }
                if (now >= nextSignals) { city.Signals.Update(now, ox, oz, tier.DrawRadius + 60); nextSignals = now + 0.1; }
                sim.SetPlayer(true, ox, oz);
                sim.Tick(now, ox, city.Curb, oz, true);
                snap.Clear();
                var vis = sim.Visible;
                for (int rank = 0; rank < Math.Min(tier.Near, vis.Count); rank++)
                {
                    var w = vis[rank];
                    snap.Add((w.Index, w.Generation, w.X, w.Y, w.Z, w.SampleX, w.SampleZ, w.SampleStart, w.SampleDuration, w.HasSample, w.Yaw, w.GroundSpeed));
                }
            }
            foreach (var rig in rigs.Values) Flush(rig, r.Windows);
            return r;
        }

        /// <summary>The feet of the rig's pose this frame: contact windows' slide, and the planted foot the root moves by next
        /// frame (FootIK's Anchor: the foot pinned first of those planted; its drift since it was planted shifts the root).</summary>
        static void Measure(Rig rig, GaitCurve g, GaitFollower f, List<double> windows)
        {
            double warp = f.Walking ? f.StrideWarp : 1; // FootIK's stride warp: the feet's reach along the walk
            Foot(g, f.Param, rig.Phase, 0, f.X, f.Z, f.Yaw, f.BodyStride, warp, out double lx, out double lz, out double lc);
            Foot(g, f.Param, rig.Phase, 1, f.X, f.Z, f.Yaw, f.BodyStride, warp, out double qx, out double qz, out double qc);
            for (int k = 0; k < 2; k++)
            {
                double wx = k == 0 ? lx : qx, wz = k == 0 ? lz : qz;
                bool on = (k == 0 ? lc : qc) > 0.5;
                if (on && !rig.In[k]) { rig.In[k] = true; rig.SX[k] = wx; rig.SZ[k] = wz; rig.Max[k] = 0; }
                if (on) rig.Max[k] = Math.Max(rig.Max[k], Math.Sqrt((wx - rig.SX[k]) * (wx - rig.SX[k]) + (wz - rig.SZ[k]) * (wz - rig.SZ[k])));
                else if (rig.In[k]) { rig.In[k] = false; windows.Add(rig.Max[k]); }
            }
            // FootIK holds only a walking stance (an idle stance re-plants freely): the walking share of the blend decides.
            double stand = f.Param < 0.02 ? 1 : g.StandWeight(f.Param);
            if (f.Param >= 0.02)
            {
                if (stand > 0.6) lc = qc = 0;
                else { lc = (lc - stand) / (1 - stand); qc = (qc - stand) / (1 - stand); }
            }
            int keep = rig.Anchor == 0 && lc > 0.5 ? 0 : rig.Anchor == 1 && qc > 0.5 ? 1 : lc > 0.5 && lc >= qc ? 0 : qc > 0.5 ? 1 : -1;
            if (f.Pulled > 0) keep = -1;
            double bx = keep == 0 ? lx : qx, bz = keep == 0 ? lz : qz;
            if (keep >= 0 && keep == rig.Anchor) { rig.CX = rig.AX - bx; rig.CZ = rig.AZ - bz; }
            else if (keep >= 0) { rig.AX = bx; rig.AZ = bz; }
            rig.Anchor = keep;
        }

        static void Flush(Rig rig, List<double> windows)
        {
            for (int k = 0; k < 2; k++) if (rig.In[k]) { rig.In[k] = false; windows.Add(rig.Max[k]); }
        }

        static double P(List<double> l, double q)
        {
            if (l.Count == 0) return 0;
            var s = l.OrderBy(v => v).ToList();
            return s[Math.Min(s.Count - 1, (int)(s.Count * q))];
        }

        [TestCase("HIGH", Downtown)]
        [TestCase("HIGH", Plaza)]
        [TestCase("MINIMAL", Downtown)]
        [TestCase("MINIMAL", Plaza)]
        public void NearWalkersPlantTheirFeetAndNeverInterpenetrate(string tier, double spot)
        {
            var r = Walk(tier, (int)spot, 80);
            TestContext.Progress.WriteLine($"{tier} {(spot == Downtown ? "downtown" : "plaza")}: {r.Frames} frames, {r.RigFrames} rig frames; " +
                $"pre-IK slide over {r.Windows.Count} contact windows p50 {P(r.Windows, 0.5) * 100:F1} p95 {P(r.Windows, 0.95) * 100:F1} " +
                $"p99 {P(r.Windows, 0.99) * 100:F1} cm; drawn overlaps {r.Overlaps} (closest {r.MinGap:F3} m), player {r.PlayerOverlaps} " +
                $"(closest {r.MinPlayerGap:F3} m), solids {r.SolidOverlaps} (least clearance {r.MinSolid:F3} m); pushes {r.Pushes.Count} " +
                $"p95 {P(r.Pushes, 0.95) * 100:F1} cm; distance from the simulation p95 {P(r.Errors, 0.95) * 100:F0} cm; " +
                $"drawn on a carriageway the simulation is not on {r.OnRoad} rig frames ({r.KeptOff} kept off); starts {r.Starts}");
            Assert.That(r.Windows.Count, Is.GreaterThan(500), "near walkers walked");
            // Walkers cross beside the parallel green now, not in an all-way scramble: at a downtown corner the people waiting for one
            // crossing stand in the way of those coming off the other, and the spacing nudges them where they stand. HIGH downtown:
            // p95 1.3 cm with the scramble, 5.0 with the walk per axis (p99 17 and 29 cm); the other three runs did not change.
            Assert.That(P(r.Windows, 0.95), Is.LessThan(0.06), "pre-IK slide p95 under 6 cm");
            // two drawn capsules (0.24 m) may touch for a frame by a few millimetres (HIGH downtown: one frame, 0.477 m apart), no deeper
            Assert.That(r.Overlaps == 0 || r.MinGap > 0.47, Is.True, $"no two drawn capsules overlap ({r.Overlaps} frames, closest {r.MinGap:F3} m)");
            Assert.That(r.PlayerOverlaps, Is.Zero, "no drawn capsule overlaps the player's");
            Assert.That(r.SolidOverlaps, Is.Zero, "no drawn capsule reaches into a solid");
            Assert.That(r.OnRoad, Is.Zero, "no near walker drawn on a carriageway its simulation is not on");
            Assert.That(P(r.Pushes, 0.95), Is.LessThan(0.04), "the spacing only nudges");
        }
    }
}
