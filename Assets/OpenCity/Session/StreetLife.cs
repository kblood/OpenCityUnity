using System;
using System.Collections.Generic;
using GameSystems.Crowd;
using GameSystems.Traffic;
using OpenCity.Crowd;
using OpenCity.CrowdData;
using OpenCity.Look;
using OpenCity.Player;
using OpenCity.Traffic;
using OpenCity.TwoWheel.Ride;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// What the systems of a session know of each other, as the browser's life.js wires them, once a frame before the traffic's tick:
    ///  - the traffic gets the player's car or bike, the player on foot, the standing vehicles and the walkers on the carriageway as
    ///    obstacles, and waits at the line while a walker is on the crossing in its way (<see cref="StreetJunctions"/>);
    ///  - the walkers get the traffic's own walk signals and junctions, the player's vehicle (they clear its way) and the standing
    ///    vehicles as solids;
    ///  - a traffic car the player runs into stops for a moment, and one that rolls onto the player on foot pushes him aside.
    /// </summary>
    [DefaultExecutionOrder(-10)] // after the entries and the vehicles' ticks, before TrafficRunner
    public sealed class StreetLife : MonoBehaviour
    {
        /// <summary>The walkers' picture of the junctions is this old at most (s), as their own signals were (CrowdDirector).</summary>
        const double JunctionPeriod = 0.1;
        /// <summary>A traffic car the player hit holds still this long (s; life.js).</summary>
        const double HitHold = 2.4;
        const float BikeLengthM = 2.1f, BikeWidthM = 0.8f;

        public PlaySession Session;
        /// <summary>Times a traffic car ended up against the player on foot and pushed him; and crashes of the player's vehicle with one.</summary>
        public int FootPushes { get; private set; }
        public int TrafficHits { get; private set; }
        public int Gaps => junctions.Gaps;
        public int TurnHolds => junctions.TurnHolds;
        /// <summary>The pedestrian signal heads (red standing / green walking figure) at the ends of the signalled crossings; null until the crowd is there.</summary>
        public PedestrianHeads Heads { get; private set; }

        sealed class Standing { public Vector2 At; public float Yaw, Y; public bool Seen; public string Id; }
        readonly Dictionary<Component, Standing> standing = new Dictionary<Component, Standing>();
        readonly List<Component> left = new List<Component>();
        readonly Dictionary<int, string> walkerIds = new Dictionary<int, string>();
        readonly HashSet<int> walkersNow = new HashSet<int>(), walkersSet = new HashSet<int>();
        readonly List<StreetJunctions.Walker> crossing = new List<StreetJunctions.Walker>();
        readonly StreetJunctions junctions = new StreetJunctions();
        CrowdDirector.StreetWalker[] seenWalkers;
        CrowdDirector seenCrowd;
        double nextJunctions;
        bool onFootSet, bikeDown;
        PlayerCar hitCar;
        int hitImpacts, nextId;

        TrafficRunner Runner => Session.Runner;

        void Update()
        {
            if (Session == null || Runner == null || Runner.Traffic == null || Session.Motor == null || Time.timeScale <= 0f) return;
            Look(false);
        }

        /// <summary>One pass; <paramref name="first"/> before the game starts (the player and the crowd may not be there yet).</summary>
        public void Look(bool first)
        {
            Player();
            StandingVehicles();
            if (first) return;
            Walkers();
            if (Runner.SimTime >= nextJunctions)
            {
                nextJunctions = Runner.SimTime + JunctionPeriod;
                Junctions();
            }
            Hits();
            if (Session.Car == null && Session.Bike == null) PushOffPlayer();
        }

        // ---- the player ----

        void Player()
        {
            var car = Session.Car;
            var bike = Session.Bike;
            Runner.PlayerBody = car != null ? car.Rig.Body : bike != null ? bike.Body : null;
            Runner.PlayerLengthM = car != null ? car.Data.DimensionsM.z : BikeLengthM;
            Runner.PlayerWidthM = car != null ? car.BodyWidthM : BikeWidthM; // the body, not the mirrors: a box truck at the kerb stopped the lane beside it
            bool foot = car == null && bike == null;
            if (foot)
            {
                var t = Session.Motor.transform;
                Vector2 js = Session.City.Js(t.position);
                Runner.SetAgent("player", "player", js.x, js.y, CitySetup.JsYaw(t), Session.Motor.PlanarSpeed, 0.6);
            }
            else if (onFootSet) Runner.RemoveAgent("player");
            onFootSet = foot;

            if (Session.Crowd == null) return;
            var v = new CrowdDirector.StreetVehicle();
            if (!foot)
            {
                Rigidbody body = Runner.PlayerBody;
                Vector2 js = Session.City.Js(body.position);
                Vector3 velocity = body.linearVelocity;
                v = new CrowdDirector.StreetVehicle
                {
                    Active = true, X = js.x, Z = js.y, Yaw = CitySetup.JsYaw(body.transform), VX = -velocity.x, VZ = velocity.z,
                    HalfLength = Runner.PlayerLengthM / 2, HalfWidth = (car != null ? car.Data.DimensionsM.x : BikeWidthM) / 2,
                };
            }
            Session.Crowd.Vehicle = v;
        }

        // ---- vehicles that stand in the street ----

        void StandingVehicles()
        {
            bool changed = false;
            foreach (var s in standing.Values) s.Seen = false;
            foreach (var car in CarEntry.Cars)
                if (car != null && car.Model != null && car != Session.Car) changed |= Stand(car, car.Model, car.Data.DimensionsM.z);
            // a reacting driver's car (hands up, getting out) is out of the traffic but not yet a car to take: the traffic behind
            // must see it too, or it drives into it and the physics proxies throw it in the air (reactions-death smoke, 2026-12-17)
            if (Session.Drivers != null)
                foreach (var d in Session.Drivers.Drivers)
                    if (d.Car != null && d.Car.Model != null && d.Car != Session.Car && !d.Registered) changed |= Stand(d.Car, d.Car.Model, d.Car.Data.DimensionsM.z);
            foreach (var bike in PlayerBike.All)
                if (bike != null && !bike.Ridden) changed |= Stand(bike, bike.transform, BikeLengthM);
            left.Clear();
            foreach (var kv in standing) if (!kv.Value.Seen) left.Add(kv.Key);
            foreach (var gone in left) { Runner.RemoveAgent(standing[gone].Id); standing.Remove(gone); changed = true; }
            var crowd = Session.Crowd;
            bool renewed = crowd != null && crowd.City != null && crowd.City != seenCity;
            if (crowd == null || crowd.City == null || !(changed || dirty || renewed)) { dirty |= changed; return; }
            seenCity = crowd.City;
            dirty = false;
            var field = new ObstacleField();
            foreach (var kv in standing)
            {
                var s = kv.Value;
                bool bike = kv.Key is PlayerBike;
                Vector3 size = bike ? new Vector3(BikeWidthM, 1.2f, BikeLengthM) : ((PlayerCar)kv.Key).Data.DimensionsM;
                field.AddBox(s.At.x, s.At.y, size.x, size.z, s.Yaw, s.Y - 0.3, s.Y + size.y);
            }
            crowd.City.Street.Parked = field;
        }

        CrowdCity seenCity;
        bool dirty;

        /// <summary>One that stands; true when it is new or has moved more than the walkers and drivers would care about.</summary>
        bool Stand(Component key, Transform at, double length)
        {
            Vector2 js = Session.City.Js(at.position);
            float yaw = CitySetup.JsYaw(at);
            bool added = !standing.TryGetValue(key, out var s);
            if (added) standing[key] = s = new Standing { Id = "parked:" + nextId++ };
            s.Seen = true;
            if (!added && (js - s.At).sqrMagnitude < 0.05f * 0.05f && Mathf.Abs(Mathf.DeltaAngle(yaw * Mathf.Rad2Deg, s.Yaw * Mathf.Rad2Deg)) < 2f) return false;
            s.At = js;
            s.Yaw = yaw;
            s.Y = at.position.y;
            Runner.SetAgent(s.Id, "parked", js.x, js.y, yaw, 0, length);
            return true;
        }

        // ---- walkers on the carriageway ----

        void Walkers()
        {
            Runner.Crossing ??= id => junctions.HeldAt.Contains(id);
            Runner.CrossingWay ??= junctions.Holds;
            var crowd = Session.Crowd;
            var walkers = crowd != null ? crowd.OnStreet : Array.Empty<CrowdDirector.StreetWalker>();
            if (ReferenceEquals(walkers, seenWalkers) && crowd == seenCrowd) return;
            seenWalkers = walkers;
            seenCrowd = crowd;
            walkersNow.Clear();
            crossing.Clear();
            foreach (var w in walkers)
            {
                if (!walkerIds.TryGetValue(w.Slot, out string id)) walkerIds[w.Slot] = id = "walker:" + w.Slot;
                walkersNow.Add(w.Slot);
                walkersSet.Add(w.Slot);
                Runner.SetAgent(id, "pedestrian", w.X, w.Z, w.Yaw, w.Speed, 0.5);
                if (w.Crossing != null)
                    crossing.Add(new StreetJunctions.Walker
                    {
                        Crossing = w.Crossing, X = w.X, Z = w.Z, Moving = w.Speed > 0.3, Axis = w.DirX == 0 && w.DirZ == 0 ? null : SignalFaces.WalkAxis(w.DirX, w.DirZ),
                    });
            }
            walkersSet.RemoveWhere(slot =>
            {
                if (walkersNow.Contains(slot)) return false;
                Runner.RemoveAgent(walkerIds[slot]);
                return true;
            });
        }

        // ---- junctions ----

        void Junctions()
        {
            var crowd = Session.Crowd;
            if (crowd == null || crowd.City == null) return;
            var traffic = Runner.Traffic;
            while (crowd.City.Signals.PedestrianCalls.TryDequeue(out string called))
            {
                CrossingSignals.SplitCall(called, out string id, out string axis);
                if (axis != null) traffic.CallPedestrian(id, axis);
                else traffic.CallPedestrian(id);
            }

            Runner.Observer(out double ox, out double oz);
            crowd.City.Signals.Shared = junctions.Read(traffic, crossing, Runner.SimTime, ox, oz);
            if (Heads == null && crowd.City.Graph != null) BuildHeads(crowd.City);
            if (Heads != null && Runner.DrawSignals) Heads.Update(traffic, ox, oz);
        }

        /// <summary>A pedestrian head at each end of every crossing over a signalled junction's arm.</summary>
        void BuildHeads(CrowdCity city)
        {
            var signalled = new Dictionary<string, LaneIntersection>();
            foreach (var j in Runner.Graph.Intersections) if (j.Mode == "signal") signalled[j.Id] = j;
            var crossings = new List<SignalCrossing>();
            foreach (var link in city.Graph.Edges)
            {
                if (!link.IsCrossing || link.Reverse || !signalled.TryGetValue(link.Crossing, out var j)) continue;
                crossings.Add(new SignalCrossing
                {
                    Junction = j.Id, JunctionX = j.X, JunctionZ = j.Z,
                    FromX = link.From.X, FromZ = link.From.Z, ToX = link.To.X, ToZ = link.To.Z, Width = link.Width,
                });
            }
            if (city.Curb > 0) PedestrianHeads.GroundY = (float)city.Curb;
            Heads = new PedestrianHeads();
            Heads.Build(crossings, Runner.transform);
        }

        // ---- contact ----

        /// <summary>The player's vehicle crashed this frame beside a traffic car: that one stops.</summary>
        void Hits()
        {
            var car = Session.Car;
            bool crashed = false;
            if (car != null)
            {
                int impacts = car.Rig.Crashes.Impacts;
                crashed = car == hitCar && impacts > hitImpacts;
                hitCar = car;
                hitImpacts = impacts;
            }
            else hitCar = null;
            var bike = Session.Bike;
            bool down = bike != null && bike.Crashed;
            crashed |= down && !bikeDown;
            bikeDown = down;
            if (!crashed) return;
            Vector3 at = car != null ? car.Model.position : bike.transform.position;
            var other = Runner.Nearest(at, out double metres);
            if (other == null || metres > 7) return;
            TrafficHits++;
            Runner.Traffic.Collision(other.Id, Runner.SimTime + HitHold);
        }

        /// <summary>A traffic car's box has reached the player on foot (its colliders are kinematic and push nobody): out to its nearest side.</summary>
        void PushOffPlayer()
        {
            var motor = Session.Motor;
            if (!motor.isActiveAndEnabled || !motor.Controller.enabled) return;
            Vector3 feet = motor.transform.position;
            Vector2 me = Session.City.Js(feet);
            foreach (var car in Runner.Traffic.Cars)
            {
                TrafficRunner.Footprint(car, out double cx, out double cz, out double length, out double width);
                double dx = me.x - cx, dz = me.y - cz;
                double reachL = length / 2 + PlayerMotor.Radius, reachW = width / 2 + PlayerMotor.Radius; // the box's corner, the player's radius out
                if (dx * dx + dz * dz > Math.Max(16, reachL * reachL + reachW * reachW)) continue;
                if (car.Pose.HasY && Math.Abs(car.Pose.Y - feet.y) > 2) continue;
                double sin = Math.Sin(car.Pose.Yaw), cos = Math.Cos(car.Pose.Yaw);
                double along = dx * sin + dz * cos, side = dx * cos - dz * sin; // forward (sin, cos), local x (cos, -sin)
                double outSide = width / 2 + PlayerMotor.Radius - Math.Abs(side), outAlong = length / 2 + PlayerMotor.Radius - Math.Abs(along);
                if (outSide <= 0.02 || outAlong <= 0.02) continue;
                double jx, jz;
                if (outSide <= outAlong) { double s = side < 0 ? -outSide : outSide; jx = cos * s; jz = -sin * s; }
                else { double a = along < 0 ? -outAlong : outAlong; jx = sin * a; jz = cos * a; }
                motor.Controller.Move(new Vector3((float)-jx, 0f, (float)jz));
                FootPushes++;
                double reach = Math.Sqrt(jx * jx + jz * jz);
                if (Session.Knock != null && reach > 0) Session.Knock.Met(car, jx / reach, jz / reach); // lane street-reactions
                return;
            }
        }
    }
}
