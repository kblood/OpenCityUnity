using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// Which vehicle gets the F press: the neutral seam between the entry systems (cars: CarEntry; bikes: BikeEntry), none of
    /// which knows another. On foot each system offers its candidate's <see cref="Score"/> (its distance in m, plus a penalty for
    /// a vehicle the player is not facing, plus a bike's <see cref="BikeYield"/>) every frame and acts on F only if
    /// <see cref="Wins"/>; the least offer wins (lane polish-4: what he faces or is nearest to; a car door wins a tie with a bike). While a system holds the player (walking to a vehicle, riding,
    /// getting off) it is engaged and only it wins, so F never opens a car door from the saddle.
    ///
    ///   on foot, every frame:   if (found) EntryClaims.Offer(this, metres);
    ///                           if (press &amp;&amp; EntryClaims.Wins(this)) { EntryClaims.Engage(this); ... }
    ///   on foot again:          EntryClaims.Release(this);
    ///
    /// Offers are compared as they stood at the end of the previous frame, so the systems get the same answer whatever order
    /// they update in (a system's first offer counts from the next frame). Equal distances go to the earlier offer.
    /// </summary>
    public static class EntryClaims
    {
        struct Claim { public object Who; public float Metres; }

        static List<Claim> now = new List<Claim>(), last = new List<Claim>();
        static int frame = -1;

        /// <summary>The system that holds the player, or null on foot.</summary>
        public static object Engaged { get; private set; }

        /// <summary>Added to an offer for a vehicle straight behind the player (m); half of it for one at his side, none ahead.
        /// What he faces wins over what is a little nearer (lane polish-4).</summary>
        public const float FacingWeight = 0.8f;
        /// <summary>Added to a bike's offer (m): its distance is to its centre line, a door's to a point the player can stand on,
        /// and the bike offers first (a tie goes to it). With this a car door wins a tie or a near one.</summary>
        public const float BikeYield = 0.25f;

        /// <summary>What a system offers: <paramref name="metres"/> to what F would take, plus <see cref="FacingWeight"/> times how
        /// far the player's facing <paramref name="forward"/> turns from the vehicle at <paramref name="vehicle"/> (0 ahead, 1
        /// behind; flat, xz), plus <paramref name="yield"/>. A vehicle within 0.1 m of the feet counts as ahead.</summary>
        public static float Score(float metres, Vector3 feet, Vector3 forward, Vector3 vehicle, float yield = 0f)
        {
            Vector3 to = vehicle - feet;
            to.y = 0f;
            forward.y = 0f;
            float behind = 0f;
            if (to.sqrMagnitude > 0.01f && forward.sqrMagnitude > 1e-6f)
                behind = (1f - Vector3.Dot(to.normalized, forward.normalized)) * 0.5f;
            return metres + FacingWeight * behind + yield;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Reset();

        public static void Reset()
        {
            now.Clear();
            last.Clear();
            frame = -1;
            Engaged = null;
        }

        static void Turn() => Turn(Time.frameCount);

        static void Turn(int current)
        {
            if (current == frame) return;
            // a gap of more than a frame leaves nothing to compare
            (last, now) = (now, last);
            if (current != frame + 1) last.Clear();
            now.Clear();
            frame = current;
        }

        public static void Offer(object who, float metres)
        {
            Turn();
            for (int i = 0; i < now.Count; i++)
                if (now[i].Who == who) { now[i] = new Claim { Who = who, Metres = metres }; return; }
            now.Add(new Claim { Who = who, Metres = metres });
        }

        public static bool Wins(object who)
        {
            Turn();
            if (Engaged != null) return Engaged == who;
            object best = null;
            float least = float.PositiveInfinity;
            foreach (var c in last)
                if (c.Metres < least) { least = c.Metres; best = c.Who; }
            return best != null && best == who;
        }

        /// <summary>Takes the player (false when another system already has it).</summary>
        public static bool Engage(object who)
        {
            if (Engaged != null && Engaged != who) return false;
            Engaged = who;
            return true;
        }

        public static void Release(object who)
        {
            if (Engaged == who) Engaged = null;
        }
    }
}
