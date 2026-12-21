using System.Collections.Generic;
using GameSystems.Traffic;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OpenCity.Session
{
    public sealed partial class PlaySession
    {
        /// <summary>Lane garages (BACKLOG 28, 69): the player's lock-ups and owned cars (<see cref="GarageHost"/>).</summary>
        public GarageHost Garages { get; private set; }

        /// <summary>The police cars he stole (they keep their light bar): a garage never takes one.</summary>
        public readonly HashSet<PlayerCar> StolenPolice = new HashSet<PlayerCar>();

        /// <summary>A traffic lane's middle within this of a car (m): left there, it is towed.</summary>
        const double LaneReach = 1.7;

        /// <summary>The garages on the session, before the saves (a save loaded at the start puts his cars back into them).</summary>
        void StartGarages()
        {
            Garages = GarageHost.Create(transform);
            Garages.Wallet = Wallet;
            Garages.Car = () => Car != null && Bike == null && CarEntry.State == CarEntry.Phase.Seated ? Car : null;
            Garages.OnFoot = OnFootInPlay;
            Garages.Player = () => Motor != null ? Motor.transform.position : Vector3.zero;
            Garages.Wanted = () => Crime != null && (Crime.Stars > 0 || Crime.Reporting);
            Garages.Police = car => StolenPolice.Contains(car);
            Garages.NotACar = car => Leg != null && Leg.Cars != null && Leg.Cars.MissionCar == car;
            Garages.Interrupted = () => Downed != null && Downed.Down || Vitals.Dead || Police != null && (Police.Busting || Police.Holding);
            Garages.OtherPrompt = () => Crime != null && Crime.Prompt.Length > 0 || Shops != null && Shops.PromptNow.Length > 0 || Dealer != null && Dealer.PromptNow.Length > 0;
            Garages.Paused = () => Paused || ScreenShut;
            Garages.Hold = Hold;
            Garages.Held = () => held;
            Garages.PutPlayer = (at, yaw) =>
            {
                if (CarEntry.State != CarEntry.Phase.OnFoot) CarEntry.Cancel();
                Motor.Teleport(at + Vector3.up * 0.02f, yaw);
                if (Feet != null) Feet.FlushStances();
                if (Follow != null) Follow.Snap();
            };
            Garages.Added = car =>
            {
                if (!Cars.Contains(car)) Cars.Add(car);
                Drivers?.Left.Remove(car); // his now: no tow truck comes for it
            };
            Garages.Removed = car =>
            {
                Cars.Remove(car);
                Drivers?.Left.Remove(car);
                StolenPolice.Remove(car);
            };
            Garages.Notice = (text, bad) => Saves?.Notice(text, bad);
            Garages.Autosave = (note, said) => Saves != null && Saves.Autosave(note, said);
            Garages.InLane = InTrafficLane;
            Garages.Counter = () => { var st = PoliceStation.Current; return new Vector2((float)st.X, (float)st.Z); };
            Garages.StationLot = () => StationLotOf(PoliceStation.Current); // lane car-dealer: a fetched car can wait on the station's lot
            Garages.Engine = (x, y, z) => City.Engine(x, y, z);
            Garages.Js = p => City.Js(p);
            Garages.Rooted = go =>
            {
                // a root of the city's scene, so the floating origin moves the walls and door with the street
                var scene = City.Origin != null ? City.Origin.gameObject.scene : default;
                if (scene.IsValid() && scene.isLoaded && scene.name != "DontDestroyOnLoad") SceneManager.MoveGameObjectToScene(go, scene);
            };
            Garages.Signs = Signs;
            Garages.Build();
            PaintStationLot();
            Missions.ModelHook += Garages.Fill;
        }

        /// <summary>Whether a JS point lies on a traffic lane (a car left there blocks it).</summary>
        bool InTrafficLane(double x, double z)
        {
            if (Roads == null) return false;
            foreach (var lane in Roads.Lanes)
                if (TrafficGraph.ProjectArc(lane, x, z).Distance < LaneReach) return true;
            return false;
        }
    }
}
