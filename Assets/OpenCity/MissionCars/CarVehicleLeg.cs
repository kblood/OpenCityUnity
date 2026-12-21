using System;
using GameSystems.Missions;
using GameSystems.Vehicles;
using OpenCity.Hud;
using OpenCity.City;
using OpenCity.Missions;
using OpenCity.Tiers;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.MissionCars
{
    /// <summary>
    /// The missions' drive leg (lane U5e) on the player's cars: the car the player is in is <see cref="CarEntry"/>'s, so any
    /// enterable car counts as driving, and a mission with a car of its own gets it parked at its anchor (a
    /// <see cref="PlayerCar"/> of the export's model, registered for entry; a locked one is broken into). A mission is refused
    /// when its car's model is not in the build or is held back (<see cref="HeldBack"/>); the people a mission needs are the
    /// <see cref="IMissionCast"/>'s refusal.
    /// </summary>
    public sealed class CarVehicleLeg : IMissionVehicleLeg
    {
        /// <summary>The mission car's id for the runner (the export's target name); another car goes by its model id.</summary>
        public const string MissionCarId = "vehicle";
        public const string NoModel = "its car is not in this build", NoPeople = NoCast.NoPeople;

        /// <summary>How long a refusal stays up (browser main.js vehicleMessage).</summary>
        public const float MessageSeconds = 3.8f;

        readonly CarEntry entry;
        readonly FloatingOrigin origin;
        PlayerCar car;
        bool hadCar;

        public CarVehicleLeg(CarEntry entry, FloatingOrigin origin)
        {
            this.entry = entry != null ? entry : throw new ArgumentNullException(nameof(entry));
            this.origin = origin;
        }

        /// <summary>The mission's own car, or null.</summary>
        public PlayerCar MissionCar => car;
        /// <summary>The car the player sits in at the wheel, or null (walking to it, getting in or out does not count).</summary>
        public PlayerCar Driven => entry != null && entry.State == CarEntry.Phase.Seated ? entry.Car : null;

        /// <summary>
        /// Drivable models whose missions stay refused (as <see cref="NoModel"/>) until their own work lands. The Tolvan box truck
        /// is in <see cref="CarCatalog.Slice"/> since BACKLOG 24, but Night Manifest (missions.json, the only mission with it) needs
        /// BACKLOG 25 first: the locked truck broken into (CarBreakIn, lane mission-objectives), its cab-climb entry takes (lane
        /// car-models) and its spawn at the mission's anchor, checked together in play. Take the id out here when 25 lands.
        /// </summary>
        public static readonly string[] HeldBack = { "tolvan_box" };

        /// <summary>Why this build cannot play <paramref name="mission"/>'s car leg: its car's model is not in it, or is held back
        /// (night-manifest's tolvan_box), or null.</summary>
        public static string RefusalFor(MissionDefinition mission) =>
            mission.Vehicle != null && (Array.IndexOf(CarCatalog.Slice, mission.Vehicle.Model) < 0 || Array.IndexOf(HeldBack, mission.Vehicle.Model) >= 0) ? NoModel : null;

        public string Refusal(MissionDefinition mission) => RefusalFor(mission);

        public void BeginMission(MissionDefinition mission, JsPoint at)
        {
            EndMission();
            if (mission.Vehicle == null) return;
            // parked, engine off, at the browser's spawn yaw of pi (nose to JS -Z)
            Vector3 p = origin != null ? origin.ToEngine(-at.X, at.Y, at.Z) : new Vector3((float)-at.X, (float)at.Y, (float)at.Z);
            if (Physics.Raycast(p + Vector3.up * 30f, Vector3.down, out RaycastHit hit, 80f, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore))
                p.y = hit.point.y;
            p = FreeSpot(p, Vector3.back, mission.Vehicle.Model);
            car = PlayerCar.Spawn(mission.Vehicle.Model, p + Vector3.up * 0.1f, Quaternion.Euler(0f, 180f, 0f));
            hadCar = true;
            Park(car);
            // the export's locked car (glass-invoice's coupe, night-manifest's van): CarBreakIn's, through its window, as the browser's
            car.Locked = mission.Vehicle.Locked;
            CarEntry.Register(car);
        }

        /// <summary>How far (m) a model's half width or length may stand past the car's box before <see cref="FreeSpot"/> takes its own.</summary>
        public const float FitSlackM = 0.1f;

        /// <summary>
        /// <paramref name="at"/>, or the nearest spot along <paramref name="way"/> (either side, at most 24 m) where no other vehicle
        /// stands: a mission's car must not appear inside one the player left there. The car faces <paramref name="way"/>. The box
        /// is a car's (half 1.1 x 0.6 x 2.6 m, 0.3-1.5 m up, round the origin); a <paramref name="model"/> more than
        /// <see cref="FitSlackM"/> wider or longer than that (the 5.4 m Linden, the 7.6 m Tolvan) takes its own outer width and length
        /// (car data dimensionsM) round its chassis box's middle (vehicle.json dynamics.chassisOffsetM z: the Tolvan's is 0.31 m back).
        /// The Mote, Vireo and Halden fit (the Halden is 6 cm wider at its mirrors): their box is the car's, as before BACKLOG 24.
        /// </summary>
        public static Vector3 FreeSpot(Vector3 at, Vector3 way, string model = null)
        {
            Vector3 half = new Vector3(1.1f, 0.6f, 2.6f), middle = Vector3.zero;
            if (model != null)
            {
                try
                {
                    var data = CarCatalog.Load(model);
                    Vector3 dims = data.DimensionsM; // width, height, length
                    if (dims.x * 0.5f > half.x + FitSlackM || dims.z * 0.5f > half.z + FitSlackM)
                    {
                        half = Vector3.Max(half, new Vector3(dims.x * 0.5f, half.y, dims.z * 0.5f));
                        if (data.Tuning != null) middle.z = (float)data.Tuning.ChassisOffsetM.Z; // z is the same in the JS and Unity frames
                    }
                }
                catch (ArgumentException) { } // no car data in this build: the car's box
            }
            Quaternion turn = Quaternion.LookRotation(way, Vector3.up);
            for (int i = 0; i <= 24; i++)
            {
                Vector3 p = at + way * ((i + 1) / 2 * 2f * (i % 2 == 0 ? -1f : 1f));
                if (!Physics.CheckBox(p + Vector3.up * 0.9f + turn * middle, half, turn, PhysicsLayers.VehicleMask | 1 << 2, QueryTriggerInteraction.Ignore)) return p;
            }
            return at;
        }

        /// <summary>A car standing for the player: braked, engine and lights off, no input until somebody sits in it.</summary>
        public static void Park(PlayerCar car)
        {
            car.AcceptInput = false;
            car.Parked = true;
            car.Running = false;
            car.Lights = false;
        }

        /// <summary>The mission is over: its car goes, unless the player is still in it (then it is an ordinary car from here on).</summary>
        public void EndMission()
        {
            if (car != null && entry != null && entry.Car != car)
            {
                CarEntry.Unregister(car);
                UnityEngine.Object.Destroy(car.gameObject);
            }
            car = null;
            hadCar = false;
        }

        JsPoint Js(Vector3 engine)
        {
            if (origin == null) return new JsPoint(-engine.x, engine.y, engine.z);
            origin.ToWorld(engine, out double x, out double y, out double z);
            return new JsPoint(-x, y, z);
        }

        public WorldTarget Target() => car == null ? null : new WorldTarget { Id = MissionCarId, Position = Js(car.Model.position).ToWorldPoint() };

        public WorldDriving Driving()
        {
            var d = Driven;
            return d == null ? null : new WorldDriving { Id = d == car ? MissionCarId : d.Data.Id, Speed = d.Rig.SignedSpeed };
        }

        public VehicleFacts Facts()
        {
            if (!hadCar) return null;
            if (car == null) return new VehicleFacts { Destroyed = true, Health = 0 };
            double health = car.Rig.Damage.Health;
            return new VehicleFacts { Destroyed = health <= 0, Health = health };
        }

        public VehicleHud Hud()
        {
            var d = Driven;
            var hud = new VehicleHud();
            if (entry == null) return hud;
            hud.Prompt = !string.IsNullOrEmpty(entry.Message) && Time.time - entry.MessageAt < MessageSeconds ? entry.Message : entry.Prompt;
            if (d == null) return hud;
            int gear = d.Controls.Gear;
            hud.Gear = gear < 0 ? "R" : gear == 0 ? "N" : gear.ToString(System.Globalization.CultureInfo.InvariantCulture); // browser main.js
            hud.Heading = Mathf.Atan2(-d.Model.forward.x, d.Model.forward.z);
            if (d.Rig != null) Status(d, ref hud);
            return hud;
        }

        EngineStage stage;
        PlayerCar staged;

        /// <summary>The car's damage for the HUD: body health, the engine's smoke stage (the kit's hysteresis kept per car) or OFF, the tyres.</summary>
        void Status(PlayerCar d, ref VehicleHud hud)
        {
            var damage = d.Rig.Damage;
            if (staged != d) { staged = d; stage = EngineStage.Clean; }
            // the car's own stages when it has them (lane car-damage: a dead engine is FAILING, then fire and the wreck)
            stage = d.Burn != null ? d.Burn.Stage : VehicleDamage.Stage(damage.Engine, damage.Health <= 0, stage);
            hud.Car = true;
            hud.Health = (float)damage.Health;
            (hud.Engine, hud.EngineLevel) = EngineLine(stage, d.Running);
            hud.Tyres = PackTyres(d.Rig.Chassis?.Tires);
        }

        /// <summary>The engine's HUD line for a smoke stage: OK, SMOKING, FAILING, ON FIRE, DEAD; OFF when it is not running.</summary>
        public static (string text, int level) EngineLine(EngineStage stage, bool running)
        {
            switch (stage)
            {
                case EngineStage.Wreck: return ("DEAD", 2);
                case EngineStage.Fire: return ("ON FIRE", 2);
                case EngineStage.Dark: return ("FAILING", 2);
                case EngineStage.Light: return (running ? "SMOKING" : "OFF", 1);
                default: return (running ? "OK" : "OFF", running ? 0 : 1);
            }
        }

        /// <summary>The tyres in <see cref="HudModel.Tyres"/>' packing: intact 0, punctured 1, flat or on the rim 2, detached 3.</summary>
        public static int PackTyres(TireState[] tires)
        {
            if (tires == null) return 0;
            int packed = 0;
            for (int i = 0; i < 4 && i < tires.Length; i++)
            {
                var c = tires[i]?.Condition ?? TireCondition.Intact;
                int v = c == TireCondition.Intact ? 0 : c == TireCondition.Punctured ? 1 : c == TireCondition.Detached ? 3 : 2;
                packed |= v << (i * 2);
            }
            return packed;
        }
    }
}
