using UnityEngine;

namespace OpenCity.Hud
{
    /// <summary>The map's colours and names, shared by the minimap and the pause map (BACKLOG 60): the browser's mission colours
    /// (OpenCity src/game/navigation/map.js markerColors) and this port's places, cars, the waypoint and the two kinds of GPS route.</summary>
    public static class MapStyle
    {
        public static readonly Color WaypointRoute = (Color)new Color32(0xc8, 0x6b, 0xff, 255);
        public static readonly Color ObjectiveRoute = (Color)new Color32(0xfa, 0xe0, 0x8a, 255);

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
            _ => kind.ToString(),
        };

        /// <summary>Round blips (people and places); the rest are squares.</summary>
        public static bool Round(BlipKind kind) => kind == BlipKind.Witness || kind == BlipKind.Shop || kind == BlipKind.Hospital || kind == BlipKind.PoliceStation;
    }
}
