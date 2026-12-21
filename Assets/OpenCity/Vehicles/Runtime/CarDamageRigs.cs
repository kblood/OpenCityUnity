using System.Collections.Generic;
using System.Linq;
using GameSystems.Vehicles;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// The slice cars' damage parts: the browser's src/game/vehicles/damage-rigs.js (the node names each GLB export carries) on
    /// GameSystems' rig builder (<see cref="DamageParts.Rig"/>, vehicle-render rig.js partRig). A car without a rig still
    /// crumples; the rig adds the bonnet, bumpers, doors, rear opening, panes and lamps that open, crack or fall off.
    /// </summary>
    public static class CarDamageRigs
    {
        static readonly DamageZone F = DamageZone.Front, R = DamageZone.Rear, Left = DamageZone.Left, Right = DamageZone.Right;
        static readonly string[] FrontDoors = { "FL", "FR" };

        static (string, DamageZone[])[] ModernLamps() => new[] { "L", "R" }.SelectMany(label =>
        {
            DamageZone side = DamageParts.SideOf(label);
            return new[] { ($"Lamp_Head_{label}", new[] { F, side }), ($"Lamp_Tail_{label}", new[] { R, side }), ($"Lamp_Brake_{label}", new[] { R, side }) };
        }).ToArray();

        static (string, DamageZone[])[] FixedPanes() => new[]
        {
            ("Glass_Windshield", new[] { F }), ("Glass_Quarter_L", new[] { Left }), ("Glass_Quarter_R", new[] { Right }),
        };

        // the carkit saloon's and the truck's indicators: front or rear, and their side
        static (string, DamageZone[])[] Indicators() => DamageParts.WheelLabels
            .Select(label => ($"Lamp_Indicator_{label}", new[] { label[0] == 'F' ? F : R, DamageParts.SideOf(label) })).ToArray();

        static (string, DamageZone[])[] FrontDoorPanes() => FrontDoors.Select(l => ($"Glass_Door_{l}", new[] { DamageParts.SideOf(l) })).ToArray();

        /// <summary>The rig of <paramref name="carId"/>, or an empty one for a car the browser has none for. Its doors stay shut
        /// (<see cref="KeepDoorsShut"/>).</summary>
        public static List<DamagePart> For(string carId) => KeepDoorsShut(Rig(carId));

        /// <summary>
        /// Lane car-damage-polish: the doors never swing open or fall off from damage (a shot-up car showed an open door): only the
        /// player or someone getting in opens one (<see cref="CarEntry"/>), and an explosion may blow one ajar (CarWrecks). The bonnet,
        /// bumpers, rear opening, panes and lamps still open, crack and fall off as the browser's rig has them.
        /// </summary>
        public static List<DamagePart> KeepDoorsShut(List<DamagePart> parts)
        {
            foreach (var part in parts)
            {
                if (!part.Node.StartsWith("Door_", System.StringComparison.Ordinal)) continue;
                part.Open = double.PositiveInfinity;
                part.Detach = double.PositiveInfinity;
                part.CrushOpen = double.PositiveInfinity;
            }
            return parts;
        }

        static List<DamagePart> Rig(string carId)
        {
            switch (carId)
            {
                case "vireo_coupe":
                    return DamageParts.Rig(FrontDoors, "Trunk",
                        FixedPanes().Concat(new[] { ("Glass_Rear", new[] { R }) }).Concat(FrontDoors.Select(l => ($"Glass_Door_{l}", new[] { DamageParts.SideOf(l) }))),
                        ModernLamps());
                case "mote_hatch":
                    return DamageParts.Rig(FrontDoors, "Hatch",
                        FixedPanes().Concat(new[] { ("Glass_Hatch", new[] { R }), ("Glass_Door_L", new[] { Left }), ("Glass_Door_R", new[] { Right }) }),
                        ModernLamps());
                case "halden_suv":
                    return DamageParts.Rig(DamageParts.WheelLabels, "Tailgate",
                        FixedPanes().Concat(new[] { ("Glass_Tailgate", new[] { R }), ("Glass_Sunroof", new[] { F, R, Left, Right }) })
                            .Concat(DamageParts.WheelLabels.Select(l => ($"Glass_Door_{l}", new[] { DamageParts.SideOf(l) }))),
                        ModernLamps());
                case "skarv_gt":
                    // the mid-engine coupe: a deck lid over the small rear boot, the glazed engine cover is its rear pane, no quarter glass
                    return DamageParts.Rig(FrontDoors, "Trunk",
                        new[] { ("Glass_Windshield", new[] { F }), ("Glass_Rear", new[] { R }) }.Concat(FrontDoorPanes()),
                        ModernLamps());
                case "linden_saloon":
                    // the carkit saloon: four doors, a boot lid, every pane its own node; indicators front and rear
                    return DamageParts.Rig(DamageParts.WheelLabels, "Trunk",
                        FixedPanes().Concat(new[] { ("Glass_Rear", new[] { R }) })
                            .Concat(DamageParts.WheelLabels.Select(l => ($"Glass_Door_{l}", new[] { DamageParts.SideOf(l) }))),
                        ModernLamps().Concat(Indicators()));
                case "tolvan_box":
                {
                    // the truck authors every breakable as its own node: a hit roll-up door jams part-way up; mirrors fold back on their arms
                    var truck = DamageParts.Rig(FrontDoors, "RollDoor",
                        new[] { ("Glass_Windshield", new[] { F }), ("Glass_Rear", new[] { R }) }.Concat(FrontDoorPanes()),
                        ModernLamps().Concat(Indicators()));
                    var rollDoor = truck.First(part => part.Node == "RollDoor");
                    rollDoor.Angle = -0.28;
                    rollDoor.Detach = double.PositiveInfinity;
                    truck.Add(new DamagePart { Node = "Mirror_L", Zones = new[] { F, Left }, Axis = new Vec3(0, 1, 0), Angle = -1.1, Kind = DamagePartKind.Panel, Open = 0.2, Detach = 0.55 });
                    truck.Add(new DamagePart { Node = "Mirror_R", Zones = new[] { F, Right }, Axis = new Vec3(0, 1, 0), Angle = 1.1, Kind = DamagePartKind.Panel, Open = 0.2, Detach = 0.55 });
                    return truck;
                }
                default:
                    return new List<DamagePart>();
            }
        }
    }
}
