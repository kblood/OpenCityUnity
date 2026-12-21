using System;
using GameSystems.Traffic;

namespace OpenCity.Traffic
{
    /// <summary>
    /// The traffic car's look as the browser's catalogue picks it (src/game/vehicles/catalog.js): the model by a hash of the serial in the
    /// district's mix (BACKLOG 24: all six of the browser's cars), the paint as PAINT[floor(paint x 8)]. The paint and the brake lamps
    /// travel to the shader as the Renderer Shader User Value (OCCar in OpenCityLook.hlsl).
    /// </summary>
    public static class CarCatalog
    {
        /// <summary>The traffic's cars, by index (the old three keep theirs): tools/traffic/car-parts.json builds their meshes.</summary>
        public static readonly string[] Models = { "mote_hatch", "vireo_coupe", "halden_suv", "linden_saloon", "skarv_gt", "tolvan_box" };
        public const int Mote = 0, Vireo = 1, Halden = 2, Linden = 3, Skarv = 4, Tolvan = 5;
        public const int Paints = 8;

        // catalog.js TRAFFIC and DISTRICT_TRAFFIC, (model, weight) in the browser's order (the roll walks them in that order). The keys
        // are the browser's: a lane of another district (the real city's midrise, corridor, suburb, arterial) takes the city-wide mix,
        // as it does in the browser.
        static readonly int[,] Traffic = { { Mote, 46 }, { Vireo, 27 }, { Halden, 16 }, { Tolvan, 6 }, { Linden, 5 }, { Skarv, 3 } };
        static readonly (string district, int[,] mix)[] DistrictTraffic =
        {
            ("downtown", new[,] { { Mote, 38 }, { Vireo, 26 }, { Halden, 18 }, { Tolvan, 6 }, { Linden, 12 }, { Skarv, 6 } }),
            ("suburbs", new[,] { { Mote, 52 }, { Vireo, 20 }, { Halden, 24 }, { Tolvan, 4 }, { Linden, 4 }, { Skarv, 2 } }),
            ("docks", new[,] { { Tolvan, 56 }, { Halden, 22 }, { Mote, 14 }, { Vireo, 8 }, { Linden, 2 } }),
            ("industrial", new[,] { { Tolvan, 38 }, { Halden, 27 }, { Mote, 22 }, { Vireo, 13 } }),
            ("park", new[,] { { Mote, 48 }, { Vireo, 30 }, { Halden, 12 }, { Linden, 10 }, { Skarv, 3 } }),
            ("highway", new[,] { { Vireo, 30 }, { Halden, 21 }, { Tolvan, 23 }, { Mote, 26 }, { Linden, 6 }, { Skarv, 5 } }),
        };

        /// <summary>The traffic mix of <paramref name="district"/> (catalog.js DISTRICT_TRAFFIC[district] ?? TRAFFIC).</summary>
        static int[,] TrafficMix(string district)
        {
            foreach (var (d, mix) in DistrictTraffic) if (d == district) return mix;
            return Traffic;
        }

        /// <summary>catalog.js chooseModel: the roll (0..1) through a weighted list, in its order.</summary>
        static int Choose(int[,] mix, double roll)
        {
            int n = mix.GetLength(0);
            double total = 0;
            for (int i = 0; i < n; i++) total += mix[i, 1];
            double remaining = roll * total;
            for (int i = 0; i < n; i++)
            {
                remaining -= mix[i, 1];
                if (remaining < 0) return mix[i, 0];
            }
            return mix[n - 1, 0];
        }

        /// <summary>The model of civilian traffic car "traffic-N" on a lane of <paramref name="district"/> (catalog.js trafficModel:
        /// roll = imul(N, 0x9e3779b1) / 2^32 through the district's mix).</summary>
        public static int CivilianModel(string carId, string district)
        {
            long serial = 0;
            if (carId != null && carId.StartsWith("traffic-", StringComparison.Ordinal)) long.TryParse(carId.Substring(8), out serial);
            // a mission car "mission-rival-N" / "mission-lead-N" (MissionRival) picks its model through a serial with the same hash
            else if (carId != null && carId.StartsWith("mission-", StringComparison.Ordinal)) long.TryParse(carId.Substring(carId.LastIndexOf('-') + 1), out serial);
            uint roll = unchecked((uint)serial * 0x9e3779b1u);
            return Choose(TrafficMix(district), roll / 4294967296.0);
        }

        /// <summary>The model of traffic car "traffic-N" in the city-wide mix (catalog.js TRAFFIC).</summary>
        public static int ModelOf(string carId) => CivilianModel(carId, null);

        /// <summary>The index of model id <paramref name="modelId"/> in <see cref="Models"/>, -1 for none.</summary>
        public static int IndexOf(string modelId) => modelId == null ? -1 : Array.IndexOf(Models, modelId);

        /// <summary>
        /// The model a traffic car is drawn as (catalog.js trafficModel): the model it was spawned as (car.ModelId: a police unit, the
        /// roadblock's truck, a parked car that pulled out), else the police car for the police, else the roll in its lane's
        /// district's mix. As the browser does, the pick is kept in car.ModelId, so the car keeps its model on other districts' lanes.
        /// </summary>
        public static int ModelOf(TrafficCar car)
        {
            if (car == null) return Mote;
            int model = IndexOf(car.ModelId);
            if (model >= 0) return model;
            model = IsPolice(car.Role) ? PoliceModel : IsFire(car.Role) ? FireModel : CivilianModel(car.Id, car.District);
            // a model the traffic has no mesh for keeps its id (drawn as the roll), as the browser keeps any modelId it was given
            if (car.ModelId == null) car.ModelId = Models[model];
            return model;
        }

        /// <summary>
        /// The browser's driving per model (catalog.js TRAFFIC_PROFILES over model.js DEFAULT_TRAFFIC_PROFILE): the saloon drives
        /// heavy and smooth, the sports car close and quick, the truck long, slow and wide in the turns. Null: the default (the old three).
        /// </summary>
        public static TrafficProfile ProfileOf(int model)
        {
            switch (model)
            {
                case Linden: return new TrafficProfile { Length = 5.43, Wheelbase = 3.2, MaxSteer = 0.52, Lookahead = 3.1, Politeness = 0.5, PaceScale = 0.96,
                    Idm = new IdmTuning(1.35, 2.2, 1.5, 2.7, 4) };
                case Skarv: return new TrafficProfile { Wheelbase = 2.68, MaxSteer = 0.46, Politeness = 0.18, PaceScale = 1.1,
                    Idm = new IdmTuning(0.95, 1.7, 2.9, 3.8, 4) };
                case Tolvan: return new TrafficProfile { Length = 7.75, Wheelbase = 4.2, MaxSteer = 0.66, Lookahead = 4.6, Politeness = 0.6, PaceScale = 0.9,
                    Idm = new IdmTuning(1.6, 2.6, 1.05, 2.4, 4) };
                default: return null;
            }
        }

        /// <summary>
        /// Each model's solid box near the player (TrafficRunner's proxy collider), { width, height, length, centre z } in m, standing on
        /// the ground: the old three keep the browser's one car box (1.9 x 1.45 x 4.5); the new ones are their GameSystems body bounds
        /// without the mirrors (export/vehicles/&lt;model&gt;.glb at the commit tools/traffic/cars.lock.json names).
        /// </summary>
        public static readonly float[][] ProxyBoxes =
        {
            new[] { 1.9f, 1.45f, 4.5f, 0f }, // mote_hatch
            new[] { 1.9f, 1.45f, 4.5f, 0f }, // vireo_coupe
            new[] { 1.9f, 1.45f, 4.5f, 0f }, // halden_suv
            new[] { 1.99f, 1.49f, 5.43f, -0.09f }, // linden_saloon: z -2.81..2.62
            new[] { 2.08f, 1.19f, 4.43f, -0.01f }, // skarv_gt
            new[] { 2.47f, 3.40f, 7.62f, -0.30f }, // tolvan_box: the box truck, z -4.11..3.51, 3.4 m tall
        };

        /// <summary>
        /// How far <paramref name="model"/>'s box (<see cref="ProxyBoxes"/>) reaches along its lane from the car's pose, on along the lane
        /// (<paramref name="ahead"/>) and back (<paramref name="behind"/>), when it stands <paramref name="yawOffset"/> off the lane's
        /// heading (m): a roadblock's truck turned across the road is kept off the junction with it.
        /// </summary>
        public static void LaneReach(int model, double yawOffset, out double ahead, out double behind)
        {
            var b = ProxyBoxes[model];
            double c = Math.Cos(yawOffset), half = Math.Abs(c) * b[2] / 2 + Math.Abs(Math.Sin(yawOffset)) * b[0] / 2;
            ahead = half + c * b[3];
            behind = half - c * b[3];
        }

        /// <summary>
        /// Where a police light bar sits on <paramref name="model"/> (car file frame: the roof's height and z), when the roof's top is
        /// not the place: the Tolvan's box (3.40 m) stands behind the cab, so its bar goes on the cab's flat roof (3.33 m at z 1.6..2.0).
        /// </summary>
        public static bool BarSeat(int model, out float roof, out float z)
        {
            if (model == Tolvan) { roof = 3.33f; z = 1.8f; return true; }
            roof = z = 0f;
            return false;
        }

        // ---- parked cars (lane parked-cars) -------------------------------------------------------------------------------------

        // catalog.js PARKING_WEIGHTS and DISTRICT_PARKING.downtown without the truck (vehicles/index.js parkingPick filters out
        // tolvan_box): 98 and 99 in all.
        static readonly int[,] Parking = { { Mote, 46 }, { Vireo, 23 }, { Halden, 20 }, { Linden, 8 }, { Skarv, 1 } };
        static readonly int[,] DowntownParking = { { Mote, 38 }, { Vireo, 24 }, { Halden, 19 }, { Linden, 10 }, { Skarv, 8 } };

        /// <summary>
        /// The parking kit draws a slot's model uniformly from 0..n-1 (one draw, ParkingFill.OccupantOf); the host passes this many
        /// buckets and maps the drawn one through the slot district's table (<see cref="ParkedModel"/>). 9702 = 98 x 99, so both tables
        /// map exactly.
        /// </summary>
        public const int ParkingBuckets = 98 * 99;

        /// <summary>The model a parked car of bucket <paramref name="bucket"/> (0..<see cref="ParkingBuckets"/>-1) is in a slot of
        /// <paramref name="district"/> (catalog.js parkingWeights: downtown's table, else the city-wide one; never the truck).</summary>
        public static int ParkedModel(string district, int bucket)
        {
            var table = district == "downtown" ? DowntownParking : Parking;
            int n = table.GetLength(0), total = 0;
            for (int i = 0; i < n; i++) total += table[i, 1];
            int b = Math.Min(Math.Max(bucket, 0), ParkingBuckets - 1);
            int scaled = b / (ParkingBuckets / total); // the bucket in the table's own units: exact, total divides ParkingBuckets
            for (int i = 0; i < n; i++)
            {
                if (scaled < table[i, 1]) return table[i, 0];
                scaled -= table[i, 1];
            }
            return table[n - 1, 0];
        }

        /// <summary>The police car (BACKLOG 19): the Halden SUV in the fictional city police's navy (the browser's #27364f; catalogue paint 2 at
        /// shade 0 is #2b4360) with a light bar. Traffic cars of role "patrol" (on patrol) or "police" (responding) wear it.</summary>
        public const int PoliceModel = 2, PolicePaint = 2;
        /// <summary>User value bit 8: the light bar flashes (OCCar's police lenses).</summary>
        public const uint LightsBit = 256u;

        public static bool IsPolice(string role) => role == "patrol" || role == "police" || role == "roadblock";
        /// <summary>A police car with its bar flashing: one responding, or one parked across the road in a roadblock (lane police-escalation).</summary>
        public static bool Flashing(string role) => role == "police" || role == "roadblock" || role == FireRole;

        /// <summary>The fire truck (BACKLOG 106): the Tolvan in fire red with an equipment kit (TrafficMeshes.FireKit). Traffic cars of role
        /// "fire" (going to a fire or standing at one, its bar flashing) and "fire-home" (driving off, its bar dark) wear it.</summary>
        public const string FireRole = "fire", FireHomeRole = "fire-home";
        public const int FireModel = Tolvan;
        /// <summary>User value bit 12: the paint is fire red, whatever the paint bits say (OCCar).</summary>
        public const uint FireRed = 4096u;
        /// <summary>The fire red as hex (OC_FIRE_RED in OpenCityCar.hlsl), for a truck that leaves the traffic.</summary>
        public const string FireHex = "#b01c1e";
        public static bool IsFire(string role) => role == FireRole || role == FireHomeRole;

        /// <summary>The paint of a traffic car as hex, for a car that leaves the traffic.</summary>
        public static string HexOf(double paint, string role) => IsFire(role) ? FireHex : PaintHex[PaintOf(paint, role)];

        /// <summary>The model of a traffic car of <paramref name="role"/>: the police car for the police, else by its serial in the
        /// city-wide mix. A car at hand: <see cref="ModelOf(TrafficCar)"/> (its spawned model and its district).</summary>
        public static int ModelOf(string carId, string role) => IsPolice(role) ? PoliceModel : IsFire(role) ? FireModel : ModelOf(carId);

        /// <summary>The paint of a traffic car of <paramref name="role"/>.</summary>
        public static int PaintOf(double paint, string role) => IsPolice(role) ? PolicePaint : PaintOf(paint);

        /// <summary>The catalogue's paints as hex (OC_CAR_PAINT in OpenCityCar.hlsl), for a car that leaves the traffic.</summary>
        public static readonly string[] PaintHex = { "#396c6b", "#a1493d", "#2d4664", "#b08b45", "#d2cec0", "#405643", "#514858", "#353a40" };

        public static int PaintOf(double paint) => Math.Min(Paints - 1, Math.Max(0, (int)Math.Floor(paint * Paints)));

        /// <summary>A car's user value: paint (bits 0-2), shade 0..15 (bits 3-6), brake lamps lit (bit 7).</summary>
        public static uint Pack(int paint, int shade, bool braking) => (uint)(paint & 7) | (uint)((shade & 15) << 3) | (braking ? 128u : 0u);

        /// <summary>Bit 9 of a car's user value: its lamps stay dark after nightfall (a parked car, lane parked-cars).</summary>
        public const uint LampsOff = 512u;

        /// <summary>
        /// BACKLOG 82: bits 10 and 11 of a car's user value: the indicators on its left / right blink (both: the hazard lights). OCCar
        /// blinks them at 90 a minute, each car a little out of step with the next by its shade (OpenCityCar.hlsl).
        /// </summary>
        public const uint IndicatorLeft = 1024u, IndicatorRight = 2048u;

        /// <summary>
        /// Where in its blink a car's indicators are, 0..1, lit below 0.5: OpenCityCar.hlsl's frac(_Time.y * 1.5 + shade / 16), where
        /// _Time.y is Unity's Time.time under URP and <paramref name="shade"/> the car's shade bits (0 for the police).
        /// </summary>
        public static double BlinkPhase(double time, int shade)
        {
            double t = time * 1.5 + shade * 0.0625;
            return t - Math.Floor(t);
        }

        public static uint PackSignal(GameSystems.Traffic.TurnSignal signal) => signal switch
        {
            GameSystems.Traffic.TurnSignal.Left => IndicatorLeft,
            GameSystems.Traffic.TurnSignal.Right => IndicatorRight,
            GameSystems.Traffic.TurnSignal.Hazard => IndicatorLeft | IndicatorRight,
            _ => 0u,
        };

        /// <summary>
        /// Where each model's indicator lenses are, in the car file's frame (OpenCity's: +z forward, and x mirrored against Unity's, so
        /// the car's left is +x here): the GameSystems model's Lamp_Indicator_FL / RL node bounds (export/vehicles/&lt;model&gt;.glb, the
        /// commit tools/traffic/cars.lock.json names), mirrored for the other side. Per model: front then rear, each
        /// { |x| from, |x| to, y from, y to, z from, z to } (m). The traffic meshes fold the indicators into the head and tail lamp lenses
        /// (tools/traffic/car-parts.json), so <see cref="IsIndicator"/> finds them again by place.
        /// </summary>
        public static readonly float[][] IndicatorBoxes =
        {
            new[] { 0.599f, 0.773f, 0.658f, 0.688f, 1.964f, 2.021f, 0.642f, 0.843f, 0.995f, 1.036f, -1.799f, -1.683f }, // mote_hatch
            new[] { 0.735f, 0.870f, 0.599f, 0.622f, 2.133f, 2.288f, 0.735f, 0.884f, 0.797f, 0.810f, -2.146f, -1.928f }, // vireo_coupe
            // halden_suv (lane smash-props): the GameSystems nodes are a 1 cm sliver along the bottom of each lens, too thin to read
            // at play distance, so the indicator is the outer end of the head lamp strip at its full height (about 14 x 10 cm) and
            // the lower half of the wrap-round tail lamp (about 20 x 8 cm); the fog lamps below (y 0.52-0.58) stay out.
            new[] { 0.800f, 0.940f, 0.870f, 0.975f, 2.050f, 2.300f, 0.720f, 0.940f, 0.900f, 0.975f, -2.350f, -2.150f },
            new[] { 0.848f, 0.922f, 0.741f, 0.790f, 2.233f, 2.418f, 0.802f, 0.904f, 0.881f, 0.893f, -2.632f, -2.431f }, // linden_saloon
            new[] { 0.720f, 0.844f, 0.558f, 0.578f, 1.699f, 1.777f, 0.767f, 0.839f, 0.859f, 0.871f, -2.092f, -2.029f }, // skarv_gt
            // tolvan_box: the front is the amber strip inside each head lamp (y 1.25..1.28, 4 mm behind its clear lens), not the node's
            // bounds (Lamp_Indicator_FL also holds the cab-side repeater at |x| 1.15, which stays trim). The shell draws the lens opaque,
            // so the strip is hidden behind it: on purpose the margin takes in the lens's lower rim in front of it (y 1.22..1.25, z
            // 3.318..3.326), and that is what blinks, blended into the head lamp's white above it (near 38 of 44 marked vertices, far 3 of 4)
            new[] { 0.820f, 1.030f, 1.247f, 1.277f, 3.302f, 3.314f, 0.982f, 1.128f, 0.792f, 0.958f, -4.077f, -4.057f },
        };

        /// <summary>How far round an indicator's box a lens vertex still counts as the indicator (m): the near and the far mesh.</summary>
        public const float IndicatorMarginNear = 0.03f, IndicatorMarginFar = 0.08f;

        /// <summary>
        /// Is a vertex of <paramref name="part"/> (3 head lamp, 4 tail lamp) at (x, y, z), in the car file's frame, on one of
        /// <paramref name="model"/>'s indicator lenses?
        /// </summary>
        public static bool IsIndicator(int model, int part, float x, float y, float z, float margin)
        {
            if ((part != 3 && part != 4) || model < 0 || model >= IndicatorBoxes.Length) return false;
            var b = IndicatorBoxes[model];
            int o = part == 3 ? 0 : 6;
            float ax = Math.Abs(x);
            return ax >= b[o] - margin && ax <= b[o + 1] + margin && y >= b[o + 2] - margin && y <= b[o + 3] + margin
                && z >= b[o + 4] - margin && z <= b[o + 5] + margin;
        }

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
