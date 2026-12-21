using UnityEngine;

namespace OpenCity.Hud
{
    /// <summary>The map's colours and names, shared by the minimap and the pause map (BACKLOG 60): the browser's mission colours
    /// (OpenCity src/game/navigation/map.js markerColors) and this port's places, cars, the waypoint and the two kinds of GPS route.</summary>
    public static class MapStyle
    {
        public static readonly Color WaypointRoute = (Color)new Color32(0xc8, 0x6b, 0xff, 255);
        public static readonly Color ObjectiveRoute = (Color)new Color32(0xfa, 0xe0, 0x8a, 255);

        /// <summary>The wanted area (lane police-perception): red while the police have the player in pursuit; searching (they lost
        /// sight of him), it flashes grey and blue <see cref="SearchFlashHz"/> times a second. The minimap, the pause map and its
        /// legend all take their colours from here, so the map draws exactly what the legend shows.</summary>
        public static readonly Color WantedArea = new Color(1f, 0.23f, 0.19f, 1f), SearchGrey = new Color(0.62f, 0.66f, 0.68f, 1f), SearchBlue = new Color(0.33f, 0.56f, 1f, 1f);
        public const float SearchFlashHz = 1.4f;

        /// <summary>The wanted area shows only while the player is wanted (a star or more, in pursuit or searched for), never at 0 stars.</summary>
        public static bool AreaShown(HudModel m) => m != null && m.WantedArea && m.WantedAreaRadius > 0 && m.WantedStars > 0;

        /// <summary>The wanted area's colour now: <see cref="WantedArea"/> in pursuit, else grey or blue by <paramref name="clock"/> (unscaled s).</summary>
        public static Color AreaColour(bool pursuit, float clock) => pursuit ? WantedArea : SearchPhase(clock) ? SearchGrey : SearchBlue;

        /// <summary>The first half of each flash of the searched area (grey), the second blue.</summary>
        public static bool SearchPhase(float clock) => Mathf.Repeat(clock * SearchFlashHz, 1f) < 0.5f;

        /// <summary>A mission's ring (<see cref="HudModel.MissionRing"/>) shows while it is set with a radius above 0.</summary>
        public static bool RingShown(HudModel m) => m != null && m.MissionRing && m.MissionRingRadius > 0;

        /// <summary>The mission ring's colour: the rival's red for an escape (<paramref name="enemy"/>), else the target's yellow, the
        /// colours of their blips.</summary>
        public static Color RingColour(bool enemy) => Colour(enemy ? BlipKind.MissionEnemy : BlipKind.MissionTarget);

        /// <summary>The legend's names for the two mission rings: stay inside the target's, get out of the rival's.</summary>
        public const string FollowRingName = "Stay close", EscapeRingName = "Rival's reach";

        public static Color Colour(BlipKind kind) => kind switch
        {
            BlipKind.MissionObjective => (Color)new Color32(0x65, 0xe6, 0xd2, 255),
            BlipKind.MissionTarget => (Color)new Color32(0xfa, 0xe0, 0x8a, 255),
            BlipKind.MissionEnemy => (Color)new Color32(0xfc, 0x69, 0x72, 255),
            BlipKind.MissionStart => (Color)new Color32(0xef, 0xbc, 0x65, 255),
            BlipKind.Safehouse => (Color)new Color32(0x9f, 0xe5, 0xfa, 255),
            // a police car (the browser's map.js: #fc6972, blinking #fff4dc while the player is wanted)
            BlipKind.Police => (Color)new Color32(0xfc, 0x69, 0x72, 255),
            BlipKind.PoliceAlert => (Color)new Color32(0xff, 0xf4, 0xdc, 255),
            // a witness calling the police (lane witness-stop): red, pulsing
            BlipKind.Witness => (Color)new Color32(0xff, 0x3b, 0x30, 255),
            BlipKind.Shop => (Color)new Color32(0x8f, 0xd1, 0x6a, 255),
            BlipKind.Hospital => (Color)new Color32(0xff, 0x8f, 0xa3, 255),
            BlipKind.PoliceStation => (Color)new Color32(0x6f, 0x9c, 0xff, 255),
            BlipKind.Car => (Color)new Color32(0xb9, 0xc4, 0xc9, 255),
            BlipKind.LastCar => Color.white,
            BlipKind.Waypoint => WaypointRoute,
            // BACKLOG 59: where a crime was just reported, a blinking red diamond (CrimeBlips)
            BlipKind.Crime => (Color)new Color32(0xff, 0x24, 0x24, 255),
            // lane garages (BACKLOG 28): his lock-ups in magenta (orange read as a mission), the cars he owns in bright blue
            BlipKind.Garage => (Color)new Color32(0xf2, 0x4f, 0xd0, 255),
            BlipKind.OwnedCar => (Color)new Color32(0x4f, 0xd1, 0xff, 255),
            // lane car-dealer (BACKLOG 69): the used-car lot in orange, cash lying in the street a small bright green dot
            BlipKind.Dealer => (Color)new Color32(0xff, 0x7a, 0x1a, 255),
            BlipKind.Cash => (Color)new Color32(0x46, 0xf0, 0x8c, 255),
            _ => (Color)new Color32(0xd4, 0xa9, 0xff, 255),
        };

        public static string Name(BlipKind kind) => kind switch
        {
            BlipKind.MissionStart => "Mission",
            BlipKind.MissionObjective => "Objective",
            BlipKind.MissionTarget => "Target",
            BlipKind.MissionEnemy => "Enemy",
            BlipKind.Safehouse => "Safehouse",
            BlipKind.Police => "Police car",
            BlipKind.PoliceAlert => "Police car",
            BlipKind.Witness => "Witness calling",
            BlipKind.Shop => "Shop",
            BlipKind.Hospital => "Hospital",
            BlipKind.PoliceStation => "Police station",
            BlipKind.Car => "Your car",
            BlipKind.LastCar => "Last car",
            BlipKind.Waypoint => "Waypoint",
            BlipKind.Crime => "Crime reported",
            BlipKind.Garage => "Garage",
            BlipKind.OwnedCar => "Owned car",
            BlipKind.Dealer => "Car lot",
            BlipKind.Cash => "Cash",
            _ => kind.ToString(),
        };

        /// <summary>Round blips (people and places: a mission's target and rival too); the rest are squares.</summary>
        public static bool Round(BlipKind kind) => kind == BlipKind.Witness || kind == BlipKind.Shop || kind == BlipKind.Hospital || kind == BlipKind.PoliceStation
            || kind == BlipKind.MissionTarget || kind == BlipKind.MissionEnemy || kind == BlipKind.Dealer || kind == BlipKind.Cash;

        /// <summary>A blip's size against the others (1): cash on the ground is a small dot, so a mugging's wads do not crowd the map.</summary>
        public static float Scale(BlipKind kind) => kind == BlipKind.Cash ? 0.65f : 1f;

        /// <summary>Diamonds (a square turned 45 degrees): the waypoint on the minimap, and a crime reported.</summary>
        public static bool Diamond(BlipKind kind) => kind == BlipKind.Waypoint || kind == BlipKind.Crime;
    }
}
