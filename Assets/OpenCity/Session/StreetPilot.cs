using System;
using System.Collections.Generic;
using System.Linq;
using GameSystems.Traffic;
using OpenCity.Look;
using OpenCity.Traffic;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// A careful driver for the session's smoke: follows a lane route and says each frame where to steer and how fast to go, as somebody
    /// in the player's seat would judge it: green of its own movement, junction free of crossing cars and walkers, the gap to
    /// whatever stands or drives ahead on its way. The route turns that into key and stick events; nothing here moves a vehicle.
    /// JS frame throughout.
    /// </summary>
    public sealed class StreetPilot
    {
        /// <summary>Ease-off (m/s2) the speed limits ahead are planned with, the room left to what is ahead (m), the look ahead for it (m).</summary>
        const float Brake = 2.6f, Room = 3.5f, Ahead = 42f, Beside = 0.3f;

        sealed class Stop { public float At; public TrafficEdge Turn; public TrafficIntersection Junction; }

        readonly PlaySession session;
        readonly List<Vector2> points = new List<Vector2>();
        readonly List<float> cumulative = new List<float>();
        readonly List<Stop> stops = new List<Stop>();
        readonly float halfLength, halfWidth;
        int segment = 1;
        float waitingSince = -1f, waited;
        TrafficCar inFront;
        /// <summary>What stops it when no traffic car queues in front (lane polish-3): the traffic car its nose points at, or the
        /// session's own, a parked or a wrecked car on its way, by id (the stand used to read "parked car" for all of these).</summary>
        string blocker = "";

        public float CruiseMps = 10.5f, CornerMps = 5f;
        public float Length => cumulative.Count == 0 ? 0f : cumulative[cumulative.Count - 1];
        public float At { get; private set; }
        public float Left => Length - At;
        public bool Done => points.Count < 2 || Left < 0.6f;
        /// <summary>Heading error to the point ahead (rad, positive = to the JS left) and how far ahead that point is.</summary>
        public float Error { get; private set; }
        public float LookAhead { get; private set; }
        public float WantMps { get; private set; }
        public float OffLaneM { get; private set; }
        /// <summary>Why it goes slower than the street allows: "red", "junction", "walkers", "car", "end" or "".</summary>
        public string Why { get; private set; } = "";
        public int Reds { get; private set; }
        public float WaitedSeconds => waited;
        /// <summary>
        /// Metres it can go on the arc it is on now (<see cref="Nose"/>) before its footprint comes within <see cref="Beside"/> of a traffic
        /// car; under 1 m it stands nose in against one (the way's gap misses a car it points at once it is off its way).
        /// </summary>
        public float NoseGap { get; private set; } = float.PositiveInfinity;
        public bool NoseIn => NoseGap < 1f;

        public StreetPilot(PlaySession session, float halfLength, float halfWidth)
        {
            this.session = session;
            this.halfLength = halfLength;
            this.halfWidth = halfWidth;
        }

        public StreetPilot Point(double x, double z)
        {
            var p = new Vector2((float)x, (float)z);
            if (points.Count > 0 && (p - points[points.Count - 1]).magnitude < 0.3f) return this;
            cumulative.Add(points.Count == 0 ? 0f : Length + (p - points[points.Count - 1]).magnitude);
            points.Add(p);
            return this;
        }

        /// <summary>The lane route from <paramref name="from"/> to <paramref name="to"/>, entered at <paramref name="fromS"/> and left at <paramref name="toS"/> (m along those lanes).</summary>
        public bool Lanes(string from, double fromS, string to, double toS)
        {
            var net = session.Roads;
            var ids = from == to ? new List<string> { from } : net.Route(from, to);
            if (ids == null) return false;
            for (int i = 0; i < ids.Count; i++)
            {
                var e = net.ById.Get(ids[i]);
                double a = i == 0 ? fromS : 0, b = i == ids.Count - 1 ? toS : e.Length;
                if (!e.IsLane) stops.Add(new Stop { At = Length, Turn = e, Junction = net.Intersections.Get(e.Intersection) });
                for (double s = a; s < b; s += e.IsLane ? 6 : 2) { var p = TrafficGraph.SampleArc(e, s); Point(p.X, p.Z); }
                if (i == ids.Count - 1) { var p = TrafficGraph.SampleArc(e, b); Point(p.X, p.Z); }
            }
            return true;
        }

        Vector2 Sample(float at, ref int from)
        {
            while (from < points.Count - 1 && cumulative[from] < at) from++;
            float span = cumulative[from] - cumulative[from - 1];
            return Vector2.LerpUnclamped(points[from - 1], points[from], span < 0.01f ? 0f : Mathf.Clamp01((at - cumulative[from - 1]) / span));
        }

        /// <summary>Reads the street from where the vehicle is: <paramref name="position"/> and <paramref name="yaw"/> in the JS frame.</summary>
        public void Look(Vector2 position, float yaw, float speed, float turnRate = 0f)
        {
            // progress: onto the next leg when past its end
            while (segment < points.Count - 1 && Vector2.Dot(position - points[segment - 1], points[segment] - points[segment - 1]) >= (points[segment] - points[segment - 1]).sqrMagnitude) segment++;
            Vector2 a = points[segment - 1], leg = points[segment] - a;
            float t = Mathf.Clamp01(Vector2.Dot(position - a, leg) / Mathf.Max(0.01f, leg.sqrMagnitude));
            At = Mathf.Max(At, cumulative[segment - 1] + t * leg.magnitude);
            OffLaneM = (position - (a + leg * t)).magnitude;

            LookAhead = 2.6f + Mathf.Max(0f, speed) * 0.48f; // near at a turning speed: a far point cuts the corner, into whoever waits there
            int k = segment;
            Vector2 target = Sample(Mathf.Min(Length, At + LookAhead), ref k);
            if (At + LookAhead > Length) target = points[points.Count - 1] + (points[points.Count - 1] - points[points.Count - 2]).normalized * (At + LookAhead - Length);
            target += (a + leg * t - position) * 0.4f; // and back onto its line
            float desired = Mathf.Atan2(target.x - position.x, target.y - position.y);
            Error = Mathf.Atan2(Mathf.Sin(desired - yaw), Mathf.Cos(desired - yaw));

            float want = CruiseMps;
            Why = "";
            void Limit(float to, string why) { if (to < want - 0.01f) { want = to; Why = why; } }
            float Before(float metres, float then = 0f) => Mathf.Sqrt(then * then + 2f * Brake * Mathf.Max(0f, metres));

            // bends ahead
            for (int i = segment; i < points.Count - 1; i++)
            {
                float to = cumulative[i] - At;
                if (to > 45f) break;
                float bend = Mathf.Abs(Vector2.SignedAngle(points[i] - points[i - 1], points[i + 1] - points[i])) * Mathf.Deg2Rad;
                float run = Mathf.Max(1f, (cumulative[i + 1] - cumulative[i - 1]) / 2f);
                float radius = bend < 0.02f ? 1000f : run / bend;
                if (radius < 60f) Limit(Before(to - 2f, Mathf.Max(CornerMps * 0.8f, Mathf.Min(CruiseMps, Mathf.Sqrt(2.6f * radius)))), "");
            }
            Limit(Before(Left - 0.2f, 0.3f), "end");

            // the next junction: its own green, and no car crossing the way (walkers in it are in the gap below)
            foreach (var stop in stops)
            {
                float to = stop.At - At - halfLength - 1.2f;
                if (stop.At - At < halfLength - 0.5f) continue; // in it
                if (to > 45f) break;
                string no = Barred(stop, to, speed);
                if (no != null) Limit(Before(to), no);
                break;
            }

            // whatever is on the way
            float gap = Gap(out string what);
            if (gap < Ahead) Limit(Before(gap - Room), what);

            // A heading error it cannot close at this speed: the rider ran wide out of a slow turn (2.8 m, into cars waiting at the
            // line across the street) while the bike leaned 8 degrees of the 20 asked. Slower, the bars turn it (StickFor, under 2.6 m/s).
            float error = Mathf.Abs(Error);
            if (error > 0.6f) Limit(Mathf.Lerp(CornerMps * 0.8f, 1.6f, Mathf.InverseLerp(0.6f, 1f, error)), "");

            // and where it really goes: the arc it turns on (at walking pace the bars hold the arc it steers for), so it stops short of
            // a car it points at instead of pushing into it
            float curve = speed < 2.6f ? 2f * Mathf.Sin(Mathf.Clamp(Error, -1.5f, 1.5f)) / Mathf.Max(2f, LookAhead) : turnRate / Mathf.Max(1f, speed);
            float reach = 2f + speed * speed / (2f * Brake);
            NoseGap = Nose(position, yaw, curve, reach);
            if (NoseGap < reach && Before(NoseGap - 0.6f) < want - 0.01f) { Limit(Before(NoseGap - 0.6f), "car"); inFront = null; blocker = noseCar; }

            WantMps = want;
            if (speed < 0.4f && want < 0.5f)
            {
                if (waitingSince < 0f) { waitingSince = Time.time; if (Why == "red") Reds++; }
                waited += Time.deltaTime;
                string why = Why == "car" ? Queue() : Why;
                waits[why] = (waits.TryGetValue(why, out float so) ? so : 0f) + Time.deltaTime;
            }
            else
            {
                if (waitingSince >= 0f && Time.time - waitingSince > 10f && Stands.Count < 20)
                    Stands.Add(FormattableString.Invariant($"{Time.time - waitingSince:0} s at JS ({position.x:0}, {position.y:0}): ") + string.Join(", ", waits.OrderByDescending(w => w.Value).Select(w => FormattableString.Invariant($"{w.Key} {w.Value:0}"))));
                waitingSince = -1f;
                waits.Clear();
            }
        }

        readonly Dictionary<string, float> waits = new Dictionary<string, float>();
        /// <summary>The stand it is in now: seconds for each reason so far.</summary>
        public string Standing => waitingSince < 0f ? "moving" : string.Join(", ", waits.OrderByDescending(w => w.Value).Select(w => FormattableString.Invariant($"{w.Key} {w.Value:0}")));

        /// <summary>Where it stood longer than 10 s, and the seconds for each reason.</summary>
        public readonly List<string> Stands = new List<string>();

        /// <summary>What the car at the head of the queue in front waits for.</summary>
        string Queue()
        {
            if (inFront == null) return blocker.Length > 0 ? blocker : "car off the lanes";
            var traffic = session.Runner.Traffic;
            var edge = session.Roads.Edge(inFront.Edge);
            if (edge == null || !edge.IsLane) return "car in the junction";
            var first = inFront;
            foreach (var car in traffic.Cars) if (car.Edge == inFront.Edge && car.S > first.S) first = car;
            if (first.Speed > 0.5) return "queue: moves";
            if (edge.Length - first.S > 14) return "queue: stands in the street";
            var turn = first.Route.Count > 1 ? session.Roads.Edge(first.Route[1]) : null;
            string at = turn != null ? turn.Intersection : null;
            if (at == null) return "queue: no way";
            if (traffic.Phase(at) is SignalState phase && phase.Green != turn.Group) return "queue: red";
            if (session.Runner.Crossing != null && session.Runner.Crossing(at)) return "queue: walkers on the crossing";
            double sin = Math.Sin(first.Pose.Yaw), cos = Math.Cos(first.Pose.Yaw);
            foreach (var w in session.Crowd.OnStreet)
            {
                double dx = w.X - first.Pose.X, dz = w.Z - first.Pose.Z, front = dx * sin + dz * cos;
                if (front > 0 && front < 19 && Math.Abs(dx * cos - dz * sin) < 1.15) return "queue: green, walker " + (w.Crossing != null ? "on a crossing" : "on the street") + " ahead";
            }
            foreach (var car in traffic.Cars)
            {
                var on = session.Roads.Edge(car.Edge);
                if (on != null && !on.IsLane && on.Intersection == at) return on.Outgoing == turn.Outgoing ? "queue: green, car in its turn" : "queue: green, car in the junction";
                if (car.Edge == turn.Outgoing && car.S < 10) return "queue: green, no room beyond";
            }
            return "queue: green";
        }

        string Barred(Stop stop, float to, float speed)
        {
            var traffic = session.Runner.Traffic;
            if (traffic.Phase(stop.Junction.Id) is SignalState phase && phase.Green != stop.Turn.Group)
            {
                // too late to stop in comfort for a light that has just changed
                if (!(to < 1.5f && speed > 4f)) return "red";
            }
            if (to > 14f) return null;
            foreach (var car in traffic.Cars)
            {
                var edge = session.Roads.Edge(car.Edge);
                if (edge == null) continue;
                // a car still on its lane counts once it is committed and near: 14 m, or 3 s at its speed (a turn at walking pace takes that long)
                if (edge.IsLane) edge = car.Committed != null && (car.Speed > 1 || stop.Junction.Mode != "signal") && edge.Length - car.S < Math.Max(14, car.Speed * 3) ? session.Roads.Edge(car.Committed) : null;
                if (edge == null || edge.IsLane || edge.Intersection != stop.Junction.Id || edge.Id == stop.Turn.Id) continue;
                if (TrafficSystem.EdgesCross(edge, stop.Turn)) return "junction";
            }
            return null;
        }

        /// <summary>Metres along the arc from <paramref name="position"/> at <paramref name="yaw"/> turning <paramref name="curve"/> (1/m,
        /// positive to the left) before its footprint comes within <see cref="Beside"/> of a traffic car, up to <paramref name="reach"/>.</summary>
        string noseCar = "";

        /// <summary>Stop short of the parked cars drawn at the kerb too (the rider: a wobble to the right took him into one).</summary>
        public bool MindParked { get; set; }

        readonly List<(double x, double z, double yaw, double width, double length)> parkedNear = new List<(double, double, double, double, double)>();

        float Nose(Vector2 position, float yaw, float curve, float reach)
        {
            noseCar = "";
            double x = position.x, z = position.y, h = yaw;
            // and the parked cars drawn at the kerb: a rider who ran wide to the right of his lane hit one (lane polish-3)
            // (one it is already alongside, as off the kerb between two, it gets away from)
            parkedNear.Clear();
            if (MindParked && session.Parked != null)
            {
                session.Parked.Footprints(parkedNear);
                parkedNear.RemoveAll(c => (c.x - x) * (c.x - x) + (c.z - z) * (c.z - z) > (reach + 6) * (reach + 6) ||
                    SessionMeter.BoxGap(x, z, h, halfLength * 2, halfWidth * 2, c.x, c.z, c.yaw, c.length, c.width) < Beside);
            }
            for (float d = 0f; d < reach; d += 0.5f)
            {
                foreach (var c in parkedNear)
                    if (SessionMeter.BoxGap(x, z, h, halfLength * 2, halfWidth * 2, c.x, c.z, c.yaw, c.length, c.width) < Beside)
                    {
                        noseCar = "nose against a parked car";
                        return d;
                    }
                foreach (var car in session.Runner.Traffic.Cars)
                    if ((car.Pose.X - x) * (car.Pose.X - x) + (car.Pose.Z - z) * (car.Pose.Z - z) < 100 &&
                        (car.Pose.X - position.x) * Math.Sin(yaw) + (car.Pose.Z - position.y) * Math.Cos(yaw) > 0 && // not one behind it
                        NoseTouches(x, z, h, car))
                    {
                        noseCar = "nose against " + car.Id;
                        return d;
                    }
                x += Math.Sin(h) * 0.5;
                z += Math.Cos(h) * 0.5;
                h += curve * 0.5;
            }
            return float.PositiveInfinity;
        }

        bool NoseTouches(double x, double z, double h, TrafficCar car)
        {
            TrafficRunner.Footprint(car, out double cx, out double cz, out double length, out double width);
            return SessionMeter.BoxGap(x, z, h, halfLength * 2, halfWidth * 2, cx, cz, car.Pose.Yaw, length, width) < Beside;
        }

        /// <summary>
        /// Metres it can go along its way before its own footprint comes within <see cref="Beside"/> of a vehicle (one under way in a
        /// junction counts as far as it gets in the next second) or near a walker on the street.
        /// </summary>
        float Gap(out string what)
        {
            what = "car";
            inFront = null;
            blocker = "";
            int k = segment, j = segment;
            for (float d = 1f; d < Ahead; d += 1f)
            {
                if (At + d > Length + 3f) break;
                Vector2 last = points[points.Count - 1], end = (last - points[points.Count - 2]).normalized;
                Vector2 p = At + d > Length ? last + end * (At + d - Length) : Sample(At + d, ref k);
                Vector2 behind = At + d - 1f > Length ? last + end * (At + d - 1f - Length) : Sample(Mathf.Max(0f, At + d - 1f), ref j);
                Vector2 way = (p - behind).sqrMagnitude > 1e-4f ? (p - behind).normalized : end;
                double yaw = Math.Atan2(way.x, way.y);
                bool Touches(double x, double z, double cyaw, double length, double width) =>
                    (x - p.x) * (x - p.x) + (z - p.y) * (z - p.y) < 100 && SessionMeter.BoxGap(p.x, p.y, yaw, halfLength * 2, halfWidth * 2, x, z, cyaw, length, width) < Beside;
                foreach (var car in session.Runner.Traffic.Cars)
                {
                    var edge = session.Roads.Edge(car.Edge);
                    double on = edge != null && !edge.IsLane ? car.Speed : 0;
                    TrafficRunner.Footprint(car, out double cx, out double cz, out double length, out double width);
                    if (Touches(cx + Math.Sin(car.Pose.Yaw) * on / 2, cz + Math.Cos(car.Pose.Yaw) * on / 2, car.Pose.Yaw, length + on, width)) { inFront = car; return d; }
                }
                foreach (var car in CarEntry.Cars)
                {
                    if (car == null || car == session.Car) continue;
                    Vector2 at = session.City.Js(car.Model.position);
                    if (Touches(at.x, at.y, CitySetup.JsYaw(car.Model), car.Data.DimensionsM.z, car.Data.DimensionsM.x))
                    {
                        var parked = session.Parked;
                        blocker = (parked != null && parked.IsParked(car) ? "parked " : session.Cars.Contains(car) ? "session car " : "car ") + car.Data.Id;
                        return d;
                    }
                }
                Vector2 nose = p + way * halfLength;
                foreach (var w in session.Crowd.OnStreet)
                    if ((new Vector2((float)w.X, (float)w.Z) - nose).magnitude < halfWidth + 0.9f) { what = "walkers"; return d; }
            }
            return float.PositiveInfinity;
        }
    }
}
