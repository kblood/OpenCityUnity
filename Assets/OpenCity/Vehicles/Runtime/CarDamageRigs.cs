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

        /// <summary>The rig of <paramref name="carId"/>, or an empty one for a car the browser has none for.</summary>
        public static List<DamagePart> For(string carId)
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
                default:
                    return new List<DamagePart>();
            }
        }
    }
}
