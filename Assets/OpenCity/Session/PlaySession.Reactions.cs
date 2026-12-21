using GameSystems.Reactions;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Session
{
    public sealed partial class PlaySession
    {
        /// <summary>Lane street-reactions: every hit on the player goes through this one (arc, camera jolt, rumble).</summary>
        public ImpactFeedback Impact { get; private set; }
        /// <summary>Lane street-reactions: traffic and hard landings knock him about on foot.</summary>
        public PlayerKnock Knock { get; private set; }
        /// <summary>Lane street-reactions: who reacts to his horn and to his being knocked down; the traffic's own horns.</summary>
        public StreetReactions Reactions { get; private set; }
        public StreetHorns Horns { get; private set; }
        /// <summary>Lane street-reactions: giving up, at any number of stars.</summary>
        public HandsUp HandsUp { get; private set; }

        /// <summary>He is on the ground (tumbling, lying, getting up): nothing is used, entered or cuffed meanwhile.</summary>
        bool KnockedDown => Knock != null && Knock.Down;
        bool InPolicehands => Police != null && (Police.Holding || Police.Busting);

        void StartReactions()
        {
            var root = Missions.Panel.View.Root;
            var go = new GameObject("Street reactions");
            go.transform.SetParent(transform, false);

            Impact = ImpactFeedback.Attach(go, root);
            Impact.View = () => City.Cam != null ? City.Cam : Camera.main;
            Impact.Player = Motor.transform;
            Police.Shot += (muzzle, damage) => Impact.Hit(ImpactCause.Round, damage, muzzle);
            Wrecks.Blasted += (at, damage) => Impact.Hit(ImpactCause.Blast, damage, at);
            if (Mugger != null) Mugger.PunchedFrom += (at, damage) => Impact.Hit(ImpactCause.Punch, damage, at);

            Knock = go.AddComponent<PlayerKnock>();
            Knock.Motor = Motor;
            Knock.Vitals = Vitals;
            Knock.Feel = Impact;
            Knock.CanFall = () => OnFootInPlay() && !Vitals.Dead && !Downed.Down && !InPolicehands;
            Knock.Held = () => Held;
            Knock.Hold = on =>
            {
                Hold(on);
                if (!on || Setup.Unattended) return;
                Cursor.lockState = CursorLockMode.Locked; // no screen is up: the pointer stays away
                Cursor.visible = false;
            };
            Knock.MayFree = () => !InPolicehands && !Downed.Down && !Vitals.Dead && !PageOpen;

            Horns = go.AddComponent<StreetHorns>();
            Horns.Ears = Motor.transform;
            Horns.At = id =>
            {
                var car = Runner != null && Runner.Traffic != null ? Runner.Traffic.Get(id) : null;
                if (car == null) return null;
                Runner.EnginePose(car, out Vector3 at, out _);
                return at;
            };
            Reactions = go.AddComponent<StreetReactions>();
            Reactions.Runner = Runner;
            Reactions.Crowd = () => Crowd;
            Reactions.Drivers = Drivers;
            Reactions.Horns = Horns;
            Reactions.Knock = Knock;
            Reactions.Car = () => CarEntry.State == CarEntry.Phase.Seated ? Car : null;

            HandsUp = HandsUp.Attach(go, root);
            HandsUp.Motor = Motor;
            HandsUp.Weapons = Weapons;
            HandsUp.CanGiveUp = () => !held && OnFootInPlay() && !Vitals.Dead && !InPolicehands;
            HandsUp.Wanted = () => Crime != null && Crime.Stars > 0;
            HandsUp.Threatened = () => Police.GunOnPlayer(HandsUp.HintWithin);
            Police.Surrendering = () => HandsUp.Up;
            Police.Floored = () => KnockedDown;
        }

        /// <summary>Zero health while he lay or tumbled: limp from where he is.</summary>
        bool DiedKnocked()
        {
            if (Knock == null || !Knock.Die(DeathPose, Follow)) return false;
            Debug.Log("[session] down while knocked over: a ragdoll");
            return true;
        }
    }
}
