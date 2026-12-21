using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Session
{
    public sealed partial class PlaySession
    {
        /// <summary>Lane car-damage (BACKLOG 41): the cars' damage stages, fires and explosions (<see cref="CarWrecks"/>).</summary>
        public CarWrecks Wrecks { get; private set; }
        /// <summary>The fire truck that comes to burning cars (BACKLOG 106).</summary>
        public FireResponse Fire { get; private set; }

        /// <summary>The burning cars: rounds from <see cref="OnFired"/>, the traffic and the parked cars, the player's body and vitals; the
        /// police's shot-up cars smoke by their damage stage from here, and the police's rounds damage cars too; a fire scares the
        /// street, an explosion more so (and is the player's crime when they set it off).</summary>
        void StartWrecks()
        {
            Wrecks = new GameObject("Car wrecks").AddComponent<CarWrecks>();
            Wrecks.Runner = Runner;
            Wrecks.Street = Jack != null ? Jack.Street : null;
            Wrecks.Player = Motor.transform;
            Wrecks.Vitals = Vitals;
            Wrecks.Entry = CarEntry;
            Wrecks.View = City.Cam;
            Wrecks.Eject = EjectFromWreck;
            Wrecks.Made = car => Cars.Add(car);
            Wrecks.Despawned = car => Cars.Remove(car);
            Fire = Wrecks.gameObject.AddComponent<FireResponse>();
            Fire.Runner = Runner;
            Fire.Wrecks = Wrecks;
            Fire.Player = Motor.transform;
            Fire.View = City.Cam;
            Wrecks.Awaited = Fire.Tends;
            Wrecks.Ignited = (at, byPlayer) =>
            {
                Fire.Call(at);
                if (Drivers != null) Drivers.Gunfire(at);
                if (Crowd != null) Crowd.Alarm(at, FireAlarmRadius);
            };
            Wrecks.Exploded = (at, byPlayer) =>
            {
                Fire.Call(at);
                if (Crowd != null) Crowd.Alarm(at, BlastAlarmRadius);
                if (Drivers != null) Drivers.Gunfire(at);
                if (Runner != null) Runner.Alarm(at, BlastAlarmRadius);
                if (byPlayer && Crime != null) Crime.Gunfire(at, BlastAlarmRadius);
            };
            if (Police != null)
            {
                Police.SmokeByDamage = true;
                // the police's rounds damage cars as the player's do: the car he drives smokes, burns and blows up under their fire
                Police.CarRound = (car, at, damage) => car != null ? Wrecks.HitCar(car, at, damage, false) : Wrecks.Hit(at, damage, false);
            }
        }

        /// <summary>How far a car fire and an explosion scare people and drivers (m).</summary>
        public const float FireAlarmRadius = 25f, BlastAlarmRadius = 90f;

        /// <summary>The player's car blew up with them in it: out, standing by the driver's side (the blast then hurts them there).</summary>
        void EjectFromWreck(PlayerCar car)
        {
            CarEntry.Cancel();
            Vector3 side = car.Model.position - car.Model.right * (car.Data.DimensionsM.x * 0.5f + 1.1f);
            if (Physics.Raycast(side + Vector3.up * 2.5f, Vector3.down, out RaycastHit hit, 6f, Physics.DefaultRaycastLayers & ~OpenCity.Tiers.PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore))
                side.y = hit.point.y;
            Motor.Teleport(side, car.Model.eulerAngles.y);
        }
    }
}
