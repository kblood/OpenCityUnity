using System;

namespace OpenCity.Traffic
{
    /// <summary>
    /// The traffic car's look as the browser's catalogue picks it (src/game/vehicles/catalog.js): the model by a hash of the serial in the
    /// district's mix (the slice has the Mote hatch, Vireo coupe and Halden SUV, so the others' shares are dropped), the paint as
    /// PAINT[floor(paint x 8)]. The paint and the brake lamps travel to the shader as the Renderer Shader User Value (OCCar in OpenCityLook.hlsl).
    /// </summary>
    public static class CarCatalog
    {
        public static readonly string[] Models = { "mote_hatch", "vireo_coupe", "halden_suv" };
        // downtown mix of the three slice models: mote 38, vireo 26, halden 18
        static readonly double[] Weights = { 38, 26, 18 };
        public const int Paints = 8;

        /// <summary>The model of traffic car "traffic-N" (catalog.js trafficModel: roll = imul(N, 0x9e3779b1) / 2^32 through the weighted list).</summary>
        public static int ModelOf(string carId)
        {
            long serial = 0;
            if (carId != null && carId.StartsWith("traffic-", StringComparison.Ordinal)) long.TryParse(carId.Substring(8), out serial);
            uint roll = unchecked((uint)serial * 0x9e3779b1u);
            double r = roll / 4294967296.0 * (Weights[0] + Weights[1] + Weights[2]);
            for (int i = 0; i < Weights.Length; i++)
            {
                if (r < Weights[i]) return i;
                r -= Weights[i];
            }
            return Weights.Length - 1;
        }

        /// <summary>The police car (BACKLOG 19): the Halden SUV in the fictional city police's navy (the browser's #27364f; catalogue paint 2 at
        /// shade 0 is #2b4360) with a light bar. Traffic cars of role "patrol" (on patrol) or "police" (responding) wear it.</summary>
        public const int PoliceModel = 2, PolicePaint = 2;
        /// <summary>User value bit 8: the light bar flashes (OCCar's police lenses).</summary>
        public const uint LightsBit = 256u;

        public static bool IsPolice(string role) => role == "patrol" || role == "police" || role == "roadblock";
        /// <summary>A police car with its bar flashing: one responding, or one parked across the road in a roadblock (lane police-escalation).</summary>
        public static bool Flashing(string role) => role == "police" || role == "roadblock";

        /// <summary>The model of a traffic car of <paramref name="role"/>: the police car for the police, else by its serial.</summary>
        public static int ModelOf(string carId, string role) => IsPolice(role) ? PoliceModel : ModelOf(carId);

        /// <summary>The paint of a traffic car of <paramref name="role"/>.</summary>
        public static int PaintOf(double paint, string role) => IsPolice(role) ? PolicePaint : PaintOf(paint);

        /// <summary>The catalogue's paints as hex (OC_CAR_PAINT in OpenCityCar.hlsl), for a car that leaves the traffic.</summary>
        public static readonly string[] PaintHex = { "#396c6b", "#a1493d", "#2d4664", "#b08b45", "#d2cec0", "#405643", "#514858", "#353a40" };

        public static int PaintOf(double paint) => Math.Min(Paints - 1, Math.Max(0, (int)Math.Floor(paint * Paints)));

        /// <summary>A car's user value: paint (bits 0-2), shade 0..15 (bits 3-6), brake lamps lit (bit 7).</summary>
        public static uint Pack(int paint, int shade, bool braking) => (uint)(paint & 7) | (uint)((shade & 15) << 3) | (braking ? 128u : 0u);

        /// <summary>Bit 9 of a car's user value: its lamps stay dark after nightfall (a parked car, lane parked-cars).</summary>
        public const uint LampsOff = 512u;

        /// <summary>A shade that varies per car but is the same every run: the serial's hash.</summary>
        public static int ShadeOf(string carId)
        {
            uint h = 2166136261u;
            if (carId != null) foreach (char c in carId) h = unchecked((h ^ c) * 16777619u);
            return (int)(h >> 28);
        }

        /// <summary>A signal face's user value: bit 0 red, 1 amber, 2 green, 3 left arrow lit (the browser's left colour, #c6e949).</summary>
        public static uint PackLamp(GameSystems.Traffic.SignalLamp lamp)
        {
            switch (lamp)
            {
                case GameSystems.Traffic.SignalLamp.Green: return 4u;
                case GameSystems.Traffic.SignalLamp.Left: return 8u;
                case GameSystems.Traffic.SignalLamp.Amber: return 2u;
                default: return 1u;
            }
        }

        /// <summary>A pedestrian head's user value: bit 4 the red standing figure lit, bit 5 the green walking figure lit, bit 6 it flashes (the clearance).</summary>
        public static uint PackWalk(GameSystems.Traffic.WalkLamp lamp)
        {
            switch (lamp)
            {
                case GameSystems.Traffic.WalkLamp.Walk: return 32u;
                case GameSystems.Traffic.WalkLamp.Clear: return 32u | 64u;
                default: return 16u;
            }
        }
    }
}
