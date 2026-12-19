using UnityEngine;
using OpenCity.Vehicles;

namespace OpenCity.Session
{
    public sealed partial class PlaySession
    {
        /// <summary>Lane respray-shop (BACKLOG 55, 62, 67): Slant Motor Works' bay and Wren Corner Market's counter (<see cref="ShopHost"/>).</summary>
        public ShopHost Shops { get; private set; }

        /// <summary>The shops on the session: the player's car, the police's eyes and the description, the wallet and the vitals.</summary>
        void StartShops()
        {
            Shops = ShopHost.Create(transform);
            Shops.Wallet = Wallet;
            Shops.Vitals = Vitals;
            Shops.Car = () => Car != null && Bike == null && CarEntry.State == CarEntry.Phase.Seated ? Car : null;
            Shops.OnFoot = OnFootInPlay;
            Shops.Player = () => Motor != null ? Motor.transform.position : Vector3.zero;
            Shops.Stars = () => Crime != null ? Crime.Stars : 0;
            Shops.Seen = PoliceSee;
            Shops.Matches = car => Crime != null && Crime.Level.Matches(Describe(car), Outfit != null ? Outfit.Id : null);
            Shops.LoseTrail = () => Crime?.Level.Clear();
            Shops.Interrupted = () => Downed != null && Downed.Down || Vitals.Dead || Police != null && (Police.Busting || Police.Holding);
            Shops.OtherPrompt = () => Crime != null && Crime.Prompt.Length > 0;
            Shops.Paused = () => Paused;
            Shops.Hold = Hold;
            Shops.Held = () => held;
            Shops.Repaired = car => Wrecks?.Repaired(car);
            Shops.Engine = (x, y, z) => City.Engine(x, y, z);
            Shops.Js = p => City.Js(p);
            Shops.Build();
            // the near kerb in front of the bay and the run-up east of it kept free of parked cars, so a car can always pull in
            if (Parked != null)
                for (double x = ShopHost.BayX - 8; x <= ShopHost.BayX + 26; x += 6) Parked.Reserved.Add(new Vector3((float)x, ShopHost.KerbZ, 5f));
            Missions.ModelHook += Shops.Fill;
        }

        /// <summary>An officer on foot, a unit or the helicopter sees the player now (police perception's eyes; they look only while he is wanted).</summary>
        bool PoliceSee()
        {
            if (Crime == null || Crime.Stars == 0 || Perception == null) return false;
            foreach (var e in Perception.Eyes) if (e.Sighting != null && e.Sighting.Sees) return true;
            return false;
        }
    }
}
