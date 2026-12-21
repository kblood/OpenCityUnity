using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameSystems.PlayerState;
using GameSystems.Wanted;
using OpenCity.City;
using OpenCity.Crowd;
using OpenCity.CrowdData;
using OpenCity.Look;
using OpenCity.Missions;
using OpenCity.MissionCars;
using OpenCity.Player;
using OpenCity.Radio;
using OpenCity.Tiers;
using OpenCity.Traffic;
using OpenCity.TwoWheel.Ride;
using OpenCity.Vehicles;
using OpenCity.Wanted;
using OpenCity.Weapons;
using UnityEngine;
using UnityEngine.InputSystem;
using TrafficGraph = GameSystems.Traffic.TrafficGraph;

namespace OpenCity.Session
{
    /// <summary>
    /// The game: one playable session in the streamed city. Everything Unity has so far, put together once: the player on foot
    /// downtown, the pedestrians, the traffic and its signals, three cars at the kerb and the bikes (F gets in or on), the missions with
    /// their cars, the HUD and the pause menu. <see cref="PlayBoot"/> starts it when the game starts; the play-session smoke starts the same one.
    ///
    /// One component lives in DontDestroyOnLoad (this, the loading screen and the menu); all world objects live in the city's boot
    /// scene, where the floating origin moves them. The player's root moves with whatever it sits in or on, so the origin, the streamer,
    /// the crowd and the traffic all follow that one transform. <see cref="StreetLife"/> lets the systems see each other.
    /// </summary>
    public sealed partial class PlaySession : MonoBehaviour
    {
        public static PlaySession Active { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Active = null;

        public sealed class Options
        {
            /// <summary>A smoke plays it: nothing is read from or written to the player's settings and the mouse is never captured.</summary>
            public bool Unattended;
            public float Night, Hour = -1f;
            public long TrafficSeed = 7;
            /// <summary>Lane weather: the weather the session starts with (clear, overcast, rain), its seed (NaN: a new one each game, 1704
            /// unattended) and whether its seeded schedule runs (null: in a game, not in a smoke, whose frames must not change with it).</summary>
            public string Weather = "clear";
            public double WeatherSeed = double.NaN;
            public bool? WeatherScheduled;
            /// <summary>Tiles load within this of the player (m; the smoke's --load-radius makes the streamer work on the ride).</summary>
            public float LoadRadius = PlaySession.LoadRadius;
            /// <summary>A save to start from (the title screen's Continue and Load), or null for a new game.</summary>
            public GameSystems.Saves.SaveGame Load;
            /// <summary>Where the saves are read and written; null: the player's own (<see cref="GameSaves.PlayerFolder"/>), or an
            /// unattended run's apart from them (<see cref="GameSaves.AutomationFolder"/>).</summary>
            public string SaveFolder;
        }

        /// <summary>A vehicle's or the player's place, JS frame (x east, z south), heading radians (0 = +z).</summary>
        public readonly struct Place
        {
            public readonly string Id;
            public readonly double X, Z, Yaw;
            public Place(string id, double x, double z, double yaw) { Id = id; X = x; Z = z; Yaw = yaw; }
        }

        /// <summary>
        /// The kerb strip of the street at the player's spawn, beside its southbound lane (x 301.5): out of the traffic's way, the
        /// bikes of <see cref="BikeCity.Spots"/> stand on the sidewalk just north of them, with room to ride off into the lane before the first car.
        /// </summary>
        public static readonly Place[] CarSpots =
        {
            new Place("halden_suv", 298.65, 282, 0),
            new Place("vireo_coupe", 298.65, 290.5, 0),
            new Place("mote_hatch", 298.65, 299, 0),
        };

        /// <summary>The sidewalk beside the first car, looking along the row to the crossing (the player routes' spot); the second is for when something stands in the first.</summary>
        public static readonly Place[] Starts = { new Place("spawn", 295.598, 277.679, Math.PI), new Place("kerb", 295.6, 290, Math.PI) };

        /// <summary>Tiles load within this of the player and go beyond the second (m). The far skyline is gone past it, so it is
        /// further out than the streamer's own default; a motorcycle at 40 m/s still has 10 s of city loaded ahead.</summary>
        public const float LoadRadius = 640f, UnloadRadius = 800f;

        /// <summary>A car nobody uses rests (no solver, kinematic) beyond the first distance from the player and wakes within the second (m).</summary>
        public const float RestBeyond = 40f, WakeWithin = 30f;

        public const string TierKey = "opencity.tier";

        public Options Setup { get; private set; }
        public CitySetup City { get; private set; }
        public PlayerMotor Motor { get; private set; }
        public FootIK Feet { get; private set; }
        public PlayerCamera Follow { get; private set; }
        public CarEntry CarEntry { get; private set; }
        /// <summary>G next to a tipped car pushes it back on its wheels.</summary>
        public CarUpright CarPush { get; private set; }
        /// <summary>F at a slow traffic car steals it (<see cref="Vehicles.CarJack"/>); a stolen car joins <see cref="Cars"/>.</summary>
        public CarJack Jack { get; private set; }
        /// <summary>F at a locked parked car breaks its window (<see cref="Vehicles.CarBreakIn"/>, lane parked-cars, BACKLOG 18).</summary>
        public CarBreakIn BreakIn { get; private set; }
        /// <summary>E at a parked car opens or shuts its doors, bonnet, rear opening or fuel flap (<see cref="Vehicles.CarPanelUse"/>,
        /// lane doors-passengers, BACKLOG 44).</summary>
        public CarPanelUse Panels { get; private set; }
        /// <summary>The cars parked along the kerbs, on the drives and in the lots round the player (lane parked-cars, BACKLOG 30); one he
        /// takes joins <see cref="Cars"/>.</summary>
        public ParkedCars Parked { get; private set; }
        public BikeEntry BikeEntry { get; private set; }
        /// <summary>The player's guns and the aim (lane aim-weapons); null when the build lacks the weapon catalog.</summary>
        public PlayerWeapons Weapons { get; private set; }
        public WeaponHud WeaponHud { get; private set; }
        /// <summary>Zero health (and F8 in development builds): <see cref="DownedPlayer"/>, the DOWN screen and the hospital.</summary>
        public DownedPlayer Downed { get; private set; }
        UnityEngine.UIElements.VisualElement fadeOverlay, downScreen;
        /// <summary>BACKLOG 12: traffic drivers reacting to a gun aimed at them, to shots close by and to the player's car hitting theirs.</summary>
        public DriverReactions Drivers { get; private set; }
        /// <summary>The hospital the player last came to after going down, and the bill he paid there ($).</summary>
        public HospitalSpot LastHospital { get; private set; }
        public HospitalTrip Hospital { get; private set; }
        public int LastBill { get; private set; }
        string downBanner = "";
        float downBannerUntil;
        /// <summary>How long the HUD says "DOWN · Hospital bill" after the fade-in (s).</summary>
        public const float DownBannerSeconds = 3.5f;
        /// <summary>Lane shooting (BACKLOG 15): the ammunition boxes near the spawn (null without weapons).</summary>
        public AmmoPickups Pickups { get; private set; }
        public readonly List<PlayerCar> Cars = new List<PlayerCar>();
        public TrafficRunner Runner { get; private set; }
        public TrafficGraph Roads { get; private set; }
        public CrowdDirector Crowd { get; private set; }
        /// <summary>The crowd's people getting hurt (lane npc-damage; made with each crowd).</summary>
        public OpenCity.Combat.CrowdDamage Harm { get; private set; }
        public StreetLife Street { get; private set; }
        /// <summary>Where the imported city ends.</summary>
        public CityEdge Edge { get; private set; }
        public MissionHost Missions { get; private set; }
        /// <summary>Lane mission-objectives: the missions' people, rival car and alarms.</summary>
        public SessionCast Cast { get; private set; }
        public SessionLeg Leg { get; private set; }
        public PauseMenu Menu { get; private set; }
        /// <summary>The saves: F5 / F9, the mission autosave, the pause menu's Save and Load (<see cref="SessionSaves"/>).</summary>
        public SessionSaves Saves { get; private set; }
        /// <summary>The pause map and the GPS (BACKLOG 60, 61): M or the pad's Back.</summary>
        public MapScreen Map { get; private set; }
        /// <summary>A game screen pauses the game (the menu, the map or the controls sheet).</summary>
        public bool Paused => Menu != null && (Menu.Open || Menu.Controls != null && Menu.Controls.Open) || Map != null && Map.Open;
        /// <summary>A game screen (the menu, the map, the controls sheet) shut this frame: the key that shut it does nothing else (a B that
        /// would reopen the garage, a Backspace that would hide a tip).</summary>
        public bool ScreenShut => Menu != null && (Menu.ClosedFrame == Time.frameCount || Menu.Controls != null && Menu.Controls.ClosedFrame == Time.frameCount)
            || Map != null && Map.ClosedFrame == Time.frameCount;
        /// <summary>First-run tips under the context prompt (BACKLOG 65), once per save; off in automated runs.</summary>
        public SessionTips Tips { get; private set; }
        // lane polish-3: no world prompt under a page
        /// <summary>A full-screen page is up: the pause menu (its settings and save/load slot pages open inside it), the map, the title
        /// screen. The HUD hides its world prompts under one (<see cref="OpenCity.Hud.HudModel.PageOpen"/>, the police's struggle prompt).</summary>
        public bool PageOpen => Paused || TitleScreen.Active != null;
        /// <summary>The player's crimes and the wanted level (BACKLOG 16, 17): carjacks and gunfire are reported; hits on people have their hook (<see cref="CrimeReporter.Hit"/>).
        /// The police read it.</summary>
        public CrimeReporter Crime { get; private set; }
        public WitnessGestures Witnesses { get; private set; }
        /// <summary>The phone markers over witnesses calling the police (lane witness-stop).</summary>
        public CallMarkers CallMarkers { get; private set; }
        /// <summary>The police (BACKLOG 19-21): patrols in the traffic, units after the wanted player, officers on foot, busted.</summary>
        public PoliceHost Police { get; private set; }
        /// <summary>The officers' shouts, the scanner and the struggle bar (lane police-combat).</summary>
        public PoliceHud PoliceOverlay { get; private set; }
        /// <summary>Lane police-perception: what the police see and hear, its HUD, and the player's clothes (part of the description).</summary>
        public PolicePerception Perception { get; private set; }
        public PoliceSearchHud SearchHud { get; private set; }
        /// <summary>Lane police-escalation: the helicopter at five stars (roadblocks and spike strips are the PoliceHost's).</summary>
        public PoliceHelicopter Helicopter { get; private set; }
        public PlayerOutfit Outfit { get; private set; }
        /// <summary>The car radio: on while the player sits in a car.</summary>
        public CarRadio Radio { get; private set; }
        /// <summary>The weather changing during play, the wet grip and the auto lamps (lane weather); Y cycles it.</summary>
        public SessionWeather Weather { get; private set; }
        /// <summary>The city's background: traffic hum, birds, insects, rain and thunder (lane audio-mix).</summary>
        public CityAmbience Ambience { get; private set; }
        /// <summary>The player's health and armour (100 and 40). Hurt so far only by car crashes (<see cref="Injury"/>) and the debug key.</summary>
        public readonly Vitals Vitals = new Vitals();
        /// <summary>Lane car-dive: what a carjacked driver who fights at the door costs the player (health).</summary>
        public const double JackStruggleHurt = 4;
        /// <summary>The player's cash: $350 at the start, the missions pay into it.</summary>
        public readonly Wallet Wallet = new Wallet();
        /// <summary>The driver's injury in a crash of the car the player drives: modest, nothing below 7 m/s of delta-v.</summary>
        public readonly CrashInjury Injury = new CrashInjury();
        /// <summary>The debug key's hit (F8, development builds only: <see cref="DownedPlayer"/>), in points before armour.</summary>
        public const float DebugHit = 15f;
        public LoadingScreen Loading { get; private set; }

        /// <summary>The city is up and the player has the controls.</summary>
        public bool Ready { get; private set; }
        public string Problem { get; private set; }
        /// <summary>The smoke's exit code for <see cref="Problem"/> (9 content missing, 1 the rest).</summary>
        public int Code { get; private set; }
        public float StartSeconds { get; private set; }
        public int OriginShifts { get; private set; }

        /// <summary>The car or bike the player is in or on, null on foot.</summary>
        public PlayerCar Car => CarEntry != null && CarEntry.State != CarEntry.Phase.OnFoot && CarEntry.State != CarEntry.Phase.Approach ? CarEntry.Car : null;
        public PlayerBike Bike => BikeEntry != null && BikeEntry.Bike != null && BikeEntry.Bike.Ridden ? BikeEntry.Bike : null;

        /// <summary>Starts the session (once): the loading screen is up from this frame, the rest follows over the next seconds.</summary>
        public static PlaySession Begin(Options options = null)
        {
            if (Active != null) return Active;
            var go = new GameObject("[PlaySession]");
            DontDestroyOnLoad(go);
            Active = go.AddComponent<PlaySession>();
            Active.Setup = options ?? new Options();
            Active.Loading = LoadingScreen.Create(go.transform);
            Active.StartCoroutine(Active.Run());
            return Active;
        }

        /// <summary><paramref name="root"/> with the enumerators it yields run in place, so an exception in any of them reaches the caller (in
        /// Unity's own nested coroutines it ends the inner one and the outer waits for ever).</summary>
        public static IEnumerator Flat(IEnumerator root)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(root);
            int spins = 0;
            while (stack.Count > 0)
            {
                if (!stack.Peek().MoveNext()) { stack.Pop(); continue; }
                if (stack.Peek().Current is IEnumerator inner)
                {
                    // a loop that yields only enumerators which end at once never lets a frame pass: Time.time stands still and
                    // the player freezes (lane mission-objectives); a million in a row without a frame is that loop
                    if (++spins > 1000000) throw new InvalidOperationException($"a coroutine spun {spins} nested steps without a frame ({stack.Peek().GetType().Name})");
                    stack.Push(inner);
                    continue;
                }
                spins = 0;
                yield return stack.Peek().Current;
            }
        }

        IEnumerator Run()
        {
            float from = Time.realtimeSinceStartup;
            var steps = Flat(Compose());
            while (Problem == null)
            {
                bool more;
                try { more = steps.MoveNext(); }
                catch (Exception e) { Debug.LogException(e); Fail(1, e.Message); break; }
                if (!more) break;
                yield return steps.Current;
            }
            if (Problem != null)
            {
                Debug.LogError("[session] " + Problem);
                Loading.ShowProblem(Problem);
                yield break;
            }
            StartSeconds = Time.realtimeSinceStartup - from;
            Debug.Log(FormattableString.Invariant($"[session] ready in {StartSeconds:0.0} s: tier {QualityTiers.Current}, {City.Streamer.States.Count} tiles, {Cars.Count} cars, {PlayerBike.All.Count} bikes, {Runner.Traffic.Count} traffic cars, {Crowd.Visible} pedestrians"));
            Loading.Close();
            Ready = true;
            Hold(false);
        }

        void Fail(int code, string problem)
        {
            if (Problem != null) return;
            Code = code;
            Problem = problem;
        }

        IEnumerator Compose()
        {
            yield return null; // a smoke's harness sets its tier in this frame
            // the player's mix and view settings; an unattended session (a test, a smoke) runs at the defaults and saves nothing
            OpenCity.Audio.AudioMix.Begin(gameObject, !Setup.Unattended);
            ViewSettings.Begin(!Setup.Unattended);
            KeyBindings.Begin(!Setup.Unattended); // BACKLOG 76: the player's keys and buttons from the settings file
            if (!Setup.Unattended)
            {
                string tier = PlayerPrefs.GetString(TierKey, "");
                if (tier.Length > 0 && tier != QualityTiers.Current) QualityTiers.Apply(tier);
                Application.targetFrameRate = -1;
            }

            // ---- the city round the start ----
            var start = Starts[0];
            City = new CitySetup();
            yield return City.Load(Setup.Night, Setup.Hour, new Vector2((float)start.X, (float)start.Z), p => Loading.Progress(p * 0.8f, "Loading the city"),
                s => { s.loadRadius = Setup.LoadRadius; s.unloadRadius = Setup.LoadRadius + (UnloadRadius - LoadRadius); });
            if (!City.Ok) { Fail(City.Code, City.Problem); yield break; }

            Edge = new CityEdge(City.Manifest.tiles);
            Edge.Build(City.Origin);

            // ---- the vehicles, before the player: a start spot may be blocked by one ----
            Loading.Progress(0.82f, "Parking the cars");
            yield return null;
            foreach (var spot in CarSpots)
            {
                var car = PlayerCar.Spawn(spot.Id, City.Ground(spot.X, spot.Z) + Vector3.up * 0.1f, CitySetup.UnityYaw(spot.Yaw));
                CarVehicleLeg.Park(car);
                CarEntry.Register(car);
                Cars.Add(car);
                yield return null;
            }

            // ---- the player ----
            if (!SpawnPlayer()) yield break;
            CarEntry = Motor.gameObject.AddComponent<CarEntry>();
            CarEntry.origin = City.Origin;
            CarEntry.follow = Follow;
            // lane car-dive: the exit key at speed dives out of the car; the fall hurts (GameSystems BailOut, no gore), and a player
            // who died of it or went down meanwhile stays lying for the DOWN screen and the hospital
            CarEntry.Dived += (car, speed) => { if (Vitals != null) Vitals.Damage(GameSystems.PlayerState.BailOut.Hurt(speed), "dive"); };
            CarEntry.StayDown = () => held || Vitals != null && Vitals.Dead || Downed != null && Downed.Down;
            CarPush = Motor.gameObject.AddComponent<CarUpright>();
            BikeEntry = BikeCity.Install(Motor, City.Cam, City.Origin, QualityTiers.Current);
            Weapons = PlayerWeapons.Install(Motor, Follow, () => CarEntry.State == CarEntry.Phase.OnFoot && !CarEntry.Diving && BikeEntry.State == BikeEntry.Phase.OnFoot);
            Hold(true);

            // ---- the street: traffic, pedestrians, and what lets them see each other ----
            Loading.Progress(0.86f, "Starting the traffic");
            yield return null;
            var graph = TrafficRoute.LoadGraph();
            Runner = new GameObject("Traffic").AddComponent<TrafficRunner>();
            Runner.origin = City.Origin;
            Runner.observer = Motor.transform;
            Runner.ProxyFocus = Motor.transform;
            Runner.View = City.Cam;
            Runner.Record = false;
            Runner.SignalTiming = StreetJunctions.CrowdSignals(graph, SignalHeadLayout.HalfKerb);
            if (!Runner.Begin(graph, Setup.TrafficSeed, TrafficRoute.CurrentQuality())) { Fail(1, "the traffic did not start"); yield break; }
            Jack = Motor.gameObject.AddComponent<CarJack>();
            var street = new StreetJack(this);
            Jack.Street = street;
            Jack.CarStolen += car =>
            {
                Cars.Add(car);
                if (street.TookPolice) { StreetJack.FitLightBar(car); StolenPolice.Add(car); } // a stolen police car keeps its light bar
            };
            Jack.readKeys = !held;
            BreakIn = Motor.gameObject.AddComponent<CarBreakIn>();
            BreakIn.readKeys = !held;
            Panels = Motor.gameObject.AddComponent<CarPanelUse>();
            Panels.readKeys = !held;
            Panels.CanUse = OnFootInPlay;
            Panels.Busy = () => CallOrWardrobe().Length > 0; // E stops a call or opens the wardrobe first
            StartParked();
            Drivers = Runner.gameObject.AddComponent<DriverReactions>();
            Drivers.Street = new StreetDrivers(this);
            Drivers.Player = Motor.transform;
            Drivers.OnFoot = () => CarEntry.State == CarEntry.Phase.OnFoot && (BikeEntry == null || BikeEntry.State == BikeEntry.Phase.OnFoot);
            Drivers.Driving = () => Car;
            Drivers.MaxActive = DriversFor(QualityTiers.Current);
            // a car gone from the traffic frees its id: whoever drives the next car with it reacts afresh
            Runner.Despawned += Drivers.Release;
            Roads = Runner.Traffic.Network;
            Street = Runner.gameObject.AddComponent<StreetLife>();
            Street.Session = this;
            Street.Look(true); // the standing vehicles, before any car comes by
            Runner.FastForward(60);
            StartCrowd();

            // ---- the missions and the HUD ----
            Loading.Progress(0.9f, "Placing the missions");
            yield return null;
            Leg = new SessionLeg(CarEntry, BikeEntry, City.Origin) { Notice = EdgeNotice, Jack = Jack, BreakIn = BreakIn, Panels = Panels, Upright = CarPush, CallPrompt = CallOrMugging, Over = MuggingOver, Quiet = () => Police != null && Police.Holding };
            // lane mission-objectives: the missions' guards, contacts, rival car and alarms (SessionCast)
            Cast = SessionCast.Attach(this);
            Missions = MissionHost.Create(Motor, City.Origin, null, Leg, null, hideRefused: true, wallet: Wallet, vitals: Vitals, cast: Cast);
            Missions.ReadKeys = false;
            // the radio plays in a car only (not on foot, not on a bike), from the moment the player sits until the door opens
            Radio = CarRadio.Create(transform, () => CarEntry.State == CarEntry.Phase.Seated && CarEntry.Car != null ? CarEntry.Car.Data.Id + "#" + CarEntry.Car.GetInstanceID() : null, QualityTiers.Current);
            Radio.Paused = () => Paused;
            Weather = SessionWeather.Create(this, double.IsNaN(Setup.WeatherSeed) && Setup.Unattended ? 1704 : Setup.WeatherSeed, Setup.Weather,
                Setup.WeatherScheduled ?? !Setup.Unattended);
            Ambience = CityAmbience.Create(this);
            Missions.PadBusy = () => Radio != null && Radio.InCar; // d-pad right turns the dial in a car; J still starts a mission
            if (Weapons != null) Weapons.DpadRightTaken = Missions.ClaimsDpadRight; // on foot at a ring d-pad right starts it, no gun step
            Downed = new DownedPlayer(Vitals) { Downed = OnDown, Respawn = AtHospital, Revived = OnRevived };
            fadeOverlay = new UnityEngine.UIElements.VisualElement { name = "downed-fade", pickingMode = UnityEngine.UIElements.PickingMode.Ignore };
            fadeOverlay.style.position = UnityEngine.UIElements.Position.Absolute;
            fadeOverlay.style.left = 0; fadeOverlay.style.top = 0; fadeOverlay.style.right = 0; fadeOverlay.style.bottom = 0;
            fadeOverlay.style.backgroundColor = Color.black;
            fadeOverlay.style.display = UnityEngine.UIElements.DisplayStyle.None;
            Missions.Panel.View.Root.Add(fadeOverlay);
            downScreen = DownScreen();
            Missions.Panel.View.Root.Add(downScreen);
            if (Weapons != null)
            {
                WeaponHud = WeaponHud.Attach(Weapons, Missions.Panel.View.Root);
                Weapons.Fired += OnFired;
                // the browser's three boxes (combat/index.js): beside the spawn, 15 m behind it and across the plaza
                var spawn = Starts[0];
                Pickups = AmmoPickups.Create(Weapons, AmmoBoxes
                    .Select(o => City.Ground(spawn.X + o.Item1, spawn.Z + o.Item2)));
            }
            var wanted = new GameObject("Wanted");
            Witnesses = wanted.AddComponent<WitnessGestures>();
            Crime = wanted.AddComponent<CrimeReporter>();
            Crime.Player = Motor.transform;
            Crime.Vehicle = () => Describe(Car);
            Crime.Witnesses = new CrowdWitnesses(() => Crowd, Witnesses);
            // stopping a call (lane witness-stop): a gun aimed at the caller, the camera's line through the crosshair
            Crime.GunOut = () => Weapons != null && Weapons.Shown;
            Crime.Aim = () => Weapons != null && Weapons.Shown && Weapons.Aim.Aiming && Follow != null ? new Ray(Follow.transform.position, Follow.transform.forward) : (Ray?)null;
            // lane polish-1: E / pad B stops a call only on foot and outside the pause menu (B closes the menu, E is a bike's gear up)
            Crime.CanInteract = OnFootInPlay;
            StartMugging(wanted); // lane mugging: a gun aimed at a pedestrian close by, and the cash on the ground (PlaySession.Mugging.cs)
            Drivers.Aim = Crime.Aim;
            CallMarkers = wanted.AddComponent<CallMarkers>();
            CallMarkers.Crime = Crime;
            Missions.Wanted = Crime.Level;
            Jack.Jacked += (car, driver) => Crime.Carjack(car.Model.position, driver ? StreetJack.VictimId(Jack.StolenId) : null, Describe(car));
            // lane car-dive: a driver who saw the player running for his door and floored it reports the threat; one who fought at the door
            // landed a blow or two
            Jack.Attempted += (car, at) => Crime.Report(GameSystems.Wanted.Crimes.Menacing, at, StreetJack.VictimId(car.Id));
            Jack.Resisted += car => Vitals.Damage(JackStruggleHurt, "struggle");
            // a window broken is seen as a break-in; an alarm going off is its own (smaller) crime, heard round the car
            BreakIn.BrokeIn += (car, at, alarm) => Crime.Report(Crimes.BreakIn, at, null, Describe(car));
            BreakIn.AlarmTripped += car => Crime.Report(Crimes.CarAlarm, car.Model.position, null, Describe(car));
            Police = wanted.AddComponent<PoliceHost>();
            Police.Runner = Runner;
            Police.Crime = Crime;
            Police.Motor = Motor;
            Police.Entry = CarEntry;
            Police.Wallet = Wallet;
            Police.Crowd = () => Crowd;
            Police.Ground = (x, z) => City.Ground(x, z);
            Police.Hold = Hold;
            Police.Tier = QualityTiers.Current;
            // lane police-combat: the officers shoot the player, see his gun and his aim, and he struggles against the cuffs
            Police.Vitals = Vitals;
            Police.Armed = () => Weapons != null && Weapons.Shown;
            Police.Aim = Crime.Aim;
            Police.Struggle = StruggleKey;
            struggle = new StrugglePresses();
            Police.StrugglePresses = struggle.Take;
            Police.Down = () => Vitals.Dead || Downed != null && Downed.Down;
            Police.Begin();
            Police.Busted += Cast.OnBusted;
            // a mission's walkers are no witnesses and no mugging victims
            if (Crime.Witnesses is CrowdWitnesses castWitnesses)
            {
                var busy = castWitnesses.Busy;
                castWitnesses.Busy = id => busy != null && busy(id) || Cast.Walkers.Involved(id);
            }
            if (Mugger != null && Mugger.Victims is CrowdVictims victims) victims.Exclude = Cast.Walkers.Involved;
            Police.Gunfire += (at, loudness) =>
            {
                if (Crowd != null) Crowd.Alarm(at, loudness);
                if (Runner != null) Runner.Alarm(at, loudness);
            };
            PoliceOverlay = OpenCity.Session.PoliceHud.Attach(Police, Missions.Panel.View.Root);
            // lane police-perception: the police know only what they see and hear; the clothes are part of the description
            Outfit = Motor.gameObject.AddComponent<PlayerOutfit>();
            Outfit.Wallet = Wallet;
            Outfit.CanUse = OnFootInPlay;
            Outfit.Busy = () => Crime != null && Crime.Prompt.Length > 0;
            Outfit.Hold = Hold;
            Outfit.Engine = (x, z) => CrimeReporter.Engine(new GameSystems.Wanted.WantedPoint(x, 0, z));
            Crime.Look = () => Outfit != null ? Outfit.Id : null;
            Perception = wanted.AddComponent<PolicePerception>();
            Perception.Police = Police;
            Perception.Crime = Crime;
            Perception.Motor = Motor;
            Perception.Tier = QualityTiers.Current;
            Perception.Night = () => Setup.Night;
            Police.Perception = Perception;
            Helicopter = wanted.AddComponent<PoliceHelicopter>();
            Helicopter.Police = Police;
            Helicopter.Crime = Crime;
            Helicopter.Perception = Perception;
            Helicopter.Motor = Motor;
            Helicopter.SetTier(QualityTiers.Current);
            Perception.Helicopter = Helicopter;
            Police.Helicopter = Helicopter;
            SearchHud = PoliceSearchHud.Attach(Perception, Crime, Missions.Panel.View.Root);
            Missions.ModelHook += SearchHud.Fill;
            Missions.ModelHook += PoliceHud;
            Missions.ModelHook += WitnessHud;
            Missions.ModelHook += DownHud;
            City.Origin.Shifted += OnShifted;
            StartWrecks(); // lane car-damage: cars that burn and blow up (PlaySession.Wrecks.cs)
            StartSmash(); // lane smash-props: street furniture a car knocks down (PlaySession.Smash.cs)

            // ---- until the street is peopled and the cars have settled ----
            for (float until = Time.realtimeSinceStartup + 20f, least = Time.realtimeSinceStartup + 1.5f; ;)
            {
                if (Crowd.Problem != null) { Fail(1, Crowd.Problem); yield break; }
                bool full = Crowd.Running && Crowd.PeopleCap > 0 && Crowd.Visible >= Crowd.PeopleCap * 0.5;
                if (full && Time.realtimeSinceStartup >= least) break;
                if (Time.realtimeSinceStartup > until)
                {
                    if (!Crowd.Running) { Fail(1, "the crowd did not start in 20 s"); yield break; }
                    Debug.LogWarning($"[session] the street holds {Crowd.Visible} of {Crowd.PeopleCap} pedestrians after 20 s");
                    break;
                }
                Loading.Progress(0.92f + 0.08f * Mathf.Clamp01(Crowd.PeopleCap > 0 ? Crowd.Visible / (Crowd.PeopleCap * 0.5f) : 0f), "Waking the street");
                yield return null;
            }
            StartGarages(); // lane garages: the lock-ups and his cars, before a save at the start puts them back (PlaySession.Garages.cs)
            Saves = new SessionSaves(this, GameSaves.FolderFor(Setup.SaveFolder, Setup.Unattended));
            if (Setup.Load != null)
            {
                Loading.Progress(1f, "Loading the save");
                yield return Saves.Load(Setup.Load, fade: false);
            }
            Menu = PauseMenu.Create(this);
            Map = MapScreen.Create(this);
            StartShops(); // lane respray-shop: Slant Motor Works and Wren Corner Market (PlaySession.Shops.cs)
            StartDealer(); // lane car-dealer: Wren Flat Motors, the used-car lot by the start (PlaySession.Dealer.cs)
            Tips = new SessionTips(this, Saves.Flags, enabled: !SessionTips.Automated(this));
            Missions.ModelHook += Tips.Fill; // last, after the hooks that blank the prompt (down, shops)
        }

        bool SpawnPlayer()
        {
            Place at = Starts[Starts.Length - 1];
            foreach (var s in Starts)
            {
                Vector3 p = City.Ground(s.X, s.Z);
                if (Physics.CheckCapsule(p + Vector3.up * (PlayerMotor.Radius + 0.3f), p + Vector3.up * (PlayerMotor.Height - PlayerMotor.Radius), PlayerMotor.Radius + 0.1f, ~(1 << 2), QueryTriggerInteraction.Ignore)) continue;
                at = s;
                break;
            }
            if (!PlayerSpawn.At(City.Ground(at.X, at.Z) + Vector3.up * 0.02f, CitySetup.UnityYaw(at.Yaw).eulerAngles.y, out var motor, out var feet, out string problem)) { Fail(9, problem); return false; }
            Motor = motor;
            Feet = feet;
            City.Origin.focus = motor.transform;
            City.Streamer.focus = motor.transform;
            Follow = PlayerSpawn.Follow(City.Cam, motor);
            return true;
        }

        PlayerCar described;
        string describedPaint;
        VehicleDescription description;

        /// <summary>A car as a witness describes it (model and paint); null on foot. A bike is not described yet (the browser's are not either).</summary>
        internal VehicleDescription Describe(PlayerCar car)
        {
            if (car == null || car.Data == null) return null;
            if (car != described || car.Paint != describedPaint)
            {
                described = car;
                describedPaint = car.Paint;
                description = VehicleDescription.Of("car-" + car.GetInstanceID(), car.Data.Id, car.Data.Name, car.Paint);
            }
            return description;
        }

        void StartCrowd()
        {
            var go = new GameObject("Crowd");
            Crowd = go.AddComponent<CrowdDirector>();
            Crowd.focus = Motor.transform;
            Harm = go.AddComponent<OpenCity.Combat.CrowdDamage>();
            Harm.CollectCars = TrafficNear;
            Harm.Halt = (id, seconds) => Runner?.Traffic?.Halt(id, seconds);
            Harm.Harmed += OnHurt;
        }

        readonly HashSet<string> brokenCars = new HashSet<string>();
        static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>The traffic cars within 70 m of the player moving fast enough to knock someone down (browser frame).</summary>
        void TrafficNear(List<OpenCity.Combat.CrowdDamage.Car> into)
        {
            var traffic = Runner != null ? Runner.Traffic : null;
            if (traffic == null || Motor == null || Crowd == null) return;
            Crowd.ToBrowser(Motor.transform.position, out double px, out double pz);
            foreach (var car in traffic.Cars)
            {
                if (!Finite(car.Pose.X) || !Finite(car.Pose.Z) || !Finite(car.Speed) || !Finite(car.Pose.Yaw))
                {
                    // a broken car in the traffic (seen once on MINIMAL): no hits from it, and said once which one it was
                    if (brokenCars.Add(car.Id))
                        Debug.LogWarning(FormattableString.Invariant($"[session] traffic car {car.Id} ({car.Kind}, {car.Role}) not finite: at ({car.Pose.X}, {car.Pose.Z}) yaw {car.Pose.Yaw} speed {car.Speed}, edge {car.Edge} s {car.S}, steered {car.Steered}, halt until {car.HaltUntil}, physics {car.Physics}"));
                    continue;
                }
                if (Math.Abs(car.Speed) < GameSystems.HitReact.CarImpact.KnockSpeed || car.Kind == "player" || car.Kind == "player-car" || car.Kind == "pedestrian") continue;
                double dx = car.Pose.X - px, dz = car.Pose.Z - pz;
                if (dx * dx + dz * dz > 70 * 70) continue;
                TrafficRunner.Footprint(car, out double boxX, out double boxZ, out double boxLength, out double boxWidth); // the truck's box is 0.3 m back
                double length = double.IsNaN(car.Length) ? boxLength : car.Length;
                into.Add(new OpenCity.Combat.CrowdDamage.Car
                {
                    Id = car.Id, X = boxX, Z = boxZ, Yaw = car.Pose.Yaw, Speed = car.Speed,
                    HalfLength = length * 0.5, HalfWidth = boxWidth * 0.5,
                });
            }
        }

        /// <summary>A person hurt by the player (a round, his car) is a crime: assault, or a killing (CrimeReporter.Hit).</summary>
        void OnHurt(OpenCity.Combat.CrowdDamage.Report r)
        {
            if (r.ByPlayer && Crime != null) Crime.Hit(r.At, r.Victim, r.Killed);
            DropWallet(r);
        }

        void OnShifted(Vector3 delta)
        {
            OriginShifts++;
            if (Police != null) Police.Shift(delta);
            Cash?.Shift(delta);
            if (Dealer != null) Dealer.Shift(delta);
        }

        /// <summary>The struggle against the cuffs: F, or the pad's south button (the struggle binding), pressed this frame (read
        /// while the controls are held: the police hold them while they cuff).</summary>
        StrugglePresses struggle;

        static bool StruggleKey() => KeyBindings.Pressed(Act.Struggle, Ctx.Cuffed);

        /// <summary>Lane shooting: a gunshot is heard as far as its loudness (m): walkers flee or cower, drivers speed away; a round
        /// landing among people startles those right there too.</summary>
        void OnFired(ShotReport shot)
        {
            if (Crowd != null) Crowd.Alarm(shot.Origin, shot.Loudness);
            // the drivers right there stop, put their hands up or get out and run; the rest of those who hear it speed away
            if (Drivers != null) Drivers.Gunfire(shot.Origin);
            if (Runner != null) Runner.Alarm(shot.Origin, shot.Loudness);
            if (shot.FirstHit && Crowd != null) Crowd.Alarm(shot.FirstEnd, HitAlarmRadius);
            // the crime: whoever sees or hears it calls it in (hits on people come with damage to people: Crime.Hit)
            if (Crime != null) Crime.Gunfire(shot.Origin, shot.Loudness);
            // lane police-combat: a round past an officer is a shot at the police, one in a police car damages it
            if (Police != null) Police.PlayerFired(shot);
            // lane car-damage: a round in any car damages it (smoke, fire, explosion)
            Wrecks?.Shot(shot);
            // lane mission-objectives: a mission's guard runs from gunfire
            if (Cast != null) Cast.Shot(shot);
        }

        /// <summary>The minimap's police cars (blinking while the player is wanted) and the busted screen's banner.</summary>
        void PoliceHud(OpenCity.Hud.HudModel m)
        {
            if (Police == null || Police.Force == null) return;
            if (Police.Banner.Length > 0) { m.Report = Police.Banner; m.ReportFailed = true; }
            bool blink = Crime != null && Crime.Stars > 0 && (int)(Time.unscaledTime * 1000f / 325f) % 2 == 1;
            foreach (var unit in Police.Force.Units)
            {
                if (unit.Abandoned) continue; // an emptied car is no police on the map (lane playtest-fix)
                var car = Police.Force.Car(unit);
                if (car == null) continue;
                m.Blips.Add(new OpenCity.Hud.MapBlip { X = car.Pose.X, Z = car.Pose.Z, Kind = blink ? OpenCity.Hud.BlipKind.PoliceAlert : OpenCity.Hud.BlipKind.Police });
            }
        }

        /// <summary>How long the HUD says "CALL STOPPED" after the player stopped a call (s).</summary>
        public const float CallStoppedShown = 1.8f;

        /// <summary>Witnesses calling the police: a pulsing red dot on the minimap for each, and the nearest call's bar under the stars
        /// (lane witness-stop); "CALL STOPPED" for a moment once the player stopped one.</summary>
        void WitnessHud(OpenCity.Hud.HudModel m)
        {
            m.WantedCall = "";
            m.WantedCallStopped = false;
            if (Crime == null) return;
            foreach (var c in Crime.Calls)
            {
                if (!c.Located || c.Official) continue;
                var js = CrimeReporter.Js(c.Feet);
                float hz = c.Stage == GameSystems.Wanted.CallStage.Reacting ? 1.2f : Mathf.Lerp(1.5f, 3.5f, c.Progress);
                m.Blips.Add(new OpenCity.Hud.MapBlip { X = js.X, Z = js.Z, Kind = OpenCity.Hud.BlipKind.Witness, Pulse = Mathf.Repeat(Time.unscaledTime * hz, 1f) });
            }
            // a call just stopped says so first, even with another still going (that one shows after)
            if (Time.time - Crime.LastStopTime < CallStoppedShown && Crime.LastStop == GameSystems.Wanted.CallStop.Threatened)
            {
                m.WantedCall = "CALL STOPPED";
                m.WantedCallStopped = true;
                m.WantedCallProgress = 1f;
            }
            else if (Crime.NearestCall(out var call))
            {
                m.WantedCall = call.Official ? "POLICE SAW IT" : call.FollowUp ? "ANOTHER CALL" : "WITNESS CALLING";
                m.WantedCallProgress = call.Progress;
                m.WantedCallSeconds = call.SecondsLeft;
            }
        }

        /// <summary>The radius startled where a round lands (m).</summary>
        public const float HitAlarmRadius = 8f;

        /// <summary>The controls off (loading, the menu) or on; where the player was in a car or on a bike, they come back there.</summary>
        public void Hold(bool on)
        {
            if (Motor == null) return;
            if (on == held) return;
            held = on;
            if (on) { motorRead = Motor.readDevices; heldCar = null; heldBike = null; }
            // on foot and free (no car, bike or break-in has the player) the keys come back even if the hold began while one had them
            bool free = (CarEntry == null || CarEntry.State == CarEntry.Phase.OnFoot) && (BikeEntry == null || BikeEntry.State == BikeEntry.Phase.OnFoot) && (BreakIn == null || !BreakIn.Busy);
            Motor.readDevices = !on && (motorRead || free);
            if (on) Motor.Intent = default;
            if (CarEntry != null) CarEntry.readKeys = !on;
            if (Jack != null) Jack.readKeys = !on;
            if (BreakIn != null) BreakIn.readKeys = !on;
            if (Panels != null) Panels.readKeys = !on;
            if (CarPush != null) CarPush.readKeys = !on;
            if (BikeEntry != null) BikeEntry.readKeys = !on;
            if (Missions != null) Missions.ReadKeys = !on;
            if (Radio != null) Radio.ReadKeys = !on;
            if (on)
            {
                if (Car != null && Car.AcceptInput) { heldCar = Car; heldCar.AcceptInput = false; }
                if (Bike != null && Bike.AcceptInput) { heldBike = Bike; heldBike.AcceptInput = false; }
            }
            else
            {
                if (heldCar != null) heldCar.AcceptInput = true;
                if (heldBike != null) heldBike.AcceptInput = true;
            }
            if (Setup.Unattended) return;
            Cursor.lockState = on ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = on;
        }

        bool held, motorRead = true;
        /// <summary>The controls are off (<see cref="Hold"/>): a screen, a bust or the wardrobe has them.</summary>
        public bool Held => held;
        PlayerCar heldCar;
        PlayerBike heldBike;

        /// <summary>Another quality tier while playing: the city's look follows by itself, the traffic and the feet are told, the crowd (its
        /// rigs and figures are made for a tier) starts again. Vehicles keep the dynamics they were made with.</summary>
        public void SetTier(string tier)
        {
            if (tier == QualityTiers.Current || !QualityTiers.Apply(tier)) return;
            if (!Setup.Unattended) { PlayerPrefs.SetString(TierKey, tier); PlayerPrefs.Save(); }
            if (!Ready) return;
            Runner.SetQuality(TrafficRoute.CurrentQuality());
            Feet.quality = FootIK.QualityForTier(tier);
            Radio?.SetTier(tier);
            if (Police != null) Police.Tier = tier;
            if (Drivers != null) Drivers.MaxActive = DriversFor(tier);
            if (Perception != null) Perception.Tier = tier;
            if (Helicopter != null) Helicopter.SetTier(tier);
            if (Parked != null) Parked.SetTier(tier);
            if (Cash != null) Cash.SetTier(tier);
            Destroy(Crowd.gameObject);
            StartCrowd();
        }

        /// <summary>The parked cars (<see cref="ParkedCars"/>): none on the session's own cars, bikes, start and ammo boxes, nor on the
        /// stretch of downtown.v2.0 the play-session route parks and jacks on; a parked car the player gets into joins <see cref="Cars"/>.</summary>
        void StartParked()
        {
            Parked = new GameObject("Parked cars").AddComponent<ParkedCars>();
            Parked.transform.SetParent(transform, false);
            Parked.Origin = City.Origin;
            Parked.Player = Motor.transform;
            Parked.Entry = CarEntry;
            Parked.OnFoot = () => CarEntry.State == CarEntry.Phase.OnFoot && (BikeEntry == null || BikeEntry.State == BikeEntry.Phase.OnFoot);
            Parked.Hour = () => City.Look != null ? City.Look.ClockHour : 12.0;
            foreach (var spot in CarSpots) Parked.Reserved.Add(new Vector3((float)spot.X, (float)spot.Z, 7f));
            foreach (var start in Starts) Parked.Reserved.Add(new Vector3((float)start.X, (float)start.Z, 6f));
            foreach (var bike in BikeCity.Spots) Parked.Reserved.Add(new Vector3((float)bike.X, (float)bike.Z, 5f));
            foreach (var (dx, dz) in AmmoBoxes) Parked.Reserved.Add(new Vector3((float)(Starts[0].X + dx), (float)(Starts[0].Z + dz), 4f));
            for (float z = ReservedFromZ; z <= ReservedToZ; z += 8f) Parked.Reserved.Add(new Vector3(ReservedX, z, 7f));
            Parked.Reserved.AddRange(ShopHost.ParkingReserved()); // lane respray-shop: Slant Motor Works' kerb
            Parked.Reserved.AddRange(GarageHost.ParkingReserved()); // lane garages: the kerb in front of each lock-up
            Parked.Reserved.AddRange(CarDealerHost.ParkingReserved()); // lane car-dealer: the kerb in front of the lot's sell bay
            Parked.Reserved.Add(StationLotReserved()); // lane car-dealer: the kerb a car fetched to the station lot drives out over
            Parked.Taken += car => { if (!Cars.Contains(car)) Cars.Add(car); };
            Parked.Begin(QualityTiers.Current);
            // BACKLOG 82: now and then a kerb car pulls out into the traffic (GameSystems' hook: HIGH and MEDIUM)
            if (Runner != null) Runner.PullOut = () => Parked != null && Parked.Ready ? Parked.PullOut(Runner) : (bool?)null;
        }

        /// <summary>Both kerbs of downtown.v2.0 (x 298.6 and 307.7) from z 255 to 340 stay free of parked cars: the route's car legs use them.</summary>
        /// <summary>The ammo boxes, from the spawn (JS metres): the browser's three (combat/index.js).</summary>
        static readonly (double, double)[] AmmoBoxes = { (0.0, 3.0), (0.0, -15.0), (33.0, 19.0) };

        public const float ReservedX = 303.2f, ReservedFromZ = 255f, ReservedToZ = 340f;

        /// <summary>Drops a car out of the physics while it stands unused far off, and back in when the player comes near and its street is there.</summary>
        void RestCars()
        {
            Vector3 me = Motor.transform.position;
            for (int i = CarEntry.Cars.Count - 1; i >= 0; i--)
            {
                var car = CarEntry.Cars[i];
                if (car == null || car.Rig == null || car == CarEntry.Car) continue;
                Vector3 to = car.Model.position - me;
                float far = new Vector2(to.x, to.z).magnitude;
                if (car.enabled && far > RestBeyond && car.Rig.Body.linearVelocity.sqrMagnitude < 0.25f)
                {
                    car.enabled = false;
                    car.Rig.Body.isKinematic = true;
                }
                else if (!car.enabled && far < WakeWithin && Physics.Raycast(car.Model.position + Vector3.up * 1.5f, Vector3.down, 4f, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore))
                {
                    car.Rig.Body.isKinematic = false;
                    car.enabled = true;
                }
            }
        }

        void Update()
        {
            if (!Ready || Time.timeScale <= 0f) return;
            RestCars();
            if (Saves == null || !Saves.Loading) BackOnTheStreet();
            Hurt();
            WatchKeys();
            Saves?.Tick(!held && Menu != null && !Menu.Open && Menu.ClosedFrame != Time.frameCount
                && (Map == null || !Map.Open && Map.ClosedFrame != Time.frameCount));
        }

        bool keysWereOff;

        /// <summary>Logs the frame the player's keys go off while he stands on foot with nothing holding him (lane playtest-fix: once
        /// he got out of a car he took on the move with no controls); one line when it starts, one when it ends.</summary>
        void WatchKeys()
        {
            if (Motor == null) return;
            bool free = !held && (CarEntry == null || CarEntry.State == CarEntry.Phase.OnFoot && !CarEntry.Diving) && (Jack == null || !Jack.Chasing) && (BikeEntry == null || BikeEntry.State == BikeEntry.Phase.OnFoot) && (BreakIn == null || !BreakIn.Busy);
            bool off = free && Motor.enabled && !Motor.readDevices;
            if (off == keysWereOff) return;
            keysWereOff = off;
            Debug.LogWarning(off ? $"[session] the player is on foot and free but his keys are off (jack {Jack?.Driver}, claim {OpenCity.Player.EntryClaims.Engaged})" : "[session] the player's keys are back");
        }

        PlayerCar injuring;

        /// <summary>The vitals' sources so far: crashes of the car the player drives, and F8 (a debug hit, development builds). Zero
        /// health: <see cref="DownedPlayer"/> (the DOWN screen, the hospital).</summary>
        void Hurt()
        {
            var car = Car != null && CarEntry.State == CarEntry.Phase.Seated ? Car : null;
            if (car != injuring)
            {
                if (injuring != null) injuring.Impact -= OnImpact;
                injuring = car;
                Injury.Clear();
                if (car != null) car.Impact += OnImpact;
            }
            var kb = Keyboard.current;
            Downed?.Tick(!held && kb != null && kb.f8Key.wasPressedThisFrame, Time.deltaTime);
            if (fadeOverlay != null)
            {
                // wasted (Downed) or busted (the police's fade): whichever is darker
                float fade = Mathf.Max(Mathf.Max(Mathf.Max(Downed != null ? Downed.Fade : 0f, Police != null ? Police.Fade : 0f), Outfit != null ? Outfit.Fade : 0f), Mathf.Max(Mathf.Max(Saves != null ? Saves.Fade : 0f, Shops != null ? Shops.Fade : 0f), Mathf.Max(Garages != null ? Garages.Fade : 0f, Dealer != null ? Dealer.Fade : 0f)));
                bool black = fade > 0.001f;
                fadeOverlay.style.display = black ? UnityEngine.UIElements.DisplayStyle.Flex : UnityEngine.UIElements.DisplayStyle.None;
                if (black) fadeOverlay.style.opacity = fade;
            }
            if (downScreen != null)
            {
                float shown = Downed != null ? Downed.Screen : 0f;
                downScreen.style.display = shown > 0.001f ? UnityEngine.UIElements.DisplayStyle.Flex : UnityEngine.UIElements.DisplayStyle.None;
                if (shown > 0.001f) downScreen.style.opacity = shown;
            }
        }

        /// <summary>Reacting drivers at once by tier (the rest floor it): 1 on MINIMAL, 2 on LOW, 3 above.</summary>
        public static int DriversFor(string tier) => tier == "MINIMAL" ? 1 : tier == "LOW" ? 2 : 3;

        /// <summary>The DOWN screen: a dark red wash, "DOWN" large in the middle and the hospital transport under it.</summary>
        static UnityEngine.UIElements.VisualElement DownScreen()
        {
            var root = new UnityEngine.UIElements.VisualElement { name = "down-screen", pickingMode = UnityEngine.UIElements.PickingMode.Ignore };
            root.style.position = UnityEngine.UIElements.Position.Absolute;
            root.style.left = 0; root.style.top = 0; root.style.right = 0; root.style.bottom = 0;
            root.style.backgroundColor = new Color(0.28f, 0.02f, 0.03f, 0.45f);
            root.style.alignItems = UnityEngine.UIElements.Align.Center;
            root.style.justifyContent = UnityEngine.UIElements.Justify.Center;
            root.style.display = UnityEngine.UIElements.DisplayStyle.None;
            var title = new UnityEngine.UIElements.Label("DOWN") { name = "down-title", pickingMode = UnityEngine.UIElements.PickingMode.Ignore };
            title.style.fontSize = 120;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = new Color(0.93f, 0.2f, 0.18f);
            title.style.letterSpacing = 18;
            title.style.unityTextOutlineColor = new Color(0f, 0f, 0f, 0.85f);
            title.style.unityTextOutlineWidth = 2.5f;
            var line = new UnityEngine.UIElements.Label("Hospital transport") { name = "down-line", pickingMode = UnityEngine.UIElements.PickingMode.Ignore };
            line.style.fontSize = 26;
            line.style.color = new Color(0.95f, 0.9f, 0.88f);
            line.style.marginTop = 6;
            root.Add(title);
            root.Add(line);
            return root;
        }

        /// <summary>The player went down: no controls, the gun away, the police silent, limp (<see cref="Collapse"/>); out of a car
        /// happens at the hospital (off a bike he is thrown at once).</summary>
        void OnDown()
        {
            Hold(true);
            if (Weapons != null && Weapons.Slots != null) Weapons.Slots.Holster();
            downBanner = "";
            downBannerUntil = 0f;
            if (Police != null) Police.Hush(); // no scanner line or shout over the DOWN screen
            Collapse();
        }

        void OnRevived()
        {
            Hold(false);
            downBannerUntil = Time.time + DownBannerSeconds;
        }

        /// <summary>How the player lies on the DOWN screen (lane ragdoll-death): a ragdoll on foot, a slump in a seat.</summary>
        public OpenCity.Combat.PlayerDeathPose DeathPose { get; private set; }
        /// <summary>The push (N s, along his facing) that sends him over as he goes limp on foot.</summary>
        public const float CollapsePush = 16f;
        /// <summary>How far the player has gone down (0 standing, 1 lying or slumped); 0 when he is not down.</summary>
        public float Collapsed => DeathPose != null ? DeathPose.Collapsed : 0f;

        /// <summary>
        /// Zero health (lane ragdoll-death): on foot he goes limp, a ragdoll of his rig on every tier that collapses onto the street or
        /// against the car or the wall beside him; in a car he slumps in the seat (the car rolls on, as no one drives it); on a bike he
        /// is thrown off it limp and the bike falls or rolls on by itself (lane polish-3, <see cref="BikeEntry.ThrowDead"/>).
        /// </summary>
        void Collapse()
        {
            if (Motor == null) return;
            DeathPose = OpenCity.Combat.PlayerDeathPose.For(Motor);
            // lane car-dive: getting up from a dive, he is up at once and goes down from there; lying from one, he stays down
            if (DeathPose.Mode == OpenCity.Combat.PlayerDeathPose.Kind.Rising) DeathPose.FinishRise();
            if (DeathPose.Down) return;
            // walking to a door under the entry's control: he stops there and falls where he is
            if (CarEntry != null && CarEntry.State == CarEntry.Phase.Approach) CarEntry.Cancel();
            // lane polish-3: on a bike he is thrown off it limp and the bike goes on without him; walking to one he stops and falls on
            // foot. Off the bike he is on foot after the hospital: the controls he had on foot come back then.
            if (BikeEntry != null && BikeEntry.State != BikeEntry.Phase.OnFoot)
            {
                var bike = BikeEntry.Bike;
                bool thrown = BikeEntry.ThrowDead(DeathPose);
                if (BikeEntry.State == BikeEntry.Phase.OnFoot)
                {
                    motorRead = Motor.readDevices;
                    Motor.readDevices = false;
                }
                if (thrown)
                {
                    Debug.Log($"[session] down on the {(bike != null ? bike.Data.Id : "bike")}: thrown off it, a ragdoll");
                    return;
                }
            }
            bool seated = CarEntry != null && CarEntry.State != CarEntry.Phase.OnFoot || BikeEntry != null && BikeEntry.State != BikeEntry.Phase.OnFoot;
            if (seated)
            {
                var seat = Car != null && Car.Model != null ? Car.Model : Bike != null ? Bike.transform : null;
                DeathPose.Slump(seat);
                Debug.Log($"[session] down in the seat of the {(Car != null ? Car.Data.Id : Bike != null ? Bike.Data.Id : "vehicle")}: slumped");
                return;
            }
            Vector3 facing = Motor.Animator != null ? Motor.Animator.transform.forward : Motor.transform.forward;
            facing = Vector3.ProjectOnPlane(facing, Vector3.up).normalized;
            if (DeathPose.Fall(facing * CollapsePush)) Debug.Log("[session] down on foot: ragdoll");
            else Debug.LogWarning("[session] down on foot without a ragdoll: " + DeathPose.Problem);
        }

        /// <summary>Upright again (at the hospital, with the screen black): the animated rig back.</summary>
        void StandUp()
        {
            if (DeathPose != null) DeathPose.Restore();
        }

        void DownHud(OpenCity.Hud.HudModel m)
        {
            if (Downed != null && Downed.Down) m.VehiclePrompt = ""; // no "F Enter" over the DOWN screen
            m.PageOpen = PageOpen; // lane polish-3: nor under the pause menu, its pages or the map
            if (downBanner.Length == 0 || Downed == null) return;
            if (!Downed.Down && Time.time > downBannerUntil) { downBanner = ""; return; }
            if (Downed.State == DownedPlayer.Phase.FadeIn || !Downed.Down) { m.Report = downBanner; m.ReportFailed = true; }
        }

        /// <summary>The screen is black: <see cref="HospitalTrip"/> (the nearest hospital, the bill, the wanted level cleared).</summary>
        void AtHospital()
        {
            if (Hospital == null)
                Hospital = new HospitalTrip
                {
                    Motor = Motor, Entry = CarEntry, Bike = () => Bike, Wallet = Wallet, Police = Police, Crime = Crime,
                    Js = p => City.Js(p), Ground = (x, z) => City.Ground(x, z),
                };
            StandUp();
            Hospital.Arrive();
            if (Hospital.LeftCar != null && Hospital.LeftCar == heldCar) heldCar = null;
            LastHospital = Hospital.Last;
            LastBill = Hospital.LastBill;
            downBanner = "DOWN · Hospital bill $" + LastBill;
        }

        void OnImpact(int crash, double deltaV)
        {
            // the traffic car he hit: its driver honks, gets out angry or drives off (not a street prop's crash: those count down from -1)
            if (Drivers != null && injuring != null && crash >= 0) Drivers.Rammed(injuring, deltaV);
            double hurt = Injury.Report(crash, deltaV);
            if (hurt > 0) Vitals.Damage(hurt, "crash");
            // a crash is heard by the police near (lane police-perception)
            if (Perception != null && Motor != null) Perception.Crash(Motor.transform.position, deltaV);
        }

        /// <summary>"E  Stop call" by a caller, else a shop's ("E  Shop · Wren Corner Market", lane respray-shop), else "E  Change clothes"
        /// by a wardrobe (lane police-perception).</summary>
        string CallOrWardrobe()
        {
            string call = Crime != null ? Crime.Prompt : "";
            if (call.Length > 0) return call;
            string shop = Shops != null ? Shops.PromptNow : "";
            if (shop.Length > 0) return shop;
            string dealer = Dealer != null ? Dealer.PromptNow : ""; // lane car-dealer: the lot's booth and its sell bay
            if (dealer.Length > 0) return dealer;
            string impound = Garages != null ? Garages.PromptNow : ""; // lane garages: the impound counter at the station
            if (impound.Length > 0) return impound;
            return Outfit != null ? Outfit.PromptNow : "";
        }

        /// <summary>The player walks the street in play: on foot (no car, no bike), the pause menu shut and not shut by this frame's key.</summary>
        bool OnFootInPlay() =>
            CarEntry != null && CarEntry.State == CarEntry.Phase.OnFoot && !CarEntry.Diving && (BikeEntry == null || BikeEntry.State == BikeEntry.Phase.OnFoot)
            && (Menu == null || !Menu.Open && Menu.ClosedFrame != Time.frameCount)
            && (Menu == null || Menu.Controls == null || !Menu.Controls.Open && Menu.Controls.ClosedFrame != Time.frameCount)
            && (Map == null || !Map.Open && Map.ClosedFrame != Time.frameCount)
            && (Shops == null || !Shops.Busy)
            && (Garages == null || !Garages.Busy)
            && (Dealer == null || !Dealer.Busy);

        string EdgeNotice()
        {
            Rigidbody body = Runner.PlayerBody;
            Vector2 at = City.Js(Motor.transform.position);
            Vector3 v = body != null ? body.linearVelocity : Motor.Velocity;
            return Edge.Near(at.x, at.y, -v.x, v.z) ? CityEdge.Notice : "";
        }

        /// <summary>Times the player was put back on the street after falling through it.</summary>
        public int Rescues { get; private set; }
        Vector2 goodAt;
        bool good;

        /// <summary>
        /// The city's ground is a sheet with nothing under it. Whatever gets the player or the vehicle off it, nobody falls for
        /// ever: with no ground below, back to the last place that had some.
        /// </summary>
        void BackOnTheStreet()
        {
            Transform mine = Car != null ? Car.Model : Bike != null ? Bike.transform : Motor.transform;
            Vector3 at = mine.position;
            const int mask = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask;
            if (Physics.Raycast(at + Vector3.up * 0.4f, Vector3.down, out RaycastHit under, 60f, mask, QueryTriggerInteraction.Ignore) && !under.collider.transform.IsChildOf(mine))
            {
                if (under.distance < 1.5f) { goodAt = City.Js(at); good = true; }
                return;
            }
            if (!good || CarEntry.State is not (CarEntry.Phase.OnFoot or CarEntry.Phase.Seated) || BikeEntry.State is not (BikeEntry.Phase.OnFoot or BikeEntry.Phase.Riding)) return;
            Vector3 ground = City.Ground(goodAt.x, goodAt.y);
            Rescues++;
            Debug.LogWarning(FormattableString.Invariant($"[session] no street under the {(Car != null ? Car.Data.Id : Bike != null ? Bike.Data.Id : "player")} at JS ({City.Js(at).x:0.0}, {City.Js(at).y:0.0}), y {at.y:0.0}: back to ({goodAt.x:0.0}, {goodAt.y:0.0})"));
            if (Car != null) Car.Place(ground + Vector3.up * 0.1f, Upright(mine));
            else if (Bike != null) Bike.Place(ground + Vector3.up * 0.05f, Upright(mine));
            else Motor.Teleport(ground + Vector3.up * 0.05f, mine.eulerAngles.y);
        }

        static Quaternion Upright(Transform t)
        {
            Vector3 f = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            return f.sqrMagnitude < 1e-4f ? Quaternion.identity : Quaternion.LookRotation(f, Vector3.up);
        }

        void OnDestroy()
        {
            if (injuring != null) injuring.Impact -= OnImpact;
            Saves?.Dispose();
            struggle?.Dispose();
            if (City?.Origin != null) City.Origin.Shifted -= OnShifted;
            if (Smash != null) Destroy(Smash.gameObject); // a root of the city scene, not our child
            if (Active == this) Active = null;
        }
    }
}
