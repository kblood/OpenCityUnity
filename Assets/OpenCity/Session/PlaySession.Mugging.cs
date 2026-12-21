using System.Collections.Generic;
using GameSystems.PlayerState;
using GameSystems.Wanted;
using OpenCity.Tiers;
using OpenCity.Wanted;
using UnityEngine;

namespace OpenCity.Session
{
    public sealed partial class PlaySession
    {
        /// <summary>Lane mugging (BACKLOG 52): a gun aimed at a pedestrian close by holds them up.</summary>
        public Mugger Mugger { get; private set; }
        /// <summary>Lane mugging (BACKLOG 53): cash on the ground, from a mugging or a body, picked up by walking over it.</summary>
        public CashPickups Cash { get; private set; }

        /// <summary>The bodies whose wallet fell already (one wallet a person).</summary>
        readonly HashSet<string> wallets = new HashSet<string>();
        System.Random walletLuck = new System.Random(5301);

        /// <summary>The mugger and the cash on the ground, on <paramref name="wanted"/> beside the crime reporter (after it is set up).</summary>
        void StartMugging(GameObject wanted)
        {
            Cash = CashPickups.Create(wanted.transform, QualityTiers.Current);
            Cash.Wallet = Wallet;
            Cash.Feet = () => Motor != null ? Motor.transform.position : Vector3.zero;
            Cash.CanCollect = () => Ready && OnFootInPlay() && !Vitals.Dead && (Downed == null || !Downed.Down);
            Cash.Js = p => City.Js(p);
            if (Missions != null) Missions.ModelHook += Cash.Fill; // lane car-dealer: a small blip for each wad lying about
            Mugger = wanted.AddComponent<Mugger>();
            Mugger.Player = Motor.transform;
            Mugger.Victims = new CrowdVictims(() => Crowd, () => Harm, Crime);
            Mugger.Aim = () => Weapons != null && Weapons.Current != null && Weapons.Current.Firearm ? Crime.Aim() : null;
            Mugger.CanMug = () => Ready && !held && OnFootInPlay() && !Vitals.Dead && (Downed == null || !Downed.Down) && (Police == null || !Police.Holding);
            Mugger.LongGun = () => Weapons != null && Weapons.Current != null && Weapons.Current.Hands >= 2;
            Mugger.District = DistrictAt;
            Mugger.Cash = Cash;
            Mugger.Reported += (at, victim, calls) => Crime.Mugging(at, victim, calls);
            Mugger.Punched += damage => Vitals.Damage(damage, "mugging");
            if (Crime.Witnesses is CrowdWitnesses crowdWitnesses) { crowdWitnesses.WalkerVictims = Mugger.Released; crowdWitnesses.Busy = Mugger.Involved; }
        }

        /// <summary>While the mugging has a note (hands up, a fight, the cash dropped) it outranks the car's prompts; a call to stop
        /// and the shops' lines still come first.</summary>
        string MuggingOver() => Mugger != null && !string.IsNullOrEmpty(Mugger.Prompt) ? CallOrMugging() : null;

        /// <summary>"E  Stop call" and the shops' and wardrobe's prompts first, then the mugging's note.</summary>
        string CallOrMugging()
        {
            string p = CallOrWardrobe();
            if (p.Length > 0) return p;
            return Mugger != null ? Mugger.Prompt : "";
        }

        /// <summary>The district at engine point <paramref name="at"/> (null outside them all).</summary>
        string DistrictAt(Vector3 at)
        {
            if (Crowd == null || Crowd.City == null || Crowd.City.Districts == null) return null;
            Crowd.ToBrowser(at, out double x, out double z);
            return Crowd.City.Districts.At(x, z);
        }

        /// <summary>A person killed leaves their wallet where they fell (once), what their kind carries in the district.</summary>
        void DropWallet(OpenCity.Combat.CrowdDamage.Report r)
        {
            if (Cash == null || !r.Killed || string.IsNullOrEmpty(r.Victim) || !wallets.Add(r.Victim)) return;
            if (wallets.Count > 512) wallets.Clear();
            var who = MuggingRules.ArchetypeOf(r.Victim);
            int amount = CashDrops.Amount(who.Cash, DistrictAt(r.At), walletLuck.NextDouble());
            // beside the body, not under it
            float a = (float)(walletLuck.NextDouble() * Mathf.PI * 2.0);
            Cash.Drop(amount, r.At + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.6f, "body");
        }
    }
}
