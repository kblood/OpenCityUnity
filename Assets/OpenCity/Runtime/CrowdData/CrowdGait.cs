using System;

namespace OpenCity.CrowdData
{
    /// <summary>
    /// The player's locomotion clips as the 1D blend tree plays them (Runtime/Player/GaitTable without the engine): per clip the
    /// blend threshold (the ground speed it was made for), its stride and cycle. The blend tree mixes the two neighbouring clips'
    /// poses and cycle lengths with the same weights, so at blend parameter p the feet travel lerp(stride) / lerp(duration) per
    /// second at playback rate 1.
    /// </summary>
    public sealed class GaitCurve
    {
        public readonly double[] Speed, Stride, Duration;
        public double MinRate = 0.35, MaxRate = 1.6;

        public GaitCurve(double[] speed, double[] stride, double[] duration)
        {
            if (speed == null || stride == null || duration == null || speed.Length == 0 || speed.Length != stride.Length || speed.Length != duration.Length)
                throw new ArgumentException("one speed, stride and duration per clip");
            Speed = speed; Stride = stride; Duration = duration;
        }

        /// <summary>The player's clips (Characters/Player/player-locomotion.json): idle, walk_slow, walk, jog, sprint.</summary>
        public static GaitCurve Player() => new GaitCurve(
            new[] { 0, 0.980535, 1.942648, 2.98556, 4.53335 }, new[] { 0, 1.192985, 1.618874, 2.23917, 3.022233 },
            new[] { 8, 1.216667, 0.833333, 0.75, 0.666667 });

        private void Blend(double p, out double stride, out double duration)
        {
            int n = Speed.Length;
            if (p <= Speed[0]) { stride = Stride[0]; duration = Duration[0]; return; }
            for (int i = 0; i + 1 < n; i++)
            {
                if (p > Speed[i + 1]) continue;
                double w = (p - Speed[i]) / Math.Max(1e-4, Speed[i + 1] - Speed[i]);
                stride = Stride[i] + (Stride[i + 1] - Stride[i]) * w;
                duration = Duration[i] + (Duration[i + 1] - Duration[i]) * w;
                return;
            }
            stride = Stride[n - 1]; duration = Duration[n - 1];
        }

        /// <summary>Ground speed of the blended animation at parameter <paramref name="p"/>, rate 1 (m/s on the player's body).</summary>
        public double AnimatedSpeed(double p)
        {
            Blend(p, out double stride, out double duration);
            return duration > 1e-6 ? stride / duration : 0;
        }

        /// <summary>Cycle length (s, rate 1) of the blended animation at parameter <paramref name="p"/>.</summary>
        public double CycleDuration(double p)
        {
            Blend(p, out _, out double duration);
            return duration;
        }

        /// <summary>Playback rate at which the blended animation's feet travel at <paramref name="p"/> (clamped).</summary>
        public double Rate(double p)
        {
            double animated = AnimatedSpeed(p);
            return animated > 1e-4 ? Math.Min(MaxRate, Math.Max(MinRate, p / animated)) : 1;
        }

        /// <summary>The slowest walking clip's speed (the first clip above standing).</summary>
        public double SlowestWalk => Speed.Length > 1 ? Speed[1] : Speed[0];

        /// <summary>Weight of the standing clip at parameter <paramref name="p"/> (1 standing, 0 from the slowest walk up).</summary>
        public double StandWeight(double p) => Speed.Length < 2 || Stride[0] > 0 ? 0 : p <= Speed[0] ? 1 : p >= Speed[1] ? 0 : 1 - (p - Speed[0]) / (Speed[1] - Speed[0]);
    }

    /// <summary>
    /// A near walker's drawn root, moved by its own feet (lane U7b, root-motion consistent). It follows the crowd simulation's
    /// presented position, but walks there as a person does: along its facing, at the speed the gait's planted feet travel,
    /// turning toward a point a little ahead on the walker's way while one foot is planted (a pivot, never with both feet down).
    /// The blend tree's speed parameter (stride and pose) follows the walker's cruising speed slowly and never drops into the
    /// blend with the standing clip while walking, so a planted foot is not moved by a change of blend; the playback rate
    /// (cadence) makes up the rest at once: the simulation's speed plus a correction for how far the root is behind or ahead.
    /// It starts and stops with the feet together (mid-stance, <see cref="MidStance"/>): a start asks the rig to begin the walk
    /// there (<see cref="Started"/>), a stop walks on at the slowest cadence until the clip gets there. A rig that knows its
    /// planted foot (CrowdBody, from FootIK) moves the root by that foot's drift with <see cref="Shift"/>. Standing, the root
    /// settles onto a still simulation position nearby at a shuffle (the feet stay pinned and step); a root more than
    /// <see cref="MaxError"/> off (a shove, a turn no stride could make) is pulled back, a jump over <see cref="Snap"/> taken at once.
    /// Engine frame: x and z in metres, yaw in degrees with yaw 0 facing +z and forward (sin yaw, cos yaw).
    /// </summary>
    public sealed class GaitFollower
    {
        /// <summary>Phases of the walk cycle with the feet together (each foot's mid-stance: the clips' contact windows).</summary>
        public static readonly double[] MidStance = { 0.31, 0.81 };

        public readonly GaitCurve Gaits;
        /// <summary>The body's stride over the clips' (its Humanoid scale over the player's).</summary>
        public double BodyStride = 1;
        /// <summary>How far ahead on the walker's way the heading aims (s of its speed), and at least this far (m).</summary>
        public double Look = 0.4, LookMin = 0.3;
        /// <summary>The along-way correction: m/s of extra (or less) speed per metre behind (or ahead).</summary>
        public double Gain = 2.5;
        /// <summary>The cruising speed's lag (s) speeding up and slowing down: the stride changes that slowly (a planted foot
        /// slides by the stride's change while it is down; the cadence takes up the rest of a speed change at once). Half these
        /// slid the near walkers' planted feet twice as far on the low tiers, whose simulation ticks 8 to 12 times a second.</summary>
        public double CruiseUp = 0.7, CruiseDown = 0.6;
        /// <summary>Turn rate (degrees per second, in single support) walking and turning sharply, and standing.</summary>
        public double TurnWalking = 320, TurnSharp = 520, TurnStanding = 60, StandingSlack = 45;
        /// <summary>Starts walking when the simulation is this far away (m) or moving; stops near a still one.</summary>
        public double StartBeyond = 0.3, StopWithin = 0.25;
        /// <summary>
        /// A standing root settles onto a still simulation position at most this fast (m/s): a glide with the feet down, so 0 by
        /// default (a standing root stays within <see cref="StartBeyond"/> of it, and walks there beyond).
        /// </summary>
        public double Settle = 0;
        public double MaxError = 0.8, Snap = 2.5;

        public double X, Z, Yaw;
        /// <summary>The blend tree's speed parameter (m/s of the clips on the player's body) and playback rate.</summary>
        public double Param, Rate = 1;
        /// <summary>Ground speed of the root (m/s, along its facing), the planted feet's speed.</summary>
        public double Speed;
        public bool Walking, Stopping;
        /// <summary>This step began walking: the rig starts the walk clip at a mid-stance phase.</summary>
        public bool Started;
        /// <summary>Metres the root moved without its feet this step: pulled toward the simulation or settled while standing.</summary>
        public double Pulled;
        /// <summary>The root's distance from the simulation's position after the step, and its share across the facing.</summary>
        public double Error, Lateral;
        /// <summary>The simulation's smoothed speed, and how far the heading was off the aim (degrees) this step.</summary>
        public double TargetSpeed, AimOff;
        /// <summary>
        /// Where the planted foot is (set by the rig before <see cref="Step"/>): a turn pivots the root round it, so the foot
        /// stays where it is. Without one (<see cref="HasPivot"/> false) the root turns about itself.
        /// </summary>
        public bool HasPivot;
        public double PivotX, PivotZ;

        private double vx, vz, cruise, lastPhase = double.NaN;
        private bool started;

        public GaitFollower(GaitCurve gaits) { Gaits = gaits ?? GaitCurve.Player(); }

        private double Stride => Math.Max(0.5, BodyStride);

        /// <summary>Puts the root at a new person's place, facing <paramref name="yaw"/>, walking at <paramref name="speed"/>.</summary>
        public void Reset(double x, double z, double yaw, double speed = 0)
        {
            X = x; Z = z; Yaw = Norm(yaw);
            double r = yaw * Math.PI / 180;
            vx = Math.Sin(r) * speed; vz = Math.Cos(r) * speed;
            Walking = speed > 0.15;
            Stopping = Started = false;
            cruise = Walking ? Math.Max(speed, Gaits.SlowestWalk * Stride) : 0;
            Param = cruise / Stride;
            Rate = Param > 0.02 ? Gaits.Rate(Param) : 1;
            Speed = Param > 0.02 ? Rate * Gaits.AnimatedSpeed(Param) * Stride : 0;
            Pulled = Error = Lateral = 0;
            lastPhase = double.NaN;
            started = true;
        }

        /// <summary>The root moved by (<paramref name="dx"/>, <paramref name="dz"/>): its planted foot's drift taken back.</summary>
        public void Shift(double dx, double dz) { X += dx; Z += dz; }

        /// <summary>
        /// Whether the walk clip's normalized time came to a mid-stance (the feet together) from <paramref name="from"/> to
        /// <paramref name="to"/> (true when either is unknown).
        /// </summary>
        public static bool FeetTogether(double from, double to)
        {
            if (double.IsNaN(from) || double.IsNaN(to)) return true;
            if (to < from) to += Math.Ceiling(from - to);
            if (to - from >= 0.5) return true;
            foreach (double m in MidStance)
            {
                double k = Math.Ceiling(from - m);
                if (m + k <= to && m + k > from) return true;
            }
            return false;
        }

        /// <summary>
        /// One frame: the simulation presents the walker at (<paramref name="tx"/>, <paramref name="tz"/>) gliding at
        /// (<paramref name="tvx"/>, <paramref name="tvz"/>) m/s and facing <paramref name="faceYaw"/>. <paramref name="phase"/>: the walk
        /// clip's normalized time (NaN when unknown: starts and stops at once); <paramref name="doubleSupport"/>: both feet are down
        /// (no turn this frame).
        /// </summary>
        public void Step(double tx, double tz, double tvx, double tvz, double faceYaw, double dt, double phase = double.NaN, bool doubleSupport = false)
        {
            Started = false;
            if (!started) { Reset(tx, tz, faceYaw); return; }
            if (dt <= 0) return;
            double ex = tx - X, ez = tz - Z, dist = Math.Sqrt(ex * ex + ez * ez);
            if (dist > Snap) { Reset(tx, tz, faceYaw, Math.Sqrt(tvx * tvx + tvz * tvz)); return; }
            double k = 1 - Math.Exp(-dt / 0.06);
            vx += (tvx - vx) * k;
            vz += (tvz - vz) * k;
            double v = Math.Sqrt(vx * vx + vz * vz);
            double r = Yaw * Math.PI / 180, fx = Math.Sin(r), fz = Math.Cos(r);
            double along = ex * fx + ez * fz;
            if (!Walking && (v > 0.3 || dist > StartBeyond))
            {
                Walking = true; Stopping = false; Started = true;
                cruise = Math.Max(Math.Max(v, cruise), Gaits.SlowestWalk * Stride);
            }
            else if (Walking && !Stopping && v < 0.12 && (dist < StopWithin || along < 0.05 && dist < 0.6)) Stopping = true;
            else if (Stopping && (v > 0.3 || dist > 0.6)) Stopping = false;
            // The stop: the clip comes to its feet together.
            if (Stopping && FeetTogether(lastPhase, phase)) { Walking = Stopping = false; cruise = 0; }
            lastPhase = phase;

            double want = Yaw, wantSpeed = 0, turnRate = TurnStanding;
            if (Walking && !Stopping)
            {
                // Aim a little ahead on the way: where the simulation will be in Look seconds (at least LookMin on).
                double look = Math.Max(Look, v > 1e-3 ? LookMin / v : 0);
                double ax = ex + vx * look, az = ez + vz * look;
                if (ax * ax + az * az > 1e-6) want = Math.Atan2(ax, az) * 180 / Math.PI;
                double ahead = vx * fx + vz * fz;
                wantSpeed = Math.Max(0, ahead + Gain * along);
                wantSpeed = Math.Min(wantSpeed, Math.Max(v, 0.9) * 1.4);
                turnRate = Math.Abs(Delta(Yaw, want)) > 35 ? TurnSharp : TurnWalking;
                if (doubleSupport) turnRate = 0;
            }
            else if (!Walking && Math.Abs(Delta(Yaw, faceYaw)) > StandingSlack) want = faceYaw;
            if (Stopping) turnRate = 0;
            double turn = Delta(Yaw, want), max = turnRate * dt;
            TargetSpeed = v; AimOff = turn;
            double d = Math.Max(-max, Math.Min(max, turn * (1 - Math.Exp(-dt * 10))));
            if (HasPivot && d != 0)
            {
                // The body turns on its planted foot: the root swings round the foot by the turn.
                double c = Math.Cos(d * Math.PI / 180), sn = Math.Sin(d * Math.PI / 180), ox = X - PivotX, oz = Z - PivotZ;
                X = PivotX + ox * c + oz * sn;
                Z = PivotZ - ox * sn + oz * c;
            }
            Yaw = Norm(Yaw + d);

            // Stride (blend parameter) from the cruising speed, slowly, never below the slowest walk while walking; cadence
            // (rate) for the speed wanted now.
            if (Walking)
            {
                double cruiseWant = Math.Max(Gaits.SlowestWalk * Stride, Math.Max(v, Math.Min(wantSpeed, 0.8)));
                if (!Stopping) cruise += (cruiseWant - cruise) * (1 - Math.Exp(-dt / (cruiseWant > cruise ? CruiseUp : CruiseDown)));
                cruise = Math.Max(cruise, Gaits.SlowestWalk * Stride);
            }
            Param = Walking ? cruise / Stride : 0;
            double animated = Param > 0.02 ? Gaits.AnimatedSpeed(Param) * Stride : 0;
            Rate = animated > 1e-4 ? Math.Min(Gaits.MaxRate, Math.Max(Gaits.MinRate, wantSpeed / animated)) : 1;
            Speed = animated > 1e-4 ? animated * Rate : 0;
            double yr = Yaw * Math.PI / 180;
            X += Math.Sin(yr) * Speed * dt;
            Z += Math.Cos(yr) * Speed * dt;

            ex = tx - X; ez = tz - Z; dist = Math.Sqrt(ex * ex + ez * ez);
            Pulled = 0;
            if (!Walking && v < 0.3 && dist > 0.02)
            {
                // Standing near a still position: settle onto it at a shuffle.
                double move = Math.Min(dist, Math.Min(Settle, 0.05 + dist) * dt);
                X += ex / dist * move; Z += ez / dist * move;
                Pulled = move;
                ex = tx - X; ez = tz - Z; dist -= move;
            }
            if (dist > MaxError)
            {
                double pull = dist - MaxError;
                X += ex / dist * pull; Z += ez / dist * pull;
                Pulled += pull;
                ex = tx - X; ez = tz - Z; dist = MaxError;
            }
            Error = dist;
            Lateral = Math.Abs(ex * Math.Cos(yr) - ez * Math.Sin(yr));
        }

        /// <summary>b - a in degrees, in (-180, 180].</summary>
        public static double Delta(double a, double b)
        {
            double d = (b - a) % 360;
            if (d > 180) d -= 360;
            if (d <= -180) d += 360;
            return d;
        }

        private static double Norm(double a)
        {
            a %= 360;
            return a < 0 ? a + 360 : a;
        }
    }
}
