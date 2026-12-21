using GameSystems.Missions;

namespace OpenCity.Missions
{
    /// <summary>A person or car an objective is about, as the cast sees it this frame (JS frame).</summary>
    public struct CastMember
    {
        /// <summary>Put in the world for the running objective (and not released since).</summary>
        public bool Spawned;
        /// <summary>Still in the world (a walker not recycled, a car not removed). False once gone for good.</summary>
        public bool Present;
        /// <summary>A person not killed, a car not wrecked.</summary>
        public bool Alive;
        /// <summary>Running from the player (a guard who was shot at or saw a gun drawn on him).</summary>
        public bool Fleeing;
        /// <summary>A contact or lead car that reached its goal and waits there.</summary>
        public bool Arrived;
        public JsPoint Position;
        /// <summary>The name the HUD and the failure lines use ("Neri", "the guard", "the rival car").</summary>
        public string Label;
    }

    /// <summary>What the cast reports each frame for the running objective's rules and HUD.</summary>
    public struct CastFacts
    {
        /// <summary>The player is down (dying, the down screen, the hospital trip).</summary>
        public bool Dead;
        /// <summary>The police have the player (the bust under way).</summary>
        public bool Arrested;
        /// <summary>The wanted stars now (0..5).</summary>
        public int Stars;
        /// <summary>The objective's person (a guard to eliminate, a contact to follow), or default.</summary>
        public CastMember Actor;
        /// <summary>The objective's car (a rival chasing the player, a lead car to follow), or default.</summary>
        public CastMember Car;
    }

    /// <summary>Where an objective happens, handed to the cast when it begins (JS frame).</summary>
    public struct CastPlaces
    {
        /// <summary>The objective's anchor, if it has one.</summary>
        public JsPoint? At;
        /// <summary>Where a contact or lead car goes (a follow objective's goal: its anchor).</summary>
        public JsPoint? Goal;
        /// <summary>Where the previous objective happened (a follow contact starts there), if it had an anchor.</summary>
        public JsPoint? From;
        /// <summary>The player now.</summary>
        public JsPoint Player;
    }

    /// <summary>
    /// The people and police of a mission, behind an interface as the cars are (<see cref="IMissionVehicleLeg"/>): the session's cast
    /// (OpenCity.Session SessionCast) puts a guard at his post, a contact on her walk, a rival car on the player's tail, turns the
    /// police on the player for a heat objective and says when the player is down or busted. A scene without a cast uses
    /// <see cref="NoCast"/>, which refuses every mission that needs people.
    /// </summary>
    public interface IMissionCast
    {
        /// <summary>Null when <paramref name="mission"/>'s people can be played, else why not (the start ring's line).</summary>
        string Refusal(MissionDefinition mission);
        /// <summary>An objective begins (or is retried): spawn its actor and its rival or lead car.</summary>
        void Enter(MissionDefinition mission, ObjectiveDefinition objective, int index, bool retry, CastPlaces places);
        /// <summary>The police are told about the player at once (an alarm: a heat objective, a heat-on-retry retry), at least
        /// <paramref name="stars"/> stars.</summary>
        void Alarm(int stars);
        /// <summary>The objective is over (cleared, the mission passed or abandoned): release whoever <see cref="Enter"/> spawned.</summary>
        void Clear();
        /// <summary>The facts this frame.</summary>
        CastFacts Facts();
    }

    /// <summary>An optional part of a cast: a checkpoint of the world taken as an objective begins, put back on a retry (the
    /// player and the mission car back where they were, the wanted level gone), as the browser's vehicles.captureCheckpoint.</summary>
    public interface IMissionCheckpoint
    {
        /// <summary>A snapshot the director keeps (immutable).</summary>
        object Capture();
        /// <summary>Puts the world back to <paramref name="snapshot"/>.</summary>
        void Restore(object snapshot);
    }

    /// <summary>The cast of a scene without people: the missions that need any are refused, the rest play in full. Wanted stars, death
    /// and arrest are read from what the host gives it.</summary>
    public sealed class NoCast : IMissionCast
    {
        public const string NoPeople = "its people are not in this build";
        public System.Func<int> Stars;
        public System.Func<bool> Dead, Arrested;

        public string Refusal(MissionDefinition mission) => MissionNeeds.NeedsPeople(mission) ? NoPeople : null;
        public void Enter(MissionDefinition mission, ObjectiveDefinition objective, int index, bool retry, CastPlaces places) { }
        public void Alarm(int stars) { }
        public void Clear() { }
        public CastFacts Facts() => new CastFacts { Stars = Stars?.Invoke() ?? 0, Dead = Dead?.Invoke() ?? false, Arrested = Arrested?.Invoke() ?? false };
    }
}
