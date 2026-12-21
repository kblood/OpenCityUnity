using System;
using GameSystems.Missions;
using OpenCity.City;
using OpenCity.Missions;
using OpenCity.MissionCars;
using OpenCity.Player;
using OpenCity.TwoWheel.Ride;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>The missions' view of everything the player can drive: the cars (<see cref="CarVehicleLeg"/>), and the bikes beside them, which
    /// count as driving (the speedometer, the turning map, "in a vehicle") and get the same prompt line the cars have.</summary>
    public sealed class SessionLeg : IMissionVehicleLeg
    {
        /// <summary>"F  Ride" and "F  Pick up and ride" with the current get-in key (BACKLOG 76).</summary>
        public static string RidePrompt => KeyBindings.Prompt(Act.Enter, "Ride");
        public static string LiftPrompt => KeyBindings.Prompt(Act.Enter, "Pick up and ride");
        /// <summary>Why F did nothing stays up this long (s), as the cars' messages do.</summary>
        public const float MessageSeconds = CarVehicleLeg.MessageSeconds;

        public readonly CarVehicleLeg Cars;
        /// <summary>A line for the prompt's place while there is nothing to press.</summary>
        public Func<string> Notice;
        /// <summary>The carjack, whose "F  Steal car" shows where no door or bike has the F key.</summary>
        public CarJack Jack;
        /// <summary>The break-in, whose "F  Break window" shows where no door, bike or carjack has the F key.</summary>
        public CarBreakIn BreakIn;
        /// <summary>"G  Push upright" next to a tipped car, where nothing else has a prompt.</summary>
        public CarUpright Upright;
        /// <summary>"E  Stop call" within reach of a witness calling the police (lane polish-1), after any F prompt (lane playtest-fix).</summary>
        public Func<string> CallPrompt;
        /// <summary>"E  Open door" (hood, trunk, fuel flap) at a parked car (lane doors-passengers): alone, or after the F line that shows
        /// (lane playtest-fix: E acts there too); not while a call can be stopped (E).</summary>
        public CarPanelUse Panels;
        /// <summary>No key prompts while it holds (the player in an officer's grip: F is the struggle, not a door).</summary>
        public Func<bool> Quiet;
        /// <summary>A line that outranks the key prompts while it is not empty (lane mugging: "Hands up!" with the gun on someone,
        /// not the trunk of the car beside them).</summary>
        public Func<string> Over;
        readonly CarEntry carEntry;
        readonly BikeEntry bikes;

        public SessionLeg(CarEntry cars, BikeEntry bikes, FloatingOrigin origin)
        {
            Cars = new CarVehicleLeg(cars, origin);
            carEntry = cars;
            this.bikes = bikes != null ? bikes : throw new ArgumentNullException(nameof(bikes));
        }

        PlayerBike Ridden => bikes != null && bikes.State == BikeEntry.Phase.Riding ? bikes.Bike : null;

        public string Refusal(MissionDefinition mission) => Cars.Refusal(mission);
        public void BeginMission(MissionDefinition mission, JsPoint at) => Cars.BeginMission(mission, at);
        public void EndMission() => Cars.EndMission();
        public WorldTarget Target() => Cars.Target();
        public VehicleFacts Facts() => Cars.Facts();

        public WorldDriving Driving()
        {
            var bike = Ridden;
            return bike != null ? new WorldDriving { Id = bike.Data.Id, Speed = bike.Output.SignedSpeedMps } : Cars.Driving();
        }

        public VehicleHud Hud()
        {
            var hud = Controls();
            if (Quiet != null && Quiet()) { hud.Prompt = ""; return hud; }
            string over = Over?.Invoke();
            if (!string.IsNullOrEmpty(over)) { hud.Prompt = over; return hud; }
            // lane playtest-fix: an E line goes beside whatever F line shows, as both keys work there (it used to be dropped next to
            // the carjack's, break-in's, bike's or push's line while E still acted, and the carjack's reach grew): the stop-call
            // first (the panels hold off while a call can be stopped), else a panel
            string call = CallPrompt?.Invoke();
            string e = !string.IsNullOrEmpty(call) ? call : Panels != null ? Panels.Prompt : null;
            if (!string.IsNullOrEmpty(e)) hud.Prompt = string.IsNullOrEmpty(hud.Prompt) ? e : hud.Prompt + "   " + e;
            if (string.IsNullOrEmpty(hud.Prompt)) hud.Prompt = Notice?.Invoke() ?? "";
            return hud;
        }

        VehicleHud Controls()
        {
            var bike = Ridden;
            if (bike != null)
            {
                return new VehicleHud
                {
                    Gear = bike.Output.Gear.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Heading = Mathf.Atan2(-bike.transform.forward.x, bike.transform.forward.z),
                };
            }
            var hud = Cars.Hud();
            if (bikes != null && bikes.State == BikeEntry.Phase.OnFoot && EntryClaims.Wins(bikes))
            {
                var near = bikes.Nearest(out _);
                if (near != null) hud.Prompt = near.Fallen ? LiftPrompt : RidePrompt;
            }
            if (string.IsNullOrEmpty(hud.Prompt) && Jack != null && !string.IsNullOrEmpty(Jack.Prompt)) hud.Prompt = Jack.Prompt;
            if (string.IsNullOrEmpty(hud.Prompt) && BreakIn != null && !string.IsNullOrEmpty(BreakIn.Prompt)) hud.Prompt = BreakIn.Prompt;
            if (string.IsNullOrEmpty(hud.Prompt) && Upright != null && !string.IsNullOrEmpty(Upright.Prompt)) hud.Prompt = Upright.Prompt;
            return hud;
        }
    }
}
