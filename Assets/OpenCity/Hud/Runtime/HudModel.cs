using System.Collections.Generic;

namespace OpenCity.Hud
{
    /// <summary>Kinds of map blip, with the browser's colours (OpenCity src/game/navigation/map.js markerColors).</summary>
    public enum BlipKind { MissionStart, MissionObjective, MissionTarget, MissionEnemy, Safehouse }

    /// <summary>A mission marker on the minimap, at a JS-frame point (x east, z south, metres).</summary>
    public struct MapBlip
    {
        public double X, Z;
        public BlipKind Kind;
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
        /// <summary>The player's position text, "x / y / z" in the JS frame.</summary>
        public string Position = "";

        /// <summary>True when driving; the speedometer shows only then.</summary>
        public bool Driving;
        /// <summary>Car speed, km/h (an absolute value).</summary>
        public int SpeedKmh;
        public string Gear = "N";
        /// <summary>The car line: the door prompt ("F  Enter") on foot, the car's message ("Stop the vehicle to exit.") inside, or empty.</summary>
        public string VehiclePrompt = "";

        /// <summary>The mission box: the prompt, or the objective text with " · Ns" appended, empty hides the box.</summary>
        public string MissionText = "";
        /// <summary>The contact's line under the objective (shown for the first seconds), or empty.</summary>
        public string Dialogue = "";
        /// <summary>A result banner ("Mission passed · ..."), or empty.</summary>
        public string Report = "";
        public bool ReportFailed;

        public string District = "";
        /// <summary>The player on the map: JS frame x, z, and the heading (radians, yaw = atan2(x, z) in the JS frame).</summary>
        public double MapX, MapZ, Heading;
        /// <summary>Ground speed in m/s: it zooms the map out.</summary>
        public double MapSpeed;
        public readonly List<MapBlip> Blips = new List<MapBlip>();
    }
}
