using GameSystems.Phone;
using GameSystems.Saves;
using OpenCity.Vehicles;
using OpenCity.TwoWheel.Ride;
using UnityEngine;

namespace OpenCity.Session
{
    public sealed partial class PlaySession
    {
        /// <summary>Lane phone (BACKLOG 71, parts of 134): contacts, jobs, messages, map, quick-save and abandon while the game goes on (<see cref="PhoneHost"/>).</summary>
        public PhoneHost Phone { get; private set; }

        void StartPhone()
        {
            Phone = PhoneHost.Create(transform);
            Phone.Director = Missions.Director;
            Phone.Content = Missions.Content;
            Phone.Player = Missions.PlayerJs;
            Phone.Speed = () => Missions.Director.Vehicles.Driving()?.Speed ?? 0;
            Phone.Wanted = () => Crime != null && (Crime.Stars > 0 || Crime.Reporting);
            Phone.Facts = PhoneFactsNow;
            Phone.SaveRefusal = () => SaveRules.SaveRefusal(Saves.Facts());
            Phone.QuickSave = () => Saves.QuickSave();
            Phone.ShowMap = () => afterPhone = () => Map.Show(true);
            Phone.ShowSettings = () => afterPhone = () => { Menu.Show(true); Menu.ShowSettings(true); };
            Phone.ClearWaypoint = () => Map.Gps.ClearWaypoint();
            Phone.Holster = () => { if (Weapons != null && Weapons.IsOnFoot && !Weapons.Slots.Holstered) Weapons.Slots.Holster(); };
            Phone.Hour = () => City.Look != null ? City.Look.ClockHour : 12;
            Phone.District = () => Missions.District;
            Phone.Notice = (text, bad) => Saves.Notice(text, bad);
            Phone.Driving = () => Car != null || Bike != null;
            Phone.Loading = () => Saves.Loading;
            Vitals.Damaged += (hit, cause) => { if (Phone != null) Phone.Hurt(); };
            if (!SessionTips.Automated(this)) Phone.Greeter = "corner-courier";
            Phone.Begin();
        }

        /// <summary>The page the phone opens, at the end of the frame: the key that chose it does nothing on that page.</summary>
        System.Action afterPhone;

        /// <summary>The phone in the character's left hand, on foot (<see cref="OpenCity.Weapons.PlayerWeapons.PhoneOut"/>).</summary>
        void LateUpdate()
        {
            if (afterPhone != null) { var open = afterPhone; afterPhone = null; open(); }
            if (Weapons != null) Weapons.PhoneOut = Phone != null && Phone.Open && OnFootInPlay();
        }

        PhoneFacts PhoneFactsNow() => new PhoneFacts
        {
            Loading = !Ready || TitleScreen.Active != null || Saves.Loading || FadeNow() > 0.05f,
            Screen = Paused || Shops != null && Shops.Busy || Garages != null && Garages.Busy || Dealer != null && Dealer.Busy,
            Held = held,
            Down = Downed != null && Downed.Down || Vitals.Dead,
            Arrest = Police != null && (Police.Holding || Police.Busting),
            Entering = CarEntry.State != CarEntry.Phase.OnFoot && CarEntry.State != CarEntry.Phase.Seated
                || BikeEntry != null && BikeEntry.State != BikeEntry.Phase.OnFoot && BikeEntry.State != BikeEntry.Phase.Riding
                || BreakIn != null && BreakIn.Busy || Jack != null && Jack.Driver == CarJack.DriverState.Pulled,
            // opening the phone puts the gun away; aiming, firing or drawing one with it up puts the phone away
            Armed = Weapons != null && Weapons.IsOnFoot && (Weapons.AimHeld || Weapons.TriggerHeld || Phone.Open && !Weapons.Slots.Holstered),
        };

        /// <summary>How dark the screen is by any of the fades (0 clear, 1 black).</summary>
        float FadeNow()
        {
            float f = Mathf.Max(Downed != null ? Downed.Fade : 0f, Police != null ? Police.Fade : 0f);
            f = Mathf.Max(f, Mathf.Max(Outfit != null ? Outfit.Fade : 0f, Saves != null ? Saves.Fade : 0f));
            f = Mathf.Max(f, Mathf.Max(Shops != null ? Shops.Fade : 0f, Garages != null ? Garages.Fade : 0f));
            return Mathf.Max(f, Dealer != null ? Dealer.Fade : 0f);
        }
    }
}
