using System.Collections.Generic;

namespace OpenCity.Hud
{
    /// <summary>Kinds of map blip, with the browser's colours (OpenCity src/game/navigation/map.js markerColors).</summary>
    public enum BlipKind { MissionStart, MissionObjective, MissionTarget, MissionEnemy, Safehouse, Police, PoliceAlert, Witness, Shop, Hospital, PoliceStation, Car, LastCar, Waypoint, Crime, Garage, OwnedCar, Dealer, Cash }

    /// <summary>A mission marker on the minimap, at a JS-frame point (x east, z south, metres).</summary>
    public struct MapBlip
    {
        public double X, Z;
        public BlipKind Kind;
        /// <summary>0..1: the blip grows and fades by this (a witness calling the police pulses).</summary>
        public float Pulse;
        /// <summary>A place on the map (a shop, the hospital, a car): the minimap shows it only within its circle, never pinned to the rim.</summary>
        public bool Local;
    }

    /// <summary>A point of a line on the map (JS frame, metres).</summary>
    public struct MapPoint
    {
        public double X, Z;
        public MapPoint(double x, double z) { X = x; Z = z; }
    }

    /// <summary>
    /// Everything the HUD shows, as plain values; the game fills one per frame and <see cref="HudView"/> applies it. The numbers are
    /// the browser build's: km/h from the car's speed (hidden on foot), the objective line with its remaining seconds, the minimap's
    /// player-up map at 52 m radius plus 1.65 m per m/s of speed up to 94 m (src/game/navigation/hud.js).
    /// </summary>
    public sealed class HudModel
    {
        public int Fps;
        public string Quality = "";
        /// <summary>The time of day, "HH:MM"; empty: the cell is not shown (no clock in this scene).</summary>
        public string Clock = "";
        /// <summary>The player's position text, "x / y / z" in the JS frame.</summary>
        public string Position = "";

        /// <summary>True when driving; the speedometer shows only then.</summary>
        public bool Driving;
        /// <summary>Car speed, km/h (an absolute value).</summary>
        public int SpeedKmh;
        public string Gear = "N";
        /// <summary>The car line: the door prompt ("F  Enter") on foot, the car's message ("Stop the vehicle to exit.") inside, or empty.</summary>
        public string VehiclePrompt = "";
        /// <summary>A full-screen page is open over the game (the pause menu and its settings and slot pages, the map, the title): the
        /// world prompts would show under it, so the HUD hides <see cref="VehiclePrompt"/> and the mission box (its "J · Start mission").</summary>
        public bool PageOpen;
        /// <summary>The world prompt as the HUD shows it: <see cref="VehiclePrompt"/>, nothing while a page is open.</summary>
        public string ShownPrompt => PageOpen ? "" : VehiclePrompt ?? "";
        /// <summary>BACKLOG 65: a first-run tip under the car line (its heading, "CARS", and its text; empty hides it), its opacity (0..1),
        /// and the line under it (how to hide it).</summary>
        public string TipTitle = "", Tip = "", TipHint = "";
        public float TipAlpha;

        /// <summary>The mission box: the prompt, or the objective text with " · Ns" appended, empty hides the box.</summary>
        public string MissionText = "";
        /// <summary>The contact's line under the objective (shown for the first seconds), or empty.</summary>
        public string Dialogue = "";
        /// <summary>A result banner ("Mission passed · ..."), or empty.</summary>
        public string Report = "";
        public bool ReportFailed;

        /// <summary>The player's health and armour, and their maximums (the browser's 100 and 40); the bars show the ratio, the number the value rounded up.</summary>
        public double Health = 100, HealthMax = 100, Armour = 40, ArmourMax = 40;
        /// <summary>0..1, 1 the moment the player was hurt: the health bar flashes red and fades.</summary>
        public float Hurt;

        /// <summary>The wallet as drawn ("$350", rolling to the new amount after a change), and the change popup beside it ("+$115", empty hides it) with its opacity.</summary>
        public string Cash = "";
        public string CashDelta = "";
        public float CashDeltaAlpha;
        /// <summary>0..1, 1 at a change: the counter flashes green for a gain (<see cref="CashGain"/>) or red for a loss, and fades.</summary>
        public float CashFlash;
        public bool CashGain = true;

        /// <summary>True while driving a car (not on a bike): the car's health, engine and tyres show beside the speedometer.</summary>
        public bool CarStatus;
        /// <summary>The car's body health, 0..1.</summary>
        public float CarHealth = 1;
        /// <summary>The engine line ("OK", "SMOKING", "FAILING", "ON FIRE", "DEAD", "OFF") and how bad it is: 0 fine, 1 warning, 2 bad.</summary>
        public string Engine = "OK";
        public int EngineLevel;
        /// <summary>The four tyres FL, FR, RL, RR, two bits each (see <see cref="Tyre"/>): 0 intact, 1 punctured, 2 flat or on the rim, 3 gone.</summary>
        public int Tyres;

        /// <summary>The state of tyre <paramref name="wheel"/> (0 FL, 1 FR, 2 RL, 3 RR) in a packed <see cref="Tyres"/> value.</summary>
        public static int Tyre(int packed, int wheel) => (packed >> (wheel * 2)) & 3;
        /// <summary>Packs four tyre states (each 0..3) into a <see cref="Tyres"/> value.</summary>
        public static int PackTyres(int fl, int fr, int rl, int rr) => (fl & 3) | (fr & 3) << 2 | (rl & 3) << 4 | (rr & 3) << 6;

        /// <summary>The wanted level: stars lit (0-5), the stars once the witnesses on the phone get through, whether one is on the phone now
        /// (the stars to come blink) and whether the heat cools with the player out of sight (the stars grey).</summary>
        public int WantedStars, WantedPending;
        public bool WantedReporting, WantedCooling;
        /// <summary>The nearest witness's call under the stars: its caption ("WITNESS CALLING", "CALL STOPPED"; empty hides it), how far it
        /// has got (0..1), the seconds left, and whether it was stopped (the bar turns green).</summary>
        public string WantedCall = "";
        /// <summary>Lane police-perception: the police search (nobody sees the player: the stars hollow); the wanted area on the minimap
        /// (JS frame centre and radius, m), red while they have him, flashing grey and blue while they search.</summary>
        public bool WantedSearching, WantedArea, WantedAreaPursuit;
        public double WantedAreaX, WantedAreaZ, WantedAreaRadius;
        /// <summary>How near the police are to recognising him (0..1, the eye under the stars; hidden at 0), and whether one has.</summary>
        public float Detection;
        public bool DetectionIdentified;
        /// <summary>A short line under the stars ("Suspect vehicle: blue hatchback", "Description broken"; empty hides it) and its fade (0..1).</summary>
        public string WantedToast = "";
        public float WantedToastAlpha;
        public float WantedCallProgress, WantedCallSeconds;
        public bool WantedCallStopped;

        public string District = "";
        /// <summary>The player on the map: JS frame x, z, and the heading (radians, yaw = atan2(x, z) in the JS frame).</summary>
        public double MapX, MapZ, Heading;
        /// <summary>Ground speed in m/s: it zooms the map out.</summary>
        public double MapSpeed;
        public readonly List<MapBlip> Blips = new List<MapBlip>();
        /// <summary>BACKLOG 61: the GPS route still ahead (from the player's point on it to the goal; empty: none), and whether it leads to the
        /// mission's objective (yellow) or to the player's waypoint (purple).</summary>
        public readonly List<MapPoint> Route = new List<MapPoint>();
        public bool RouteToObjective;
        /// <summary>The player's waypoint (BACKLOG 60), shown as a <see cref="BlipKind.Waypoint"/> blip too.</summary>
        public bool Waypoint;
        public double WaypointX, WaypointZ;
        /// <summary>A mission's ring on the maps (JS frame centre and radius, m; hidden while <see cref="MissionRing"/> is false or the
        /// radius is 0). A follow objective rings the target, yellow: the player must stay inside it. An escape objective rings the
        /// rival (<see cref="MissionRingEnemy"/>), red: the player must get outside it.</summary>
        public bool MissionRing;
        public double MissionRingX, MissionRingZ, MissionRingRadius;
        /// <summary>The ring is the rival's reach (red, get out of it), not the target's (yellow, stay in it).</summary>
        public bool MissionRingEnemy;
    }
}
