using System;
using System.Collections.Generic;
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
        const float Brake = 2.6f, Room = 3.5f, Ahead = 42f;

        sealed class Stop { public float At; public TrafficEdge Turn; public TrafficIntersection Junction; }

        readonly PlaySession session;
        readonly List<Vector2> points = new List<Vector2>();
        readonly List<float> cumulative = new List<float>();
        readonly List<Stop> stops = new List<Stop>();
        readonly float halfLength, halfWidth;
        int segment = 1;
        float waitingSince = -1f, waited;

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
        public void Look(Vector2 position, float yaw, float speed)
        {
            // progress: onto the next leg when past its end
            while (segment < points.Count - 1 && Vector2.Dot(position - points[segment - 1], points[segment] - points[segment - 1]) >= (points[segment] - points[segment - 1]).sqrMagnitude) segment++;
            Vector2 a = points[segment - 1], leg = points[segment] - a;
            float t = Mathf.Clamp01(Vector2.Dot(position - a, leg) / Mathf.Max(0.01f, leg.sqrMagnitude));
            At = Mathf.Max(At, cumulative[segment - 1] + t * leg.magnitude);
            OffLaneM = (position - (a + leg * t)).magnitude;

            LookAhead = 4.2f + Mathf.Max(0f, speed) * 0.35f;
            int k = segment;
            Vector2 target = Sample(Mathf.Min(Length, At + LookAhead), ref k);
            if (At + LookAhead > Length) target = points[points.Count - 1] + (points[points.Count - 1] - points[points.Count - 2]).normalized * (At + LookAhead - Length);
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

            // the next junction: its own green, and nobody crossing the way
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
            float gap = Gap(position, out string what);
            if (gap < Ahead) Limit(Before(gap - Room), what);

            WantMps = want;
            if (speed < 0.4f && want < 0.5f)
            {
                if (waitingSince < 0f) { waitingSince = Time.time; if (Why == "red") Reds++; }
                waited += Time.deltaTime;
            }
            else waitingSince = -1f;
        }

        string Barred(Stop stop, float to, float speed)
        {
            var traffic = session.Runner.Traffic;
            if (to < 25f && session.Runner.Crossing != null && session.Runner.Crossing(stop.Junction.Id)) return "walkers";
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
                if (edge.IsLane) edge = car.Committed != null && (car.Speed > 1 || stop.Junction.Mode != "signal") && edge.Length - car.S < 14 ? session.Roads.Edge(car.Committed) : null;
                if (edge == null || edge.IsLane || edge.Intersection != stop.Junction.Id || edge.Id == stop.Turn.Id) continue;
                if (TrafficSystem.EdgesCross(edge, stop.Turn)) return "junction";
            }
            return null;
        }

        /// <summary>Metres along the way from the vehicle's nose to the first thing on it.</summary>
        float Gap(Vector2 position, out string what)
        {
            what = "car";
            int k = segment;
            for (float d = halfLength; d < Ahead; d += 1f)
            {
                if (At + d > Length + 6f) break;
                Vector2 p = At + d > Length ? points[points.Count - 1] + (points[points.Count - 1] - points[points.Count - 2]).normalized * (At + d - Length) : Sample(At + d, ref k);
                foreach (var car in session.Runner.Traffic.Cars)
                    if (Covers(p, car.Pose.X, car.Pose.Z, car.Pose.Yaw, TrafficRunner.CarLengthM / 2, TrafficRunner.CarWidthM / 2)) return d - halfLength;
                foreach (var car in CarEntry.Cars)
                {
                    if (car == null || car == session.Car) continue;
                    Vector2 at = session.City.Js(car.Model.position);
                    if (Covers(p, at.x, at.y, CitySetup.JsYaw(car.Model), car.Data.DimensionsM.z / 2, car.Data.DimensionsM.x / 2)) return d - halfLength;
                }
                foreach (var w in session.Crowd.OnStreet)
                    if ((new Vector2((float)w.X, (float)w.Z) - p).magnitude < halfWidth + 0.9f) { what = "walkers"; return d - halfLength; }
            }
            return float.PositiveInfinity;
        }

        bool Covers(Vector2 p, double x, double z, double yaw, double length, double width)
        {
            double dx = p.x - x, dz = p.y - z;
            if (dx * dx + dz * dz > 36) return false;
            double sin = Math.Sin(yaw), cos = Math.Cos(yaw);
            return Math.Abs(dx * cos - dz * sin) < width + halfWidth + 0.3 && Math.Abs(dx * sin + dz * cos) < length + 0.2;
        }
    }
}
