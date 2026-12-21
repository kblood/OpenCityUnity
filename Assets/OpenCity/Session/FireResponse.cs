using System;
using GameSystems.Police;
using GameSystems.Traffic;
using GameSystems.Wanted;
using OpenCity.Traffic;
using OpenCity.Wanted;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// BACKLOG 106: the fire truck. A car that catches fire or blows up (<see cref="CarWrecks.Ignited"/>, <see cref="CarWrecks.Exploded"/>)
    /// calls it: a few seconds later one red Tolvan with its kit (<see cref="TrafficMeshes.FireKit"/>) enters the traffic out of sight,
    /// comes with its bar flashing and a two-tone siren (the traffic makes way as for the police, and it runs the lights), stops short of
    /// the wreck, throws water on it until it is out, then drives off dark and quiet and leaves the traffic out of sight. One truck at a
    /// time on every tier; a fire near the one it stands at is its too, one elsewhere is its next. It is a traffic car like any other:
    /// the player can take it with F (<see cref="StreetJack"/>), and then the next fire's truck is some time in coming.
    /// </summary>
    public sealed class FireResponse : MonoBehaviour
    {
        public enum Phase { Idle, Responding, OnScene, Leaving }

        /// <summary>From the call to the truck (s), a call's life (s), the pause after a truck has gone home and after one was taken.</summary>
        public const float CallDelay = 5f, CallLife = 60f, Pause = 30f, PauseTaken = 90f;
        /// <summary>Standing this near the fire is there (m); its water reaches this far (m); fires this near one another are one (m).</summary>
        public const float There = 30f, HoseReach = 32f, SameFire = 40f;
        /// <summary>The longest drive to a fire, the time at a scene before the water, the longest stay, and the time after the last
        /// wreck is out before it goes (s).</summary>
        public const float LongestDrive = 100f, WaterAfter = 2.5f, LongestStay = 45f, PackUp = 5f;
        /// <summary>Where it enters the traffic: far enough to be seen coming, near enough to be there within a minute.</summary>
        public static readonly DispatchWindow Window = new DispatchWindow(70, 280, 130);

        public TrafficRunner Runner;
        public CarWrecks Wrecks;
        public Transform Player;
        public Camera View;

        public Phase State { get; private set; }
        /// <summary>The truck's traffic id (null: none out).</summary>
        public string TruckId { get; private set; }
        public int Calls { get; private set; }
        public int Dispatches { get; private set; }
        public int Arrivals { get; private set; }
        /// <summary>Wrecks its water put out.</summary>
        public int PutOut { get; private set; }
        public bool SirenPlaying => siren != null && siren.isPlaying;

        // the fire it goes to or stands at, and the next one (JS frame: it holds across a floating origin's shift)
        double x, z, nextX, nextZ;
        bool calls;
        float callAt, callUntil, notBefore, since, stillSince, retargetAt, outSince, nextPuff;
        AudioSource siren;
        readonly System.Random rng = new System.Random(106);

        TrafficCar Truck => TruckId != null && Runner != null && Runner.Traffic != null ? Runner.Traffic.Get(TruckId) : null;

        /// <summary>A car burns (or blew up) at <paramref name="at"/> (engine frame).</summary>
        public void Call(Vector3 at)
        {
            if (!isActiveAndEnabled) return;
            var p = CrimeReporter.Js(at);
            Calls++;
            if ((State == Phase.Responding || State == Phase.OnScene) && Dist(p.X, p.Z, x, z) < SameFire) { outSince = -1f; return; }
            if (!calls) callAt = Time.time + CallDelay;
            calls = true;
            nextX = p.X;
            nextZ = p.Z;
            callUntil = Time.time + CallLife;
        }

        /// <summary>A truck is on its way to a fire here, or stands at it (<see cref="CarWrecks.Awaited"/>).</summary>
        public bool Tends(Vector3 at)
        {
            if (State != Phase.Responding && State != Phase.OnScene) return false;
            var p = CrimeReporter.Js(at);
            return Dist(p.X, p.Z, x, z) < SameFire;
        }

        void Update()
        {
            if (Runner == null || Runner.Traffic == null) return;
            float now = Time.time;
            if (calls && now > callUntil) calls = false;
            var truck = Truck;
            if (TruckId != null && truck == null) { Lose("taken or gone"); return; }
            if (truck != null && Wrecks != null && Wrecks.Dead(TruckId)) { Lose("burnt out"); return; } // CarWrecks has it now
            switch (State)
            {
                case Phase.Idle: if (calls && now >= callAt && now >= notBefore) Send(now); break;
                case Phase.Responding: Drive(truck, now); break;
                case Phase.OnScene: Stand(truck, now); break;
                case Phase.Leaving: Home(truck, now); break;
            }
            Sound();
        }

        void Send(float now)
        {
            callAt = now + 1.5f; // no lane out of sight just now: again soon, until the call is old
            var traffic = Runner.Traffic;
            var lane = PoliceDispatch.PickLane(traffic, nextX, nextZ, Window, InView);
            if (lane == null) return;
            var goal = traffic.NearestLane(nextX, nextZ);
            var truck = traffic.Spawn(lane.Id, lane.Length * 0.52, new SpawnOptions { Role = CarCatalog.FireRole, ModelId = CarCatalog.Models[CarCatalog.FireModel], Goal = goal?.Id, Paint = 0.2 });
            if (truck == null) return;
            TruckId = truck.Id;
            Dispatches++;
            Go(truck, now);
            Debug.Log(FormattableString.Invariant($"[fire] {TruckId} sent to JS ({x:0.0}, {z:0.0}) from {Dist(truck.Pose.X, truck.Pose.Z, x, z):0} m"));
        }

        /// <summary>Off to the call, with the lights, the siren and the right of way.</summary>
        void Go(TrafficCar truck, float now)
        {
            x = nextX;
            z = nextZ;
            calls = false;
            var traffic = Runner.Traffic;
            truck.Role = CarCatalog.FireRole;
            traffic.Halt(truck.Id, 0);
            truck.HeldUntil = double.PositiveInfinity; // the traffic's gridlock recovery leaves it alone: it goes from here
            traffic.SetPriority(truck.Id, true);
            traffic.SetPursuit(truck.Id, new PursuitState { Pace = 1.25, Reckless = true });
            truck.Response = new ResponseState { Edge = null, S = 0, Siren = true };
            State = Phase.Responding;
            since = now;
            retargetAt = now;
            stillSince = outSince = -1f;
        }

        void Drive(TrafficCar truck, float now)
        {
            var traffic = Runner.Traffic;
            if (now >= retargetAt)
            {
                retargetAt = now + (float)PoliceRules.RetargetEvery;
                var lane = PoliceDispatch.ApproachLane(traffic, truck, x, z);
                if (lane != null)
                {
                    traffic.Retarget(truck.Id, lane.Id);
                    // short of the fire by its own length and a car's: it stands behind the wreck, not in it
                    double s = Math.Max(5, Math.Min(lane.Length - 6, TrafficGraph.ProjectArc(lane, x, z).S - 13));
                    truck.Response = new ResponseState { Edge = lane.Id, S = s, Siren = true };
                }
            }
            if (truck.Speed > 0.5) stillSince = -1f;
            else if (stillSince < 0f) stillSince = now;
            double d = Dist(truck.Pose.X, truck.Pose.Z, x, z);
            if (d < There && stillSince >= 0f && now - stillSince > 0.8f) { Arrive(truck, now, d); return; }
            if (now - since > LongestDrive)
            {
                Debug.Log(FormattableString.Invariant($"[fire] {TruckId} did not get there in {LongestDrive:0} s ({d:0} m short), goes home"));
                Leave(truck, now);
            }
        }

        void Arrive(TrafficCar truck, float now, double d)
        {
            Arrivals++;
            State = Phase.OnScene;
            Debug.Log(FormattableString.Invariant($"[fire] {TruckId} at the fire after {now - since:0} s, {d:0} m from it"));
            since = now;
            outSince = -1f;
            truck.Response = null;
            Runner.Traffic.SetPursuit(truck.Id, null);
            Runner.Traffic.Halt(truck.Id, 3600);
            truck.HeldUntil = double.PositiveInfinity;
        }

        void Stand(TrafficCar truck, float now)
        {
            if (now - since < WaterAfter) return;
            Runner.EnginePose(truck, out Vector3 at, out Quaternion rot);
            if (Wrecks != null && Wrecks.Smouldering(at, HoseReach, out var wreck))
            {
                outSince = -1f;
                if (Wrecks.Hose(wreck, Time.deltaTime))
                {
                    PutOut++;
                    Debug.Log(FormattableString.Invariant($"[fire] the {wreck.Data.Id} is out ({now - since:0} s at the fire)"));
                }
                var effects = CarFireEffects.Get();
                if (now >= nextPuff)
                {
                    nextPuff = now + 0.25f / effects.Spend.SmokePerSecond; // by tier: 28 puffs a second on HIGH, 12 on MINIMAL
                    effects.Water(at + rot * TrafficMeshes.FireMonitor, wreck.Model.position + Vector3.up * 0.8f, rng);
                }
            }
            else if (outSince < 0f) outSince = now;
            if (outSince >= 0f && now - outSince > PackUp || now - since > LongestStay)
            {
                if (calls) Go(truck, now); else Leave(truck, now);
            }
        }

        void Leave(TrafficCar truck, float now)
        {
            var traffic = Runner.Traffic;
            truck.Role = CarCatalog.FireHomeRole;
            truck.Response = null;
            traffic.SetPursuit(truck.Id, null);
            traffic.SetPriority(truck.Id, false);
            traffic.Halt(truck.Id, 0);
            traffic.Retarget(truck.Id, null);
            State = Phase.Leaving;
            since = now;
        }

        void Home(TrafficCar truck, float now)
        {
            if (calls && now >= callAt) { Go(truck, now); return; }
            if (now - since < 4f || InView(truck.Pose.X, truck.Pose.Z)) return;
            var me = Player != null ? CrimeReporter.Js(Player.position) : new WantedPoint(x, 0, z);
            if (Dist(truck.Pose.X, truck.Pose.Z, me.X, me.Z) < 60 && now - since < 90f) return;
            string id = TruckId;
            Done(Pause);
            Runner.Traffic.Remove(id, "fire-home");
            Debug.Log($"[fire] {id} home");
        }

        void Lose(string why)
        {
            Debug.Log($"[fire] {TruckId} {why} ({State})");
            Done(PauseTaken);
            Sound();
        }

        void Done(float pause)
        {
            TruckId = null;
            State = Phase.Idle;
            notBefore = Time.time + pause;
        }

        /// <summary>A truck neither appears nor goes in sight: within 150 m in the camera's frame (it is as tall as a van and red).</summary>
        bool InView(double jx, double jz)
        {
            if (View == null) return false;
            Vector3 p = CrimeReporter.Engine(new WantedPoint(jx, 0, jz));
            p.y = View.transform.position.y;
            float d = (p - View.transform.position).magnitude;
            if (d > 150f) return false;
            Vector3 v = View.WorldToViewportPoint(p);
            return d < 15f || v.z > 0f && v.x > -0.15f && v.x < 1.15f;
        }

        void Sound()
        {
            var truck = State == Phase.Responding ? Truck : null;
            if (truck == null)
            {
                if (siren != null && siren.isPlaying) siren.Stop();
                return;
            }
            if (siren == null)
            {
                var go = new GameObject("Fire siren");
                go.transform.SetParent(transform, false);
                siren = OpenCity.Audio.AudioMix.Route(go.AddComponent<AudioSource>(), GameSystems.Soundscape.MixBus.Sfx);
                siren.clip = PoliceHost.SirenClip();
                siren.loop = true;
                siren.playOnAwake = false;
                siren.spatialBlend = 1f;
                siren.rolloffMode = AudioRolloffMode.Linear;
                siren.minDistance = 8f;
                siren.maxDistance = (float)PoliceRules.SirenRange;
                siren.dopplerLevel = 0f;
                siren.volume = 0.95f;
            }
            Runner.EnginePose(truck, out Vector3 at, out _);
            siren.transform.position = at + Vector3.up * 3.4f;
            siren.pitch = Mathf.Repeat(Time.time, 1.3f) < 0.65f ? 0.62f : 0.82f; // two tones, lower than the police's
            if (!siren.isPlaying) siren.Play();
        }

        void OnDisable()
        {
            calls = false;
            if (siren != null && siren.isPlaying) siren.Stop();
            string id = TruckId;
            Done(0f);
            if (id != null && Runner != null && Runner.Traffic != null) Runner.Traffic.Remove(id, "stand-down");
        }

        static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));
    }
}
