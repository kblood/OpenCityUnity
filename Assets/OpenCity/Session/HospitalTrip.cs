using System;
using GameSystems.PlayerState;
using OpenCity.CityData;
using OpenCity.Player;
using OpenCity.TwoWheel.Ride;
using OpenCity.Vehicles;
using OpenCity.Wanted;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// The black screen after the player went down (BACKLOG 14, <see cref="DownedPlayer.Respawn"/>): he stands again at the nearest
    /// hospital (<see cref="Hospitals"/>, the browser's four from the export) facing along the pavement; a car he sat in stays where it
    /// is (parked, engine off), and so does a bike he died on, where it fell (lane polish-3: he is thrown off it, so he arrives on
    /// foot; one still ridden, <see cref="Bike"/>, comes with him). The bill (<see cref="HospitalRules.Fee"/> $75, as far as the cash goes), the
    /// wanted level cleared and the police sent home, as the browser does on 'combat:player-respawned'; he keeps his guns
    /// (<see cref="HospitalRules.LoseWeapons"/>).
    /// </summary>
    public sealed class HospitalTrip
    {
        public PlayerMotor Motor;
        public CarEntry Entry;
        /// <summary>The bike he still rides (null: none, or the one he died on, left lying where it fell).</summary>
        public Func<PlayerBike> Bike;
        public Wallet Wallet;
        public PoliceHost Police;
        public CrimeReporter Crime;
        /// <summary>The engine point to JS (x, z) and a JS (x, z) to the engine point on the ground.</summary>
        public Func<Vector3, Vector2> Js;
        public Func<double, double, Vector3> Ground;

        public HospitalSpot Last { get; private set; }
        public int LastBill { get; private set; }
        public int Trips { get; private set; }
        /// <summary>The car he was in when he went down (left where it stood), if any.</summary>
        public PlayerCar LeftCar { get; private set; }

        public void Arrive()
        {
            Vector2 js = Js != null ? Js(Motor.transform.position) : new Vector2(-Motor.transform.position.x, Motor.transform.position.z);
            var h = Hospitals.Nearest(js.x, js.y);
            Last = h;
            Vector3 ground = Ground != null ? Ground(h.X, h.Z) : new Vector3((float)-h.X, (float)h.Y, (float)h.Z);
            Quaternion yaw = Quaternion.Euler(0f, CityPlacement.YawDegrees(h.Yaw), 0f);
            LeftCar = null;
            if (Entry != null && Entry.State != CarEntry.Phase.OnFoot)
            {
                LeftCar = Entry.Car;
                Entry.Cancel();
            }
            var bike = Bike?.Invoke();
            if (bike != null) bike.Place(ground + Vector3.up * 0.05f, yaw);
            else Motor.Teleport(ground + Vector3.up * 0.05f, yaw.eulerAngles.y);
            LastBill = Wallet != null ? HospitalRules.Bill(Wallet) : 0;
            if (Police != null) Police.StandDown();
            else Crime?.Level.Clear();
            Trips++;
            Debug.Log(FormattableString.Invariant($"[session] down: at {h.Id} JS ({h.X:0.0}, {h.Z:0.0}), bill ${LastBill}, cash ${(Wallet != null ? Wallet.Cash : 0)}, wanted cleared"));
        }
    }
}
