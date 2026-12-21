using System;
using System.Collections.Generic;
using GameSystems.Reactions;
using GameSystems.Traffic;
using OpenCity.Crowd;
using OpenCity.Traffic;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane street-reactions: who reacts to what the player does or what happens to him, by the kit's one table
    /// (<see cref="ReactionTable.Street"/>). His horn: walkers before the car hurry out of the way, the driver ahead moves on, honks back or
    /// gets out angry. A driver who knocks him down stops, drives off or gets out; the walkers near hurry away. Blocked drivers' own
    /// horns are heard from their cars (<see cref="StreetHorns"/>).
    /// </summary>
    public sealed class StreetReactions : MonoBehaviour
    {
        /// <summary>A driver told to move on goes for this long (s); one honks back this long after (s).</summary>
        public const float MoveSeconds = 6f, AnswerAfter = 0.55f;
        /// <summary>The horn held down asks again this often (s).</summary>
        public const float HeldEvery = 1.5f;
        /// <summary>A car that knocked him down stands at least this long (s), one whose driver stops for him so much longer (s).</summary>
        public const float KnockHalt = 5f, StopLonger = 4f;
        /// <summary>A driver slower than this (m/s) is waiting: only he gets the horn's message.</summary>
        public const float Waiting = 1.5f;

        public TrafficRunner Runner;
        public Func<CrowdDirector> Crowd;
        public DriverReactions Drivers;
        public StreetHorns Horns;
        public PlayerKnock Knock;
        /// <summary>The car the player drives (null on foot).</summary>
        public Func<PlayerCar> Car;

        public ReactionTable Table = ReactionTable.Street;
        /// <summary>Tests set the rolls (0..1).</summary>
        public Func<double> Roll;
        public readonly ReactionMemory Memory = new ReactionMemory();
        /// <summary>What the reactions came to, by kind.</summary>
        public readonly Dictionary<Reaction, int> Counts = new Dictionary<Reaction, int>();
        public string LastDriver { get; private set; }
        public Reaction LastReaction { get; private set; }

        readonly List<CrowdDirector.Walker> walkers = new List<CrowdDirector.Walker>();
        readonly List<CarJack.TrafficCar> near = new List<CarJack.TrafficCar>();
        readonly System.Random rng = new System.Random(8117);
        TrafficRunner heard;
        PlayerKnock knockHeard;
        PlayerCar horned;
        int blasts;
        float heldAt;

        struct Later { public string Id; public Reaction What; public float At; }
        readonly List<Later> later = new List<Later>();

        double Dice() => Roll != null ? Roll() : rng.NextDouble();
        void Count(Reaction r) { Counts.TryGetValue(r, out int n); Counts[r] = n + 1; }

        void Listen()
        {
            if (heard != Runner)
            {
                if (heard != null) heard.Honked -= OnHonked;
                heard = Runner;
                if (heard != null) heard.Honked += OnHonked;
            }
            if (knockHeard != Knock)
            {
                if (knockHeard != null) knockHeard.HitByCar -= OnKnocked;
                knockHeard = Knock;
                if (knockHeard != null) knockHeard.HitByCar += OnKnocked;
            }
        }

        void Start() => Listen();

        void OnDestroy()
        {
            Runner = null;
            Knock = null;
            Listen();
        }

        void OnHonked(TrafficCar car)
        {
            if (Horns == null) return;
            Runner.EnginePose(car, out Vector3 at, out _);
            // in a queue behind other cars (not kept by the player): a grumble, only near by
            Horns.Honk(car.Id, car.ModelId, at, idle: car.QueuedSince != null && car.StandoffSince == null);
        }

        void Update()
        {
            Listen();
            if (Time.timeScale <= 0f || Runner == null || Runner.Traffic == null) return;
            PlayersHorn();
            for (int i = later.Count - 1; i >= 0; i--)
            {
                if (Time.time < later[i].At) continue;
                var l = later[i];
                if (l.What != Reaction.HonkBack && Knock != null && Knock.Down) continue; // he drives off or gets out once the player is up
                later.RemoveAt(i);
                Do(l.Id, l.What);
            }
        }

        void PlayersHorn()
        {
            var car = Car?.Invoke();
            if (car != horned) { horned = car; blasts = car != null && car.Horn != null ? car.Horn.Blasts : 0; }
            if (car == null || car.Horn == null || car.Model == null) return;
            bool pressed = car.Horn.Blasts != blasts;
            blasts = car.Horn.Blasts;
            if (!pressed && !(car.Horn.Sounding && Time.time - heldAt > HeldEvery)) return;
            heldAt = Time.time;
            Honked(car.Model.position + car.Model.forward * (car.Data.DimensionsM.z * 0.5f), car.Model.forward);
        }

        static void Split(Vector3 to, Vector3 forward, out double ahead, out double side)
        {
            ahead = to.x * forward.x + to.z * forward.z;
            side = to.x * forward.z - to.z * forward.x;
        }

        /// <summary>A horn sounded at engine point <paramref name="at"/> (a car's nose), pointing <paramref name="forward"/>.</summary>
        public void Honked(Vector3 at, Vector3 forward)
        {
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-4f) return;
            forward.Normalize();
            double now = Time.time;
            var crowd = Crowd?.Invoke();
            if (crowd != null)
            {
                walkers.Clear();
                crowd.WalkersNear(at, (float)Table.Reach(StreetEvent.Horn, Audience.Walker), walkers);
                foreach (var w in walkers)
                {
                    Split(crowd.EngineOf(w) - at, forward, out double ahead, out double side);
                    if (Table.Pick(StreetEvent.Horn, Audience.Walker, ahead, side, 0) == Reaction.None) continue; // not before the car
                    if (!Memory.Ask("walker:" + w.Slot + ":" + w.Generation, now)) continue;
                    if (Table.Pick(StreetEvent.Horn, Audience.Walker, ahead, side, Dice()) != Reaction.Hurry) continue;
                    crowd.Dodge(w.Slot, w.Generation, at);
                    Count(Reaction.Hurry);
                }
            }
            // the driver right ahead of him, if he is waiting there
            if (Runner == null || Runner.Traffic == null) return;
            TrafficCar first = null;
            double best = double.PositiveInfinity;
            foreach (var c in Runner.Traffic.Cars)
            {
                if (c.Role != "civilian" || Math.Abs(c.Speed) > Waiting) continue;
                Runner.EnginePose(c, out Vector3 p, out Quaternion r);
                Split(p - at, forward, out double ahead, out double side);
                if (ahead >= best || Table.Pick(StreetEvent.Horn, Audience.Driver, ahead, side, 0) == Reaction.None) continue;
                if (Vector3.Dot(r * Vector3.forward, forward) < 0.5f) continue; // crossing, or coming the other way
                best = ahead;
                first = c;
            }
            if (first == null || !Memory.Ask(first.Id, now)) return;
            var what = Table.Pick(StreetEvent.Horn, Audience.Driver, best, 0, Dice());
            if (what == Reaction.HonkBack) later.Add(new Later { Id = first.Id, What = what, At = Time.time + AnswerAfter });
            else Do(first.Id, what);
        }

        void OnKnocked(string id, Vector3 from, KnockLevel level)
        {
            if (level != KnockLevel.Fall || Runner == null || Runner.Traffic == null) return;
            var what = Table.Pick(StreetEvent.KnockedDown, Audience.Driver, 0, 0, Dice());
            // whatever he is like, he brakes: nobody drives over the player lying there
            Runner.Traffic.Halt(id, what == Reaction.Stop ? KnockHalt + StopLonger : KnockHalt + 30f);
            if (what == Reaction.Stop) { Note(id, what); }
            else later.Add(new Later { Id = id, What = what, At = Time.time + 1f });
            var crowd = Crowd?.Invoke();
            if (crowd == null || Knock == null || Knock.Motor == null) return;
            Vector3 me = Knock.Motor.transform.position;
            walkers.Clear();
            crowd.WalkersNear(me, (float)Table.Reach(StreetEvent.KnockedDown, Audience.Walker), walkers);
            foreach (var w in walkers)
            {
                if (Table.Pick(StreetEvent.KnockedDown, Audience.Walker, 0, 0, Dice()) != Reaction.Hurry) continue;
                crowd.Dodge(w.Slot, w.Generation, from);
                Count(Reaction.Hurry);
            }
        }

        void Note(string id, Reaction what)
        {
            Count(what);
            LastDriver = id;
            LastReaction = what;
            Debug.Log($"[reactions] {id}: {what}");
        }

        void Do(string id, Reaction what)
        {
            var car = Runner.Traffic.Get(id);
            if (car == null || what == Reaction.None) return;
            switch (what)
            {
                case Reaction.Move:
                case Reaction.DriveOff:
                    // a hold on him goes (not that of a car standing at the kerb); at a red light he still waits
                    if (!car.HoldOffset) Runner.Traffic.Halt(id, 0);
                    Runner.Flee(id, MoveSeconds, false);
                    break;
                case Reaction.HonkBack:
                    Runner.EnginePose(car, out Vector3 at, out _);
                    Horns?.Honk(id, car.ModelId, at, answer: true);
                    break;
                case Reaction.Angry:
                    if (Drivers == null || Drivers.Street == null || !Angry(id, car)) { Runner.Traffic.Halt(id, 0); return; }
                    break;
                default: return;
            }
            Note(id, what);
        }

        bool Angry(string id, TrafficCar car)
        {
            Runner.EnginePose(car, out Vector3 at, out _);
            near.Clear();
            Drivers.Street.Near(at, 3f, near);
            foreach (var c in near)
                if (c.Id == id) return Drivers.React(c, DriverReactions.Reaction.Angry, "honked at") != DriverReactions.Reaction.None;
            return false;
        }
    }
}
