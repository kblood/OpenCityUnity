using System;
using GameSystems.Saves;
using OpenCity.Look;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OpenCity.Session
{
    public sealed partial class PlaySession
    {
        /// <summary>Lane car-dealer (BACKLOG 69): Wren Flat Motors, the used-car lot by the start (<see cref="CarDealerHost"/>).</summary>
        public CarDealerHost Dealer { get; private set; }

        /// <summary>The used-car lot on the session: his cars (the garages'), the police, the wallet; after the garages and the shops.</summary>
        void StartDealer()
        {
            Dealer = CarDealerHost.Create(transform);
            Dealer.Wallet = Wallet;
            Dealer.Car = () => Car != null && Bike == null && CarEntry.State == CarEntry.Phase.Seated ? Car : null;
            Dealer.OnFoot = OnFootInPlay;
            Dealer.Player = () => Motor != null ? Motor.transform.position : Vector3.zero;
            Dealer.Wanted = () => Crime != null && (Crime.Stars > 0 || Crime.Reporting);
            Dealer.Police = car => StolenPolice.Contains(car);
            Dealer.NotACar = car => Leg != null && Leg.Cars != null && Leg.Cars.MissionCar == car;
            Dealer.Owns = car => Garages != null && Garages.Owns(car);
            Dealer.Adopt = car => Garages?.Adopt(car);
            Dealer.Parked = (x, z) => Garages != null && Garages.ParkedAt(x, z, 2.5);
            Dealer.Gone = DiscardCar;
            Dealer.Interrupted = () => Downed != null && Downed.Down || Vitals.Dead || Police != null && (Police.Busting || Police.Holding);
            Dealer.OtherPrompt = () => Crime != null && Crime.Prompt.Length > 0 || Shops != null && Shops.PromptNow.Length > 0;
            Dealer.Paused = () => Paused || ScreenShut;
            Dealer.Hold = Hold;
            Dealer.Held = () => held;
            Dealer.PutPlayer = (at, yaw) =>
            {
                if (CarEntry.State != CarEntry.Phase.OnFoot) CarEntry.Cancel();
                Motor.Teleport(at + Vector3.up * 0.02f, yaw);
                if (Feet != null) Feet.FlushStances();
                if (Follow != null) Follow.Snap();
            };
            Dealer.Autosave = (note, said) => Saves != null && Saves.Autosave(note, said);
            Dealer.Engine = (x, y, z) => City.Engine(x, y, z);
            Dealer.Js = p => City.Js(p);
            Dealer.Rooted = RootInCity;
            Dealer.Signs = Signs;
            Dealer.Build();
            Missions.ModelHook += Dealer.Fill;
        }

        /// <summary>A car sold at the lot: one of his goes off his list (the garages), any other just out of the world and the lists.</summary>
        void DiscardCar(PlayerCar car)
        {
            if (car == null) return;
            if (Garages != null && Garages.Sell(car)) return;
            CarEntry.Unregister(car);
            Cars.Remove(car);
            Drivers?.Left.Remove(car);
            StolenPolice.Remove(car);
            Destroy(car.gameObject);
        }

        /// <summary>Makes <paramref name="go"/> a root of the city's scene, so the floating origin moves it with the street.</summary>
        void RootInCity(GameObject go)
        {
            var scene = City.Origin != null ? City.Origin.gameObject.scene : default;
            if (scene.IsValid() && scene.isLoaded && scene.name != "DontDestroyOnLoad") SceneManager.MoveGameObjectToScene(go, scene);
        }

        /// <summary>The police station's own lot (lane car-dealer): a car fetched from the impound waits here, beside the building on
        /// its open block, facing the street. JS frame; for the anchor station (no body) beside the door spot.</summary>
        public static SavedPlace StationLotOf(PoliceStation st)
        {
            double fx = Math.Sin(st.Yaw), fz = Math.Cos(st.Yaw);
            // along the front (the station's right hand as it faces out, east for a north front)
            double ax = Math.Abs(fz), az = Math.Abs(fx);
            if (st.Body.Width <= 0 || st.Body.Depth <= 0) return new SavedPlace(st.X + ax * 12, 0.16, st.Z + az * 12, st.Yaw);
            double along = ax > 0.5 ? st.Body.Width : st.Body.Depth;
            // the front face's middle: back from the door spot by the step out
            double frontX = st.X - fx * (PoliceStation.DoorOut + PoliceStation.Out), frontZ = st.Z - fz * (PoliceStation.DoorOut + PoliceStation.Out);
            double x = frontX + ax * (along / 2 + StationLotBeside) - fx * StationLotIn;
            double z = frontZ + az * (along / 2 + StationLotBeside) - fz * StationLotIn;
            return new SavedPlace(x, 0.16, z, st.Yaw);
        }

        /// <summary>The station lot's car stands this far beside the building's side and this far in from its front (m).</summary>
        public const double StationLotBeside = 12, StationLotIn = 7;
        /// <summary>The lot's painted box (m, along the car and across it).</summary>
        public const float StationLotLength = 6.2f, StationLotWidth = 3.4f;

        GameObject stationLot;

        /// <summary>The kerb in front of the station lot (JS x, z, radius): kept free of parked cars, so the fetched car can drive out.</summary>
        static Vector3 StationLotReserved()
        {
            var st = PoliceStation.Current;
            var lot = StationLotOf(st);
            double fx = Math.Sin(st.Yaw), fz = Math.Cos(st.Yaw);
            double out_ = StationLotIn + PoliceStation.Setback + PoliceStation.DoorOut; // to the kerb lane
            return new Vector3((float)(lot.X + fx * out_), (float)(lot.Z + fz * out_), 6.5f);
        }

        /// <summary>The station lot's painted box: a white outline where the fetched car waits.</summary>
        void PaintStationLot()
        {
            if (stationLot != null) return;
            var lot = StationLotOf(PoliceStation.Current);
            stationLot = new GameObject("Station lot");
            stationLot.transform.SetPositionAndRotation(City.Ground(lot.X, lot.Z) + Vector3.up * 0.03f, CitySetup.UnityYaw(lot.Yaw));
            var white = StreetMarks.Mark(new Color(0.92f, 0.93f, 0.95f), 0.75f, null);
            StreetMarks.Outline(stationLot.transform, Vector3.zero, new Vector2(StationLotWidth, StationLotLength), 0.16f, white);
            RootInCity(stationLot);
        }
    }
}
