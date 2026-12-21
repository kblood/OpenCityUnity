using System.Collections.Generic;
using GameSystems.Police;
using GameSystems.Wanted;
using OpenCity.Wanted;
using UnityEngine;

namespace OpenCity.Session
{
    // Lane police-perception (BACKLOG 54, 59): the police know only what they see and hear (PolicePerception). Until an officer or a
    // unit identifies the player, the force is given where the police believe he is (the report, the last sighting, a shot heard), not
    // where he is: the units go to the reported place, then search the wanted area's roads slowly with the sirens off
    // (PoliceSituation.Searching), and now and then an officer gets out to look round on foot. An officer on foot who has not
    // identified the player himself never runs at him nor arrests him: he walks to the known position (straight to the player only
    // while another officer has him and calls it in), looks round near it, and after a while (or when his unit's check is done) walks
    // back to his car and drives on. The combat lane's officers engage only past Searching (identified by Perception).
    public sealed partial class PoliceHost
    {
        /// <summary>The perception that tells who has identified the player (null: every officer knows, the browser's way).</summary>
        public PolicePerception Perception;
        /// <summary>A searching officer looks round this long before he walks back to his car (s, ±20%).</summary>
        public const float LookRoundSeconds = 16f;
        /// <summary>He walks at this share of the running pace while he searches; the spot he looks round is within this of his start (m).</summary>
        public const float SearchWalk = 0.42f, LookRoundRadius = 14f;
        /// <summary>The known position within this of him (m): he goes to look there.</summary>
        public const float CheckKnownWithin = 45f;

        /// <summary>A unit got to the reported place (searches from then on).</summary>
        public int OnScenes { get; private set; }
        public int Returned { get; private set; }

        sealed class Walk
        {
            public Vector3 Origin, Spot;
            public bool HasSpot, Returning, CheckedKnown;
            public float Until, SpotUntil, ReturnBy;
        }

        readonly Dictionary<Officer, Walk> walks = new Dictionary<Officer, Walk>();
        readonly List<Officer> stale = new List<Officer>();

        void BeginSearch()
        {
            Force.Arrived += u =>
            {
                if (Crime != null && Crime.Level.Knowledge && Crime.State == WantedState.Reported)
                {
                    Crime.Level.OnScene(Time.time);
                    OnScenes++;
                    Debug.Log($"[police] {u.Id} on scene: searching");
                }
            };
            Force.CheckDone += u =>
            {
                foreach (var o in Officers) if (o.Unit == u && walks.TryGetValue(o, out var w)) Return(o, w);
            };
        }

        bool Knows => Perception != null && Crime != null && Crime.Level.Knowledge;

        /// <summary>What the force is told: the known position while nobody identifies the player, and the area to search.</summary>
        void Know(ref PoliceSituation s, int stars)
        {
            stale.Clear();
            foreach (var o in walks.Keys) if (!Officers.Contains(o)) stale.Add(o);
            foreach (var o in stale) walks.Remove(o);
            if (!Knows || stars == 0) return;
            var level = Crime.Level;
            if (!level.Identified && level.TryLastSeen(out var known))
            {
                s.PlayerX = known.X; s.PlayerZ = known.Z; s.PlayerY = known.Y;
                s.Pursuit = false;
                s.Driving = false;
                s.PlayerSpeed = 0;
            }
            var state = level.State;
            if ((state == WantedState.Search || state == WantedState.Cooling) && level.AreaCentre is WantedPoint c)
            {
                s.Searching = true;
                s.AreaX = c.X; s.AreaZ = c.Z;
                s.AreaRadius = level.AreaRadius;
            }
        }

        /// <summary>
        /// An officer on foot who has not identified the player searches instead of chasing (true: done with him this frame); false lets
        /// the chase (and the arrest) go on.
        /// </summary>
        bool Searching(Officer o, float dt)
        {
            if (!Knows || Crime.Stars == 0 || Perception.Identified(o))
            {
                walks.Remove(o);
                return false;
            }
            // posted at a roadblock: he holds the road, not a search (PoliceHost.Roadblock.cs)
            if (o.Post) { HoldPost(o, dt); return true; }
            float now = Time.time;
            if (!walks.TryGetValue(o, out var w))
            {
                w = new Walk { Origin = o.At, Until = now + LookRoundSeconds * Random.Range(0.8f, 1.2f) };
                walks[o] = w;
            }
            if (!w.Returning && now >= w.Until) Return(o, w);
            Vector3 goal;
            float pace = (float)PoliceRules.OfficerSpeed * SearchWalk, reach = 0.8f;
            if (w.Returning)
            {
                var car = o.Unit != null ? Force.Car(o.Unit) : null;
                if (car == null || now >= w.ReturnBy) { Back(o); return true; }
                Runner.EnginePose(car, out Vector3 door, out Quaternion rot);
                door += rot * Vector3.left * 1.2f;
                goal = door;
                Vector3 left = goal - o.At;
                left.y = 0f;
                if (left.magnitude < 1.6f) { Back(o); return true; }
            }
            else if (Crime.Level.Identified && Perception.KnownPosition(out var radioed))
            {
                // another officer has him and calls it in: there at a run
                goal = radioed;
                pace = (float)PoliceRules.OfficerSpeed;
                reach = 2f;
            }
            else
            {
                if (!w.HasSpot || now >= w.SpotUntil || Flat(o.At, w.Spot) < 1.2f) Pick(o, w, now);
                goal = w.Spot;
            }
            Vector3 heading = Vector3.zero;
            float moved = 0f;
            o.Pace = Vector3.zero;
            Vector3 to = goal - o.At;
            to.y = 0f;
            if (!Busting && to.magnitude > reach && dt > 0f)
            {
                float step = Mathf.Min(pace * dt, to.magnitude - reach);
                Vector3 next = o.Nav != null ? o.Nav.Step(o.At, goal, reach, step, now, out heading) : o.At + to.normalized * step;
                Vector3 flat = next - o.At;
                flat.y = 0f;
                moved = flat.magnitude;
                if (moved > 0f) o.At = Grounded(next);
                o.Pace = flat / dt;
            }
            if (heading.sqrMagnitude > 0.01f && moved > 0.001f) o.Yaw = Mathf.MoveTowardsAngle(o.Yaw, Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg, 360f * dt);
            else o.Yaw += Mathf.Sin(now * 0.9f + o.Id) * 55f * dt; // looking round
            o.Body.transform.SetPositionAndRotation(o.At, Quaternion.Euler(0f, o.Yaw, 0f));
            if (o.Anim != null) o.Anim.SetFloat(SpeedId, dt > 0f ? moved / dt : 0f);
            return true;
        }

        /// <summary>The next spot to look round: the known position once if it is near, else somewhere near where he got out.</summary>
        void Pick(Officer o, Walk w, float now)
        {
            w.HasSpot = true;
            w.SpotUntil = now + Random.Range(5f, 9f);
            if (!w.CheckedKnown && Perception.KnownPosition(out var known) && Flat(known, o.At) < CheckKnownWithin)
            {
                w.CheckedKnown = true;
                w.Spot = known;
                return;
            }
            Vector2 r = Random.insideUnitCircle * LookRoundRadius;
            w.Spot = Grounded(w.Origin + new Vector3(r.x, 0f, r.y));
        }

        void Return(Officer o, Walk w)
        {
            if (w.Returning) return;
            w.Returning = true;
            w.ReturnBy = Time.time + 25f;
        }

        /// <summary>Back in his car: the unit drives on (searching).</summary>
        void Back(Officer o)
        {
            Returned++;
            walks.Remove(o);
            Dismiss(o);
        }

        static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
    }
}
