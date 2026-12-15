using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// Which vehicle gets the F press: the neutral seam between the entry systems (cars: CarEntry; bikes: BikeEntry), none of
    /// which knows another. On foot each system offers its candidate's distance (m) every frame and acts on F only if
    /// <see cref="Wins"/>; the nearest of the offers wins. While a system holds the player (walking to a vehicle, riding,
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
