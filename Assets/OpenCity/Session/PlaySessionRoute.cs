using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GameSystems.Traffic;
using OpenCity.Look;
using OpenCity.Missions;
using OpenCity.Player;
using OpenCity.Smoke;
using OpenCity.Tiers;
using OpenCity.TwoWheel.Ride;
using OpenCity.Vehicles;
using OpenCity.Weapons;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace OpenCity.Session
{
    /// <summary>
    /// Smoke route play-session: a player's first quarter of an hour, in the session the game itself starts (<see cref="PlaySession.Begin"/>)
    /// and by Input System events only. On foot along the kerb, the pause menu, into a car with F, round two blocks through the
    /// traffic and its signals, out again, across the street between the cars, onto the motorcycle, 2 km round the edge of the district (the
    /// floating origin shifts), off it, and Corner Courier from its ring to the drop in the car. Before that, the
    /// cost of each system: windows at the start spot with one of them off.
    /// Fails (exit 10) when a step does not happen, the player's vehicle crashes or ends up in a traffic car, a traffic car stands for
    /// 150 s, a street near the player is not loaded in time or the mission does not pay $115; exit 1 on any exception or error in the log.
    /// Last, a carjack: a traffic car that stands near the player is held there, the player is set down beside it, walks to its
    /// driver's door, F pulls the driver out (he runs off as a pedestrian), drives it a few metres and leaves it parked; the carjack
    /// must give a star once the first call goes through (the wanted level is cleared of the shots' heat first: the driver, at least,
    /// calls it in). Before it, a witness's call stopped: a threat near a walker in sight, the walker reacts and takes the phone out (the
    /// marker over them, the HUD's call bar), the player runs up and E stops the call.
    /// Then (BACKLOG 12, 14) a gun aimed at a traffic driver: hands up, out and running at the door, the car left running and taken without a pull; and the player down with a star: the DOWN screen, the nearest hospital, the $75 bill, no stars.
    /// Before the last (BACKLOG 18, 30): a kerb lined with parked cars, F at a locked one breaks its window (the alarm when it has one,
    /// the break-in reported), the player gets in and drives it off its slot.
    /// Runs only through tools/play-smoke.mjs (it passes --via=play-smoke; exit 2 without): one's own leg while working on it, --legs=dealer (with the
    /// legs it needs, <see cref="Needs"/>), and everything once per game version (tools/version-run.mjs).
    /// Groups (lane polish-3): the whole route ran past the 1800 s job limit on HIGH, so it runs in named groups, --groups=core (the
    /// default), bike, mission, objectives, police, vehicles, street, shops, a list of them (core,police) or all; see <see cref="Groups"/>.
    /// The legs keep their order whatever the groups; a group sets up what it needs (mission drives the hatch over first, bike starts
    /// on the far sidewalk so the crossing runs).
    /// Options: --legs=KEY,KEY or --groups=NAME,NAME (above), --skip=rebind,walk,settings,save,weapons,harm,mug,deaths,polish,car,map,upright,bike,mission,witness,jack,police,evade,escalate,crew,jackmove,drivers,wreck,parked,doors,indicators,smash,lampwalk,trees,trees-traffic,bike-smash,fallen-prop,garages,models,death,weather,shops,costs (parts left out of the groups run), --ride-lanes=ID,ID (the lanes the ride goes by), --ride-mps=N (its cruise, 15), --load-radius=M (tiles load within it; less than the session's 640 and they come and go on the ride), --costs-frames=N (120) and --costs-rounds=N (3).
    /// </summary>
    public static partial class PlaySessionRoute
    {
        public const string Name = "play-session";
        public const int FailCode = 10;
        const string South = "lane:downtown.v2.0#2:f0", North = "lane:downtown.v2.0#2:b0", West = "lane:downtown.u3.0#1:b0", DropLane = "lane:downtown.v3.0#0:b0", FarLanes = "lane:arterial.ns#13:b0,lane:arterial.ew#9:f0,lane:downtown.v4.0#1:f0";
        /// <summary>The kerb strip across the street, beside the northbound lane.</summary>
        const double FarKerbX = 307.75;
        /// <summary>The far pavement's inner walking line, clear of the kerb's lamps and trees (lane smoke-flakes).</summary>
        const double InnerWalkX = 311.0;
        /// <summary>The parked leg's kerb: at least this far before the end of its lane first, behind no queue at the junction's red (m).</summary>
        const double KerbQueueRoomM = 45.0;
        /// <summary>How far ahead (s) the test rider reads the motorcycle's heading from its turn rate at cruise speed.</summary>
        const float RideLeadS = 0.35f;

        /// <summary>
        /// The route's groups and the leg keys each runs (HIGH; the budget is 5 min a group, and tools/play-smoke.mjs
        /// prints the seconds of each leg). core: the start, the controls sheet, the rebind page (get-in on G through the car leg), costs, walk and settings, quick-save, weapons, harm and the mugging, polish, the deaths (two walkers shot and one run over, settled ragdolls close up), the drive with its
        /// map, the car upright, death, the weather; bike: the crossing and the 2 km ride; mission: the drive to the far kerb and Corner Courier with its save
        /// checks; objectives: the guard, the follow, the survive, the rival and the lose-the-police of Glass Invoice and Last Address; police: the witness, carjack, police, evading, escalation, the helicopter's rotor, a police crew shot down and a car taken on the move; vehicles: driver reactions, the
        /// wreck, parked cars, doors and passengers, indicators, a car stored in a garage and loaded back (lane garages), and the Linden, Skarv and Tolvan each parked, driven, ridden in and left (lane car-models); street: street props knocked down, a lamp solid to the player on foot, trees, trunks, bike and fallen-prop checks; shops: Slant Motor Works' respray and Wren Corner Market's counter, then Wren Flat Motors (a used Mote bought, a stolen SUV sold, a cash blip; lane car-dealer).
        /// </summary>
        public static readonly (string Name, string[] Keys)[] Groups =
        {
            ("core", new[] { "controls", "rebind", "costs", "walk", "settings", "save", "weapons", "harm", "mug", "polish", "deaths", "car", "map", "upright", "death", "weather" }),
            ("bike", new[] { "bike" }),
            ("mission", new[] { "car", "mission", "mission-save" }),
            ("objectives", new[] { "objectives" }),
            ("police", new[] { "witness", "jack", "police", "evade", "escalate", "rotor", "crew", "jackmove" }),
            ("vehicles", new[] { "drivers", "wreck", "parked", "doors", "indicators", "garages", "models" }),
            ("street", new[] { "smash", "lampwalk", "trees", "trees-traffic", "bike-smash", "fallen-prop" }),
            ("shops", new[] { "shops", "dealer" }),
        };

        /// <summary>The leg keys to leave out for <paramref name="groups"/> (comma list, or all; null: core) and the user's own --skip; null when a group is unknown.</summary>
        public static HashSet<string> SkipFor(string groups, string skip, out string[] chosen)
        {
            var names = (string.IsNullOrWhiteSpace(groups) ? "core" : groups).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(n => n.Trim().ToLowerInvariant()).ToArray();
            if (names.Contains("all")) names = Groups.Select(g => g.Name).ToArray();
            chosen = names;
            var keep = new HashSet<string>();
            foreach (string name in names)
            {
                int i = Array.FindIndex(Groups, g => g.Name == name);
                if (i < 0) return null;
                keep.UnionWith(Groups[i].Keys);
            }
            var left = new HashSet<string>(Groups.SelectMany(g => g.Keys).Where(k => !keep.Contains(k)));
            foreach (string key in (skip ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(k => k.Trim()))
            {
                left.Add(key);
                // the older keys the user gives still leave out what they did: save the mission's save checks, polish the rotor's close
                // shot (a group left out does not: the mission group checks its saves without the quick-save leg of core)
                if (key == "save") left.Add("mission-save");
                if (key == "polish") left.Add("rotor");
            }
            return left;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => SmokeRoutes.Register(Name, ctx => PlaySession.Flat(new Play(ctx).Run()));

        /// <summary>What a ready session lacks (nothing, when the start is sound).</summary>
        public static IEnumerable<string> Missing(PlaySession s)
        {
            if (s.Motor == null || !s.Motor.enabled || !s.Motor.readDevices) yield return "the player on foot has no controls";
            else if (!s.Motor.Grounded) yield return "the player does not stand on the ground";
            if (s.Follow == null || !s.Follow.enabled) yield return "the on-foot camera is off";
            if (s.Cars.Count != 3 || s.Cars.Any(c => c == null || c.Model == null)) yield return $"{s.Cars.Count(c => c != null)} of 3 cars are parked";
            if (PlayerBike.All.Count != BikeCity.Spots.Length) yield return $"{PlayerBike.All.Count} of {BikeCity.Spots.Length} bikes are parked";
            if (s.Runner == null || s.Runner.Traffic == null || s.Runner.Traffic.Count == 0) yield return "there is no traffic";
            if (s.Crowd == null || !s.Crowd.Running || s.Crowd.Visible == 0) yield return "there are no pedestrians";
            if (s.Missions == null || s.Missions.Director == null || !s.Missions.Director.Offered().Any()) yield return "no mission is offered";
            if (s.Missions == null || s.Missions.Panel == null || s.Missions.Redraws == 0) yield return "the HUD is not drawn";
            if (s.City.Look == null || !s.City.Look.Ready) yield return "the city's look is not on";
            if (s.Weapons == null) yield return "the player has no weapons";
        }

        /// <summary>Esc opens the menu and time stands still with it; Esc closes it.</summary>
        public static IEnumerator Pause(PlaySession session, BikeRouteRig rig, SmokeRouteContext ctx, string shot)
        {
            yield return rig.Tap(Key.Escape);
            if (!session.Menu.Open || Time.timeScale != 0f) { ctx.Fail(FailCode, "Esc did not pause the game"); yield break; }
            double sim = session.Runner.SimTime;
            Vector3 at = session.Motor.transform.position;
            rig.Keys(Key.D);
            for (int i = 0; i < 30; i++) yield return null;
            rig.Keys();
            for (int i = 0; i < 3; i++) yield return null;
            if (session.Runner.SimTime != sim || (session.Motor.transform.position - at).magnitude > 0.001f) ctx.Fail(FailCode, "the game went on while paused");
            yield return rig.Shot(shot);
            yield return rig.Tap(Key.Escape);
            if (session.Menu.Open || Time.timeScale != 1f) ctx.Fail(FailCode, "Esc did not close the pause menu");
        }

        /// <summary>
        /// Lane audio-mix: Esc, down to Settings and Enter opens the settings page (a level per bus of the mix, mute, look
        /// sensitivity, invert Y, field of view); Left takes the master a step down and Right back up, the listener staying at 0
        /// in this automated run; Esc goes back to the first page and Esc closes the menu.
        /// </summary>
        public static IEnumerator Settings(PlaySession session, BikeRouteRig rig, SmokeRouteContext ctx, string shot)
        {
            var menu = session.Menu;
            yield return rig.Tap(Key.Escape);
            if (!menu.Open) { ctx.Fail(FailCode, "Esc did not open the pause menu"); yield break; }
            for (int i = 0; i < 6 && menu.Selected != PauseMenu.SettingsItem; i++) yield return rig.Tap(Key.DownArrow);
            yield return rig.Tap(Key.Enter);
            if (!menu.OnSettings) { ctx.Fail(FailCode, $"Enter on '{menu.Selected}' did not open the settings page"); yield break; }
            string bus = PauseMenu.BusItem(GameSystems.Soundscape.MixBus.Master);
            if (menu.Selected != bus) { ctx.Fail(FailCode, $"the settings page opened on '{menu.Selected}', not the master volume"); yield break; }
            float was = (float)OpenCity.Audio.AudioMix.Levels.Level(GameSystems.Soundscape.MixBus.Master);
            yield return rig.Tap(Key.LeftArrow);
            float now = (float)OpenCity.Audio.AudioMix.Levels.Level(GameSystems.Soundscape.MixBus.Master);
            string shown = menu.Value(bus);
            if (Mathf.Abs(now - (was - 0.1f)) > 0.01f || shown == null || !shown.Contains(Mathf.RoundToInt(now * 100f) + " %"))
                ctx.Fail(FailCode, FormattableString.Invariant($"Left on the master volume: {was:0.00} to {now:0.00}, the row shows '{shown}'"));
            if (AudioListener.volume != 0f) ctx.Fail(FailCode, FormattableString.Invariant($"an automated run is audible: the listener at {AudioListener.volume:0.00} after a volume change"));
            // down to the field of view, the last row with a value: the whole page is drawn in the shot
            for (int i = 0; i < 16 && menu.Selected != PauseMenu.FovItem; i++) yield return rig.Tap(Key.DownArrow);
            yield return rig.Shot(shot);
            for (int i = 0; i < 16 && menu.Selected != bus; i++) yield return rig.Tap(Key.UpArrow);
            yield return rig.Tap(Key.RightArrow);
            if (Mathf.Abs((float)OpenCity.Audio.AudioMix.Levels.Level(GameSystems.Soundscape.MixBus.Master) - was) > 0.01f) ctx.Fail(FailCode, "Right did not put the master volume back");
            yield return rig.Tap(Key.Escape);
            if (!menu.Open || menu.OnSettings) ctx.Fail(FailCode, "Esc on the settings page did not go back to the first page");
            yield return rig.Tap(Key.Escape);
            if (menu.Open || Time.timeScale != 1f) ctx.Fail(FailCode, "Esc did not close the pause menu");
            if (AudioListener.volume != 0f) ctx.Fail(FailCode, "an automated run is audible after the settings page");
        }

        sealed partial class Play
        {
            readonly SmokeRouteContext ctx;
            readonly BikeRouteRig rig;
            readonly List<string> log = new List<string>();
            readonly CultureInfo inv = CultureInfo.InvariantCulture;
            readonly HashSet<string> skip;
            readonly string[] groups;
            PlaySession s;
            SessionMeter meter;
            string costs = "null";
            float rode, drove;
            int impacts, reds;
            bool reboundShot;

            public Play(SmokeRouteContext ctx)
            {
                this.ctx = ctx;
                rig = new BikeRouteRig(ctx) { Tag = "session" };
                string legs = ctx.Option("legs"); // lane test-diet (PlaySessionRoute.Legs.cs)
                skip = legs != null ? SkipForLegs(legs, out groups) : SkipFor(ctx.Option("groups"), ctx.Option("skip"), out groups);
            }

            bool Failed => ctx.Problem != null;

            void Fail(string problem)
            {
                Vector2 js = s != null && s.Motor != null ? s.City.Js(s.Motor.transform.position) : default;
                string text = FormattableString.Invariant($"{meter?.Phase}: {problem} (player at JS {js.x:0.0}, {js.y:0.0})");
                Debug.LogWarning("[session] " + text);
                log.Add("FAIL " + text);
                ctx.Fail(FailCode, text);
            }

            void Say(string what)
            {
                log.Add(what);
                Debug.Log("[session] " + what);
            }

            IEnumerator Shot(string name)
            {
                yield return rig.Shot("play-" + name);
                meter?.Skip();
            }

            public IEnumerator Run()
            {
                if (Refusal(ctx.Option("via")) is string refused) { ctx.Fail(RefusedCode, refused); yield break; }
                if (skip == null && ctx.Option("legs") != null) { ctx.Fail(FailCode, $"--legs={ctx.Option("legs")}: not legs of {string.Join(", ", Groups.SelectMany(g => g.Keys).Distinct())}"); yield break; }
                if (skip == null) { ctx.Fail(FailCode, $"--groups={ctx.Option("groups")}: not a group of {string.Join(", ", Groups.Select(g => g.Name))} or all"); yield break; }
                rig.LiveInput();
                // the saves go beside the run's results, an empty folder each run (never the player's own)
                string saves = System.IO.Path.Combine(ctx.OutDir, "saves");
                if (System.IO.Directory.Exists(saves))
                    foreach (string slot in GameSystems.Saves.SaveStore.Slots)
                        System.IO.File.Delete(System.IO.Path.Combine(saves, slot + GameSystems.Saves.SaveStore.Extension));
                s = PlaySession.Begin(new PlaySession.Options { Unattended = true, Night = rig.Float("night", 0f), Hour = rig.Float("hour", -1f), LoadRadius = rig.Float("load-radius", PlaySession.LoadRadius), SaveFolder = saves });
                for (float until = Time.realtimeSinceStartup + 180f; !s.Ready && s.Problem == null && Time.realtimeSinceStartup < until;) yield return null;
                if (!s.Ready) { ctx.Fail(s.Code != 0 ? s.Code : FailCode, s.Problem ?? "the session was not ready in 180 s"); yield break; }
                rig.Motor = s.Motor;
                rig.Feet = s.Feet;
                rig.Cam = s.City.Cam;
                rig.Entry = s.BikeEntry;
                rig.Probe = s.Motor.gameObject.AddComponent<BikeProbe>();
                rig.Probe.entry = s.BikeEntry;
                meter = SessionMeter.Create(s);
                Say($"groups: {string.Join(",", groups)} (left out: {string.Join(",", skip.OrderBy(k => k))})");
                meter.Begin("stand");
                yield return rig.Seconds(1.5f);
                foreach (string missing in Missing(s)) Fail(missing);
                yield return Shot("01-start");
                if (!Failed && s.Pickups != null && s.Pickups.Count > 0) yield return AmmoBox();
                if (!Failed) yield return Vitals();
                if (!Failed && !skip.Contains("controls")) yield return ControlsLeg(); // lane controls-sheet (PlaySessionRoute.Controls.cs)
                if (!Failed && !skip.Contains("rebind")) yield return RebindLeg(); // BACKLOG 76 (PlaySessionRoute.Controls.cs)
                if (!Failed && !skip.Contains("costs")) yield return Costs();
                if (!Failed && !skip.Contains("walk")) yield return Walk();
                if (!Failed && !skip.Contains("save")) yield return QuickSaveLoad();
                if (!Failed && !skip.Contains("weapons")) yield return Arms();
                // the police wait for their own leg from here on (it switches them on): the kill in the harm step, and walkers the
                // drive or the ride knock down (an assault each), would bring a unit to arrest the player mid-leg
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = false; }
                if (!Failed && !skip.Contains("weapons") && !skip.Contains("harm")) yield return AmongCalmWalkers(Harm);
                // lane mugging (PlaySessionRoute.Mugging.cs): sets itself up (the pistol drawn, a calm street away from any gunfire), so it
                // runs with or without the weapons and harm legs
                if (!Failed && !skip.Contains("mug")) yield return Mug();
                if (!Failed && !skip.Contains("deaths")) yield return AmongCalmWalkers(Deaths); // lane limp-green (PlaySessionRoute.Deaths.cs)
                // the shots (and the people hurt) may have made the player wanted: the police would come for him on the drive, the ride and the mission. The
                // police leg starts from the carjack's own star.
                if (s.Crime != null && s.Crime.Stars > 0) { Say(Wanted("weapons") + ": cleared before the drive"); s.Crime.Level.Clear(); }
                // a driver the shots made bail out leaves his car in the lane, beside the hatch's way out (the drive stood 150 s behind
                // one): towed, as the ride, the courier, the carjack and the parked cars do before they start
                Tow("harm");
                if (!Failed && !skip.Contains("polish")) yield return Polish(); // lane polish-3 (PlaySessionRoute.Polish.cs)
                if (!Failed && !skip.Contains("car")) yield return Drive();
                if (!Failed && KeyBindings.Set.AnyChanged) yield return RebindReset(); // BACKLOG 76: the defaults back before upright's G
                if (!Failed && !skip.Contains("car") && !skip.Contains("upright")) yield return Upright();
                if (!Failed && !skip.Contains("bike"))
                {
                    // without the drive the player is still on the start side: over to the far sidewalk, where the drive leaves him,
                    // so the crossing between the cars runs too
                    if (skip.Contains("car")) yield return FarSidewalk();
                    yield return Ride();
                }
                if (!Failed && !skip.Contains("mission")) yield return Courier();
                if (!Failed && !skip.Contains("objectives")) yield return Objectives(); // lane mission-objectives (PlaySessionRoute.Objectives.cs)
                if (s.Harm != null) Say(FormattableString.Invariant($"people hurt so far: {s.Harm.Hits} hits, {s.Harm.CarHits} by cars (the player's and traffic), {s.Harm.Downs} down, {s.Harm.GotUp} got up, {s.Harm.Kills} killed, {s.Harm.Ragdolls} ragdolls, {s.Harm.Bodies} bodies lying, {s.Harm.BodiesGone} gone"));
                if (!Failed && !skip.Contains("witness")) yield return WitnessStop();
                if (!Failed && !skip.Contains("jack")) yield return Jack();
                if (!Failed && !skip.Contains("police")) yield return Police();
                if (!Failed && !skip.Contains("evade")) yield return Evade();
                if (!Failed && !skip.Contains("escalate")) yield return Escalate();
                if (!Failed && !skip.Contains("shops")) yield return Shops(); // lane respray-shop (PlaySessionRoute.Shops.cs)
                if (!Failed && !skip.Contains("dealer")) yield return DealerLeg(); // lane car-dealer (PlaySessionRoute.Dealer.cs)
                if (!Failed && !skip.Contains("crew")) yield return CrewDown();
                if (!Failed && !skip.Contains("jack") && !skip.Contains("jackmove")) yield return JackMoving();
                if (!Failed && !skip.Contains("drivers")) yield return Reactions();
                if (!Failed && !skip.Contains("wreck")) yield return Wreck();
                if (!Failed && !skip.Contains("parked")) yield return ParkedLeg();
                if (!Failed && !skip.Contains("doors")) yield return DoorsLeg();
                if (!Failed && !skip.Contains("indicators")) yield return IndicatorsLeg(); // lane pad-indicators (PlaySessionRoute.Indicators.cs)
                if (!Failed && !skip.Contains("smash")) yield return SmashLeg(); // lane smash-props (PlaySessionRoute.Smash.cs)
                if (!Failed && !skip.Contains("lampwalk")) yield return LampWalkLeg(); // lane polish-4 (PlaySessionRoute.LampWalk.cs)
                if (!Failed && !skip.Contains("trees")) yield return TreesLeg(); // lane tree-colliders (PlaySessionRoute.Trees.cs)
                if (!Failed && !skip.Contains("trees-traffic")) yield return TreesTrafficLeg();
                if (!Failed && !skip.Contains("bike-smash")) yield return BikeSmashLeg();
                if (!Failed && !skip.Contains("fallen-prop")) yield return FallenPropLeg();
                if (!Failed && !skip.Contains("garages")) yield return GaragesLeg(); // lane garages (PlaySessionRoute.Garages.cs)
                if (!Failed && !skip.Contains("models")) yield return ModelsLeg(); // lane car-models (PlaySessionRoute.Models.cs)
                if (!Failed && !skip.Contains("death")) yield return Death();
                if (!Failed && !skip.Contains("weather")) yield return WeatherLeg();
                rig.Release();
                meter.Begin("end");
                yield return rig.Seconds(1f);
                Judge();
            }

            void Judge()
            {
                if (meter.ExceptionCount + meter.ErrorCount > 0) ctx.Fail(1, $"{meter.ExceptionCount} exceptions and {meter.ErrorCount} errors in the log: " + string.Join("; ", meter.Errors));
                if (meter.BadFrames > 0) Fail($"{meter.BadFrames} frames with the player nowhere or under the street");
                if (s.Rescues > 0) Fail($"the player fell through the street {s.Rescues} times");
                if (meter.OverlapFrames > 0) Fail($"{meter.OverlapFrames} frames with a traffic car in the player's vehicle: " + meter.Overlaps[0]);
                foreach (string wait in meter.LongWaits) Say("traffic " + wait);
                foreach (string hold in meter.GreenHolds) Say("traffic green hold " + hold);
                if (meter.Stuck.Count > 0) Fail($"{meter.Stuck.Count} traffic cars stood {SessionMeter.StuckSeconds:0} s: " + meter.Stuck[0]);
                if (meter.LateFrames > 0) Fail($"{meter.LateFrames} frames with a tile within {SessionMeter.StreamMetres:0} m not loaded: " + meter.Late[0]);
                if (impacts > 0) Fail($"the player's car crashed {impacts} times");
                ctx.Json = string.Format(inv, "{{\"tier\":\"{0}\",\"droveM\":{1:0},\"rodeM\":{2:0},\"impacts\":{3},\"redsWaited\":{4},\"steps\":[{5}],\"costs\":{6},\"meter\":{7}}}",
                    QualityTiers.Current, drove, rode, impacts, reds, string.Join(",", log.Select(BikeRouteRig.Quote)), costs, meter.Json());
                Debug.Log("[session] result " + ctx.Json);
            }

            /// <summary>Cars the drivers left in the road (bailed out at a gun or shots) towed away before a leg that wants the street.</summary>
            void Tow(string leg)
            {
                int towed = s.Drivers != null ? s.Drivers.TowAll() : 0;
                if (towed > 0) Say($"{leg}: towed {towed} car(s) the drivers left in the road");
            }

            /// <summary>Lane flakes-2: a blast leaves traffic cars dead or burning, halted in their lane for good while the player is near
            /// (the queue behind one held the parked leg's pull-out 40 s): towed, and a wreck an exploded traffic car left in a lane taken away.</summary>
            void ClearWrecks(string leg)
            {
                int towed = s.Wrecks != null ? s.Wrecks.TowDead() : 0, gone = 0;
                foreach (var c in s.Cars.ToList())
                {
                    if (c == null || c.Burn == null || !c.Burn.Exploded || c.Model == null || s.CarEntry.Car == c) continue;
                    Vector2 js = s.City.Js(c.Model.position);
                    var lane = s.Runner.Traffic.NearestLane(js.x, js.y);
                    if (lane == null || TrafficGraph.ProjectArc(lane, js.x, js.y).Distance > TrafficSystem.LaneReach) continue;
                    CarEntry.Unregister(c);
                    s.Cars.Remove(c);
                    UnityEngine.Object.Destroy(c.gameObject);
                    gone++;
                }
                if (towed + gone > 0) Say($"{leg}: towed {towed} dead or burning traffic car(s), {gone} wreck(s) out of the lanes");
            }

            /// <summary>The bike group alone: the player set down on the far sidewalk, where the drive would have left him.</summary>
            IEnumerator FarSidewalk()
            {
                meter.Begin("to-far-sidewalk");
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                s.Motor.Teleport(s.City.Ground(309.6, 296) + Vector3.up * 0.05f, CitySetup.UnityYaw(Math.PI).eulerAngles.y);
                yield return rig.Seconds(1f);
                Say(FormattableString.Invariant($"bike: set down on the far sidewalk at JS ({Me.x:0.0}, {Me.y:0.0})"));
            }

            // ---- on foot ----

            Func<Vector3> Js(double x, double z) => () => s.City.Engine(x, 0, z);

            Vector2 Me => s.City.Js(s.Motor.transform.position);

            /// <summary>Lane polish-1: the ammunition box beside the spawn close up (olive with a yellow band; magenta once in builds).</summary>
            IEnumerator AmmoBox()
            {
                var box = s.Pickups.Box(0);
                var root = s.Motor.transform;
                Quaternion yaw = Quaternion.Euler(0f, root.eulerAngles.y, 0f);
                Vector3 at = Quaternion.Inverse(yaw) * (box.position - root.position);
                Vector3 back = new Vector3(-at.x, 0f, -at.z);
                Vector3 eye = at + (back.sqrMagnitude > 0.01f ? back.normalized : Vector3.back) * 1.2f + Vector3.up * 0.75f;
                yield return rig.SideShot("play-01a-ammo-box", eye, at, 40f, player: true);
                var mat = s.Pickups.BoxMaterialOf(0);
                var band = s.Pickups.StripeMaterialOf(0);
                Say($"ammo box: {mat?.name} ({mat?.shader?.name}), band {band?.name} ({band?.shader?.name})");
                if (mat == null || mat.shader == null || !mat.shader.isSupported || mat.shader.name != "Universal Render Pipeline/Lit") Fail("the ammo box has no URP Lit material: " + mat?.shader?.name);
            }

            IEnumerator Walk()
            {
                meter.Begin("walk");
                Vector2 from = Me;
                yield return rig.WalkTo(Js(295.6, 291), 0.8f, 20f);
                yield return Shot("02-walk");
                float walked = (Me - from).magnitude;
                if (walked < 11f) Fail(FormattableString.Invariant($"walked {walked:0.0} m of 13"));
                yield return Pause(s, rig, ctx, "play-03-paused");
                meter.Skip();
                if (skip.Contains("settings")) yield break;
                yield return Settings(s, rig, ctx, "play-03b-settings");
                meter.Skip();
                Ambience();
            }

            /// <summary>Lane audio-mix: the city's background plays (into the Ambience bus) while the listener stays at 0 in this automated run.</summary>
            void Ambience()
            {
                var a = s.Ambience;
                if (a == null || a.Loop(CityAmbience.Traffic) == null || !a.Loop(CityAmbience.Traffic).isPlaying) { Fail("the city ambience is not playing"); return; }
                var bus = a.Loop(CityAmbience.Traffic).outputAudioMixerGroup;
                Say(FormattableString.Invariant($"ambience in {a.Input.District} at {a.Input.Hour:0.0} h, rain {a.Input.Rain:0.00}: {a.Target} (bus {bus?.name ?? "none"}, listener {AudioListener.volume:0.00})"));
                if (bus == null || bus.name != GameSystems.Soundscape.MixBus.Ambience) Fail($"the ambience plays into {bus?.name ?? "no bus"}, not the Ambience bus");
                if (AudioListener.volume != 0f) Fail("an automated run is audible");
            }

            /// <summary>The right mouse button and the wheel, as <see cref="BikeRouteRig"/> sends the keys.</summary>
            static void Buttons(bool right = false, bool left = false, float scroll = 0f)
            {
                var state = new MouseState { scroll = new Vector2(0f, scroll) };
                if (right) state = state.WithButton(MouseButton.Right);
                if (left) state = state.WithButton(MouseButton.Left);
                if (Mouse.current != null) InputSystem.QueueStateEvent(Mouse.current, state);
            }

            /// <summary>The buttons held for <paramref name="seconds"/> and at least <paramref name="frames"/> frames, sent again every
            /// frame (a state event from the desktop's own mouse would let them go). The frames count too: a screenshot stalls a frame
            /// for a fifth of a second, and a hold measured in game time alone was over in two frames.</summary>
            IEnumerator HoldButtons(float seconds, bool right = false, bool left = false, int frames = 0)
            {
                float end = Time.time + seconds;
                for (int f = 0; Time.time < end || f < frames; f++)
                {
                    Buttons(right, left);
                    yield return null;
                }
            }

            /// <summary>Slots 1-3, the wheel, aim over each shoulder and back, holstered again (BACKLOG 4-5); firing (BACKLOG 6, 10,
            /// 11): pistol shots and a reload, a shotgun blast, a rifle burst, and the crowd within earshot running.</summary>
            IEnumerator Arms()
            {
                meter.Begin("weapons");
                var w = s.Weapons;
                string Now() => FormattableString.Invariant($"slot {w.Slots.Selected} {w.Slots.Current}, aim {s.Follow.aimWeight:0.00} side {s.Follow.aimSide:0.00}, boom {s.Follow.Distance:0.00} m, fov {s.City.Cam.fieldOfView:0.0}, shown {w.Shown}");
                // lane weapon-hold: where the hands are on the gun, the muzzle ahead of the grip hand
                string Pose()
                {
                    var hand = s.Motor.Animator != null ? s.Motor.Animator.GetBoneTransform(HumanBodyBones.RightHand) : null;
                    float ahead = hand != null ? Vector3.Dot(w.MuzzleWorld - hand.position, w.ShownModel != null ? -w.ShownModel.transform.forward : Vector3.zero) : float.NaN;
                    string text = FormattableString.Invariant($"pose {w.Current?.Id} tier {w.Tier.Name}: grip {Vector3.Distance(w.RightPalm, w.GripWorld):0.000} m, support {(w.SupportWeight > 0.99f ? Vector3.Distance(w.LeftPalm, w.SupportWorld).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "free")} m, muzzle {ahead:0.00} m ahead of the hand");
                    if (!(ahead > 0.05f)) Fail("the muzzle is not ahead of the hand: " + text);
                    return text;
                }
                if (!w.Slots.Holstered || w.Shown) Fail("not holstered at the start: " + Now());
                yield return rig.Tap(Key.Digit1);
                yield return rig.Seconds(0.5f);
                if (w.Slots.Current != "kestrel" || !w.Shown) { Fail("1 did not put the pistol in the hand: " + Now()); yield break; }
                yield return Shot("04a-pistol");
                Buttons(right: true);
                yield return rig.Seconds(0.8f);
                if (s.Follow.aimWeight < 0.999f || s.Follow.Distance > 2.8f) Fail("the right button did not aim over the shoulder: " + Now());
                yield return Shot("04b-aim-pistol");
                Say(Pose());
                var ammo = w.CurrentAmmo;
                string Ammo()
                {
                    var a = w.CurrentAmmo;
                    string held = a == null ? "holstered" : FormattableString.Invariant($"{w.Current.Id} {a.Rounds} / {a.Reserve}{(a.Reloading ? " reloading" : "")}");
                    return FormattableString.Invariant($"{held}, shots {w.Shots}, pellets {w.PelletsFired} ({w.PelletHits} hit), dry {w.DryClicks}");
                }
                int heardBefore = s.Crowd != null ? s.Crowd.AlarmsHeard : 0;
                Buttons(right: true, left: true);
                yield return null;
                yield return Shot("04b2-pistol-shot"); // the flash is up for 3 frames
                Buttons(right: true);
                yield return rig.Seconds(0.3f);
                if (w.Shots != 1 || ammo.Rounds != ammo.Capacity - 1) Fail("one press of the trigger did not fire one round: " + Ammo());
                for (int i = 0; i < 2; i++)
                {
                    Buttons(right: true, left: true);
                    yield return null;
                    yield return null;
                    Buttons(right: true);
                    yield return rig.Seconds(0.25f);
                }
                yield return rig.Seconds(0.6f);
                yield return Shot("04b3-pistol-after");
                if (w.Shots != 3) Fail("three presses, not three shots: " + Ammo());
                if (s.Crowd != null)
                {
                    int near = s.Crowd.Near(s.Motor.transform.position, 35f, out int fleeing, out int cowering);
                    Say($"pistol: {Ammo()}; crowd heard {s.Crowd.AlarmsHeard - heardBefore} shots, {near} walkers within 35 m: {fleeing} fleeing, {cowering} cowering; drivers alarmed {(s.Runner != null ? s.Runner.Alarmed : 0)}; decals {ShotEffects.Get().DecalsLive}, sparks {ShotEffects.Get().SparkBursts}, gunshots heard {GunshotAudio.Get().Played}");
                    if (s.Crowd.AlarmsHeard <= heardBefore) Fail("the crowd did not hear the shots");
                    else if (near > 2 && fleeing + cowering == 0) Fail($"{near} walkers within 35 m of three shots and none ran or cowered");
                    if (s.Crime != null) Say(Wanted("pistol"));
                }
                yield return rig.Tap(Key.R);
                if (!ammo.Reloading) Fail("R did not reload: " + Ammo());
                yield return rig.Seconds(1.4f);
                if (ammo.Reloading || ammo.Rounds != ammo.Capacity) Fail("the reload did not fill the magazine: " + Ammo());
                Buttons(right: true, scroll: -120f);
                yield return null;
                Buttons(right: true);
                yield return rig.Seconds(0.6f);
                if (w.Slots.Current != "brant") Fail("the wheel did not take the shotgun: " + Now());
                yield return Shot("04c-aim-shotgun");
                Say(Pose());
                int pellets = w.PelletsFired;
                Buttons(right: true, left: true);
                yield return null;
                yield return Shot("04c2-shotgun-blast");
                Buttons(right: true);
                yield return rig.Seconds(0.3f);
                if (w.PelletsFired - pellets != 9) Fail("the shotgun did not fire nine pellets: " + Ammo());
                yield return rig.Tap(Key.Digit3);
                yield return rig.Seconds(0.8f);
                yield return Shot("04d0-aim-rifle-right");
                Say(Pose());
                yield return rig.Tap(Key.Q);
                yield return rig.Seconds(0.7f);
                if (w.Slots.Current != "corvid" || s.Follow.aimSide > -0.99f) Fail("3 and Q: the rifle over the left shoulder: " + Now());
                yield return Shot("04d-aim-rifle-left");
                int before = w.Shots, frame0 = Time.frameCount;
                float time0 = Time.time;
                yield return HoldButtons(0.3f, right: true, left: true, frames: 20);
                yield return Shot("04d2-rifle-auto");
                yield return HoldButtons(0.3f, right: true, left: true, frames: 20);
                string held = FormattableString.Invariant($"{Time.frameCount - frame0} frames in {Time.time - time0:0.00} s, held {w.TriggerHeld}, left {Mouse.current?.leftButton.isPressed}, aim {w.Aim.Weight:0.00}, mode {w.CurrentAmmo?.Mode}, ready {w.CurrentAmmo?.Ready(w.Clock)}");
                Buttons(right: true);
                yield return rig.Seconds(0.3f);
                // 0.6 s and 40 frames held at 0.086 s a round: 7 at a steady 60 fps, at least 4 at any frame rate (one round a frame at most)
                if (w.Shots - before < 4) Fail("the rifle did not fire automatic: " + Ammo() + "; " + held);
                Say("weapons fired: " + Ammo() + (s.Pickups != null ? $"; ammo boxes taken {s.Pickups.Collected} of {s.Pickups.Count}" : ""));
                Buttons();
                yield return rig.Tap(Key.Q);
                yield return rig.Seconds(0.8f);
                if (s.Follow.aimWeight > 0f || Mathf.Abs(s.City.Cam.fieldOfView - PlayerCamera.Fov) > 0.01f) Fail("the camera did not go back from the aim: " + Now());
                yield return Shot("04e-rifle-hip");
                yield return rig.Tap(Key.Digit3);
                yield return rig.Seconds(0.8f); // put back on the sling first
                if (!w.Slots.Holstered || w.Shown) Fail("3 again did not holster the rifle: " + Now());
                Say("weapons: " + Now());
                meter.Skip();
            }

            /// <summary>
            /// Does the line of fire from <paramref name="me"/> to <paramref name="chest"/> pass near a session car (the hatch parked at
            /// the kerb for the drive)? A rifle round that strays over its roof costs it 0.14 of its health (corvid vehicleDamage), and the
            /// drive then starts in a damaged car: the harm and deaths legs pick no walker behind one.
            /// </summary>
            bool FireNearCar(Vector3 me, Vector3 chest)
            {
                Vector2 a = new Vector2(me.x, me.z), b = new Vector2(chest.x, chest.z), ab = b - a;
                float len2 = ab.sqrMagnitude;
                foreach (var c in s.Cars)
                {
                    if (c == null || c.Model == null || c.Data == null) continue;
                    Vector2 p = new Vector2(c.Model.position.x, c.Model.position.z);
                    float t = len2 > 1e-4f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2) : 0f;
                    if (Vector2.Distance(p, a + ab * t) < c.Data.DimensionsM.z * 0.5f + 1.5f) return true;
                }
                return false;
            }

            /// <summary>The camera (motor yaw and pitch) turned over a few frames so that the crosshair covers <paramref name="at"/>.</summary>
            IEnumerator AimAt(Func<Vector3> at, int frames)
            {
                for (int i = 0; i < frames; i++)
                {
                    var cam = s.City.Cam.transform;
                    Vector3 d = at() - cam.position;
                    if (d.sqrMagnitude > 1e-4f)
                    {
                        d.Normalize();
                        s.Motor.cameraYaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                        s.Motor.cameraPitch = Mathf.Clamp(-Mathf.Asin(d.y), s.Motor.pitchMin, PlayerMotor.PitchMax);
                    }
                    Buttons(right: true);
                    yield return null;
                }
            }

            /// <summary>
            /// Lane npc-damage (BACKLOG 8, 9): a walker held 5-14 m off is shot with the pistol until it falls (a flinch at the first
            /// hit, the fall, the body), and the walkers who cower at it crouch. Fails only when no round of eight hits the person
            /// the crosshair covers.
            /// </summary>
            IEnumerator Harm()
            {
                meter.Begin("harm");
                var harm = s.Harm;
                if (harm == null || s.Crowd == null || !s.Crowd.Running) { Say("harm: no crowd"); yield break; }
                Buttons();
                if (s.Crime != null && s.Crime.Stars > 0) { Say(Wanted("weapons") + ": cleared before the harm"); s.Crime.Level.Clear(); }
                yield return rig.Seconds(1f);
                // the walkers calm down from the weapons' shots; on the calm street (AmongCalmWalkers) there is mostly nothing to wait for
                for (float calm = Time.time + 6f; Time.time < calm; yield return null)
                {
                    s.Crowd.Near(s.Motor.transform.position, 45f, out int fleeing, out int cowering);
                    if (fleeing + cowering == 0) break;
                }
                // lane smoke-flakes: a car that stops in the line of fire (a driver's hands up at the gunfire) can eat a whole round,
                // so a round of eight that hits no one picks another walker once and says what was in the way
                int slot = -1, generation = -1, hits0 = harm.Hits, shots0 = s.Weapons.Shots, kills0 = harm.Kills;
                Transform body = null;
                Vector3 last = Vector3.zero;
                Vector3 Chest()
                {
                    if (body == null) return last; // the body went (a cap, a despawn)
                    var anim = body.GetComponentInChildren<Animator>();
                    var spine = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Chest) : null;
                    return last = spine != null ? spine.position : body.position + Vector3.up * 1.2f;
                }
                bool shownHit = false;
                for (int attempt = 0; attempt < 2 && harm.Hits == hits0; attempt++)
                {
                    OpenCity.Crowd.CrowdBody target = null;
                    int missed = slot;
                    // 5-14 m first; the thin MINIMAL crowd may have no one that near, so after 8 s anyone up to 30 m
                    float start = Time.time, far = 14f;
                    for (float until = Time.time + 20f; target == null && Time.time < until;)
                    {
                        Vector3 me = s.Motor.transform.position;
                        float best = float.PositiveInfinity;
                        far = Time.time - start < 8f ? 14f : 30f;
                        foreach (var r in s.Crowd.NearRigs())
                        {
                            if (r == null || r.Culled || r.Slot == missed) continue;
                            float d = Vector3.Distance(r.transform.position, me);
                            if (d < 5f || d > far || d >= best) continue;
                            int at = s.Crowd.Present(r.Slot, r.Generation);
                            if (at < 0 || s.Crowd.DrawnAt(at).Mode == "flee") continue;
                            // a clear line to the chest from the gun and from the camera (not behind the shelter, a tree, a car)
                            Vector3 chest = r.transform.position + Vector3.up * 1.25f;
                            const int clear = ~(1 << 2);
                            if (Physics.Linecast(me + Vector3.up * 1.4f, chest, clear, QueryTriggerInteraction.Ignore)) continue;
                            Vector3 back = me - Vector3.ProjectOnPlane(chest - me, Vector3.up).normalized * 2.2f + Vector3.up * 1.7f; // the camera once turned
                            if (Physics.Linecast(back, chest, clear, QueryTriggerInteraction.Ignore)) continue;
                            if (FireNearCar(me, chest)) continue;
                            best = d;
                            target = r;
                        }
                        if (target == null) yield return rig.Seconds(0.5f);
                    }
                    if (target == null)
                    {
                        if (attempt == 0) { Say("harm: no walker drawn 5-30 m from the player in a clear line of fire"); yield break; }
                        break;
                    }
                    Say(FormattableString.Invariant($"harm: target {Vector3.Distance(target.transform.position, s.Motor.transform.position):0.0} m off{(attempt > 0 ? " (second walker)" : "")}"));
                    slot = target.Slot; generation = target.Generation;
                    body = target.transform;
                    last = body.position + Vector3.up * 1.2f;
                    s.Crowd.Witness(slot, generation, 30, s.Motor.transform.position);
                    if (attempt == 0)
                    {
                        yield return rig.Tap(Key.Digit3); // the rifle: short bursts drop them before they are behind something (MINIMAL lost one so)
                        yield return rig.Seconds(0.6f);
                    }
                    yield return AimAt(Chest, 40);
                    for (int i = 0; i < 8 && harm.Kills == kills0; i++)
                    {
                        // held for the camera: hurt, a walker runs; the rig keeps them standing for the next round
                        if (harm.Walking(slot, generation)) s.Crowd.Witness(slot, generation, 30, s.Motor.transform.position);
                        yield return AimAt(Chest, 8);
                        yield return HoldButtons(0.2f, right: true, left: true, frames: 10);
                        Buttons(right: true);
                        yield return null;
                        if (!shownHit && harm.Hits > hits0)
                        {
                            shownHit = true;
                            yield return Shot("05a-hit");
                        }
                        yield return rig.Seconds(0.35f);
                    }
                    if (harm.Hits == hits0)
                    {
                        Vector3 eye = s.City.Cam.transform.position;
                        string inWay = Physics.Linecast(eye, Chest(), out var block, ~(1 << 2), QueryTriggerInteraction.Ignore)
                            ? $"{block.collider.name} (layer {block.collider.gameObject.layer}) {block.distance:0.0} m out" : "nothing";
                        Say(FormattableString.Invariant($"harm: a round of eight missed the walker {Vector3.Distance(Chest(), eye):0.0} m from the camera; in the way: {inWay}"));
                    }
                }
                string Stats() => FormattableString.Invariant($"{s.Weapons.Shots - shots0} shots, {harm.Hits - hits0} hits on people, kills {harm.Kills}, downs {harm.Downs}, bodies {harm.Bodies} ({harm.Ragdolls} ragdolls), state {harm.StateOf(slot, generation)}, health {harm.HealthOf(slot, generation):0}, flinches posed {harm.Flinched}, stains {ShotEffects.Get().Stains}, flesh hits {ShotEffects.Get().FleshHits}");
                if (harm.Hits == hits0) { Fail("eight rifle bursts at a held walker's chest and none hit a person: " + Stats()); yield break; }
                if (harm.Kills > kills0)
                {
                    yield return rig.Seconds(0.25f);
                    yield return Shot("05b-death");
                }
                Say("harm: " + Stats());
                if (s.Crime != null) Say(Wanted("killing"));
                // a walker cowering at it, if one is drawn: the crouch
                Buttons();
                yield return rig.Seconds(0.5f);
                OpenCity.Crowd.CrowdBody cowering = null;
                for (float until = Time.time + 2f; cowering == null && Time.time < until;)
                {
                    yield return null;
                    float best = float.PositiveInfinity;
                    for (int i = 0; i < s.Crowd.DrawnCount; i++)
                    {
                        var w = s.Crowd.DrawnAt(i);
                        if (w.Mode != "cower" || !s.Crowd.Rigs.TryBound(w.Slot, out var r) || r == null || r.Generation != w.Generation) continue;
                        float d = Vector3.Distance(r.transform.position, s.Motor.transform.position);
                        if (d < best && d < 25f) { best = d; cowering = r; }
                    }
                }
                if (cowering != null)
                {
                    var c = cowering.transform;
                    Vector3 face = c.position - s.Motor.transform.position;
                    s.Motor.cameraYaw = Mathf.Atan2(face.x, face.z) * Mathf.Rad2Deg;
                    s.Motor.cameraPitch = 0.25f;
                    yield return rig.Seconds(0.4f);
                    yield return Shot("05d-cower");
                    Say($"harm: cowering poses drawn {harm.CoweringPosed} now, {harm.CowerPosedTotal} frames in all");
                }
                else Say("harm: no walker cowering drawn near");
                if (body != null)
                {
                    Vector3 face = body.position - s.Motor.transform.position;
                    s.Motor.cameraYaw = Mathf.Atan2(face.x, face.z) * Mathf.Rad2Deg;
                    s.Motor.cameraPitch = 0.35f;
                    yield return rig.Seconds(1.5f);
                    yield return Shot("05c-body");
                    // lane ragdoll-death: the dead lie limp on every tier; close by, from the side
                    var anim = body.GetComponentInChildren<Animator>();
                    var hipsBone = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Hips) : null;
                    Vector3 hips = hipsBone != null ? hipsBone.position : body.position;
                    Vector3 from = Vector3.ProjectOnPlane(s.Motor.transform.position - hips, Vector3.up).normalized;
                    Vector3 across = Vector3.Cross(Vector3.up, from);
                    Say(FormattableString.Invariant($"harm: the body lies with its hips {hips.y - body.position.y:0.00} m over its feet's start, {harm.Ragdolls} ragdolls made, {OpenCity.Combat.Ragdoll.Live} simulating, {OpenCity.Combat.Ragdoll.CapFrozen} frozen by the cap, {harm.RagdollFailures} rigs that could not go limp"));
                    if (harm.Kills > kills0 && harm.Ragdolls == 0) Say("harm: WARNING the dead walker did not go limp: " + OpenCity.Combat.Ragdoll.LastProblem);
                    yield return WorldShot("05e-body-close", hips + from * 2.6f + across * 1.2f + Vector3.up * 1.6f, hips, 50f);
                    if (!skip.Contains("polish")) yield return PolishRagdoll(body, harm.Kills > kills0);
                }
                yield return rig.Tap(Key.Digit3); // back on the sling
                yield return rig.Seconds(0.8f);
                meter.Skip();
            }

            /// <summary>To the nearer door of <paramref name="car"/> and F, round the car's end when that door is on its far side; a door
            /// that offers nothing or is pinned (a parked car, a body) sends him round to the other one, as a player goes; fails when he
            /// does not sit in it.</summary>
            IEnumerator GetIn(PlayerCar car, string shot)
            {
                var data = CarEntryData.Car(car.Data.Id);
                // lane smoke-flakes: the legs before leave the camera pitched where they put it (the harm leg's 0.35 at a body put the camera
                // over the bus shelter roof beside the hatch's door): the door shots frame from the start's pitch whatever ran before
                s.Motor.cameraPitch = PlayerMotor.PitchStart;
                Vector3 DoorOf(string id) => car.Model.TransformPoint(CarFrame.Point(data.Seat(id).entry));
                // the car's ends in its own frame, from its renderers' world boxes (a turned car's box is a little big: a little more room)
                float front = 2f, back = -2f, half = 0.9f;
                foreach (var r in car.Model.GetComponentsInChildren<Renderer>())
                    for (int k = 0; k < 4; k++)
                    {
                        Vector3 e = r.bounds.extents, l = car.Model.InverseTransformPoint(r.bounds.center + new Vector3((k & 1) == 0 ? e.x : -e.x, 0f, (k & 2) == 0 ? e.z : -e.z));
                        front = Mathf.Max(front, l.z); back = Mathf.Min(back, l.z); half = Mathf.Max(half, Mathf.Abs(l.x));
                    }
                front = Mathf.Min(front, 4f); back = Mathf.Max(back, -4f); half = Mathf.Min(half, 1.6f);
                // to the door's side of the car: across its nearer end when the player stands on the other side
                IEnumerator Round(string id)
                {
                    Vector3 me = car.Model.InverseTransformPoint(s.Motor.transform.position);
                    float side = Mathf.Sign(car.Model.InverseTransformPoint(DoorOf(id)).x);
                    if (Mathf.Sign(me.x) == side || Mathf.Abs(me.x) < 0.3f) yield break;
                    float end = Mathf.Abs(me.z - front) <= Mathf.Abs(me.z - back) ? front + 1.0f : back - 1.0f, wide = half + 0.8f;
                    yield return rig.WalkTo(() => car.Model.TransformPoint(new Vector3(-side * wide, 0f, end)), 0.6f, 12f);
                    yield return rig.WalkTo(() => car.Model.TransformPoint(new Vector3(side * wide, 0f, end)), 0.6f, 12f);
                }
                bool Ours() => s.CarEntry.Candidate(out var c, out _, out _) && c == car;
                string Other() => s.CarEntry.Candidate(out var c, out _, out _) && c != null && c.Data != null ? c.Data.Id : "-";
                Vector3 me0 = s.Motor.transform.position;
                string first = (DoorOf(CarEntry.Driver) - me0).sqrMagnitude <= (DoorOf(CarEntry.Passenger) - me0).sqrMagnitude ? CarEntry.Driver : CarEntry.Passenger;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    string id = attempt == 0 ? first : first == CarEntry.Driver ? CarEntry.Passenger : CarEntry.Driver;
                    yield return Round(id);
                    yield return rig.WalkTo(() => DoorOf(id), 0.7f, 25f);
                    yield return rig.Seconds(0.3f);
                    // lane polish-3: a door in the gap beside another car (a parked one at the kerb) shares its reach with that car's
                    // door and F takes the nearest: right up to its own door first
                    if (!Ours())
                    {
                        yield return rig.WalkTo(() => DoorOf(id), 0.25f, 8f);
                        yield return rig.Seconds(0.3f);
                    }
                    string why;
                    if (!Ours())
                        why = $"F at the {id} door would take the {Other()} beside it";
                    else if (string.IsNullOrEmpty(s.CarEntry.Prompt))
                        why = $"no prompt at the {id} door (the carjack prompt '{s.Jack?.Prompt}', the hud '{s.Leg.Hud().Prompt}', claim {EntryClaims.Engaged}; {InTheWayAt(car, DoorOf(id))})";
                    else
                    {
                        yield return Shot(shot + (attempt == 0 ? "-door" : "-door-other"));
                        if (!KeyBindings.Set.IsDefault(Act.Enter, GameSystems.Bindings.BindingSide.Keys) && !reboundShot)
                        {
                            // BACKLOG 76: get-in rebound by the rebind leg, the door's prompt names the new key
                            reboundShot = true;
                            string want = CarEntry.EnterPrompt;
                            if (!s.CarEntry.Prompt.Contains(want)) { Fail($"{car.Data.Id}: the prompt at the {id} door is '{s.CarEntry.Prompt}', not '{want}' after the rebind"); yield break; }
                            yield return Shot("04-rebound-prompt");
                        }
                        yield return rig.Tap(EnterKey());
                        for (float until = Time.time + 20f; s.CarEntry.State != CarEntry.Phase.Seated && s.CarEntry.Message != CarEntry.InTheWayMessage && Time.time < until;) yield return null;
                        if (s.CarEntry.State == CarEntry.Phase.Seated && s.CarEntry.Car == car) break;
                        why = $"F at the {id} door did not seat the player ({s.CarEntry.State}, {s.CarEntry.Message}; {InTheWayAt(car, DoorOf(id))})";
                    }
                    if (attempt == 0 && (s.CarEntry.State == CarEntry.Phase.OnFoot))
                    {
                        Say($"{car.Data.Id}: {why}; round to the other door");
                        continue;
                    }
                    Fail($"{car.Data.Id}: {why}");
                    yield break;
                }
                yield return rig.Seconds(0.6f);
                yield return Shot(shot + "-seated");
            }

            // what stands at a door's entry point: the player's feet off it and the solids in a body-sized capsule there, the car's own left out
            string InTheWayAt(PlayerCar car, Vector3 at)
            {
                Vector3 feet = s.Motor.transform.position;
                var hits = Physics.OverlapCapsule(at + Vector3.up * 0.4f, at + Vector3.up * 1.5f, 0.3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    .Where(c => !c.transform.IsChildOf(car.transform) && !c.transform.IsChildOf(s.Motor.transform))
                    .Select(c => $"{c.transform.root.name}/{c.name}").Distinct().Take(4).ToArray();
                return FormattableString.Invariant($"feet {new Vector2(feet.x - at.x, feet.z - at.z).magnitude:0.00} m off the entry point, there: {(hits.Length == 0 ? "nothing solid" : string.Join(", ", hits))}");
            }

            IEnumerator GetOut()
            {
                yield return rig.Tap(EnterKey());
                // traffic queued tight on both sides (a car left in the road at a red light) blocks both exits for a while: the player
                // waits and presses F again, up to 25 s (vehicles on MINIMAL, lane tree-colliders)
                for (float wait = Time.time + 25f, tries = 1; Time.time < wait;)
                {
                    yield return rig.Seconds(0.5f);
                    if (s.CarEntry.State == CarEntry.Phase.Seated && s.CarEntry.Message == CarEntry.StopMessage && s.CarEntry.Car != null && s.CarEntry.Car.Rig != null)
                    {
                        // still rolling (or rocking): the handbrake until it is still, then F again
                        var body = s.CarEntry.Car.Rig.Body;
                        Say(FormattableString.Invariant($"get out: the car still moves ({body.linearVelocity.magnitude:0.00} m/s, spin {body.angularVelocity.magnitude:0.00} rad/s); handbrake, F again"));
                        rig.Keys(Key.Space);
                        for (float still = Time.time + 6f; Time.time < still && !CarEntry.Stopped(s.CarEntry.Car);) yield return null;
                        yield return rig.Seconds(0.3f);
                        rig.Keys();
                        tries++;
                        yield return rig.Tap(EnterKey());
                        continue;
                    }
                    if (s.CarEntry.State != CarEntry.Phase.Seated || s.CarEntry.Message != CarEntry.BlockedMessage) break;
                    yield return rig.Seconds(2f);
                    tries++;
                    Say(FormattableString.Invariant($"get out: both exits blocked, F again ({tries:0})"));
                    yield return rig.Tap(EnterKey());
                }
                for (float until = Time.time + 12f; s.CarEntry.State != CarEntry.Phase.OnFoot && Time.time < until;) yield return null;
                if (s.CarEntry.State != CarEntry.Phase.OnFoot)
                {
                    var held = s.CarEntry.Car != null && s.CarEntry.Car.Rig != null ? s.CarEntry.Car.Rig.Body : null;
                    string moving = held != null ? FormattableString.Invariant($"; the car at {held.linearVelocity.magnitude:0.00} m/s, spin {held.angularVelocity.magnitude:0.00} rad/s") : "";
                    Fail($"F did not let the player out ({s.CarEntry.State}, {s.CarEntry.Message}{moving})");
                    yield break;
                }
                yield return rig.Seconds(0.8f);
            }

            /// <summary>
            /// A glance over the shoulder at the kerb: a short fixed pause, then it pulls out whatever comes along the lane (it no longer
            /// waits for a gap). Traffic gives way to a car pulling out (GameSystems traffic 0.9.0), and the route fails if a car or the
            /// player's then stands too long, so these legs prove it.
            /// </summary>
            IEnumerator LookBack(string lane, double atS)
            {
                int near = s.Runner.Traffic.Cars.Count(c => c.Edge == lane && c.S > atS - 30 && c.S < atS + 11);
                if (near > 0) Say(FormattableString.Invariant($"pulling out with {near} car(s) on {lane} within 30 m"));
                yield return rig.Seconds(0.5f);
            }

            double ArcS(string lane, double x, double z) => TrafficGraph.ProjectArc(s.Roads.ById.Get(lane), x, z).S;

            // ---- driving ----

            /// <summary>Drives the player's car along the pilot's way with W, A, S, D; <paramref name="at"/> is called with the metres driven.</summary>
            IEnumerator DriveAlong(StreetPilot pilot, Func<float, IEnumerator> at)
            {
                var car = s.CarEntry.Car;
                int before = car.Rig.Crashes.Impacts;
                Vector2 anchor = s.City.Js(car.Model.position), last = anchor;
                float movedAt = Time.time;
                while (!pilot.Done && !Failed)
                {
                    yield return null;
                    Vector2 pos = s.City.Js(car.Model.position);
                    float speed = (float)car.Rig.SignedSpeed;
                    drove += (pos - last).magnitude;
                    last = pos;
                    pilot.Look(pos, CitySetup.JsYaw(car.Model), speed);
                    var more = at(pilot.At);
                    if (more != null) { HurryWait(false); yield return more; }
                    rig.Set(Key.A, pilot.Error > 0.065f);
                    rig.Set(Key.D, pilot.Error < -0.065f);
                    bool halt = pilot.WantMps < 0.4f && speed < 0.6f;
                    rig.Set(Key.W, !halt && speed < pilot.WantMps);
                    rig.Set(Key.S, !halt && speed > pilot.WantMps + 0.9f);
                    rig.Set(Key.Space, halt);
                    HurryWait(halt);
                    if ((pos - anchor).magnitude > 1f) { anchor = pos; movedAt = Time.time; }
                    if (Time.time - movedAt > SessionMeter.StuckSeconds) Fail($"the {car.Data.Id} stood {SessionMeter.StuckSeconds:0} s ({pilot.Why}, {pilot.Left:0} m to go; {pilot.Standing})");
                    else if (pilot.OffLaneM > 6f) Fail($"the {car.Data.Id} is {pilot.OffLaneM:0.0} m off its way");
                    else if (car.Rig.Crashes.Impacts > before)
                    {
                        yield return Shot("crash");
                        Fail(FormattableString.Invariant($"the {car.Data.Id} crashed, the nearest traffic car {s.Runner.NearestToPlayerM:0.0} m off"));
                    }
                }
                HurryWait(false);
                impacts += car.Rig.Crashes.Impacts - before;
                reds += pilot.Reds;
                foreach (string stood in pilot.Stands) Say("stood " + stood);
                rig.Keys(Key.Space);
                for (float until = Time.time + 5f; car.Rig.Body.linearVelocity.magnitude > 0.3f && Time.time < until;) yield return null;
                rig.Keys();
            }

            static StreetPilot PilotFor(PlaySession s, PlayerCar car) => new StreetPilot(s, car.Data.DimensionsM.z / 2, car.Data.DimensionsM.x / 2);

            /// <summary>The HUD shows the start's $350, health 100 and armour 40; F8 (the debug hit of 15) takes 9.75 armour and 5.25 health, as the browser's split does.</summary>
            IEnumerator Vitals()
            {
                var m = s.Missions.Model;
                if (m.Cash != "$350" || m.Health != 100 || m.Armour != 40) { Fail($"the HUD starts with {m.Cash}, health {m.Health} and armour {m.Armour} (want $350, 100 and 40)"); yield break; }
                yield return rig.Tap(Key.F8);
                yield return null;
                if (!DownedPlayer.DevelopmentBuild)
                {
                    // a release build has no debug key: F8 must do nothing, the hit comes from here
                    if (s.Vitals.Health != 100 || s.Vitals.Armour != 40) { Fail($"F8 hurt the player in a release build (health {s.Vitals.Health}, armour {s.Vitals.Armour})"); yield break; }
                    s.Vitals.Damage(PlaySession.DebugHit, "smoke");
                    yield return null;
                }
                if (Math.Abs(s.Vitals.Health - 94.75) > 1e-6 || Math.Abs(s.Vitals.Armour - 30.25) > 1e-6) { Fail($"F8 left health {s.Vitals.Health} and armour {s.Vitals.Armour} (want 94.75 and 30.25)"); yield break; }
                if (m.Health != s.Vitals.Health || m.Hurt <= 0f) { Fail($"the HUD did not follow the hit (health {m.Health}, hurt {m.Hurt:0.00})"); yield break; }
                yield return Shot("01b-hurt");
                Say(FormattableString.Invariant($"{(DownedPlayer.DevelopmentBuild ? "F8" : "hit (release: F8 off)")}: health {s.Vitals.Health:0.##}, armour {s.Vitals.Armour:0.##}"));
            }

            IEnumerator Drive()
            {
                meter.Begin("enter-car");
                var car = s.Cars.First(c => c.Data.Id == "mote_hatch");
                yield return GetIn(car, "04-car");
                if (Failed) yield break;
                yield return Radio();
                if (Failed) yield break;
                if (s.Weapons != null)
                {
                    // no aim and no gun at the wheel
                    Buttons(right: true);
                    yield return rig.Seconds(0.5f);
                    bool aimed = s.Follow.aimWeight > 0f || s.Weapons.Shown || s.Weapons.Aim.Aiming;
                    Buttons();
                    if (aimed) { Fail($"the right button aims in the car (weight {s.Follow.aimWeight:0.00}, shown {s.Weapons.Shown})"); yield break; }
                }
                meter.Begin("drive");
                Vector2 pos = s.City.Js(car.Model.position);
                double pull = ArcS(South, pos.x, pos.y), home = ArcS(North, 304.9, 316);
                // the pause map first: a waypoint where the drive turns west, the GPS line along it on the minimap while driving (before
                // the look back, so the car pulls out straight after it, whatever comes along the lane)
                var bend = TrafficGraph.SampleArc(s.Roads.ById.Get(West), 100);
                if (!skip.Contains("map")) yield return MapLeg(new Vector2((float)bend.X, (float)bend.Z));
                if (Failed) yield break;
                yield return LookBack(South, pull);
                var pilot = PilotFor(s, car).Point(pos.x, pos.y).Point(pos.x + 0.3, pos.y + 4).Point(pos.x + 2.2, pos.y + 12);
                if (!pilot.Lanes(South, pull + 18, West, 100) || !pilot.Lanes(West, 100.5, North, home)) { Fail("no lane route round the blocks"); yield break; }
                // parked 40 m short of the stop line: a queue at the red there does not stand beside it when the courier pulls out
                pilot.Point(306.4, 309).Point(FarKerbX, 303).Point(FarKerbX, 299.5);
                float whole = pilot.Length;
                int shots = 0;
                bool passed = false, hudChecked = false, routeShot = skip.Contains("map");
                float hudFrom = -1f;
                yield return DriveAlong(pilot, at =>
                {
                    if (!routeShot && at > 30f)
                    {
                        routeShot = true;
                        var drawn = s.Missions.Panel.View.Minimap.RouteDrawn;
                        Say(FormattableString.Invariant($"gps while driving: {s.Map.Gps.Describe()}, {s.Missions.Model.Route.Count} points ahead, {drawn.Count} on the minimap, {s.Map.Gps.Plans} plans, {s.Map.Gps.Reroutes} reroutes, ground line {s.Map.Line?.Count ?? 0} points"));
                        if (s.Map.Gps.HasWaypoint && drawn.Count < 2) Fail("the minimap does not draw the GPS route");
                        return Shot("05b-minimap-route");
                    }
                    if (!hudChecked)
                    {
                        // lane flakes-2: up and true to the car, not a pristine car: a traffic car that clipped the hatch at the kerb before
                        // the drive left it under 0.99 and failed this; a moment's grace while the HUD fills (once a frame)
                        var hm = s.Missions.Model;
                        if (hudFrom < 0f) hudFrom = Time.time;
                        double health = car.Rig.Damage.Health;
                        string engine = car.Burn != null ? OpenCity.MissionCars.CarVehicleLeg.EngineLine(car.Burn.Stage, car.Running).text : hm.Engine;
                        int tyres = OpenCity.MissionCars.CarVehicleLeg.PackTyres(car.Rig.Chassis?.Tires);
                        bool up = car.Running && hm.CarStatus && hm.Engine == engine && Math.Abs(hm.CarHealth - health) < 0.01 && hm.Tyres == tyres; // running, as the old engine OK asked
                        if (up || Time.time - hudFrom > 1.5f)
                        {
                            hudChecked = true;
                            if (!up)
                                Fail(FormattableString.Invariant($"the car HUD is not up while driving (car {hm.CarStatus}, engine {hm.Engine}, health {hm.CarHealth:0.00}, tyres {hm.Tyres}; the car: engine {engine}, health {health:0.00}, tyres {tyres}, running {car.Running}; seated {s.CarEntry.State})"));
                            else if (health < 0.99 || engine != "OK" || tyres != 0)
                                Say(FormattableString.Invariant($"car: the {car.Data.Id} was hurt before the drive ({car.Rig.Crashes.Impacts} impacts on it so far): the HUD shows engine {hm.Engine}, health {hm.CarHealth:0.00}, tyres {hm.Tyres}"));
                        }
                    }
                    if (shots < 3 && at > whole * (0.25f + 0.25f * shots)) return Shot("05-drive-" + ++shots);
                    if (!passed && s.Runner.NearestToPlayerM < 7 && car.Rig.SignedSpeed > 5) { passed = true; return Shot("05-drive-past-traffic"); }
                    return null;
                });
                if (Failed) yield break;
                Say(FormattableString.Invariant($"drove {drove:0} m round the blocks, {pilot.Reds} reds, stood {pilot.WaitedSeconds:0} s, nearest traffic {meter.MinGapM:0.00} m"));
                if (!skip.Contains("map"))
                {
                    var gps = s.Map.Gps;
                    Say(FormattableString.Invariant($"gps after the drive: waypoint {(gps.HasWaypoint ? "still set" : "reached and cleared")}, {gps.Plans} plans, {gps.Reroutes} reroutes, {gps.Planner.Searches} searches (last {gps.Planner.LastExpanded} nodes)"));
                    gps.ClearWaypoint(); // the mission's route takes over
                }
                if (!passed) Say("no traffic car came within 7 m while driving");
                yield return Shot("06-parked");
                yield return Horn(car);
                if (Failed) yield break;
                meter.Begin("leave-car");
                yield return GetOut();
                if (!Failed) yield return Shot("07-out");
                yield return rig.Seconds(1f);
                if (s.Radio.InCar || s.Radio.LiveSource != null && s.Radio.LiveSource.isPlaying) Fail("the radio played on after the player got out");
            }

            /// <summary>Lane audio-mix: H held at the wheel sounds the car class's horn (the hatch's bright one) into the Vehicles bus, and it stops when H is let go.</summary>
            IEnumerator Horn(PlayerCar car)
            {
                int blasts = car.Horn.Blasts;
                rig.Set(Key.H, true);
                yield return rig.Seconds(0.4f);
                var src = car.Horn.Source;
                bool sounding = car.Horn.Sounding && src != null && src.isPlaying;
                string clip = src != null && src.clip != null ? src.clip.name : "none", bus = src != null && src.outputAudioMixerGroup != null ? src.outputAudioMixerGroup.name : "none";
                rig.Set(Key.H, false);
                yield return rig.Seconds(0.4f);
                Say(FormattableString.Invariant($"horn: H held 0.4 s on the {car.Data.Id}: {clip} into {bus}, {car.Horn.Blasts - blasts} blast, listener {AudioListener.volume:0.00}"));
                if (!sounding) Fail($"H did not sound the horn of the {car.Data.Id} (sounding {car.Horn.Sounding}, clip {clip})");
                else if (car.Horn.Sounding) Fail("the horn sounded on after H was let go");
                else if (bus != GameSystems.Soundscape.MixBus.Vehicles) Fail($"the horn plays into {bus}, not the Vehicles bus");
                if (AudioListener.volume != 0f) Fail("an automated run is audible");
            }

            /// <summary>
            /// Lane audio-mix (BACKLOG 43): the hatch just parked is tipped onto its roof where it stood, the
            /// HUD offers "G  Push upright" beside it, G rolls it back onto its wheels and it stays there.
            /// </summary>
            IEnumerator Upright()
            {
                meter.Begin("upright");
                var car = s.Cars.First(c => c.Data.Id == "mote_hatch");
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { Fail("not on foot for the push"); yield break; }
                Vector3 size = car.Data.DimensionsM;
                Vector3 me = s.Motor.transform.position, centre = car.Model.TransformPoint(0f, size.y * 0.5f, 0f);
                Vector3 away = Vector3.ProjectOnPlane(centre - me, Vector3.up);
                Vector3 side = -car.Model.right * Mathf.Sign(Vector3.Dot(away, car.Model.right) + 1e-4f); // the car's flank towards the player
                // on its roof (a car with its weight low rolls off its flank back onto its wheels; on the roof it stays)
                var roll = Quaternion.AngleAxis(180f, car.Model.forward) * car.Model.rotation;
                float ground = car.Model.position.y;
                // dropped from a hand's breadth over the street (over the kerb's lip) where it stood
                Vector3 lieCentre = new Vector3(centre.x, ground + size.y * 0.5f + 0.1f, centre.z);
                car.Place(lieCentre - roll * Vector3.up * (size.y * 0.5f), roll);
                for (float until = Time.time + 6f; Time.time < until; )
                {
                    yield return null;
                    var body = car.Rig.Body;
                    if (CarUpright.Tipped(car) && body != null && body.linearVelocity.magnitude < 0.2f && body.angularVelocity.magnitude < 0.2f && Time.time > until - 4.5f) break;
                }
                if (!CarUpright.Tipped(car)) { Fail(FormattableString.Invariant($"the {car.Data.Id} would not stay on its roof (up.y {car.Model.up.y:0.00})")); yield break; }
                // beside its flank, the side the player is on, clear of where it will stand
                Vector3 Beside()
                {
                    Vector3 c = car.Model.TransformPoint(0f, size.y * 0.5f, 0f);
                    return new Vector3(c.x, s.Motor.transform.position.y, c.z) + Vector3.ProjectOnPlane(side, Vector3.up).normalized * (size.x * 0.5f + 0.9f);
                }
                yield return rig.WalkTo(Beside, 0.5f, 15f);
                yield return rig.Seconds(0.3f);
                string hud = s.Leg.Hud().Prompt;
                if (s.CarPush.Prompt != CarUpright.PushPrompt || !hud.StartsWith(CarUpright.PushPrompt, StringComparison.Ordinal))
                {
                    yield return Shot("07a-tipped-no-prompt");
                    Fail(FormattableString.Invariant($"no push prompt at the tipped {car.Data.Id} (upright '{s.CarPush.Prompt}', hud '{hud}', gap {CarUpright.Gap(car, s.Motor.transform.position):0.00} m)"));
                    yield break;
                }
                yield return Shot("07a-tipped-prompt");
                int righted = s.CarPush.Righted;
                yield return rig.Tap(Key.G);
                for (float until = Time.time + 5f; s.CarPush.Righted == righted && Time.time < until;) yield return null;
                if (s.CarPush.Righted == righted) { Fail($"G did not push the {car.Data.Id} upright (pushing {s.CarPush.Pushing?.Data.Id ?? "nothing"})"); yield break; }
                yield return rig.Seconds(2f);
                Say(FormattableString.Invariant($"pushed the {car.Data.Id} upright with G: up.y {car.Model.up.y:0.000}, at {car.Model.position.y - ground:+0.00;-0.00} m"));
                yield return Shot("07b-pushed-upright");
                if (car.Model.up.y < 0.95f) Fail(FormattableString.Invariant($"the {car.Data.Id} did not stay on its wheels (up.y {car.Model.up.y:0.00})"));
                if (s.CarPush.Prompt != null) Fail("the push prompt stays after the car stands");
            }

            /// <summary>The pause map (BACKLOG 60, 61), seated: M opens it and time stands still (the traffic too), the listener paused; a
            /// click at <paramref name="target"/> sets the waypoint, a second click on it clears it, a third sets it again and the GPS line
            /// runs to it; M shuts the map and time goes on.</summary>
            IEnumerator MapLeg(Vector2 target)
            {
                string phase = meter.Phase;
                meter.Begin("map");
                var map = s.Map;
                yield return rig.Tap(Key.M);
                if (!map.Open || Time.timeScale != 0f || !AudioListener.pause) { Fail($"M did not open the map paused (open {map.Open}, timeScale {Time.timeScale}, listener paused {AudioListener.pause})"); yield break; }
                // read once the map is open: the traffic may still have stepped in the frame M was pressed, before the map paused
                double sim = s.Runner.SimTime;
                for (int i = 0; i < 4; i++) yield return null; // laid out and centred on the player
                Vector2 at = map.View.WorldToViewport(target.x, target.y);
                yield return Click(map, at);
                if (!map.Gps.HasWaypoint) { Fail($"a click on the map did not set the waypoint ({map.WaypointsSet} set)"); yield break; }
                yield return Click(map, map.View.WorldToViewport(map.Gps.WaypointX, map.Gps.WaypointZ));
                if (map.Gps.HasWaypoint) Fail("a click on the waypoint did not clear it");
                yield return Click(map, at);
                for (int i = 0; i < 5 && s.Missions.Model.Route.Count < 2; i++) yield return null;
                yield return Shot("05a-map");
                Say(FormattableString.Invariant($"map: waypoint at {map.Gps.WaypointX:0.0}, {map.Gps.WaypointZ:0.0} (wanted {target.x:0.0}, {target.y:0.0}), {map.WaypointsSet} set, {map.WaypointsCleared} cleared; {map.Gps.Describe()}, {s.Missions.Model.Route.Count} route points; zoom {map.View.Zoom:0.00}"));
                if (!map.Gps.HasWaypoint || Math.Abs(map.Gps.WaypointX - target.x) + Math.Abs(map.Gps.WaypointZ - target.y) > 8) Fail("the waypoint is not where the map was clicked");
                if (s.Missions.Model.Route.Count < 2) Fail("no GPS route to the waypoint: " + map.Gps.Describe());
                if (s.Runner.SimTime != sim) Fail("the traffic ran on under the map");
                yield return rig.Tap(Key.M);
                if (map.Open || Time.timeScale != 1f || AudioListener.pause) Fail("M did not shut the map");
                meter.Begin(phase);
            }

            /// <summary>The left button pressed and let go at viewport point <paramref name="local"/> of the map (as the desktop's mouse would).</summary>
            IEnumerator Click(MapScreen map, Vector2 local)
            {
                var mouse = Mouse.current;
                var panelSize = map.View.worldBound.size;
                Vector2 p = UnityEngine.UIElements.VisualElementExtensions.LocalToWorld(map.View.Viewport, local);
                var screen = new Vector2(p.x / panelSize.x * Screen.width, Screen.height - p.y / panelSize.y * Screen.height);
                if (mouse == null) { Say("map: no mouse, the waypoint set directly"); map.ToggleAt(local); yield break; }
                for (int i = 0; i < 6; i++)
                {
                    var state = new MouseState { position = screen };
                    if (i >= 2 && i < 4) state = state.WithButton(MouseButton.Left);
                    InputSystem.QueueStateEvent(mouse, state);
                    yield return null;
                }
            }

            /// <summary>Seated: the radio is on a station, live (the clip the schedule has on air, at its second), and . turns the dial.</summary>
            IEnumerator Radio()
            {
                var radio = s.Radio;
                if (!radio.InCar || radio.Station == null) { Fail($"no radio in the car ({radio.Problem ?? "no station"})"); yield break; }
                for (float until = Time.time + 6f; radio.OnAir == null && Time.time < until;) yield return null;
                if (radio.OnAir == null) { Fail($"{radio.Station.Id}: nothing on air 6 s after getting in"); yield break; }
                double drift = radio.LiveSource.time - radio.ScheduledOffset;
                Say(FormattableString.Invariant($"radio {radio.Station.Frequency} {radio.Station.Name}: '{radio.OnAir.Title}' at {radio.LiveSource.time:0.0} s, schedule {radio.ScheduledOffset:0.0} s"));
                if (Math.Abs(drift) > 2) Fail(FormattableString.Invariant($"the radio is {drift:0.0} s off the live schedule"));
                string before = radio.Station.Id;
                yield return rig.Tap(Key.Period);
                yield return rig.Seconds(0.4f);
                if (radio.Station?.Id == before || !radio.ToastShown) Fail($"'.' did not turn the dial ({before} to {radio.Station?.Id ?? "off"}, toast {radio.ToastShown})");
                yield return Shot("04-car-radio");
            }

            // ---- the motorcycle ----

            IEnumerator Cross()
            {
                meter.Begin("cross-street");
                bool Coming() => s.Runner.Traffic.Cars.Any(c => (c.Edge == North || c.Edge == South) && Math.Abs(c.Pose.Z - 277.6) < 25 && c.Speed > 1);
                for (float until = Time.time + 40f; Coming() && Time.time < until;) yield return null;
                // round the front of the car just left, and over north of the parked ones
                yield return rig.WalkTo(Js(309.6, 278.2), 0.6f, 30f);
                yield return rig.WalkTo(Js(303.2, 277.6), 0.6f, 15f);
                yield return Shot("08-crossing");
                yield return rig.WalkTo(Js(295.4, 277), 0.6f, 20f); // inside the tree line: the trunk at (296.5, 273.2) is solid
                yield return rig.WalkTo(Js(295.9, 271), 0.7f, 25f);
            }

            IEnumerator Ride()
            {
                if (Me.x > 300) yield return Cross();
                if (Failed) yield break;
                // a car a driver left in the road earlier (a shot near the traffic) blocks its lane: the ride leg wants the street
                Tow("ride");
                meter.Begin("mount");
                var bike = PlayerBike.All.Where(b => b.Data.Id == BikeCatalog.Motorcycle).OrderBy(b => (b.transform.position - s.Motor.transform.position).sqrMagnitude).First();
                yield return rig.WalkTo(() => bike.transform.position, 1.3f, 20f);
                yield return rig.Seconds(0.3f);
                string prompt = s.Leg.Hud().Prompt;
                if (!prompt.StartsWith(SessionLeg.RidePrompt, StringComparison.Ordinal)) { Fail($"the prompt at the motorcycle is '{prompt}'"); yield break; }
                yield return Shot("09-bike-prompt");
                yield return rig.GetOn();
                if (Failed) yield break;
                if (s.BikeEntry.Bike != bike) { Fail("F took another bike"); yield break; }
                bike.Measure = false; // its samples of every tick would grow all the way
                meter.Begin("ride");
                yield return Shot("10-mounted");
                if (s.Radio.InCar || s.Radio.LiveSource != null && s.Radio.LiveSource.isPlaying) Fail("the radio plays on the motorcycle");

                Vector2 pos = s.City.Js(bike.transform.position);
                double pull = ArcS(South, pos.x, pos.y), home = ArcS(North, 304.9, 294);
                string[] by = (ctx.Option("ride-lanes") ?? FarLanes).Split(',');
                yield return LookBack(South, pull + 4);
                // off the sidewalk over the kerb into the lane
                var pilot = new StreetPilot(s, 1.05f, 0.45f) { CruiseMps = rig.Float("ride-mps", 15f), CornerMps = 4.5f, MindParked = true }.Point(pos.x, pos.y).Point(pos.x + 0.6, pos.y + 1.2).Point(pos.x + 3.2, pos.y + 4.5).Point(pos.x + 4.2, pos.y + 10);
                string leg = South;
                double s0 = pull + 16;
                foreach (string next in by.Append(North))
                {
                    var lane = s.Roads.ById.Get(next);
                    double s1 = next == North ? home : lane != null ? lane.Length * 0.45 : 0;
                    if (lane == null || !pilot.Lanes(leg, s0, next, s1)) { Fail($"no lane route from {leg} to {next}"); yield break; }
                    leg = next;
                    s0 = s1 + 0.5;
                }
                pilot.Point(306.4, 289).Point(FarKerbX, 285).Point(FarKerbX, 282); // in front of the car
                float whole = pilot.Length, start = (float)bike.DistanceM, fastest = 0f, movedAt = Time.time;
                int shifts = s.OriginShifts, loads = s.City.Streamer.LoadTimes.Count, shots = 0;
                Vector2 anchor = pos;
                var trail = new Queue<string>();
                float sampled = 0f;
                // The rider steers for where the bike will point a moment from now, not where it points: the bike turns only once it has leaned,
                // so it answers the stick late, and steering on the heading alone at cruise speed swung it from side to side, wider each time,
                // until it was 6 m off its way (twice, on the west street at JS x 0..10). Only at cruise speed: in a slow corner the turn is the point.
                float lastYaw = CitySetup.JsYaw(bike.transform), yawRate = 0f, noseSince = -1f, backUntil = 0f;
                int backs = 0;
                while (!pilot.Done && !Failed)
                {
                    yield return null;
                    pos = s.City.Js(bike.transform.position);
                    float speed = rig.Speed;
                    float yaw = CitySetup.JsYaw(bike.transform);
                    if (Time.deltaTime > 0f) yawRate = Mathf.Lerp(yawRate, Mathf.DeltaAngle(lastYaw * Mathf.Rad2Deg, yaw * Mathf.Rad2Deg) * Mathf.Deg2Rad / Time.deltaTime, 0.25f);
                    lastYaw = yaw;
                    float lead = RideLeadS * Mathf.InverseLerp(7f, 11f, speed);
                    if (Time.time - sampled > 0.25f && Time.time - movedAt < 4f)
                    {
                        // the last 8 s on the move, told when it leaves its way or stands
                        sampled = Time.time;
                        if (trail.Count >= 32) trail.Dequeue();
                        trail.Enqueue(FormattableString.Invariant($"{Time.time:0.00} s ({pos.x:0.0}, {pos.y:0.0}) {speed:0.0} m/s want {pilot.WantMps:0.0} {pilot.Why} error {pilot.Error:0.00} off {pilot.OffLaneM:0.0} turn {yawRate:0.00} rad/s lean {(float)bike.Output.LeanRad * Mathf.Rad2Deg:0} traffic {s.Runner.NearestToPlayerM:0.0} m"));
                    }
                    fastest = Mathf.Max(fastest, speed);
                    if (bike.Crashed)
                    {
                        foreach (string line in trail) Say("  " + line);
                        yield return Shot("bike-crash");
                        Fail(FormattableString.Invariant($"the motorcycle crashed at {bike.CrashSpeedMps:0.0} m/s ({bike.CrashCause}), the nearest traffic car {s.Runner.NearestToPlayerM:0.0} m off"));
                        break;
                    }
                    pilot.Look(pos, yaw + yawRate * lead, speed, yawRate);
                    // nose in against a traffic car it ran into (one queued at the line has no room to back off): walk the bike back
                    // 1.5 s, then the bars turn it onto its way
                    if (pilot.NoseIn && Mathf.Abs(speed) < 0.3f && backs < 6) { if (noseSince < 0f) noseSince = Time.time; } else noseSince = -1f;
                    if (noseSince >= 0f && Time.time - noseSince > 2f) { backUntil = Time.time + 1.5f; noseSince = -1f; backs++; }
                    if (Time.time < backUntil) { rig.Set(Key.Space, false); rig.Pad(0f, 0f, 0.6f); continue; }
                    bool halt = pilot.WantMps < 0.5f && speed < 0.6f;
                    rig.Set(Key.Space, halt);
                    HurryWait(halt);
                    float over = speed - pilot.WantMps;
                    if (halt) rig.Pad(0f);
                    else rig.Pad(rig.StickFor(pilot.Error, pilot.LookAhead, speed), over < 0f ? Mathf.Clamp(-over * 0.35f, 0.12f, 0.7f) : 0f, over > 0.6f ? Mathf.Clamp(over * 0.3f, 0.1f, 0.8f) : 0f);
                    if (shots < 6 && !halt && pilot.At > whole * (0.08f + 0.16f * shots)) yield return Shot("11-ride-" + ++shots);
                    if ((pos - anchor).magnitude > 1f) { anchor = pos; movedAt = Time.time; }
                    if (Time.time - movedAt > SessionMeter.StuckSeconds)
                    {
                        foreach (string line in trail) Say("  " + line);
                        yield return Shot("bike-stood");
                        Fail($"the motorcycle stood {SessionMeter.StuckSeconds:0} s ({pilot.Why}, {pilot.Left:0} m to go; {pilot.Standing}; {pilot.OffLaneM:0.0} m off its way)");
                    }
                    else if (pilot.OffLaneM > 6f)
                    {
                        foreach (string line in trail) Say("  " + line);
                        yield return Shot("bike-off-its-way");
                        Fail($"the motorcycle is {pilot.OffLaneM:0.0} m off its way");
                    }
                }
                HurryWait(false);
                rode = (float)bike.DistanceM - start;
                reds += pilot.Reds;
                foreach (string stood in pilot.Stands) Say("stood " + stood);
                Say(FormattableString.Invariant($"rode {rode:0} m, up to {fastest * 3.6f:0} km/h, {pilot.Reds} reds, stood {pilot.WaitedSeconds:0} s, {backs} walked back, {s.OriginShifts - shifts} origin shifts, {s.City.Streamer.LoadTimes.Count - loads} tiles loaded on the way"));
                rig.Pad(0f);
                rig.Keys();
                if (Failed) yield break;
                yield return rig.Stop();
                if (rode < 1500f) Fail($"rode {rode:0} m of 1500");
                if (s.OriginShifts == shifts && ctx.Option("ride-lanes") == null) Fail("the floating origin never moved on the ride");
                meter.Begin("dismount");
                yield return rig.Tap(Key.F);
                for (float until = Time.time + 8f; s.BikeEntry.State != BikeEntry.Phase.OnFoot && Time.time < until;) yield return null;
                if (s.BikeEntry.State != BikeEntry.Phase.OnFoot || !bike.Parked) { Fail($"F did not get the player off ({s.BikeEntry.State})"); yield break; }
                yield return rig.Seconds(0.8f);
                yield return Shot("12-off");
            }

            // ---- Corner Courier ----

            IEnumerator Courier()
            {
                meter.Begin("to-mission");
                Tow("mission");
                var director = s.Missions.Director;
                var mission = s.Missions.Content.Catalog.Find("corner-courier");
                var ring = s.Missions.Content.Place(mission.Start);
                var drop = s.Missions.Content.Place(mission.Objectives[1].Anchor);
                // onto the sidewalk first (the parked car is in the straight way), then along it
                if (Me.x < 309) yield return rig.WalkTo(Js(310.4, Me.y + 1), 0.6f, 15f);
                // lane smoke-flakes: along the inner side of the pavement, off the kerb's lamp line (a lamp by a car stands solid
                // since smash-props: the straight line from beside the parked car walked into one for the whole minute)
                yield return rig.WalkTo(Js(InnerWalkX, Me.y), 0.4f, 10f);
                yield return rig.WalkTo(Js(InnerWalkX, ring.Z + 1.5), 0.6f, 45f);
                yield return rig.WalkTo(Js(ring.X, ring.Z), 0.5f, 15f);
                for (float until = Time.time + 2f; director.NearStart() == null && Time.time < until;) yield return null;
                if (director.NearStart()?.Id != mission.Id) { Fail("the player is not at the start ring of Corner Courier"); yield break; }
                yield return rig.Seconds(0.4f);
                yield return Shot("13-mission-ring");
                yield return rig.Tap(Key.J);
                if (director.Mission?.Id != mission.Id) { Fail("J at the start ring did not start Corner Courier"); yield break; }
                if (!skip.Contains("mission-save"))
                {
                    // no quick-save on a mission (a star left from the ride, a walker clipped on the bike, would refuse it for being
                    // wanted first: this checks the mission's own refusal)
                    if (s.Crime.Stars > 0) { Say($"to-mission: {s.Crime.Stars} star(s) left from the ride ({s.Crime.State}), cleared for the save check"); s.Crime.Level.Clear(); yield return null; }
                    int refused = s.Saves.Refusals;
                    yield return rig.Tap(Key.F5);
                    if (s.Saves.Refusals != refused + 1 || s.Saves.LastRefusal != GameSystems.Saves.SaveRules.MissionRefusal) { Fail($"F5 on a mission was not refused (\"{s.Saves.LastRefusal}\")"); yield break; }
                    Say("F5 on the mission: " + s.Saves.LastRefusal);
                }
                float started = Time.time;
                meter.Begin("mission");
                // the car nearest the ring that stands beside the northbound lane
                var car = CarEntry.Cars.Where(c => c != null && Math.Abs(s.City.Js(c.Model.position).x - FarKerbX) < 1.5).OrderBy(c => (c.Model.position - s.Motor.transform.position).sqrMagnitude).FirstOrDefault();
                if (car == null) { Fail("no car stands on the ring's side of the street"); yield break; }
                yield return GetIn(car, "14-mission");
                if (Failed) yield break;
                Vector2 pos = s.City.Js(car.Model.position);
                double pull = ArcS(North, pos.x, pos.y), end = ArcS(DropLane, drop.X, drop.Z);
                yield return LookBack(North, pull);
                var pilot = PilotFor(s, car);
                pilot.CruiseMps = 13.5f; // 49 km/h: the clock runs
                pilot.Point(pos.x, pos.y).Point(pos.x - 0.3, pos.y - 4).Point(pos.x - 2.2, pos.y - 12);
                if (!pilot.Lanes(North, pull + 17, DropLane, end)) { Fail("no lane route to the drop"); yield break; }
                float whole = pilot.Length, took = 0f;
                int shots = 0;
                int tries = 0;
                bool passed = false;
                yield return DriveAlong(pilot, at =>
                {
                    if (director.Failed)
                    {
                        // two red lights behind a queue can still cost the time limit: J tries again from where one is, as a player would
                        Say("the time ran out on the road: " + s.Missions.Model.MissionText);
                        if (++tries < 3) return rig.Tap(Key.J);
                        Fail("Corner Courier ran out of time three times");
                    }
                    if (!passed && director.Mission == null) { passed = true; took = Time.time - started; if (s.Missions.Model.CashDelta != "+$115") Say("no +$115 beside the cash at the payout: \"" + s.Missions.Model.CashDelta + "\""); return Shot("16-mission-passed"); } // on the way: it passes 9 m before the drop, and the banner goes
                    return shots < 2 && at > whole * (0.3f + 0.4f * shots) ? Shot("15-mission-drive-" + ++shots) : null;
                });
                if (Failed) yield break;
                director.Completed.TryGetValue(mission.Id, out int runs);
                Say(FormattableString.Invariant($"Corner Courier: {runs} run in {took:0} s, {tries} retries (limit {mission.Objectives[1].Limit} s), paid ${director.Earned}, wallet ${director.Wallet}, {pilot.Reds} reds"));
                if (runs != 1 || director.Earned != 115 || director.Wallet != GameSystems.PlayerState.Wallet.StartingCash + 115) { Fail($"Corner Courier ended with {runs} runs, paid {director.Earned} and wallet {director.Wallet} (want 1, 115 and 465)"); yield break; }
                // the HUD's counter has rolled to the new amount
                for (float until = Time.time + 3f; s.Missions.Model.Cash != "$465" && Time.time < until;) yield return null;
                if (s.Missions.Model.Cash != "$465") { Fail($"the HUD shows {s.Missions.Model.Cash} after the payout, not $465"); yield break; }
                yield return GetOut();
                if (!Failed) yield return Shot("17-end");
                if (!Failed && !skip.Contains("mission-save")) yield return MissionAutosave(mission.Id);
            }

            /// <summary>BACKLOG 29: the mission passed wrote the autosave slot: the pass, the payout and the car the player drove.</summary>
            IEnumerator MissionAutosave(string id)
            {
                var saves = s.Saves;
                for (float until = Time.time + 3f; saves.LastSave?.Made != GameSystems.Saves.SaveGame.ByMission && Time.time < until;) yield return null;
                var read = saves.Store.Read(GameSystems.Saves.SaveStore.Auto);
                if (!read.Ok || read.Save.Made != GameSystems.Saves.SaveGame.ByMission) { Fail($"no mission autosave after Corner Courier ({read.Status}, made {read.Save?.Made}, {read.Problem})"); yield break; }
                var save = read.Save;
                Say(FormattableString.Invariant($"autosave: \"{save.Note}\", {save.Passes(id)} pass, ${save.Cash}, {save.Cars.Count} car(s) {string.Join(", ", save.Cars.Select(c => c.Model))}, {save.Weapons.Count} gun(s)"));
                if (save.Passes(id) != 1 || save.Cash != GameSystems.PlayerState.Wallet.StartingCash + 115 || save.Cars.Count != 1) Fail($"the autosave holds {save.Passes(id)} passes, ${save.Cash} and {save.Cars.Count} cars (want 1, $465 and the car driven)");
            }

            /// <summary>
            /// BACKLOG 28, 70: F5 writes the quick-save (a line at the top says so); the player walks away, gets $40 and a hit; F9 fades to
            /// black and back and he stands where he saved with what he had. While wanted F5 is refused.
            /// </summary>
            IEnumerator QuickSaveLoad()
            {
                meter.Begin("save");
                var saves = s.Saves;
                Vector2 at = Me;
                double health = s.Vitals.Health, armour = s.Vitals.Armour;
                int cash = s.Wallet.Cash, written = saves.Saves, loads = saves.Loads;
                yield return rig.Tap(Key.F5);
                yield return null;
                var read = saves.Store.Read(GameSystems.Saves.SaveStore.Auto);
                if (saves.Saves != written + 1 || !read.Ok) { Fail($"F5 wrote no quick-save ({read.Status} {read.Problem}; refused: {saves.LastRefusal})"); yield break; }
                double off = new Vector2((float)read.Save.Player.X - at.x, (float)read.Save.Player.Z - at.y).magnitude;
                Say(FormattableString.Invariant($"F5: {read.Save.Made} save at JS ({read.Save.Player.X:0.00}, {read.Save.Player.Z:0.00}), {off:0.00} m from the player; toast \"{saves.Toast}\""));
                if (read.Save.Made != GameSystems.Saves.SaveGame.ByQuickSave || off > 0.05 || read.Save.Cash != cash) { Fail(FormattableString.Invariant($"the quick-save is a {read.Save.Made} save {off:0.00} m off with ${read.Save.Cash}")); yield break; }
                yield return Shot("03a-quick-saved");

                // away, richer and hurt
                yield return rig.WalkTo(Js(295.6, 281), 0.8f, 20f);
                s.Wallet.Credit(40);
                s.Vitals.Damage(10, "smoke");
                float away = (Me - at).magnitude;
                if (away < 6f) { Fail(FormattableString.Invariant($"walked only {away:0.0} m away from the save")); yield break; }

                yield return rig.Tap(Key.F9);
                for (float until = Time.realtimeSinceStartup + 30f; saves.Loads == loads && Time.realtimeSinceStartup < until;) yield return null;
                for (float until = Time.realtimeSinceStartup + 5f; saves.Loading && Time.realtimeSinceStartup < until;) yield return null;
                if (saves.Loads != loads + 1 || saves.Loading) { Fail("F9 did not load the quick-save in 30 s"); yield break; }
                yield return rig.Seconds(0.8f);
                float error = (Me - at).magnitude;
                Say(FormattableString.Invariant($"F9 from {away:0.0} m away: back at JS ({Me.x:0.00}, {Me.y:0.00}), {error:0.00} m from the save ({saves.LastLoadError:0.00} m as placed), ${s.Wallet.Cash}, health {s.Vitals.Health:0.##}, armour {s.Vitals.Armour:0.##}, controls {(s.Motor.readDevices ? "on" : "off")}"));
                if (error > 0.5f) Fail(FormattableString.Invariant($"the quick-load put the player {error:0.00} m from where he saved"));
                if (s.Wallet.Cash != cash || Math.Abs(s.Vitals.Health - health) > 1e-6 || Math.Abs(s.Vitals.Armour - armour) > 1e-6)
                    Fail(FormattableString.Invariant($"the quick-load left ${s.Wallet.Cash}, health {s.Vitals.Health:0.##} and armour {s.Vitals.Armour:0.##} (want ${cash}, {health:0.##} and {armour:0.##})"));
                if (!s.Motor.enabled || !s.Motor.readDevices || !s.Motor.Grounded) Fail("the player has no controls or no ground after the quick-load");
                yield return Shot("03b-quick-loaded");
                if (Failed) yield break;

                // wanted: no quick-save (the police stay off for it)
                bool police = s.Police != null && s.Police.enabled;
                if (s.Police != null) s.Police.enabled = false;
                s.Crime.Level.Crime(GameSystems.Wanted.Crimes.Carjack, OpenCity.Wanted.CrimeReporter.Js(s.Motor.transform.position),
                    new[] { new GameSystems.Wanted.Witness("smoke-officer", 0.1, official: true) }, Time.time);
                for (float until = Time.time + 3f; s.Crime.Stars < 1 && Time.time < until;) yield return null;
                int refused = saves.Refusals;
                yield return rig.Tap(Key.F5);
                yield return null;
                bool ok = saves.Refusals == refused + 1 && saves.LastRefusal == GameSystems.Saves.SaveRules.WantedRefusal && saves.Saves == written + 1;
                Say($"F5 with {s.Crime.Stars} star(s): \"{saves.LastRefusal}\"");
                yield return Shot("03c-save-refused");
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = police; }
                s.Crime.Level.Clear();
                if (!ok) Fail($"F5 while wanted was not refused ({s.Crime.Stars} stars, \"{saves.LastRefusal}\", {saves.Saves - written} saves)");
                if (!Failed) yield return SlotPages();
                meter.Skip();
            }

            /// <summary>BACKLOG 28, 72: the pause menu's Save game page writes slot 1 and its Load game page lists it; the title screen
            /// (which an automated run never gets by itself) offers Continue from the newest save.</summary>
            IEnumerator SlotPages()
            {
                s.Menu.Show(true);
                yield return null;
                var slots = s.Menu.Slots;
                slots.Show(true);
                yield return null;
                slots.Choose("slot1");
                var read = s.Saves.Store.Read("slot1");
                yield return Shot("03d-save-page");
                string saved = slots.Why;
                slots.Show(false);
                yield return null;
                yield return Shot("03e-load-page");
                bool listed = slots.Selected == GameSystems.Saves.SaveStore.Auto;
                s.Menu.Show(false);
                yield return null;
                if (!read.Ok || read.Save.Made != GameSystems.Saves.SaveGame.ByMenu) { Fail($"the pause menu's Save game wrote no slot 1 ({read.Status} {read.Problem}; \"{saved}\")"); yield break; }
                if (!listed) { Fail($"the Load game page selected {slots.Selected}, not the autosave"); yield break; }
                var title = TitleScreen.Create(s.Saves.Store.Folder);
                yield return null;
                yield return null;
                string first = title.Selected;
                yield return Shot("03f-title");
                UnityEngine.Object.Destroy(title.gameObject);
                yield return null;
                Say($"pause menu: \"{saved}\"; load page lists {string.Join(", ", GameSystems.Saves.SaveStore.Slots)}; title screen selects {first}");
                if (first != TitleScreen.ContinueItem) Fail($"the title screen selected {first}, not Continue, with saves on disk");
            }

            /// <summary>Why a number key might not draw: the gates PlayerWeapons reads (on foot, devices read, camera following).</summary>
            string Arming()
            {
                var w = s.Weapons;
                var f = s.Follow;
                return FormattableString.Invariant($"car {s.CarEntry?.State}, bike {s.BikeEntry?.State}, motor on {s.Motor.enabled} reads {s.Motor.readDevices} controller {s.Motor.Controller != null && s.Motor.Controller.enabled}, follow on {f != null && f.enabled} point {(f != null && f.followPoint != null)}, weapons read {w?.readDevices} slot {w?.Slots?.Current ?? "holstered"} shown {w?.Shown}, jack {s.Jack?.Driver}, timeScale {Time.timeScale:0.##}");
            }

            string Wanted(string when) => FormattableString.Invariant($"wanted after the {when}: {s.Crime.Stars} star(s), heat {s.Crime.Level.Heat:0}, {s.Crime.State}, {s.Crime.Witnessed} crime(s) reported, {s.Crime.Unwitnessed} unseen, {s.Crime.Level.PendingCount} call(s) pending; witnesses posed {s.Witnesses.Shown} ({s.Witnesses.Phoned} on the phone), {s.Witnesses.DrawnThisFrame} drawn now, crowd held {s.Crowd.Calls}");

            string Calls() => s.Crime.Calls.Count == 0 ? "no call on" : "calls " + string.Join(", ", s.Crime.Calls.Select(c => FormattableString.Invariant(
                $"{c.Id} {c.Stage} {c.Progress:0.00} ({c.SecondsLeft:0.0} s left{(c.Located ? FormattableString.Invariant($", {Flat(c.Feet, s.Motor.transform.position):0} m off") : "")}{(c.FollowUp ? ", follow-up" : "")})"))) +
                "; " + Marker() + FormattableString.Invariant($"; HUD '{s.Missions.Model.WantedCall}'");

            string Marker()
            {
                var m = s.CallMarkers;
                if (m == null || m.Shown == 0) return "no marker";
                Vector3 p = s.City.Cam.WorldToScreenPoint(m.FirstAt);
                return FormattableString.Invariant($"markers {m.Shown}, the first at screen ({p.x:0}, {p.y:0}) depth {p.z:0.0} m, {m.FirstSize:0.00} m wide, {(m.FirstVisible ? "drawn" : "not drawn")}");
            }

            static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

            /// <summary>Clear road (m, at most <paramref name="most"/>) from <paramref name="car"/> along <paramref name="way"/>: traffic and the session's parked cars in a 5 m wide strip.</summary>
            float Room(PlayerCar car, Vector3 way, float most = 30f)
            {
                Vector3 from = car.Model.position;
                float room = most;
                void By(Vector3 p)
                {
                    Vector3 d = p - from;
                    float along = Vector3.Dot(d, way), side = Vector3.Cross(way, d).magnitude;
                    if (along > 0f && side < 2.5f) room = Mathf.Min(room, along);
                }
                foreach (var o in s.Runner.Traffic.Cars) { s.Runner.EnginePose(o, out Vector3 p, out _); By(p); }
                foreach (var o in CarEntry.Cars) if (o != car && o != null && o.Model != null) By(o.Model.position);
                return room;
            }

            // ---- a witness's call, stopped ----

            /// <summary>
            /// The player walks up to a walker in sight and threatens someone there (the crime, made by hand: there is no shove yet); the
            /// walker reacts, takes the phone out (the marker, the HUD's bar), the player runs up and E stops each call made: no star.
            /// </summary>
            IEnumerator WitnessStop()
            {
                meter.Begin("witness");
                yield return OwnStart("witness", PlaySession.Starts[0]);
                if (Failed) yield break;
                var people = s.Crime.Witnesses;
                if (people == null) { Fail("no witnesses in the session"); yield break; }
                var near = new List<OpenCity.Wanted.CrimeReporter.Candidate>();
                OpenCity.Wanted.CrimeReporter.Candidate who = default;
                bool found = false;
                for (float until = Time.time + 30f; !found && Time.time < until;)
                {
                    near.Clear();
                    Vector3 me = s.Motor.transform.position;
                    people.Near(me, 40f, near);
                    foreach (var c in near)
                        if (!c.Guard && people.Where(c, out var f) && Flat(f, me) > 3f && s.Crime.LineOfSight(me + Vector3.up * 1.5f, f + Vector3.up * 1.5f)) { who = c; found = true; break; }
                    if (!found) yield return rig.Seconds(0.5f);
                }
                if (!found) { Fail("no walker in sight within 40 m for 30 s"); yield break; }
                Vector3 Feet() => people.Where(who, out var f) ? f : who.Feet;
                Say(FormattableString.Invariant($"witness: {who.Id} {Flat(Feet(), s.Motor.transform.position):0} m off"));
                yield return rig.WalkTo(Feet, 7f, 15f);
                Vector3 at = s.Motor.transform.position;
                if (!s.Crime.Report(GameSystems.Wanted.Crimes.Menacing, at)) { Fail("nobody saw the threat: " + Wanted("threat")); yield break; }
                int callers = s.Crime.LastCallers.Count;
                Say(FormattableString.Invariant($"witness: a threat at {Flat(Feet(), at):0} m from {who.Id}: {s.Crime.LastWitnesses.Count} saw it, {callers} call(s), first {s.Crime.LastCaller.Id} ({s.Crime.LastCaller.Call})"));
                yield return rig.Seconds(1.6f);
                yield return Shot("17b-witness-calling");
                Say("witness: " + Calls());
                if (s.CallMarkers == null || s.CallMarkers.Shown < 1) Say("witness: no call marker drawn");
                if (string.IsNullOrEmpty(s.Missions.Model.WantedCall)) Fail("the HUD shows no witness call: " + Calls());
                // run up to each caller in turn and press E
                int stops = 0;
                bool shotStopped = false, shotPrompt = false;
                for (int i = 0; i < 4 && !Failed; i++)
                {
                    OpenCity.Wanted.CrimeReporter.CallView call = default;
                    bool any = false;
                    foreach (var c in s.Crime.Calls) if (c.Located && !c.Official && (!any || Flat(c.Feet, s.Motor.transform.position) < Flat(call.Feet, s.Motor.transform.position))) { call = c; any = true; }
                    if (!any) break;
                    string id = call.Id;
                    Vector3 CallerAt()
                    {
                        foreach (var c in s.Crime.Calls) if (c.Id == id && c.Located) return c.Feet;
                        return s.Motor.transform.position; // the call is over: stop where he is
                    }
                    rig.Set(Key.LeftShift, true);
                    yield return rig.WalkTo(CallerAt, 2.6f, 10f);
                    bool still = s.Crime.Calls.Exists(c => c.Id == id);
                    if (still)
                    {
                        // lane polish-1: the prompt in reach of the caller (an F prompt, a car door, outranks it)
                        string prompt = s.Leg.Hud().Prompt;
                        if (string.IsNullOrEmpty(prompt)) Fail("no 'E  Stop call' prompt 2.6 m from a caller: " + Calls());
                        else if (prompt != OpenCity.Wanted.CrimeReporter.StopCallPrompt) Say($"witness: the prompt by the caller is '{prompt}'");
                        if (!shotPrompt)
                        {
                            shotPrompt = true;
                            yield return Shot("17b2-stop-call-prompt");
                            if (s.CallMarkers != null) Say(FormattableString.Invariant($"witness: marker on the head {s.CallMarkers.FirstOnHead}, at {s.CallMarkers.FirstAt}, size {s.CallMarkers.FirstSize:0.00} m"));
                        }
                    }
                    // lane smoke-flakes: the prompt's shot (a HIGH frame stalls) may have run the call out: E only on one still going, and a
                    // miss only if it goes on after E
                    still = still && s.Crime.Calls.Exists(c => c.Id == id);
                    int before = s.Crime.Threatened;
                    if (still) yield return rig.Tap(Key.E);
                    if (s.Crime.Threatened > before) stops++;
                    bool missed = still && s.Crime.Threatened == before && s.Crime.Calls.Exists(c => c.Id == id);
                    Say(FormattableString.Invariant($"witness: {id} {(still ? s.Crime.Threatened > before ? "stopped with E" : missed ? "not stopped by E" : "finished the call as E went in" : "had finished the call")} ({Flat(CallerAt(), s.Motor.transform.position):0.0} m off)"));
                    if (missed) { Fail("E 2.6 m from a caller did not stop the call: " + Calls()); yield break; }
                    if (stops == 1 && !shotStopped)
                    {
                        shotStopped = true;
                        yield return rig.Seconds(0.35f);
                        if (s.Missions.Model.WantedCall != "CALL STOPPED") Fail($"witness: the HUD shows '{s.Missions.Model.WantedCall}' after the stop");
                        yield return Shot("17c-witness-stopped");
                    }
                }
                rig.Keys();
                for (float until = Time.time + 14f; s.Crime.Level.PendingCount > 0 && Time.time < until;) yield return null;
                Say(FormattableString.Invariant($"witness: {stops} call(s) stopped of {callers}; ") + Wanted("threat"));
                if (stops == 0) Fail("no witness call was stopped: " + Wanted("threat"));
                else if (stops >= callers && s.Crime.Stars > 0) Fail("every call was stopped but a star came: " + Wanted("threat"));
                yield return rig.Seconds(0.5f);
                s.Crime.Level.Clear();
            }

            // ---- a carjack ----

            IEnumerator Jack()
            {
                meter.Begin("to-jack");
                // the police wait for their own leg: a unit is there in seconds and would arrest the player mid-carjack
                yield return OwnStart("jack", PlaySession.Starts[0]);
                if (Failed) yield break;
                Vector3 me = s.Motor.transform.position;
                double Gap(GameSystems.Traffic.TrafficCar c)
                {
                    s.Runner.EnginePose(c, out Vector3 p, out _);
                    return new Vector2(p.x - me.x, p.z - me.z).magnitude;
                }
                // a car that stands with room ahead of it to drive off into
                bool Clear(GameSystems.Traffic.TrafficCar c) => !s.Runner.Traffic.Cars.Any(o =>
                {
                    if (o == c) return false;
                    double dx = o.Pose.X - c.Pose.X, dz = o.Pose.Z - c.Pose.Z, sin = Math.Sin(c.Pose.Yaw), cos = Math.Cos(c.Pose.Yaw);
                    double ahead = dx * sin + dz * cos, side = Math.Abs(dx * cos - dz * sin);
                    return ahead > 0 && ahead < 16 && side < 2.5;
                }) && !CarEntry.Cars.Any(o =>
                {
                    if (o == null || o.Model == null) return false; // the session's own parked cars stand in lanes too
                    s.Runner.EnginePose(c, out Vector3 p, out Quaternion r);
                    Vector3 d = o.Model.position - p, way = r * Vector3.forward;
                    float ahead = Vector3.Dot(d, way);
                    return ahead > 0f && ahead < 16f && Vector3.Cross(way, d).magnitude < 2.5f;
                });
                // lane playtest-fix: the leg used to halt its car (Traffic.Halt) and walk to the driver's door in the road, which hid what the
                // owner met: nothing to steal from the pavement, and a car at a red pulled away as he came. Now the car is not held: the
                // player comes from the kerb side (the front passenger's door), on W and the mouse, and presses F the frame "F  Steal car"
                // shows, whether the car still stands or is moving off (up to CarJack.MaxSpeed). A car that got away is followed by another.
                GameSystems.Traffic.TrafficCar target = null;
                var tried = new HashSet<string>();
                float jackedAt = 0f;
                for (int attempt = 0; attempt < 4 && s.Jack.Steals == 0; attempt++)
                {
                    target = null;
                    for (float until = Time.time + 90f; target == null && Time.time < until;)
                    {
                        me = s.Motor.transform.position;
                        target = s.Runner.Traffic.Cars.Where(c => c.Speed < 0.5 && !c.Stationary && !tried.Contains(c.Id) && !OpenCity.Traffic.CarCatalog.IsPolice(c.Role) && Gap(c) < 150 && Clear(c)).OrderBy(Gap).FirstOrDefault();
                        if (target == null) yield return rig.Seconds(0.5f);
                    }
                    if (target == null) { Fail("no traffic car stood with room ahead within 150 m for 90 s"); yield break; }
                    tried.Add(target.Id);
                    var aim = target;
                    string model = OpenCity.Traffic.CarCatalog.Models[OpenCity.Traffic.CarCatalog.ModelOf(aim)];
                    var seat = CarEntryData.Car(model).Seat(CarEntry.Passenger) ?? CarEntryData.Car(model).Seat(CarEntry.Driver);
                    Vector3 last = Vector3.zero;
                    Vector3 Door()
                    {
                        if (s.Runner.Traffic.Get(aim.Id) == null) return last;
                        s.Runner.EnginePose(aim, out Vector3 p, out Quaternion r);
                        return last = p + r * CarFrame.Point(seat.entry);
                    }
                    s.Runner.EnginePose(aim, out Vector3 centre, out _);
                    Vector3 door = Door(), outward = door - centre;
                    outward.y = 0f;
                    outward.Normalize();
                    Vector3 stand = door + outward * 4f; // outside the reach (entryRange + ReachExtra, 3.45 m): W and the mouse bring him in
                    Vector3 look = -outward;
                    s.Motor.Teleport(stand + Vector3.up * 0.05f, Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg);
                    Say(FormattableString.Invariant($"carjack: {aim.Id} ({model}) stands at JS ({aim.Pose.X:0.0}, {aim.Pose.Z:0.0}), not held; the player comes to its {seat.id} door"));
                    yield return rig.Seconds(0.3f);
                    bool Offered() => s.Leg.Hud().Prompt.StartsWith(CarJack.StealPrompt, StringComparison.Ordinal);
                    yield return rig.WalkTo(Door, 0.7f, 12f, Offered);
                    if (!Offered()) yield return rig.Seconds(0.3f);
                    double speed = s.Runner.Traffic.Get(aim.Id)?.Speed ?? -1;
                    if (!Offered())
                    {
                        Say(FormattableString.Invariant($"carjack: no steal prompt at {aim.Id} (speed {speed:0.0} m/s, prompt '{s.Leg.Hud().Prompt}'): it got away"));
                        if (attempt == 3) { Fail($"the prompt at the traffic car's door is '{s.Leg.Hud().Prompt}' after four cars"); yield break; }
                        continue;
                    }
                    // the carjack's own report, apart from what the shots earlier made
                    s.Crime.Level.Clear();
                    yield return Shot("18-jack-door");
                    meter.Begin("carjack");
                    jackedAt = Time.time;
                    yield return rig.Tap(Key.F);
                    Say(FormattableString.Invariant($"carjack: F at {aim.Id} going {speed:0.0} m/s: {s.Jack.Steals} steal(s), through the {s.Jack.StolenThrough} door"));
                    if (s.Jack.Steals != 1 || s.Jack.Stolen == null) { Fail("F at the steal prompt did not take the car out of the traffic"); yield break; }
                }
                if (s.Jack.Steals != 1 || s.Jack.Stolen == null) { Fail("no car stolen"); yield break; }
                var car = s.Jack.Stolen;
                // F takes whichever slow car's door is nearest: one that pulled up in the near lane may stand between the player and the target
                if (s.Jack.StolenId != target.Id) Say($"carjack: F took {s.Jack.StolenId} ({car.Data.Id}), which pulled up nearer than {target.Id}");
                if (s.Runner.Traffic.Get(s.Jack.StolenId) != null) Fail($"the stolen car {s.Jack.StolenId} is still in the traffic");
                Say(FormattableString.Invariant($"carjack: {s.Crime.LastWitnesses.Count} witness(es) ({string.Join(", ", s.Crime.LastWitnesses.GetRange(0, Math.Min(6, s.Crime.LastWitnesses.Count)).ConvertAll(w => FormattableString.Invariant($"{w.Id} {w.Delay:0.00} s")))}{(s.Crime.LastWitnesses.Count > 6 ? ", ..." : "")}), caller {s.Crime.LastCaller.Id}"));
                if (s.Crime.LastCrime != GameSystems.Wanted.Crimes.Carjack) Fail("the carjack was not reported to the wanted level (" + Wanted("carjack") + ")");
                // at the driver's door he pulls the driver out; at the passenger's the driver gets out of his own door as the player comes
                for (float until = Time.time + 12f; !s.CarEntry.Pulling && s.Jack.Driver != CarJack.DriverState.Stumbling && s.Jack.DriversOut == 0 && Time.time < until;) yield return null;
                if (s.Jack.StolenThrough == CarEntry.Driver && !s.CarEntry.Pulling) { Fail($"the player did not open the door to pull the driver out ({s.CarEntry.State}, {s.Jack.Driver})"); yield break; }
                yield return rig.Seconds(0.45f);
                yield return Shot("19-jack-pull");
                for (float until = Time.time + 6f; s.Jack.Driver != CarJack.DriverState.Stumbling && Time.time < until;) yield return null;
                yield return rig.Seconds(0.25f);
                yield return Shot("20-jack-stumble");
                for (float until = Time.time + 20f; s.CarEntry.State != CarEntry.Phase.Seated && Time.time < until;) yield return null;
                if (s.CarEntry.State != CarEntry.Phase.Seated || s.CarEntry.Car != car) { Fail($"the player did not end up at the wheel of the stolen car ({s.CarEntry.State}, {s.CarEntry.Message})"); yield break; }
                if (s.Jack.DriversOut != 1) { Fail("the driver was not pulled out"); yield break; }
                for (float until = Time.time + 3f; s.Crowd.Joined < 1 && Time.time < until;) yield return null;
                if (s.Crowd.Joined < 1) { Fail("the pulled-out driver did not join the crowd"); yield break; }
                yield return rig.Seconds(0.4f);
                Vector2 dropped = s.City.Js(s.Jack.LastDriverAt);
                bool walking = s.Crowd.WalkerOf(s.Crowd.LastJoinedSlot, out double wx, out double wz, out string mode);
                Say(FormattableString.Invariant($"carjack: the driver joined the crowd at JS ({dropped.x:0.0}, {dropped.y:0.0}); {(walking ? $"drawn 0.8 s later {new Vector2((float)wx - dropped.x, (float)wz - dropped.y).magnitude:0.0} m on, {mode}" : "not drawn 0.8 s later")}"));
                yield return Shot("21-jack-seated");
                Say(Wanted("carjack") + "; " + Calls());
                // the calls take 5-12 s: the star comes when the first goes through (the driver's, or a walker's)
                float waited = Time.time;
                for (float until = Time.time + 14f; s.Crime.Stars < 1 && Time.time < until;) yield return null;
                Say(FormattableString.Invariant($"carjack: the star {Time.time - waited:0.0} s after the seat, {Time.time - jackedAt:0.0} s after the crime; ") + Calls());
                if (s.Crime.Stars < 1) Fail("no star for the carjack: " + Wanted("carjack"));
                if (Time.time - jackedAt < 4.5f) Fail(FormattableString.Invariant($"the carjack's star came {Time.time - jackedAt:0.0} s after the crime: the call should take 5 s or more"));
                meter.Begin("drive-stolen");
                Vector3 from = car.Model.position;
                // off the way there is room: forward, or back (S reverses from a stop) when the queue moved up ahead
                float ahead = Room(car, car.Model.forward), behind = Room(car, -car.Model.forward);
                bool back = ahead < 10f && behind > ahead;
                Say(FormattableString.Invariant($"carjack: {ahead:0} m clear ahead, {behind:0} m behind: drives {(back ? "back" : "off")}"));
                rig.Keys(back ? Key.S : Key.W);
                yield return rig.Seconds(back ? 2.6f : 2.2f);
                rig.Keys(Key.Space);
                for (float until = Time.time + 5f; car.Rig.Body.linearVelocity.magnitude > 0.3f && Time.time < until;) yield return null;
                rig.Keys();
                float moved = (car.Model.position - from).magnitude;
                Say(FormattableString.Invariant($"carjack: drove the stolen {car.Data.Id} {moved:0.0} m"));
                if (moved < 2f) Fail(FormattableString.Invariant($"the stolen car moved {moved:0.0} m on W"));
                yield return Shot("22-jack-drove");
                meter.Begin("leave-stolen");
                yield return GetOut();
                if (Failed) yield break;
                Vector3 left = car.Model.position;
                yield return rig.Seconds(1.5f);
                yield return Shot("23-jack-out");
                if (!CarEntry.Cars.Contains(car) || !s.Cars.Contains(car) || !car.Parked || (car.Model.position - left).magnitude > 0.3f)
                    Fail("the stolen car did not stay parked where the player left it");
            }

            // ---- the police ----

            /// <summary>
            /// From the carjack's star: a unit comes with the lights and the siren (the player turned to watch it come), an officer gets out
            /// and arrests the player standing by the stolen car, the bail goes, and he is back at the police station with no stars and the
            /// units on patrol.
            /// </summary>
            IEnumerator Police()
            {
                meter.Begin("police");
                var p = s.Police;
                if (p == null || p.Force == null) { Fail("no police in the session"); yield break; }
                p.enabled = true;
                if (s.Crime.Stars < 1)
                {
                    Say("police: no star left from the carjack: an officer's report of one");
                    s.Crime.Level.Crime(GameSystems.Wanted.Crimes.Carjack, OpenCity.Wanted.CrimeReporter.Js(s.Motor.transform.position),
                        new[] { new GameSystems.Wanted.Witness("smoke-officer", 0.1, official: true) }, Time.time);
                    for (float until = Time.time + 3f; s.Crime.Stars < 1 && Time.time < until;) yield return null;
                }
                int cash = s.Wallet.Cash;
                for (float until = Time.time + 20f; p.Force.Responding == 0 && Time.time < until;) yield return null;
                if (p.Force.Responding == 0) { Fail($"no police unit responded in 20 s at {s.Crime.Stars} star(s)"); yield break; }
                GameSystems.Police.PoliceUnit unit = null;
                float sirenSeen = 0f, dispatched = Time.time, nearestUnit = float.PositiveInfinity;
                bool shot = false;
                float nextNote = Time.time + 10f;
                string Unit()
                {
                    var uc = unit != null ? p.Force.Car(unit) : null;
                    if (uc == null) return "no unit car";
                    Vector2 me = s.City.Js(s.Motor.transform.position);
                    return FormattableString.Invariant($"{unit} {new Vector2((float)uc.Pose.X - me.x, (float)uc.Pose.Z - me.y).magnitude:0} m off at JS ({uc.Pose.X:0}, {uc.Pose.Z:0}), {uc.Speed:0.0} m/s, on {uc.Edge} at {uc.S:0}, response {uc.Response?.Edge} at {uc.Response?.S:0}, route {uc.Route?.Count ?? 0}");
                }
                string Officer()
                {
                    if (p.Officers.Count == 0) return "";
                    var o = p.Officers[0];
                    Vector2 js = s.City.Js(o.At);
                    return FormattableString.Invariant($" (officer {o.Id} at JS ({js.x:0.0}, {js.y:0.0}), {(o.At - s.Motor.transform.position).magnitude:0.0} m off, {(o.Nav == null ? "no nav" : $"{(o.Nav.Direct ? "direct" : "by road")}, steps {o.Nav.Steps}, turned {o.Nav.Turned}, stalled {o.Nav.Stalled}")})");
                }
                // (a) the first officer to take hold of the player: F mashed, he breaks free (a star more for resisting); (b) the next one
                // cuffs him with no struggle: busted; (c) after the station, a shootout at two stars in which he kills an officer
                bool struggled = false;
                float cuffedFor = 0f;
                for (float until = Time.time + 75f; p.Busts == 0 && Time.time < until;)
                {
                    if (p.Cuffing != null && !struggled)
                    {
                        struggled = true;
                        yield return BreakFree();
                        if (Failed) yield break;
                        until = Math.Max(until, Time.time + 45f);
                        continue;
                    }
                    if (p.Cuffing != null && struggled) cuffedFor = p.Cuffing.Elapsed > cuffedFor ? (float)p.Cuffing.Elapsed : cuffedFor;
                    // lane smoke-flakes: the reporting officer keeps the player identified until an officer is out and has him, as in the
                    // shootout. On MINIMAL the unit identified him at 39 m, the 0.35 s hold ran out as it turned past him, the level went
                    // to Search and the unit combed the roads to the north for the rest of the 75 s.
                    if (p.Cuffing == null && !s.Crime.Level.Identified && (p.Officers.Count == 0 || p.Perception == null || !p.Perception.AnyIdentified))
                        s.Crime.Level.Identify("smoke-officer", OpenCity.Wanted.CrimeReporter.Js(s.Motor.transform.position), s.Crime.Vehicle?.Invoke(), s.Crime.Look?.Invoke(), null, Time.time);
                    unit = p.Force.Units.FirstOrDefault(u => u.Responding) ?? unit;
                    if (p.SirenPlaying) sirenSeen += Time.deltaTime;
                    if (unit != null && p.Force.Car(unit) is { } uc0)
                    {
                        Vector2 me0 = s.City.Js(s.Motor.transform.position);
                        nearestUnit = Mathf.Min(nearestUnit, new Vector2((float)uc0.Pose.X - me0.x, (float)uc0.Pose.Z - me0.y).magnitude);
                    }
                    if (Time.time >= nextNote) { nextNote = Time.time + 10f; Say("police: " + Unit() + Officer()); }
                    var c = p.Force.Car(unit);
                    if (!chased && c != null && unit.Closing && (Math.Abs(c.Speed) > 2.5 && nearestUnit < 70f || unit.Arrived))
                    {
                        // the chase cam behind the unit as it comes: the navy livery and the light bar flashing
                        chased = true;
                        yield return ChaseShot(c, "24-police-chase");
                        Say("police: chase cam " + Unit());
                        continue;
                    }
                    if (!shot && c != null && unit.Arrived)
                    {
                        // face the unit: the camera behind the player looks at it
                        s.Runner.EnginePose(c, out Vector3 at, out _);
                        Vector3 me = s.Motor.transform.position, to = at - me;
                        s.Motor.Teleport(me, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg);
                        yield return rig.Seconds(0.3f);
                        shot = true;
                        Say(FormattableString.Invariant($"police: {unit.Id} arrived {Time.time - dispatched:0.0} s after the dispatch, {new Vector2(at.x - me.x, at.z - me.z).magnitude:0} m off, siren heard {sirenSeen:0.0} s, {p.Force.Responding} unit(s), {p.Force.Units.Count - p.Force.Responding} on patrol"));
                        yield return Shot("24-police-arrive");
                        continue;
                    }
                    if (!shotParked && struggled && p.Force.Units.Count(u => u.Closing && u.PulledUp) >= 2)
                    {
                        shotParked = true;
                        yield return UnitsParked();
                        continue;
                    }
                    if (p.Officers.Count > 0 && p.Officers[0].Body != null && !shotOfficer && (p.Officers[0].At - s.Motor.transform.position).magnitude < 6f)
                    {
                        shotOfficer = true;
                        yield return Shot("25-police-officer");
                        // the uniform close up: a camera 4.2 m in front of him (he walks on while the shot is taken), a little to his side, at head height
                        {
                            var o = p.Officers[0];
                            Vector3 face = s.Motor.transform.position - o.At;
                            face.y = 0f;
                            face = face.sqrMagnitude > 0.01f ? face.normalized : o.Body.transform.forward;
                            Vector3 side = Vector3.Cross(Vector3.up, face);
                            yield return WorldShot("25a-police-uniform", o.At + face * 4.2f + side * 0.6f + Vector3.up * 1.6f, o.At + face * 0.8f + Vector3.up * 1.0f, 42f);
                        }
                        continue;
                    }
                    yield return null;
                }
                if (!shot) Say("police: no unit arrived before the arrest");
                if (!chased) Say("police: no chase-cam shot of a unit closing in");
                if (p.Busts == 0) { Fail(FormattableString.Invariant($"not busted in 75 s: {p.Force.Responding} unit(s), {Unit()}, {p.Officers.Count} officer(s){Officer()}, broke free {p.BrokeFree}, {Wanted("police")}")); yield break; }
                if (!struggled) Fail("busted with no cuffing to struggle against first");
                else Say(FormattableString.Invariant($"police: cuffed again with no struggle: busted after {p.LastCuffSeconds:0.00} s of cuffing ({p.LastCuff}), {p.Cuffings} cuffings in all"));
                if (p.LastCuffSeconds < 2f) Fail(FormattableString.Invariant($"busted after {p.LastCuffSeconds:0.00} s of cuffing, under 2 s"));
                // the siren is heard from the nearest unit within PoliceRules.SirenRange; a unit stuck farther out sends its officer to
                // run (PoliceRules.StuckRange) and is never heard
                if (sirenSeen <= 0f && nearestUnit < GameSystems.Police.PoliceRules.SirenRange - 2)
                    Fail(FormattableString.Invariant($"no siren while the units came (nearest {nearestUnit:0} m)"));
                else if (sirenSeen <= 0f) Say(FormattableString.Invariant($"police: no siren heard, the unit stayed {nearestUnit:0} m out (siren range {GameSystems.Police.PoliceRules.SirenRange:0} m)"));
                yield return rig.Seconds(0.6f);
                yield return Shot("26-busted");
                for (float until = Time.time + 4f; p.Busting && Time.time < until;) yield return null;
                yield return rig.Seconds(0.5f);
                Vector2 now = s.City.Js(s.Motor.transform.position);
                var station = PoliceHost.Station;
                float fromStation = new Vector2(now.x - (float)station.X, now.y - (float)station.Z).magnitude;
                Say(FormattableString.Invariant($"police: busted, bail ${p.LastBail} (cash ${cash} -> ${s.Wallet.Cash}), {fromStation:0.0} m from the station, {s.Crime.Stars} star(s), {p.Force.Responding} responding, siren {p.SirenPlaying}"));
                if (p.LastBail != Math.Min(cash, GameSystems.Police.PoliceRules.Bail) || s.Wallet.Cash != cash - p.LastBail) Fail($"the bail: took ${p.LastBail} of ${cash}, ${s.Wallet.Cash} left");
                if (fromStation > 3f) Fail(FormattableString.Invariant($"not respawned at the police station ({station}): {fromStation:0.0} m off"));
                if (!OfficerNav.Free(s.Motor.transform.position)) Fail(FormattableString.Invariant($"respawned inside something at the police station ({station})"));
                if (s.Crime.Stars != 0 || p.Force.Responding != 0) Fail("still wanted after the arrest: " + Wanted("arrest"));
                yield return Shot("27-station");
                // and turned round: the station building he was let out of
                {
                    Vector3 here = s.Motor.transform.position;
                    s.Motor.Teleport(here, OpenCity.CityData.CityPlacement.YawDegrees(station.Yaw) + 180f);
                    yield return rig.Seconds(0.4f);
                    yield return Shot("27b-station-door");
                    s.Motor.Teleport(here, OpenCity.CityData.CityPlacement.YawDegrees(station.Yaw));
                }
                yield return rig.Seconds(2f);
                if (p.SirenPlaying) Fail("the siren still sounds with no stars");
                if (!Failed) yield return Shootout();
            }

            /// <summary>(a) Held by an officer: F mashed until he breaks free, the struggle bar on screen, the officer shoved down, a star more.</summary>
            IEnumerator BreakFree()
            {
                var p = s.Police;
                var o = p.Cuffer;
                int stars = s.Crime.Stars;
                Say(FormattableString.Invariant($"police: officer {o?.Id} took hold of the player at {stars} star(s){(s.Car != null ? " in the car" : "")}: mashing F"));
                // a car stopped round him first: the officer pulls him out, then the cuffs
                for (float until = Time.time + 6f; p.Cuffing != null && p.Cuffing.Elapsed <= 0 && Time.time < until;) yield return null;
                // lane smoke-flakes: F mashed as a player does, MashRate a second by the clock, half a second after the prompt shows;
                // the presses due inside a slow frame (or a screenshot's stall) all go in, as a keyboard delivers them. The route used to
                // tap once every four frames: five a second at 20 fps, and busted after 2.48 s on HIGH.
                yield return rig.Seconds(MashReaction);
                var mash = new Mash(MashRate);
                for (float until = Time.realtimeSinceStartup + 0.5f; p.Cuffing != null && Time.realtimeSinceStartup < until;) { mash.Press(rig); yield return null; }
                if (p.Cuffing != null)
                {
                    var overlay = s.PoliceOverlay;
                    Say(FormattableString.Invariant($"police: struggling {p.Cuffing.Progress:0.00} after {p.Cuffing.Elapsed:0.00} s ({p.Cuffing.Presses} presses of {mash.Sent} sent), bark \"{p.Bark}\", prompt shown {overlay != null && overlay.StruggleShown}"));
                    if (overlay == null || !overlay.StruggleShown) Fail("no \"" + PoliceHost.StrugglePrompt + "\" prompt while cuffed");
                    // from his side: the officer behind him and his hands behind his back both in the shot, not hidden by his back
                    Vector3 side = s.Motor.transform.position + s.Motor.transform.right * 4f;
                    FaceAt(side);
                    s.Motor.cameraPitch = 0.25f;
                    yield return null;
                    mash.Press(rig);
                    yield return Shot("25b-police-cuffing");
                }
                for (float until = Time.realtimeSinceStartup + 8f; p.Cuffing != null && Time.realtimeSinceStartup < until;) { mash.Press(rig); yield return null; }
                rig.Set(Key.F, false);
                Say(FormattableString.Invariant($"police: mashed F {mash.Sent} times in {mash.Seconds:0.00} s ({mash.Sent / Mathf.Max(0.01f, mash.Seconds):0.0} a second), {Time.frameCount - mash.Frame0} frames; the cuffing: {p.LastCuff} after {p.LastCuffSeconds:0.00} s"));
                if (p.BrokeFree == 0) { Fail(FormattableString.Invariant($"mashing F {MashRate:0} a second did not break free: {p.LastCuff} after {p.LastCuffSeconds:0.00} s, {mash.Sent} presses sent, busts {p.Busts}")); yield break; }
                yield return rig.Seconds(0.4f);
                Say(FormattableString.Invariant($"police: broke free after {p.LastCuffSeconds:0.00} s, stars {stars} -> {s.Crime.Stars}, officer down {(o != null && o.DownUntil > Time.time)}, bark \"{p.Bark}\""));
                if (s.Crime.Stars <= stars) Fail("breaking free did not add a star for resisting arrest");
                // the shoved officer beside him in the shot, not behind his back
                if (o != null) FaceAt(o.At, 35f);
                yield return rig.Seconds(0.3f);
                yield return Shot("25c-police-broke-free");
            }

            /// <summary>How fast the route mashes F against the cuffs (presses a second, by the clock) and how long after the prompt it starts.</summary>
            const float MashRate = 7f, MashReaction = 0.5f;

            /// <summary>Key presses at a steady rate by the real clock: each frame sends the presses due since the last (down and up as
            /// two events, so several in one frame all count with an event-counting reader).</summary>
            sealed class Mash
            {
                readonly float rate, start = Time.realtimeSinceStartup;
                public readonly int Frame0 = Time.frameCount;
                public int Sent { get; private set; }
                public float Seconds => Time.realtimeSinceStartup - start;
                public Mash(float rate) { this.rate = rate; }

                public void Press(BikeRouteRig rig, Key key = Key.F)
                {
                    int due = Mathf.FloorToInt(Seconds * rate) + 1;
                    for (; Sent < due; Sent++)
                    {
                        rig.Set(key, true);
                        rig.Set(key, false);
                    }
                }
            }

            /// <summary>The camera turned towards <paramref name="at"/>, <paramref name="offset"/> degrees to the side of it.</summary>
            void FaceAt(Vector3 at, float offset = 0f)
            {
                Vector3 d = at - s.Motor.transform.position;
                d.y = 0f;
                if (d.sqrMagnitude < 1e-4f) return;
                s.Motor.cameraYaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg + offset;
                s.Motor.cameraPitch = 0.2f;
            }

            Vector3 ChestOf(PoliceHost.Officer o)
            {
                var anim = o.Body != null ? o.Body.GetComponentInChildren<Animator>() : null;
                var chest = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Chest) : null;
                return chest != null ? chest.position : o.At + Vector3.up * 1.3f;
            }

            /// <summary>
            /// (c) Two stars and the pistol drawn: the units come, an officer aims and orders him to drop it, and the player shoots him down
            /// (kept alive by a heal when the officers' rounds bring him low). The kill brings three stars; then the stars are cleared.
            /// </summary>
            IEnumerator Shootout()
            {
                meter.Begin("police-shootout");
                var p = s.Police;
                var w = s.Weapons;
                if (w == null) { Say("shootout: no weapons"); yield break; }
                s.Crime.Level.Witnessed(GameSystems.Wanted.Crimes.Menacing, OpenCity.Wanted.CrimeReporter.Js(s.Motor.transform.position), Time.time, atLeastStars: 2, officer: "smoke-officer");
                for (float until = Time.time + 2f; s.Crime.Stars < 2 && Time.time < until;) yield return null;
                if (!w.Shown) yield return rig.Tap(Key.Digit1);
                yield return rig.Seconds(0.5f);
                Say(FormattableString.Invariant($"shootout: {s.Crime.Stars} star(s), {w.Current?.Id} drawn {w.Shown}, {p.Force.Responding} unit(s) responding"));
                if (!w.Shown) { Fail("shootout: 1 did not draw the pistol"); yield break; }
                int shots0 = p.PoliceShots, kills0 = p.OfficersKilled, healed = 0;
                double dealt0 = p.PlayerDamage;
                void KeepAlive()
                {
                    if (s.Vitals.Health >= 45) return;
                    healed++;
                    s.Vitals.Restore();
                }
                // a line both ways: the officer has his line of fire, and the player's camera and gun see his chest (not one crouched
                // behind his own car, which the player's rounds would only hit)
                int sightMask = Physics.DefaultRaycastLayers & ~(1 << 2);
                bool InSight(PoliceHost.Officer o)
                {
                    if (o.Dead || o.Body == null || (o.At - s.Motor.transform.position).magnitude > 26f) return false;
                    Vector3 chest = ChestOf(o);
                    return !Physics.Linecast(s.City.Cam.transform.position, chest, sightMask, QueryTriggerInteraction.Ignore)
                        && !Physics.Linecast(s.Motor.transform.position + Vector3.up * 1.4f, chest, sightMask, QueryTriggerInteraction.Ignore);
                }
                PoliceHost.Officer target = null;
                string Officers() => p.Officers.Count == 0 ? "no officers" : string.Join("; ", System.Linq.Enumerable.Select(p.Officers, o => p.Describe(o) + (InSight(o) ? ", in the player's sight" : ", out of the player's sight")));
                float logAt = Time.time + 10f;
                for (float until = Time.time + 75f; target == null && Time.time < until;)
                {
                    KeepAlive();
                    // lane smoke-flakes: the officer who saw the threat keeps the player identified (WantedLevel.Identify each frame, as the
                    // police's own eyes do) until a unit's officer is out and one of the police has him. Witnessed alone held it 0.35 s: the
                    // level went to Search, the units combed the roads nearest them and on HIGH (two patrols, denser traffic) no officer came in 75 s.
                    if (!s.Crime.Level.Identified && (p.Officers.Count == 0 || p.Perception == null || !p.Perception.AnyIdentified))
                        s.Crime.Level.Identify("smoke-officer", OpenCity.Wanted.CrimeReporter.Js(s.Motor.transform.position), null, s.Crime.Look?.Invoke(), null, Time.time);
                    foreach (var o in p.Officers)
                        if (o.Intent.Aim && o.ClearShot && InSight(o)) { target = o; break; }
                    if (target == null && Time.time >= logAt) { logAt = Time.time + 10f; Say("shootout waiting: " + Officers() + "; units " + string.Join(", ", p.Force.Units.Where(u => u.Responding)) + "; " + Wanted("wait")); }
                    yield return null;
                }
                if (target == null) { Fail(FormattableString.Invariant($"shootout: no officer aimed at the armed player in sight in 75 s: {p.Officers.Count} officer(s), {p.Force.Responding} unit(s), police fired {p.PoliceShots - shots0}; {Officers()}; {Wanted("shootout")}")); yield break; }
                FaceAt(target.At, 12f);
                for (float until = Time.time + 2f; p.Bark.Length == 0 && Time.time < until;) { KeepAlive(); yield return null; }
                Say(FormattableString.Invariant($"shootout: officer {target.Id} aims from {(target.At - s.Motor.transform.position).magnitude:0.0} m, {target.Weapon?.Id}, stance {target.Intent.Stance}, bark \"{p.Bark}\", shots so far {p.PoliceShots - shots0}"));
                // over the shoulder with the gun up (right button): the officer aiming back in the crosshair, big enough to read
                if (!shotParked) yield return UnitsParked();
                var aimingAt = target;
                yield return AimAt(() => ChestOf(aimingAt) + Vector3.up * 0.1f, 24);
                Buttons(right: true);
                yield return Shot("28-police-aiming");
                // the player fires at whichever officer he can see, the first one first, until one of them is dead
                int fired = 0;
                for (float until = Time.time + 60f; p.OfficersKilled == kills0 && fired < 48 && Time.time < until;)
                {
                    KeepAlive();
                    if (target.Dead || !InSight(target))
                    {
                        PoliceHost.Officer next = null;
                        foreach (var o in p.Officers) if (InSight(o)) { next = o; break; }
                        if (next == null) { Buttons(right: true); yield return null; continue; }
                        target = next;
                    }
                    var aimed = target;
                    Vector3 last = ChestOf(aimed);
                    yield return AimAt(() => aimed.Dead || aimed.Body == null ? last : last = ChestOf(aimed), 6);
                    Buttons(right: true, left: true);
                    yield return null;
                    yield return null;
                    Buttons(right: true);
                    fired++;
                    yield return rig.Seconds(0.3f);
                    if (w.CurrentAmmo != null && w.CurrentAmmo.Rounds == 0) { yield return rig.Tap(Key.R); yield return rig.Seconds(1.4f); }
                }
                if (p.OfficersKilled > kills0 && !target.Dead) foreach (var b in p.Fallen) target = b;
                Buttons();
                string Stats() => FormattableString.Invariant($"officer {target.Id} dead {target.Dead}, health {target.Health.Health:0}; player fired {fired}; officers hit {p.OfficersHit}, killed {p.OfficersKilled - kills0}; police fired {p.PoliceShots - shots0} rounds, {p.PlayerHits} hits for {p.PlayerDamage - dealt0:0} damage, healed {healed}x; {s.Crime.Stars} star(s), hostile {p.Hostile}, bark \"{p.Bark}\"");
                if (!target.Dead) { Fail("shootout: the officer not killed: " + Stats()); yield break; }
                yield return rig.Seconds(1.2f);
                var down = target;
                Vector3 lying = down.Body != null ? ChestOf(down) : down.At + Vector3.up * 0.3f;
                yield return AimAt(() => lying, 24);
                Buttons(right: true);
                yield return Shot("29-police-officer-down");
                Buttons();
                Say("shootout: " + Stats());
                if (s.Crime.Stars < 3) Fail("killing an officer did not bring three stars: " + Stats());
                if (p.PoliceShots == shots0) Fail("the officers never fired at the armed player who shot at them: " + Stats());
                yield return ShootCar();
                yield return rig.Tap(Key.Digit1); // holstered
                p.StandDown();
                s.Crime.Level.Clear();
                s.Vitals.Restore();
                yield return rig.Seconds(1f);
                meter.Skip();
            }

            /// <summary>
            /// The units that came for the shootout, stopped: seen from above, and the gap between each two of them logged (their outlines
            /// at least <see cref="GameSystems.Police.PoliceRules.UnitGap"/> apart while closing in; never one inside another).
            /// </summary>
            IEnumerator UnitsParked()
            {
                var p = s.Police;
                var cars = new List<GameSystems.Traffic.TrafficCar>();
                Vector3 me = s.Motor.transform.position;
                foreach (var u in p.Force.Units)
                    if (p.Force.Car(u) is { } c && Math.Abs(c.Speed) < 0.5)
                    {
                        s.Runner.EnginePose(c, out Vector3 at, out _);
                        if ((at - me).magnitude < 45f) cars.Add(c);
                    }
                double least = double.PositiveInfinity;
                for (int i = 0; i < cars.Count; i++)
                    for (int j = 0; j < cars.Count; j++)
                        if (i != j)
                        {
                            var a = cars[i].Pose; var b = cars[j].Pose;
                            least = Math.Min(least, Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z)));
                        }
                Say(FormattableString.Invariant($"police units parked: {cars.Count} stopped within 45 m, nearest two centres {least:0.0} m apart"));
                if (cars.Count < 2) yield break;
                Vector3 mid = Vector3.zero;
                foreach (var c in cars) { s.Runner.EnginePose(c, out Vector3 at, out _); mid += at; }
                mid /= cars.Count;
                Vector3 back = me - mid;
                back.y = 0f;
                back = back.sqrMagnitude > 0.01f ? back.normalized : Vector3.forward;
                yield return WorldShot("28a-police-units-parked", mid + back * 13f + Vector3.up * 11f, mid, 55f);
            }

            /// <summary>(c, after the kill) The nearest police car in sight shot until its engine dies: it stops and smokes.</summary>
            IEnumerator ShootCar()
            {
                var p = s.Police;
                var w = s.Weapons;
                int sightMask = Physics.DefaultRaycastLayers & ~(1 << 2);
                GameSystems.Police.PoliceUnit unit = null;
                Vector3 Middle(GameSystems.Police.PoliceUnit u)
                {
                    var c = p.Force.Car(u);
                    if (c == null) return Vector3.zero;
                    s.Runner.EnginePose(c, out Vector3 at, out _);
                    return at + Vector3.up * 0.8f;
                }
                float best = 28f;
                foreach (var u in p.Force.Units)
                {
                    if (p.Force.Car(u) == null) continue;
                    Vector3 mid = Middle(u);
                    float d = Vector3.Distance(mid, s.Motor.transform.position);
                    if (d >= best || d < 5f) continue;
                    // the camera sees the car's middle (the first thing on the line is the car itself)
                    if (Physics.Linecast(s.City.Cam.transform.position, mid, out var hit, sightMask, QueryTriggerInteraction.Ignore) && Vector3.Distance(hit.point, mid) > 2.8f) continue;
                    best = d;
                    unit = u;
                }
                if (unit == null) { Say("police car: none in sight to shoot up"); yield break; }
                int fired = 0;
                for (; fired < 30 && p.Force.Car(unit) != null && !(p.HarmOf(unit)?.Disabled ?? false); fired++)
                {
                    KeepAliveAll();
                    yield return AimAt(() => Middle(unit), 5);
                    Buttons(right: true, left: true);
                    yield return null;
                    yield return null;
                    Buttons(right: true);
                    yield return rig.Seconds(0.25f);
                    if (w.CurrentAmmo != null && w.CurrentAmmo.Rounds == 0) { yield return rig.Tap(Key.R); yield return rig.Seconds(1.4f); }
                }
                Buttons();
                var harm = p.HarmOf(unit);
                Say(FormattableString.Invariant($"police car: {unit.Id} {best:0.0} m off, {fired} shots, {harm?.Hits ?? 0} hits, health {harm?.Health ?? 1:0.00}, dead {harm?.Disabled ?? false}; {p.CarsHit} police car(s) hit, {p.CarsDisabled} shot dead; {s.Crime.Stars} star(s)"));
                if (harm != null && harm.Disabled)
                {
                    yield return rig.Seconds(1.5f);
                    if (p.Force.Car(unit) != null) FaceAt(Middle(unit), 10f);
                    s.Motor.cameraPitch = 0.3f;
                    yield return rig.Seconds(0.4f);
                    yield return Shot("29b-police-car-smoking");
                }
            }

            void KeepAliveAll()
            {
                if (s.Vitals.Health < 45) s.Vitals.Restore();
            }

            bool shotOfficer, chased, shotParked;

            // ---- the drivers and the hospital ----

            /// <summary>
            /// Lane polish-3: where to stand the camera for a shot of the helicopter at <paramref name="heli"/> (its beam on the
            /// ground at <paramref name="beam"/>): 24 m out and 14 m below it, on the first of eight bearings (beside the beam first,
            /// so its cone does not stand in front) with a clear line to it, looking a little under it so the beam leaves the frame below.
            /// </summary>
            static (Vector3 eye, Vector3 at) HeliShot(Vector3 heli, Vector3 beam, Vector3 fallback)
            {
                Vector3 away = beam - heli;
                away.y = 0f;
                away = away.sqrMagnitude > 1f ? away.normalized : (fallback.sqrMagnitude > 1e-4f ? new Vector3(fallback.x, 0f, fallback.z).normalized : Vector3.forward);
                Vector3 look = heli - Vector3.up * 4f;
                Vector3 first = default;
                for (int i = 0; i < 8; i++)
                {
                    // beside the beam (90 and 270 degrees), then the diagonals, then along it and behind
                    float deg = new[] { 90f, 270f, 45f, 315f, 135f, 225f, 180f, 0f }[i];
                    Vector3 eye = heli + Quaternion.Euler(0f, deg, 0f) * away * 24f - Vector3.up * 14f;
                    if (i == 0) first = eye;
                    Vector3 to = heli - eye;
                    int mask = Physics.DefaultRaycastLayers & ~(1 << 2);
                    // both ways: a ray that starts inside a tower does not hit the tower's own walls; and the eye clear of the ground
                    if (!Physics.Raycast(eye, to.normalized, to.magnitude - 3f, mask, QueryTriggerInteraction.Ignore)
                        && !Physics.Raycast(heli - to.normalized * 3f, -to.normalized, to.magnitude - 3f, mask, QueryTriggerInteraction.Ignore)
                        && !Physics.CheckSphere(eye, 0.5f, mask, QueryTriggerInteraction.Ignore)
                        && !Physics.Raycast(eye, Vector3.down, 2f, mask, QueryTriggerInteraction.Ignore))
                        return (eye, look);
                }
                return (first, look);
            }

            /// <summary>A shot of <paramref name="at"/> from <paramref name="eye"/> (world points; the camera rig works relative to the player).</summary>
            IEnumerator WorldShot(string name, Vector3 eye, Vector3 at, float fov)
            {
                var root = s.Motor.transform;
                Quaternion yaw = Quaternion.Euler(0f, root.eulerAngles.y, 0f);
                yield return rig.SideShot("play-" + name, Quaternion.Inverse(yaw) * (eye - root.position), Quaternion.Inverse(yaw) * (at - root.position), fov, player: true);
                meter?.Skip();
            }

            /// <summary>
            /// BACKLOG 12: the pistol aimed at a traffic car's driver: he stops and puts his hands up within 2 s and reports the menacing;
            /// the player walking up to his door makes him get out and run, the car left in the road with the engine running; F gets the
            /// player in with no carjack pull.
            /// </summary>
            IEnumerator Reactions()
            {
                meter.Begin("drivers");
                var d = s.Drivers;
                var w = s.Weapons;
                if (d == null || w == null) { Fail("no driver reactions or no guns in the session"); yield break; }
                // lane smoke-flakes: from the spawn's street, whatever the legs before left (the shops leave the player at the market)
                yield return OwnStart("drivers", PlaySession.Starts[0]);
                if (Failed) yield break;
                Vector3 me = s.Motor.transform.position;
                double Gap(GameSystems.Traffic.TrafficCar c)
                {
                    s.Runner.EnginePose(c, out Vector3 p, out _);
                    return new Vector2(p.x - me.x, p.z - me.z).magnitude;
                }
                GameSystems.Traffic.TrafficCar target = null;
                for (float until = Time.time + 60f; target == null && Time.time < until;)
                {
                    target = s.Runner.Traffic.Cars.Where(c => c.Role == "civilian" && !c.Stationary && !c.Abandoning && c.Criminal == null && Gap(c) < 160).OrderBy(Gap).FirstOrDefault();
                    if (target == null) yield return rig.Seconds(0.5f);
                }
                if (target == null) { Fail("no civilian traffic car within 160 m for 60 s"); yield break; }
                s.Runner.Traffic.Halt(target.Id, 20);
                string model = OpenCity.Traffic.CarCatalog.Models[OpenCity.Traffic.CarCatalog.ModelOf(target)];
                var seat = CarEntryData.Car(model).Seat(CarEntry.Driver);
                s.Runner.EnginePose(target, out Vector3 centre, out Quaternion rot);
                Vector3 door = centre + rot * CarFrame.Point(seat.entry), outward = door - centre;
                outward.y = 0f;
                outward.Normalize();
                // a spot the aim reaches the driver from: DriverReactions drops an aim that a wall, tree, post or shelter cuts (cars do
                // not), and its ray starts at the chase camera, a few metres behind the player; the first spot tried, 7 m out from his
                // door, once stood behind the bus shelter at the jack-moving kerb (ps-high13, lane playtest-fix)
                int sightMask = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask & ~(1 << 2);
                Vector3 driverAt = centre + Vector3.up * 0.9f;
                bool Sees(Vector3 from) => !Physics.Linecast(from, driverAt, sightMask, QueryTriggerInteraction.Ignore);
                Vector3 stand = door + outward * 7f + rot * Vector3.back * 2f;
                bool clear = false;
                foreach (float o in new[] { 7f, 6f, 8f, 9f })
                {
                    foreach (float b in new[] { 2f, 0f, 4f, -2f })
                    {
                        Vector3 at = door + outward * o + rot * Vector3.back * b, toCar = driverAt - at;
                        toCar.y = 0f;
                        if (Sees(at + Vector3.up * 1.5f) && Sees(at - toCar.normalized * 4f + Vector3.up * 2.2f)) { stand = at; clear = true; break; }
                    }
                    if (clear) break;
                }
                if (!clear) Say($"drivers: no spot beside {target.Id} with a clear line to its driver; the aim goes from 7 m out");
                else if ((stand - (door + outward * 7f + rot * Vector3.back * 2f)).sqrMagnitude > 0.01f)
                    Say(FormattableString.Invariant($"drivers: 7 m out from {target.Id}'s door the line to its driver is cut; the player aims from {Vector3.Distance(stand, door):0.0} m off it"));
                Vector3 look = centre - stand;
                s.Motor.Teleport(stand + Vector3.up * 0.05f, Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg);
                yield return rig.Seconds(0.6f);
                if (w.Shown) Say("drivers: the pistol was already out at the leg's start (" + Arming() + ")");
                else
                {
                    string armedBefore = Arming();
                    yield return rig.Tap(Key.Digit1);
                    yield return rig.Seconds(0.5f);
                    if (!w.Shown) { Fail("1 did not draw the pistol for the drivers (before: " + armedBefore + "; after: " + Arming() + ")"); yield break; }
                }
                d.Force = DriverReactions.Reaction.HandsUp;
                int before = d.Reacted;
                s.Runner.Traffic.Halt(target.Id, 0);
                Vector3 Aimed()
                {
                    var r = d.Last != null && d.Reacted > before ? d.Last : null;
                    if (r?.Car != null && r.Car.Model != null) return r.Car.Model.position + Vector3.up * 0.9f;
                    var c = s.Runner.Traffic.Get(target.Id);
                    if (c != null) s.Runner.EnginePose(c, out centre, out _);
                    return centre + Vector3.up * 0.9f;
                }
                float aimedAt = Time.time;
                for (float until = Time.time + 2f; d.Reacted == before && Time.time < until;) yield return AimAt(Aimed, 1);
                if (d.Reacted == before) { Fail(FormattableString.Invariant($"no driver reacted to the gun aimed at {target.Id} {Gap(target):0.0} m off")); yield break; }
                var driver = d.Last;
                float reactedAt = Time.time;
                float Speed() => driver.Car != null && driver.Car.Rig?.Body != null ? driver.Car.Rig.Body.linearVelocity.magnitude : 0f;
                for (float until = reactedAt + 2.5f; !(driver.HandsUp >= 0.99f && Speed() < 0.3f) && Time.time < until;) yield return AimAt(Aimed, 1);
                Say(FormattableString.Invariant($"drivers: {driver.Id} ({driver.Car?.Data.Id}) {driver.Reaction} {Time.time - aimedAt:0.00} s after the aim, {Speed():0.00} m/s, hands {driver.HandsUp:0.00}, body {driver.Body != null}; {Wanted("aim")}"));
                if (driver.Reaction != DriverReactions.Reaction.HandsUp || driver.HandsUp < 0.99f || Speed() > 0.3f) { Fail("the driver did not stop with his hands up within 2 s of the aim"); yield break; }
                if (driver.Body == null) Fail("no driver to see in the car");
                if (s.Crime.LastCrime != GameSystems.Wanted.Crimes.Menacing) Say("drivers: the last crime reported is " + s.Crime.LastCrime + " (the driver's menacing call may still be pending)");
                yield return Shot("28-hands-up-aim");
                {
                    var car = driver.Car.Model;
                    Vector3 head = driver.Body != null ? driver.Body.transform.position + Vector3.up * 1.0f : car.position + Vector3.up * 1.1f;
                    Vector3 side = Vector3.Dot(door - centre, car.right) >= 0f ? car.right : -car.right;
                    yield return WorldShot("29-hands-up", car.position + car.forward * 3.6f + side * 1.6f + Vector3.up * 1.55f, head, 40f);
                }
                // the gun on him again after the shots (he drives off ThreatOver s after the last aim with the player KeepOff away),
                // then away, then up to his door: he gets out and runs
                for (float until = Time.time + 1.5f; Time.time - driver.AimedAt > 0.2f && Time.time < until;) yield return AimAt(Aimed, 1);
                if (driver.Stage != DriverReactions.Stage.Seated || driver.Car == null || driver.Car.Model == null) { Fail(FormattableString.Invariant($"the hands-up driver drove off before the player went to his door ({driver.Stage}, last aimed {Time.time - driver.AimedAt:0.0} s ago)")); yield break; }
                Buttons();
                yield return rig.Tap(Key.Digit1);
                yield return rig.Seconds(0.4f);
                var taken = driver.Car;
                var takenData = CarEntryData.Car(taken.Data.Id);
                Vector3 lastDoor = door, lastOut = outward;
                Vector3 DoorNow() => taken.Model != null ? lastDoor = taken.Model.TransformPoint(CarFrame.Point(takenData.Seat(CarEntry.Driver).entry)) : lastDoor;
                Vector3 OutNow() { if (taken.Model == null) return lastOut; Vector3 o = DoorNow() - taken.Model.position; o.y = 0f; return lastOut = o.normalized; }
                yield return rig.WalkTo(() => DoorNow() + OutNow() * 2.4f, 0.5f, 15f);
                if (taken.Model == null) { Fail($"the hands-up car went away while the player walked to its door ({driver.Stage})"); yield break; }
                for (float until = Time.time + 3f; driver.Stage == DriverReactions.Stage.Seated && Time.time < until;) yield return null;
                if (driver.Stage == DriverReactions.Stage.Seated) { Fail("the hands-up driver stayed in his seat with the player at his door"); yield break; }
                yield return rig.Seconds(0.9f);
                yield return Shot("30-driver-out");
                for (float until = Time.time + 8f; driver.Body != null && Time.time < until;) yield return null;
                if (driver.Body != null) { Fail($"the driver did not get out and run ({driver.Stage})"); yield break; }
                yield return rig.Seconds(1.2f);
                Say(FormattableString.Invariant($"drivers: {driver.Id} got out and ran; the {taken.Data.Id} left in the road, engine {(taken.Running ? "running" : "off")}, {(CarEntry.Cars.Contains(taken) ? "free to take" : "not registered")}; reacted {d.Reacted}, hands up {d.HandsUpCount}, bailed {d.Bailed}, floored {d.Floored}"));
                {
                    var car = taken.Model;
                    yield return WorldShot("31-car-abandoned", car.position - car.forward * 7.5f + car.right * 3.5f + Vector3.up * 2.6f, car.position + Vector3.up * 0.7f, 45f);
                }
                if (!CarEntry.Cars.Contains(taken) || !taken.Running) { Fail("the abandoned car is not free to take with the engine running"); yield break; }
                {
                    // the traffic behind must stop for it, not drive into it (the first smoke threw it a metre into the air)
                    Vector2 cj = s.City.Js(taken.Model.position);
                    float lift = taken.Model.position.y - s.City.Ground(cj.x, cj.y).y;
                    Say(FormattableString.Invariant($"drivers: the left car stands {lift:0.00} m over the street, up {taken.Model.up.y:0.00}"));
                    if (lift > 0.8f || taken.Model.up.y < 0.9f) Fail(FormattableString.Invariant($"the left car was thrown about: {lift:0.00} m up, up {taken.Model.up.y:0.00}"));
                }
                int steals = s.Jack.Steals;
                yield return GetIn(taken, "32-abandoned");
                if (Failed) yield break;
                if (s.Jack.Steals != steals || s.CarEntry.Pulling) Fail("getting into the abandoned car was a carjack");
                yield return GetOut();
                // lane smoke-flakes: sat in, not driven, so still a left car the street tows (it was dropped from the tow list the
                // moment he sat in it, and a car queued behind it 12 m before the stop line stood for the rest of the session)
                if (!s.Drivers.Left.Contains(taken)) { Fail("the abandoned car he only sat in is no longer towed"); yield break; }
                s.Drivers.Tow(taken);
                Say($"drivers: out of the abandoned {taken.Data.Id} again: still a left car, towed (towed {s.Drivers.Towed})");
                d.Force = DriverReactions.Reaction.None;
            }

            // ---- parked cars (BACKLOG 18, 30) ----

            /// <summary>
            /// To a kerb lined with parked cars away from the session's own spots, the shot along it, then F at a locked one: the window
            /// goes (the shards, the sound), its alarm when it has one (the lamps flash, the horn), the break-in reported to the wanted
            /// level; the player gets in through that door, the car is his (the session's cars) and he drives it off its slot.
            /// </summary>
            IEnumerator ParkedLeg()
            {
                meter.Begin("parked");
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = false; }
                Tow("parked");
                ClearWrecks("parked");
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                var p = s.Parked;
                if (p == null || !p.Ready) { Fail("no parked cars in the session"); yield break; }
                var slots = p.Stream.Grid.Slots;
                // lane smoke-flakes: the kerb is looked for from the wreck leg's end spot whatever ran before (from where the player stood, a
                // skipped wreck leg sent the search to another street)
                Vector2 from = new Vector2(300.6f, 307.6f);
                bool Free(GameSystems.Parking.Slot k)
                {
                    foreach (var r in p.Reserved) if (new Vector2((float)k.X - r.x, (float)k.Z - r.y).magnitude < r.z + 25f) return false;
                    return true;
                }
                int Lined(GameSystems.Parking.Slot k) => slots.Count(o => o.Kind == GameSystems.Parking.SlotKind.Kerb && Math.Abs(o.X - k.X) < 16 && Math.Abs(o.Z - k.Z) < 16);
                var kerbs = slots.Where(k => k.Kind == GameSystems.Parking.SlotKind.Kerb && new Vector2((float)k.X - from.x, (float)k.Z - from.y).magnitude < 320f && Free(k))
                    .OrderBy(k => new Vector2((float)k.X - from.x, (float)k.Z - from.y).magnitude).ToList();
                var tried = new List<Vector2>();
                var visited = new List<Vector2>();
                PlayerCar car = null;
                Vector3 stand = default, kerbAt = default, sidewalk = default;
                double laneLeft = 0;
                // lane flakes-2: a kerb with room before the end of its lane first (the queue at the junction's red reaches back past a
                // slot 40 m short of it), then any
                for (int pass = 0; pass < 2 && car == null; pass++)
                {
                    tried.Clear();
                    foreach (var k in kerbs)
                    {
                        if (tried.Count >= 8) break;
                        var at = new Vector2((float)k.X, (float)k.Z);
                        if (tried.Any(t => (t - at).magnitude < 60f) || visited.Any(t => (t - at).magnitude < 1f) || Lined(k) < 5) continue;
                        var lane = s.Runner.Traffic.NearestLane(k.X, k.Z);
                        if (lane == null) continue;
                        double onS = TrafficGraph.ProjectArc(lane, k.X, k.Z).S;
                        if (pass == 0 && lane.Length - onS < KerbQueueRoomM) continue;
                        tried.Add(at);
                        visited.Add(at);
                        laneLeft = lane.Length - onS;
                        var on = TrafficGraph.SampleArc(lane, onS);
                        var out2 = new Vector2((float)(k.X - on.X), (float)(k.Z - on.Z));
                        if (out2.magnitude < 0.5f) continue;
                        out2.Normalize();
                        kerbAt = s.City.Ground(k.X, k.Z);
                        stand = s.City.Ground(k.X + out2.x * 3.4, k.Z + out2.y * 3.4);
                        sidewalk = stand - kerbAt;
                        sidewalk.y = 0f;
                        sidewalk.Normalize();
                        s.Motor.Teleport(stand + Vector3.up * 0.05f, Mathf.Atan2(-sidewalk.x, -sidewalk.z) * Mathf.Rad2Deg);
                        yield return rig.Seconds(1.8f); // the stream steps every 0.2 s and makes one car real a step
                        var locked = p.RealCars.Where(c => c != null && c.Model != null && c.Locked && Flat(c.Model.position, stand) < 12f).ToList();
                        // room to pull out: the nearest parked car ahead of its nose in its own row (a car with a free slot ahead first; a tight
                        // slot had the leg's pull-out clip the car in front)
                        float Room(PlayerCar c)
                        {
                            Vector3 f = c.Model.forward, at0 = c.Model.position;
                            f.y = 0f;
                            f.Normalize();
                            float best = 99f;
                            foreach (var o in p.Views.Select(v => v.at).Concat(p.RealCars.Where(r => r != null && r != c && r.Model != null).Select(r => r.Model.position)))
                            {
                                Vector3 d = o - at0;
                                d.y = 0f;
                                float ahead = Vector3.Dot(d, f), side = Mathf.Abs(Vector3.Dot(d, new Vector3(f.z, 0f, -f.x)));
                                if (ahead > 0.5f && side < 1.6f) best = Mathf.Min(best, ahead);
                            }
                            return best;
                        }
                        car = locked.OrderByDescending(c => Room(c) >= 8.5f).ThenByDescending(c => c.Alarmed).ThenBy(c => Flat(c.Model.position, stand)).FirstOrDefault();
                        Say(FormattableString.Invariant($"parked: kerb at JS ({k.X:0.0}, {k.Z:0.0}), {laneLeft:0} m before the end of lane {lane.Id}: {p.ViewCount} drawn, {p.RealCount} real ({locked.Count} locked) on {p.Stream.Tier.Name}"));
                        if (car != null) break;
                    }
                }
                if (car == null) { Fail("no locked parked car at " + visited.Count + " kerbs"); yield break; }
                if (p.ViewCount > p.Stream.Tier.MaxViews || p.RealCount > p.Stream.Tier.MaxReal) Fail($"the parked pool is over its bounds: {p.ViewCount} drawn, {p.RealCount} real");
                if (!car.Alarmed) { Say("parked: no car with an alarm at this kerb; the leg gives this one one"); car.Alarmed = true; }
                {
                    Vector3 along = car.Model.forward;
                    along.y = 0f;
                    along.Normalize();
                    yield return WorldShot("40-parked-kerb", stand + sidewalk * 1.5f - along * 11f + Vector3.up * 2.2f, kerbAt + along * 9f + Vector3.up * 0.7f, 55f);
                }

                // the break-in
                s.Crime.Level.Clear();
                Vector3 Door() => CarBreakIn.DoorOf(car, out Vector3 d, out _) ? d : car.Model.position;
                yield return rig.WalkTo(Door, 0.7f, 12f);
                yield return rig.Seconds(0.3f);
                string prompt = s.Leg.Hud().Prompt;
                if (!prompt.StartsWith(CarBreakIn.BreakPrompt, StringComparison.Ordinal)) { Fail($"the prompt at the locked car's door is '{prompt}' (break-in '{s.BreakIn.Prompt}', entry '{s.CarEntry.Prompt}', claim {EntryClaims.Engaged})"); yield break; }
                yield return Shot("40b-break-in-door");
                int panes = car.Model.GetComponentsInChildren<Transform>(false).Count(t => t.name.StartsWith("Glass_Door", StringComparison.Ordinal));
                yield return rig.Tap(Key.F);
                for (float until = Time.time + 1.2f; s.BreakIn.BreakIns == 0 && Time.time < until;) yield return null;
                if (s.BreakIn.BreakIns != 1) { Fail("F at the locked car did not break its window"); yield break; }
                yield return null;
                yield return Shot("40c-break-in");
                int left = car.Model.GetComponentsInChildren<Transform>(false).Count(t => t.name.StartsWith("Glass_Door", StringComparison.Ordinal));
                if (left != panes - 1) Fail($"the window did not go: {panes} door panes before, {left} after");
                var siren = car.GetComponent<CarAlarmSiren>();
                if (siren == null || !siren.Active) Fail("the alarm did not go off");
                if (s.Crime.LastCrime != GameSystems.Wanted.Crimes.CarAlarm && s.Crime.LastCrime != GameSystems.Wanted.Crimes.BreakIn) Fail($"the break-in was not reported (last crime {s.Crime.LastCrime})");
                for (float until = Time.time + 0.5f; !car.Flash && Time.time < until;) yield return null;
                {
                    Vector3 fore = car.Model.forward, right = car.Model.right;
                    yield return WorldShot("40d-alarm", car.Model.position + fore * 6.5f + right * 2.5f * Mathf.Sign(Vector3.Dot(sidewalk, right)) + Vector3.up * 1.7f, car.Model.position + Vector3.up * 0.6f, 50f);
                }
                Say($"parked: window broken, alarm {(siren != null && siren.Active ? "on" : "off")}, flash {car.Flash}; " + Wanted("break-in"));

                for (float until = Time.time + 15f; s.CarEntry.State != CarEntry.Phase.Seated && Time.time < until;) yield return null;
                if (s.CarEntry.State != CarEntry.Phase.Seated || s.CarEntry.Car != car) { Fail($"the player did not get into the broken-into car ({s.CarEntry.State}, {s.CarEntry.Message})"); yield break; }
                for (float until = Time.time + 1f; !s.Cars.Contains(car) && Time.time < until;) yield return null;
                if (!s.Cars.Contains(car)) Fail("the broken-into car is not among the session's cars");
                if (p.IsParked(car)) Fail("the broken-into car is still on its slot");

                // lane smoke-flakes: the look over the shoulder before pulling out. The queue at the lights of the junction 40 m on reaches
                // back past the slot, and the car drove into its last car and stood there (moved 3.6 m on HIGH). Traffic gives way to a car
                // pulling out beside it (GameSystems traffic: it brakes for the nose, a car alongside backs off) but a queue cannot move
                // until the light does: the driver waits, at most about a signal cycle.
                string InTheWay(Vector3 from0, Vector3 way0, Vector3 outward)
                {
                    foreach (var t in s.Runner.Traffic.Cars)
                    {
                        s.Runner.EnginePose(t, out Vector3 q, out _);
                        Vector3 dq = q - from0;
                        dq.y = 0f;
                        float a = Vector3.Dot(dq, way0), o = Vector3.Dot(dq, outward);
                        if (o < 1f || o > 4.6f) continue;
                        if (t.Speed < 2.0 ? a > -4.5f && a < 20f : Mathf.Abs(a) < 7f)
                            return FormattableString.Invariant($"{t.Id} {a:0.0} m ahead, {o:0.0} m out, {t.Speed * 3.6:0} km/h");
                    }
                    return null;
                }
                // a traffic car standing (or crawling) in the lane up to 9.5 m ahead of the car's centre, within 2.2 m of its line
                GameSystems.Traffic.TrafficCar QueuedBy(Vector3 from0, Vector3 nose) => s.Runner.Traffic.Cars.FirstOrDefault(t =>
                {
                    s.Runner.EnginePose(t, out Vector3 q, out _);
                    Vector3 dq = q - from0;
                    dq.y = 0f;
                    float a = Vector3.Dot(dq, nose);
                    return t.Speed < 1.5 && a > 0f && a < 9.5f && Mathf.Abs(Vector3.Dot(dq, new Vector3(nose.z, 0f, -nose.x))) < 2.2f;
                });
                bool Queued(Vector3 from0, Vector3 nose) => QueuedBy(from0, nose) != null;
                {
                    Vector3 along0 = car.Model.forward;
                    along0.y = 0f;
                    along0.Normalize();
                    float looked = Time.time;
                    string way = InTheWay(car.Model.position, along0, -sidewalk);
                    if (way != null) Say("parked: waiting at the kerb for the lane to clear: " + way);
                    for (float until = Time.time + 45f; way != null && Time.time < until; way = InTheWay(car.Model.position, along0, -sidewalk)) yield return rig.Seconds(0.25f);
                    if (way != null) Say("parked: WARNING the lane did not clear in 45 s, pulling out anyway: " + way);
                    else if (Time.time - looked > 0.1f) Say(FormattableString.Invariant($"parked: the lane cleared after {Time.time - looked:0.0} s"));
                }

                // off the slot the way a driver leaves a tight kerb: back up about a metre, out at full lock until the nose is clear of
                // the car in front (1.8 m out, or turned 30 degrees out), then steered key by key at a point in the lane further on (a
                // shallow pull-out wedged its nose on the next parked car's corner)
                Vector3 start = car.Model.position;
                Vector3 road = -sidewalk;
                Key steer = Vector3.Dot(road, car.Model.right) > 0f ? Key.D : Key.A;
                Vector3 ahead0 = car.Model.forward;
                ahead0.y = 0f;
                ahead0.Normalize();
                rig.Set(Key.S, true);
                for (float until = Time.time + 1.6f; Time.time < until && Vector3.Dot(car.Model.position - start, ahead0) > -1.0f;) yield return null;
                rig.Set(Key.S, false);
                rig.Set(Key.Space, true);
                yield return rig.Seconds(0.5f);
                rig.Set(Key.Space, false);
                rig.Set(steer, true);
                yield return rig.Seconds(0.3f);
                rig.Set(Key.W, true);
                for (float until = Time.time + 3f; Time.time < until;)
                {
                    Vector3 f = car.Model.forward;
                    f.y = 0f;
                    if (Vector3.Dot(car.Model.position - start, road) >= 1.8f || Vector3.Angle(f, ahead0) >= 30f) break;
                    yield return null;
                }
                rig.Set(steer, false);
                Vector3 goal = start + road * 3.0f + ahead0 * (Vector3.Dot(car.Model.position - start, ahead0) + 12f);
                float pulled = Time.time, top = 0f, trackAt = 0f, stood = 0f, slowSince = -1f;
                int backs = 0;
                string ended = "6 s";
                var track = new System.Text.StringBuilder();
                for (float until = Time.time + 6f, cap = Time.time + 60f; Time.time < until;)
                {
                    Vector3 to = goal - car.Model.position, f = car.Model.forward;
                    to.y = 0f;
                    f.y = 0f;
                    top = Mathf.Max(top, (float)Math.Abs(car.Rig.SignedSpeed));
                    if (Time.time >= trackAt) { trackAt = Time.time + 1f; Vector2 js = s.City.Js(car.Model.position); track.Append(FormattableString.Invariant($" ({js.x:0.0}, {js.y:0.0}) {car.Rig.SignedSpeed * 3.6:0} km/h;")); }
                    if (to.magnitude < 3f) { ended = "at the lane point"; break; }
                    // a car standing in the lane in front (the queue at the lights): stop behind it and wait for it to move off, the 6 s on
                    // hold (at most 60 s in all: a red and the queue moving off, lane flakes-2), as a driver does, not push into its bumper
                    bool queued = Queued(car.Model.position, f.normalized);
                    // wedged on the car in front (MINIMAL's real parked cars are solid, and one held the nose at full throttle for 4 s):
                    // a driver backs off a metre with the wheel the other way, then out at full lock again (lane tree-colliders); not
                    // while it waits behind the queue on purpose
                    if (!queued && Math.Abs(car.Rig.SignedSpeed) < 0.5) { if (slowSince < 0f) slowSince = Time.time; } else slowSince = -1f;
                    if (backs < 2 && slowSince >= 0f && Time.time - slowSince > 0.8f && Time.time - pulled > 1f)
                    {
                        backs++;
                        track.Append(" wedged, backed off;");
                        Key away = steer == Key.D ? Key.A : Key.D;
                        rig.Set(Key.W, false);
                        rig.Set(Key.D, false);
                        rig.Set(Key.A, false);
                        rig.Set(Key.S, true);
                        rig.Set(away, true);
                        Vector3 b0 = car.Model.position;
                        for (float backUntil = Time.time + 1.4f; Time.time < backUntil && Flat(car.Model.position, b0) < 1.2f;) yield return null;
                        rig.Set(Key.S, false);
                        rig.Set(away, false);
                        rig.Set(Key.Space, true);
                        yield return rig.Seconds(0.4f);
                        rig.Set(Key.Space, false);
                        rig.Set(steer, true);
                        rig.Set(Key.W, true);
                        yield return rig.Seconds(0.8f);
                        rig.Set(steer, false);
                        slowSince = -1f;
                        until += 3f;
                        continue;
                    }
                    if (Vector3.Dot(to, ahead0) < 0f) { ended = "past the lane point"; break; }
                    float angle = Vector3.SignedAngle(f, to, Vector3.up);
                    rig.Set(Key.D, angle > 4f);
                    rig.Set(Key.A, angle < -4f);
                    if (queued) { until = Mathf.Min(until + Time.deltaTime, cap); stood += Time.deltaTime; }
                    rig.Set(Key.W, !queued && car.Rig.SignedSpeed < 4.0); // about 14 km/h: off a kerb, not into the queue at the lights
                    rig.Set(Key.S, queued && car.Rig.SignedSpeed > 0.3);
                    yield return null;
                }
                rig.Set(Key.D, false);
                rig.Set(Key.A, false);
                rig.Set(Key.S, false);
                if (stood > 0f) Say(FormattableString.Invariant($"parked: stood {stood:0.0} s behind traffic standing in the lane"));
                {
                    Vector3 f0 = car.Model.forward;
                    f0.y = 0f;
                    var queue = QueuedBy(car.Model.position, f0.normalized);
                    if (queue != null) Say(FormattableString.Invariant($"parked: WARNING still behind {queue.Id} at {queue.Speed * 3.6:0} km/h on {queue.Edge}{(queue.HaltUntil > s.Runner.Traffic.Now ? FormattableString.Invariant($", halted {queue.HaltUntil - s.Runner.Traffic.Now:0} s more") : "")}"));
                }
                yield return rig.Seconds(0.4f);
                var held = car.Controls;
                {
                    // what is in front of the car when it stands
                    Vector3 fwd = car.Model.forward;
                    fwd.y = 0f;
                    fwd.Normalize();
                    var near = Physics.OverlapBox(car.Model.position + fwd * 3.2f + Vector3.up * 0.8f, new Vector3(1.4f, 0.7f, 1.6f), Quaternion.LookRotation(fwd), Physics.AllLayers, QueryTriggerInteraction.Ignore);
                    var names = near.Where(c => c != null && !c.transform.IsChildOf(car.transform) && (car.Model == null || !c.transform.IsChildOf(car.Model))).Select(c => $"{c.name} (layer {c.gameObject.layer}, under {(c.transform.root != null ? c.transform.root.name : "-")}, {(c.attachedRigidbody != null ? (c.attachedRigidbody.isKinematic ? "kinematic" : "dynamic") : "static")})").Distinct().Take(8);
                    Say("parked: in front of the car: " + string.Join("; ", names) + "; track" + track);
                }
                Say(FormattableString.Invariant($"parked: pulled out for {Time.time - pulled:0.0} s ({ended}), top {top * 3.6f:0} km/h, now {car.Rig.SignedSpeed * 3.6:0} km/h; parked {car.Parked}, running {car.Running}, input {car.AcceptInput}, power {car.Power:0.00}; forward {car.Intent.Forward}, throttle {held.Throttle:0.00}, brake {held.Brake:0.00}, handbrake {held.Handbrake}, gear {held.Gear}; entry {s.CarEntry.State}"));
                yield return Shot("40e-drive-off");
                rig.Set(Key.W, false);
                rig.Set(Key.S, true); // the brake while it rolls forward; let go once stopped, before it backs up
                for (float until = Time.time + 4f; car.Rig.SignedSpeed > 0.3 && Time.time < until;) yield return null;
                rig.Set(Key.S, false);
                rig.Set(Key.Space, true);
                yield return rig.Seconds(0.8f);
                rig.Set(Key.Space, false);
                float moved = Flat(car.Model.position, start);
                Say(FormattableString.Invariant($"parked: drove {moved:0.0} m off the slot, {Vector3.Dot(car.Model.position - start, road):0.0} m out into the road; alarm {(car.GetComponent<CarAlarmSiren>() != null ? "still on" : "off")}; {s.Cars.Count} session cars; pool peak {p.PeakViews} drawn, {p.PeakReal} real, {p.PeakObjects} view objects, {p.Promotions} promoted, {p.TakenCount} taken; ") + Wanted("drive-off"));
                if (moved < 4f) Fail(FormattableString.Invariant($"the broken-into car moved only {moved:0.0} m"));
                yield return GetOut();
                s.Crime.Level.Clear();
            }

            /// <summary>
            /// BACKLOG 14: with a star on him the player goes down (zero health): the DOWN screen, the fade, and he stands again at the
            /// nearest hospital with the $75 bill paid, no stars and full health, and the controls back.
            /// </summary>
            IEnumerator Death()
            {
                meter.Begin("death");
                if (s.Police != null) s.Police.enabled = true;
                s.Crime.Level.Crime(GameSystems.Wanted.Crimes.Carjack, OpenCity.Wanted.CrimeReporter.Js(s.Motor.transform.position),
                    new[] { new GameSystems.Wanted.Witness("smoke-officer", 0.1, official: true) }, Time.time);
                for (float until = Time.time + 3f; s.Crime.Stars < 1 && Time.time < until;) yield return null;
                // lane ragdoll-death: he goes down beside a standing car, facing its flank, so the ragdoll falls against it
                Vector3 side = Vector3.zero;
                PlayerCar beside = null;
                {
                    Vector3 me = s.Motor.transform.position;
                    float best = 80f;
                    foreach (var c in CarEntry.Cars)
                    {
                        if (c == null || c.Model == null || c.Rig == null || c.Rig.Body == null || c == s.CarEntry.Car) continue;
                        if (c.Rig.Body.linearVelocity.sqrMagnitude > 0.25f || c.Model.up.y < 0.9f) continue;
                        float d = Vector3.Distance(c.Model.position, me);
                        if (d < best) { best = d; beside = c; }
                    }
                    if (beside != null)
                    {
                        var car = beside.Model;
                        Vector3 right = Vector3.ProjectOnPlane(car.right, Vector3.up).normalized;
                        side = Vector3.Dot(me - car.position, right) >= 0f ? right : -right;
                        Vector3 probe = car.position + side * 4f + Vector3.up * 0.7f;
                        RaycastHit flank = default;
                        bool found = false;
                        foreach (var ray in Physics.RaycastAll(probe, -side, 6f, OpenCity.Tiers.PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
                            if (ray.rigidbody == beside.Rig.Body || ray.collider.transform.IsChildOf(car)) { flank = ray; found = true; break; }
                        Vector3 stand = (found ? flank.point : car.position + side * 1.0f) + side * 0.5f;
                        Vector2 js = s.City.Js(stand);
                        stand = s.City.Ground(js.x, js.y) + Vector3.up * 0.05f;
                        float yaw = Mathf.Atan2(-side.x, -side.z) * Mathf.Rad2Deg;
                        s.Motor.Teleport(stand, yaw);
                        s.Motor.cameraYaw = yaw;
                        s.Motor.cameraPitch = 0.3f;
                        yield return rig.Seconds(0.8f);
                        Say(FormattableString.Invariant($"death: beside the {beside.Data.Id}, {Vector3.Dot(s.Motor.transform.position - car.position, side):0.00} m from its middle line ({(found ? "flank " + flank.collider.name : "no flank found")}), facing it"));
                    }
                    else Say("death: no standing car within 80 m; he goes down where he is");
                }
                int cash = s.Wallet.Cash, stars = s.Crime.Stars;
                int chirps0 = s.Police != null ? s.Police.Chirps : 0;
                Vector2 was = Me;
                s.Vitals.Damage(1000, "smoke");
                for (float until = Time.time + 3f; s.Downed.Screen < 0.99f && Time.time < until;) yield return null;
                if (!s.Downed.Down) { Fail("zero health did not put the player down"); yield break; }
                var pose = s.DeathPose;
                if (pose == null || pose.Mode != OpenCity.Combat.PlayerDeathPose.Kind.Ragdoll) { Fail($"the player on foot did not go limp ({pose?.Mode}, {pose?.Problem})"); yield break; }
                // down and still before the fade (the DOWN screen shows 1.8 s)
                for (float until = Time.time + 1.3f; (s.Collapsed < 1f || !pose.Resting) && Time.time < until;) yield return null;
                // 0.75: hips about 0.55 m up at most; lying on his back against a car's sill reads lower than flat on the street
                if (s.Collapsed < 0.75f) Fail(FormattableString.Invariant($"the player did not go over on the DOWN screen ({s.Collapsed:0.00})"));
                {
                    // nothing of him inside the car, a wall or the street
                    float worst = 0f;
                    string into = "nothing";
                    var r = pose.Ragdoll;
                    foreach (var c in r.Colliders)
                    {
                        if (c == null) continue;
                        foreach (var o in Physics.OverlapSphere(c.bounds.center, c.bounds.extents.magnitude + 0.05f, ~(1 << 2), QueryTriggerInteraction.Ignore))
                        {
                            if (o == null || o.transform.IsChildOf(s.Motor.transform) || o is CharacterController) continue;
                            if (Physics.ComputePenetration(c, c.transform.position, c.transform.rotation, o, o.transform.position, o.transform.rotation, out _, out float depth) && depth > worst)
                            {
                                worst = depth;
                                into = o.name + (beside != null && (o.attachedRigidbody == beside.Rig.Body || o.transform.IsChildOf(beside.Model)) ? " (the car)" : "");
                            }
                        }
                    }
                    Vector3 hips = pose.Hips;
                    Vector2 hj = s.City.Js(hips);
                    float over = hips.y - s.City.Ground(hj.x, hj.y).y;
                    string police = s.PoliceOverlay != null ? s.PoliceOverlay.Shown : "";
                    Say(FormattableString.Invariant($"death: ragdoll down {s.Collapsed:0.00} after {pose.Since:0.00} s, resting {pose.Resting}, hips {over:0.00} m over the street, deepest contact {worst * 100f:0.0} cm into {into}, police on screen '{police}', scanner beeps while down {(s.Police != null ? s.Police.Chirps - chirps0 : 0)}, falls turned from a car or wall {OpenCity.Combat.PlayerDeathPose.TurnedFromWall} (ahead: {pose.Ahead})"));
                    if (worst > 0.08f) Fail(FormattableString.Invariant($"the ragdoll sank {worst * 100f:0} cm into {into}"));
                    if (over < -0.05f) Fail(FormattableString.Invariant($"the ragdoll's hips are {-over:0.00} m under the street"));
                    if (police.Length > 0) Fail($"the police subtitle shows over the DOWN screen: '{police}'");
                    if (beside != null)
                    {
                        Vector3 eye = hips + side * 3.0f + Vector3.ProjectOnPlane(beside.Model.forward, Vector3.up).normalized * 1.6f + Vector3.up * 1.5f;
                        yield return WorldShot("33-down-car", eye, hips, 55f);
                    }
                }
                yield return Shot("33-down");
                for (float until = Time.time + 10f; s.Downed.Down && Time.time < until;) yield return null;
                if (s.Downed.Down) { Fail($"still down 10 s later ({s.Downed.State})"); yield break; }
                yield return rig.Seconds(0.4f);
                var h = s.LastHospital;
                Vector2 now = Me;
                float off = new Vector2(now.x - (float)h.X, now.y - (float)h.Z).magnitude;
                int want = Math.Min(cash, GameSystems.PlayerState.HospitalRules.Fee);
                Say(FormattableString.Invariant($"death: down at JS ({was.x:0}, {was.y:0}) with {stars} star(s), at {h.Id} {off:0.0} m off, bill ${s.LastBill} (cash ${cash} -> ${s.Wallet.Cash}), {s.Crime.Stars} star(s), health {s.Vitals.Health}, report '{s.Missions.Model.Report}'"));
                yield return Shot("34-hospital");
                if (off > 3f) Fail(FormattableString.Invariant($"not at the hospital ({h.Id}): {off:0.0} m off"));
                if (!OfficerNav.Free(s.Motor.transform.position)) Fail($"came to inside something at {h.Id}");
                if (s.LastBill != want || s.Wallet.Cash != cash - want) Fail($"the hospital bill: took ${s.LastBill} of ${cash} (want ${want}), ${s.Wallet.Cash} left");
                if (s.Crime.Stars != 0) Fail("still wanted after the hospital: " + Wanted("hospital"));
                if (s.Vitals.Health < 100) Fail($"health {s.Vitals.Health} after the hospital");
                // the controls are back: a step forward
                Vector3 from = s.Motor.transform.position;
                rig.Keys(Key.W);
                yield return rig.Seconds(0.8f);
                rig.Keys();
                if ((s.Motor.transform.position - from).magnitude < 0.3f) Fail("no controls after the hospital");
            }

            /// <summary>
            /// Lane police-perception: a crime reported from the coupe at the kerb (the car and the clothes described: the HUD says the
            /// suspect vehicle, the minimap shows the wanted area), out and into the SUV behind it before any unit is there ("Description
            /// broken"), a few car lengths off in it, then the police search the area and a unit that sees him in the other car from
            /// outside close range does not identify him (the eye over it fills but stays white-amber); an officer's close look at the
            /// window may (that ends the leg). Busted, or identified from outside close range, fails.
            /// </summary>
            IEnumerator Evade()
            {
                meter.Begin("evade");
                var p = s.Police;
                var seer = s.Perception;
                if (p == null || p.Force == null || seer == null) { Fail("no police perception in the session"); yield break; }
                var a = s.Cars.FirstOrDefault(c => c != null && c.Data.Id == "vireo_coupe");
                var b = s.Cars.FirstOrDefault(c => c != null && c.Data.Id == "halden_suv");
                if (a == null || b == null) { Say("evade: the coupe or the SUV is not at the kerb, skipped"); yield break; }
                // lane smoke-flakes: on foot whatever the leg before left (it teleports the player)
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                if (a.Wrecked || b.Wrecked) { Say("evade: the coupe or the SUV is burnt out, skipped"); yield break; }
                s.Crime.Level.Clear();
                // nobody about while he commits it and swaps: the units come from out of sight afterwards
                p.StandDown();
                p.enabled = false;
                var kerb = PlaySession.Starts[1];
                s.Motor.Teleport(s.City.Ground(kerb.X, kerb.Z) + Vector3.up * 0.05f, OpenCity.CityData.CityPlacement.YawDegrees(kerb.Yaw));
                yield return rig.Seconds(0.5f);
                yield return GetIn(a, "40-evade");
                if (Failed) yield break;
                int busts = p.Busts;
                var js = OpenCity.Wanted.CrimeReporter.Js(s.Motor.transform.position);
                s.Crime.Level.Crime(GameSystems.Wanted.Crimes.Carjack, js, new[] { new GameSystems.Wanted.Witness("smoke-caller", 0.3, official: true) }, Time.time,
                    s.Crime.Vehicle?.Invoke(), null, s.Outfit != null ? s.Outfit.Id : null, true);
                for (float until = Time.time + 3f; s.Crime.Stars < 1 && Time.time < until;) yield return null;
                if (s.Crime.Stars < 1) { Fail("evade: the report brought no star"); yield break; }
                yield return rig.Seconds(0.4f);
                Say($"evade: reported, {s.Crime.State}, description {s.Crime.Level.Description?.Color} {s.Crime.Level.Description?.Label}, look {s.Crime.Level.Look}, area {s.Crime.Level.AreaRadius:0} m, HUD '{s.Missions.Model.WantedToast}'");
                if (s.Crime.State != GameSystems.Wanted.WantedState.Reported) Fail($"evade: {s.Crime.State} after a report, not Reported");
                if (!s.Missions.Model.WantedArea) Fail("evade: no wanted area on the minimap");
                yield return rig.Seconds(1.2f);
                var mini = s.Missions.Panel.View.Minimap;
                Say(FormattableString.Invariant($"evade: minimap shows {mini.ShownRadius:0} m, area circle {(mini.AreaShown ? "shown" : "hidden")} {mini.AreaRadiusPx:0} px of {OpenCity.Hud.Minimap.Diameter / 2f:0}"));
                if (!mini.AreaShown || mini.AreaRadiusPx <= 4f || mini.AreaRadiusPx >= OpenCity.Hud.Minimap.Diameter / 2f) Fail("evade: the wanted area's circle does not fit on the minimap");
                yield return Shot("41-evade-reported");
                yield return GetOut();
                if (Failed) yield break;
                yield return GetIn(b, "42-evade-swap");
                if (Failed) yield break;
                for (float until = Time.time + 2f; !s.Crime.Level.ChangedDescription && Time.time < until;) yield return null;
                if (!s.Crime.Level.ChangedDescription) { Fail($"evade: the description not broken in the SUV ({s.Crime.Level.Description?.Label})"); yield break; }
                yield return rig.Seconds(0.3f);
                Say($"evade: description broken, HUD '{s.Missions.Model.WantedToast}', toasts [{string.Join(" | ", s.SearchHud.Toasts)}]");
                if (!s.SearchHud.Toasts.Contains(PoliceSearchHud.BrokenToast)) Fail("evade: no 'Description broken' on the HUD");
                yield return Shot("42-evade-broken");
                // off from the reported place, where the police will look first (W, or S when the coupe is in the way), and stop
                Vector3 parked = b.Model.position;
                float ahead = Room(b, b.Model.forward, 60f), behind = Room(b, -b.Model.forward, 60f);
                bool back = ahead < 25f && behind > ahead;
                rig.Keys(back ? Key.S : Key.W);
                int braked = 0;
                for (float until = Time.time + (back ? 3.2f : 3f); Time.time < until;)
                {
                    // brake for people in the way (backing, it ran over a crossing full of walkers: an assault the police heard of)
                    Vector3 way = back ? -b.Model.forward : b.Model.forward;
                    // look as far as the SUV needs to stop from its speed (a walker hit is an assault: a new report that names the SUV)
                    float reach = 5f + b.Rig.Body.linearVelocity.magnitude * 1.2f;
                    if (s.Crowd != null)
                        for (float d = 4f; d <= reach && braked == 0; d += 3f) braked = s.Crowd.Near(b.Model.position + way * d, 3.5f, out _, out _);
                    if (braked > 0) break;
                    yield return null;
                }
                rig.Keys(Key.Space);
                if (braked > 0) Say($"evade: braked for {braked} walker(s) in the way");
                for (float until = Time.time + 6f; b.Rig.Body.linearVelocity.magnitude > 0.3f && Time.time < until;) yield return null;
                rig.Keys();
                Say(FormattableString.Invariant($"evade: {(back ? "backed" : "drove")} the SUV {(b.Model.position - parked).magnitude:0} m off the reported place ({ahead:0} m clear ahead, {behind:0} m behind)"));
                // the police come and search; a unit that sees him from outside close range does not identify him
                p.enabled = true;
                float seenFor = 0f, nearestSeen = float.PositiveInfinity, nextNote = Time.time + 10f;
                bool shotSees = false, shotSearch = false;
                int ids = seer.Identifications;
                bool closeLook = false;
                for (float until = Time.time + 100f; Time.time < until && seenFor < 4f && !closeLook;)
                {
                    if (p.Busts > busts) { Fail("evade: busted while hiding in the SUV"); yield break; }
                    if (seer.Identifications > ids)
                    {
                        // a new identification: only a close look (an officer at the window) may see through the swap
                        ids = seer.Identifications;
                        foreach (var e in seer.Eyes)
                        {
                            if (!e.Sighting.Identified || !e.Had) continue;
                            // the close look builds within CloseLookRange and fades only slowly: a unit that had it and has just
                            // pulled a metre or two away still identifies him by it; without it, from outside close range, it is a fail
                            if (e.Distance > seer.Rules.CloseLookRange + 1f && e.Sighting.CloseLook < seer.Rules.CloseLook)
                            { Fail(FormattableString.Invariant($"evade: {e.Id} identified him in the SUV at {e.Distance:0} m without a close look ({e.Sighting.CloseLook:0.0} s)")); yield break; }
                            closeLook = true;
                            Say(FormattableString.Invariant($"evade: {e.Id} took a close look ({e.Sighting.CloseLook:0.0} s) at {e.Distance:0} m and identified him: {s.Crime.State}"));
                            yield return Shot("44-evade-close-look");
                        }
                        if (closeLook) break;
                    }
                    if (!shotSearch && s.Crime.State == GameSystems.Wanted.WantedState.Search)
                    {
                        shotSearch = true;
                        Say($"evade: searching (on scene {p.OnScenes}), area {s.Crime.Level.AreaRadius:0} m");
                        yield return Shot("43-evade-search");
                        continue;
                    }
                    foreach (var e in seer.Eyes)
                    {
                        if (!e.Sighting.Sees || e.Distance <= seer.Rules.CloseLookRange) continue;
                        if (e.Sighting.Identified) continue;
                        seenFor += Time.deltaTime;
                        nearestSeen = Mathf.Min(nearestSeen, e.Distance);
                        break;
                    }
                    if (!shotSees && seenFor > 0.6f)
                    {
                        shotSees = true;
                        Say(FormattableString.Invariant($"evade: a unit sees him at {nearestSeen:0} m, detection {seer.Detection:0.00}, identified {seer.AnyIdentified}"));
                        yield return Shot("44-evade-unit-sees");
                        continue;
                    }
                    if (Time.time >= nextNote) { nextNote = Time.time + 10f; Say(FormattableString.Invariant($"evade: {s.Crime.State}, {p.Force.Responding} unit(s), area {s.Crime.Level.AreaRadius:0} m, detection {seer.Detection:0.00}, rays {seer.RaysThisFrame}")); }
                    yield return null;
                }
                Say(FormattableString.Invariant($"evade: seen {seenFor:0.0} s from outside close range (nearest {nearestSeen:0} m), not identified from there; {s.Crime.State}, {p.Force.Responding} unit(s), identifications {seer.Identifications}, heard {seer.Heard}"));
                if (seenFor <= 0f) Say("evade: no unit came within sight in 100 s");
                s.Crime.Level.Clear();
                p.StandDown();
                yield return GetOut();
            }

            /// <summary>
            /// Lane police-escalation (BACKLOG 40, 56, 58): three stars with the police believing him on the SUV's lane heading along it;
            /// a roadblock goes up ahead of that (two police cars across the road, a spike strip before them, officers posted behind); he
            /// rolls onto the strip at a walking pace and brakes short of the cars, the front tyres burst and go flat (drawn squashed);
            /// five stars call the helicopter, whose beam finds him and the police know him. The police themselves are held off (no
            /// units, no shots): the leg is about what the escalation looks like. Everything is taken down and the tyres renewed after.
            /// </summary>
            IEnumerator Escalate()
            {
                meter.Begin("escalate");
                var p = s.Police;
                var heli = s.Helicopter;
                if (p == null || p.Force == null || heli == null) { Fail("escalate: no police or helicopter in the session"); yield break; }
                // lane smoke-flakes: on foot and a whole car whatever the legs before left
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                var car = s.Cars.FirstOrDefault(c => c != null && c.Data.Id == "halden_suv" && !c.Wrecked) ?? s.Cars.FirstOrDefault(c => c != null && !c.Wrecked);
                if (car == null) { Say("escalate: no car at the kerb, skipped"); yield break; }
                s.Crime.Level.Clear();
                p.StandDown();
                p.enabled = false;
                var traffic = s.Runner.Traffic;
                var net = traffic.Network;
                // the believed place and heading: the car's lane, along it
                var js0 = OpenCity.Wanted.CrimeReporter.Js(car.Model.position);
                var lane = traffic.NearestLane(js0.X, js0.Z);
                if (lane == null) { Say("escalate: no lane by the SUV, skipped"); p.enabled = true; yield break; }
                double s0 = GameSystems.Traffic.TrafficGraph.ProjectArc(lane, js0.X, js0.Z).S;
                var on = GameSystems.Traffic.TrafficGraph.SampleArc(lane, s0);
                var believed = new GameSystems.Wanted.WantedPoint(on.X, on.HasY ? on.Y : 0, on.Z);
                s.Crime.Level.Witnessed(GameSystems.Wanted.Crimes.PoliceAssault, believed, Time.time, atLeastStars: 3, officer: "smoke-officer");
                s.Crime.Level.Identify("smoke-officer", believed, s.Crime.Vehicle?.Invoke(), s.Outfit != null ? s.Outfit.Id : null, on.Yaw, Time.time);
                var block = p.RaiseRoadblock(3, 55, 120, inSight: true) ?? p.RaiseRoadblock(3, 30, 260, inSight: true);
                if (block == null) { Say($"escalate: no roadblock site ahead of {lane.Id} at {s0:0} m, skipped"); s.Crime.Level.Clear(); p.enabled = true; yield break; }
                var plan = block.Plan;
                Say(FormattableString.Invariant($"escalate: {s.Crime.Stars} stars, believed at ({believed.X:0.0}, {believed.Z:0.0}) heading {on.Yaw * Mathf.Rad2Deg:0} deg: {plan}, {block.Posts.Count} officer(s) posted"));
                // the SUV 26 m short of the strip on the block's lane, the road there cleared of civilians
                var site = net.Edge(plan.Lane);
                double startS = plan.S - GameSystems.Police.RoadblockRules.SpikeBack - 26;
                if (startS < 2) { Say("escalate: the block's lane is too short to roll up to it, skipped"); p.ClearRoadblock("smoke"); s.Crime.Level.Clear(); p.enabled = true; yield break; }
                var start = GameSystems.Traffic.TrafficGraph.SampleArc(site, startS);
                foreach (var c in traffic.Cars.Where(c => c.Role == "civilian").ToList())
                {
                    double d0 = Math.Sqrt((c.Pose.X - start.X) * (c.Pose.X - start.X) + (c.Pose.Z - start.Z) * (c.Pose.Z - start.Z));
                    double d1 = Math.Sqrt((c.Pose.X - plan.X) * (c.Pose.X - plan.X) + (c.Pose.Z - plan.Z) * (c.Pose.Z - plan.Z));
                    if (d0 < 45 || d1 < 45) traffic.Remove(c.Id, "smoke-escalate");
                }
                Quaternion along = Quaternion.Euler(0f, OpenCity.CityData.CityPlacement.YawDegrees(start.Yaw), 0f);
                car.Place(s.City.Ground(start.X, start.Z) + Vector3.up * 0.08f, along);
                // he is put by its side (the car moved up to 260 m; a walk there would outlast GetIn's 25 s)
                Vector3 kerbSide = car.Model.position - (along * Vector3.right) * 2.4f;
                var kerbJs = OpenCity.Wanted.CrimeReporter.Js(kerbSide);
                s.Motor.Teleport(s.City.Ground(kerbJs.X, kerbJs.Z) + Vector3.up * 0.05f, OpenCity.CityData.CityPlacement.YawDegrees(start.Yaw) + 90f);
                yield return rig.Seconds(0.6f);
                yield return GetIn(car, "50-escalate");
                if (Failed) yield break;
                Vector3 fwd = along * Vector3.forward, right = along * Vector3.right;
                Vector3 strip = s.City.Ground(plan.Spikes.X, plan.Spikes.Z), cars = s.City.Ground(plan.X, plan.Z);
                yield return WorldShot("51-escalate-roadblock", strip - fwd * 9f + right * 4.5f + Vector3.up * 3.2f, cars + Vector3.up * 0.6f - fwd * 5f, 55f);
                // up to a walking pace, coast onto the strip, brake once the front wheels are over it
                bool braking = false, pushing = false;
                float rolled = 0f;
                for (float until = Time.time + 25f; Time.time < until; rolled += Time.deltaTime)
                {
                    p.SpikeStep();
                    float v = car.Rig.Body.linearVelocity.magnitude;
                    float past = Vector3.Dot(car.Tyres.Contact(0) - strip, fwd);
                    if (!braking && (past > 1.2f || car.Tyres.Damaged >= 2)) { braking = true; rig.Keys(Key.Space); }
                    else if (!braking && (v < 4.5f) != pushing) { pushing = v < 4.5f; if (pushing) rig.Keys(Key.W); else rig.Keys(); }
                    if (braking && v < 0.2f) break;
                    yield return null;
                }
                rig.Keys();
                for (float until = Time.time + 6f; Time.time < until; )
                {
                    p.SpikeStep();
                    yield return null;
                    if (car.Tyres.Condition(0) == GameSystems.Vehicles.TireCondition.Flat || car.Tyres.Condition(0) == GameSystems.Vehicles.TireCondition.Rim) break;
                }
                float left = Vector3.Dot(cars - car.Model.position, fwd);
                Say(FormattableString.Invariant($"escalate: over the strip in {rolled:0.0} s, stopped {left:0.0} m short of the block; tyres {car.Tyres.Condition(0)}/{car.Tyres.Condition(1)}/{car.Tyres.Condition(2)}/{car.Tyres.Condition(3)}, {p.SpikeHits} spike hit(s), FL radius x{car.Tyres.RadiusScale(0):0.00}, grip {car.Rig.Chassis.TireProfiles[0].Grip:0.00}"));
                if (car.Tyres.Damaged < 2) Fail($"escalate: the spike strip burst {car.Tyres.Damaged} tyre(s), not the two front ones");
                Vector3 hub = car.Tyres.Hub(0);
                Vector3 side = Vector3.Dot(hub - car.Model.position, car.Model.right) >= 0f ? car.Model.right : -car.Model.right;
                yield return WorldShot("52-escalate-flat-tyre", hub + side * 2.4f + car.Model.forward * 1.3f + Vector3.up * 0.35f, hub - Vector3.up * 0.15f, 42f);
                // five stars: the helicopter, near; its beam finds him and the police know him
                var me = OpenCity.Wanted.CrimeReporter.Js(s.Motor.transform.position);
                s.Crime.Level.Witnessed(GameSystems.Wanted.Crimes.PoliceAssault, me, Time.time, atLeastStars: 5, officer: "smoke-officer");
                heli.Call(me, 110);
                int ids = s.Perception.Identifications;
                float lit = -1f;
                for (float until = Time.time + 30f; Time.time < until; )
                {
                    if (heli.Lit && lit < 0f) lit = Time.time;
                    if (lit > 0f && Time.time - lit > 1.5f && heli.Pilot.Phase == GameSystems.Police.HeliPhase.Overhead) break;
                    yield return null;
                }
                Say(FormattableString.Invariant($"escalate: helicopter {heli.Pilot?.Phase} at {heli.At.y - s.Motor.transform.position.y:0} m up, lit {heli.Lit} ({heli.LitSeconds:0.0} s), identified by the air eye {s.Perception.Identified(PolicePerception.HelicopterId)}, identifications {ids} -> {s.Perception.Identifications}, {s.Crime.State}"));
                if (!heli.Flying) Fail("escalate: five stars brought no helicopter");
                else if (lit < 0f) Fail("escalate: the helicopter's beam never found him in 30 s");
                if (heli.Flying)
                {
                    // lane polish-3: on the helicopter itself (the shot from the street, 34 m off and 5 m up, had it a speck over a
                    // tree): from 24 m out at a third of its height down, the beam running down out of the frame below it
                    Vector3 up = heli.Model != null ? heli.Model.position : heli.At;
                    var (eye, look) = HeliShot(up, heli.BeamPoint, fwd);
                    Say(FormattableString.Invariant($"escalate: the helicopter's shot from {Vector3.Distance(eye, up):0} m, {up.y - eye.y:0} m below it"));
                    yield return WorldShot("53-escalate-helicopter", eye, look, 58f);
                    if (!skip.Contains("rotor")) yield return PolishHelicopter(heli);
                }
                p.ClearRoadblock("smoke");
                heli.Dismiss();
                s.Crime.Level.Clear();
                p.StandDown();
                p.enabled = true;
                yield return GetOut();
                car.Tyres.Repair();
                Say("escalate: block and helicopter gone, tyres renewed");
            }

            /// <summary>A shot from behind and above <paramref name="car"/> (the player's camera off for it), then the player's camera back.</summary>
            IEnumerator ChaseShot(GameSystems.Traffic.TrafficCar car, string name, Func<bool> ready = null)
            {
                bool follow = s.Follow != null && s.Follow.enabled;
                if (s.Follow != null) s.Follow.enabled = false;
                var cam = s.City.Cam.transform;
                void Frame()
                {
                    s.Runner.EnginePose(car, out Vector3 at, out Quaternion rot);
                    Vector3 fwd = rot * Vector3.forward;
                    fwd.y = 0f;
                    if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
                    fwd.Normalize();
                    Vector3 right = Vector3.Cross(Vector3.up, fwd);
                    Vector3 eye = at - fwd * 8f + right * 2.2f + Vector3.up * 3.6f;
                    cam.SetPositionAndRotation(eye, Quaternion.LookRotation(at + fwd * 1.5f + Vector3.up * 0.9f - eye));
                }
                for (int f = 0; f < 4; f++) { Frame(); yield return null; }
                // the moment the caller waits for (a blink lit), at most 1.5 s
                for (float until = Time.time + 1.5f; ready != null && !ready() && Time.time < until;) { Frame(); yield return null; }
                Frame();
                yield return Shot(name);
                if (s.Follow != null) s.Follow.enabled = follow;
                yield return null;
            }

            // ---- what each system costs ----

            /// <summary>The same view with one system off at a time and a window with everything on before and after each: the difference of the medians.</summary>
            IEnumerator Costs()
            {
                int frames = (int)rig.Float("costs-frames", 120f), rounds = (int)rig.Float("costs-rounds", 3f);
                void Traffic(bool on) { s.Runner.DrawCars = on; s.Street.enabled = on; } // its sim stops two frames later, once the cars are hidden
                var bikes = PlayerBike.All.ToList(); // a switched off one leaves the list
                void Vehicles(bool on)
                {
                    foreach (var c in s.Cars) { c.enabled = on; c.Model.gameObject.SetActive(on); }
                    foreach (var b in bikes) b.gameObject.SetActive(on);
                }
                // hidden, not switched off: a UIDocument switched on again builds a new tree, and the HUD's elements were gone for the rest of the run
                void Hud(bool on) { s.Missions.Panel.View.Root.style.display = on ? UnityEngine.UIElements.DisplayStyle.Flex : UnityEngine.UIElements.DisplayStyle.None; s.Missions.enabled = on; }
                var parts = new (string name, Action<bool> on)[] { ("crowd", on => s.Crowd.Pause(!on)), ("traffic", Traffic), ("vehicles", Vehicles), ("hud-missions", Hud) };
                string Key(string name) => "cost:" + name;
                IEnumerator Window(string name)
                {
                    meter.Begin("settle");
                    for (int i = 0; i < 40; i++) yield return null;
                    meter.Begin(Key(name));
                    for (int i = 0; i < frames; i++) yield return null;
                    meter.Begin("settle");
                }
                IEnumerator Off(int i)
                {
                    parts[i].on(false);
                    if (parts[i].name != "traffic") yield break;
                    yield return null;
                    yield return null;
                    s.Runner.enabled = false;
                }
                void On(int i)
                {
                    if (parts[i].name == "traffic") s.Runner.enabled = true;
                    parts[i].on(true);
                }
                // off and on in turn, several rounds: each off window is compared with the on windows on either side of it
                yield return Window("all-0");
                for (int n = 0; n < rounds * parts.Length; n++)
                {
                    int i = n % parts.Length;
                    yield return Off(i);
                    yield return Window(parts[i].name + "-" + n / parts.Length);
                    On(i);
                    yield return Window("all-" + (n + 1));
                }
                // everything off but the city and its look
                for (int i = 0; i < parts.Length; i++) yield return Off(i);
                var skins = s.Motor.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToList();
                foreach (var r in skins) r.enabled = false;
                s.Feet.enabled = false;
                yield return Window("city-only");
                yield return Shot("00-city-only");
                foreach (var r in skins) r.enabled = true;
                s.Feet.enabled = true;
                for (int i = parts.Length - 1; i >= 0; i--) On(i);
                yield return rig.Seconds(1.5f);
                if (s.Missions.Panel.View.Root.panel == null) Fail("the HUD is off the screen after the costs");

                double P50(List<double> v) => FrameStats.Summarize(v).P50;
                var rows = new List<string>();
                for (int i = 0; i < parts.Length; i++)
                {
                    // the middle round, with the lowest and the highest in brackets
                    string Cost(Func<SessionMeter.Times, List<double>> of)
                    {
                        var each = Enumerable.Range(0, rounds).Select(r =>
                        {
                            int n = r * parts.Length + i;
                            return (P50(of(meter.Phases[Key("all-" + n)])) + P50(of(meter.Phases[Key("all-" + (n + 1))]))) / 2 - P50(of(meter.Phases[Key(parts[i].name + "-" + r)]));
                        }).OrderBy(v => v).ToList();
                        return string.Format(inv, "[{0:0.00},{1:0.00},{2:0.00}]", each[0], each[each.Count / 2], each[each.Count - 1]);
                    }
                    rows.Add($"\"{parts[i].name}\":{{\"frameMs\":{Cost(t => t.Frame)},\"mainMs\":{Cost(t => t.Main)},\"renderMs\":{Cost(t => t.Render)},\"gpuMs\":{Cost(t => t.Gpu)}}}");
                }
                string Whole(string name, string window)
                {
                    var t = meter.Phases[Key(window)];
                    return string.Format(inv, "\"{0}\":{{\"frameMs\":{1:0.00},\"mainMs\":{2:0.00},\"renderMs\":{3:0.00},\"gpuMs\":{4:0.00}}}", name, P50(t.Frame), P50(t.Main), P50(t.Render), P50(t.Gpu));
                }
                rows.Add(Whole("city-and-look", "city-only"));
                rows.Add(Whole("whole-session", "all-0"));
                costs = "{" + string.Join(",", rows) + "}";
                Debug.Log("[session] costs " + costs);
            }
        }
    }
}
