using GameSystems.Missions;
using OpenCity.Hud;

namespace OpenCity.Missions
{
    /// <summary>
    /// The drive leg of a mission, behind an interface so the car lane (U5, with U5e's entry and exit) plugs in without touching the
    /// mission code. A leg owns the mission car: it puts it at the vehicle anchor when a mission starts, tells the runner which
    /// car the player is driving and how fast, reports its health and loss, and takes it away when the mission ends.
    /// <para>The client's leg is OpenCity.MissionCars' CarVehicleLeg (PlayerCar with CarEntry's entry and exit, lane U5e). A session
    /// without cars uses <see cref="NoVehicleLeg"/>: a mission that needs a car cannot be started and says so, the on-foot
    /// missions play in full. See docs/MISSIONS.md.</para>
    /// </summary>
    public interface IMissionVehicleLeg
    {
        /// <summary>Null when <paramref name="mission"/> can be played with this leg, else why not (shown after its name at the start ring).</summary>
        string Refusal(MissionDefinition mission);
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
        /// <summary>What the cars add to the HUD this frame.</summary>
        VehicleHud Hud();
    }

    /// <summary>The cars' part of the HUD: the door prompt or the car's message, and while driving the gear and the heading the map turns to.</summary>
    public struct VehicleHud
    {
        public string Prompt, Gear;
        /// <summary>The driven car's heading in the JS frame (radians), or null on foot.</summary>
        public double? Heading;
        /// <summary>True while a car (not a bike) is driven: the fields below are its damage for the HUD.</summary>
        public bool Car;
        /// <summary>Body health 0..1.</summary>
        public float Health;
        /// <summary>The engine line and its level (0 fine, 1 warning, 2 bad), see <see cref="HudModel.Engine"/>.</summary>
        public string Engine;
        public int EngineLevel;
        /// <summary>The four tyres packed as <see cref="HudModel.Tyres"/>.</summary>
        public int Tyres;
    }

    /// <summary>The leg of a build without cars: nothing to drive, so car missions are refused at the start and on-foot missions are unaffected.</summary>
    public sealed class NoVehicleLeg : IMissionVehicleLeg
    {
        public string Refusal(MissionDefinition mission) => MissionNeeds.NeedsCar(mission) ? "needs a car (not in this build)" : null;
        public void BeginMission(MissionDefinition mission, JsPoint at) { }
        public void EndMission() { }
        public WorldTarget Target() => null;
        public WorldDriving Driving() => null;
        public VehicleFacts Facts() => null;
        public VehicleHud Hud() => default;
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

        /// <summary>Whether <paramref name="mission"/> needs somebody the Unity client cannot put in the world yet: a scripted person,
        /// the police or a rival driver.</summary>
        public static bool NeedsPeople(MissionDefinition mission)
        {
            foreach (var o in mission.Objectives)
                if (!string.IsNullOrEmpty(o.Actor) || o.Rival || o.Heat || o.HeatOnRetry || o.Type == ObjectiveTypes.LoseWanted) return true;
            return false;
        }
    }
}
