using GameSystems.Missions;

namespace OpenCity.Missions
{
    /// <summary>
    /// The drive leg of a mission, behind an interface so the car lane (U5, with U5e's entry and exit) plugs in without touching the
    /// mission code. A leg owns the mission car: it puts it at the vehicle anchor when a mission starts, tells the runner which
    /// car the player is driving and how fast, reports its health and loss, and takes it away when the mission ends.
    /// <para>Until U5 lands the client uses <see cref="NoVehicleLeg"/>: <see cref="Available"/> is false, a mission that needs a car
    /// (a vehicle in its export, or an enter, deliver, in-vehicle or vehicle-target objective) cannot be started and says so, and
    /// the on-foot missions (Corner Courier) play in full. See docs/MISSIONS.md for what the car lane has to implement.</para>
    /// </summary>
    public interface IMissionVehicleLeg
    {
        /// <summary>Whether this leg can run missions that need a car.</summary>
        bool Available { get; }
        /// <summary>The mission starts: put its car (the export's model and anchor, <paramref name="at"/> in the JS frame) in the world.</summary>
        void BeginMission(MissionDefinition mission, JsPoint at);
        /// <summary>The mission is over (passed, cancelled): remove its car.</summary>
        void EndMission();
        /// <summary>The mission car's id and position, or null when there is none or it is gone (the runner's target for follow, chase and enter objectives).</summary>
        WorldTarget Target();
        /// <summary>The car the player is driving (id and speed in m/s), or null on foot.</summary>
        WorldDriving Driving();
        /// <summary>The mission car's state for the failure rules (health 0..1, destroyed), or null when there is no car.</summary>
        VehicleFacts Facts();
    }

    /// <summary>The leg of a build without cars: nothing to drive, so car missions are refused at the start and on-foot missions are unaffected.</summary>
    public sealed class NoVehicleLeg : IMissionVehicleLeg
    {
        public bool Available => false;
        public void BeginMission(MissionDefinition mission, JsPoint at) { }
        public void EndMission() { }
        public WorldTarget Target() => null;
        public WorldDriving Driving() => null;
        public VehicleFacts Facts() => null;
    }

    public static class MissionNeeds
    {
        /// <summary>Whether <paramref name="mission"/> cannot be played on foot: it has a car, or an objective that needs one.</summary>
        public static bool NeedsCar(MissionDefinition mission)
        {
            if (mission.Vehicle != null) return true;
            foreach (var o in mission.Objectives)
                if (o.InVehicle || o.Type == ObjectiveTypes.Enter || o.Type == ObjectiveTypes.Deliver || o.Target == "vehicle") return true;
            return false;
        }
    }
}
