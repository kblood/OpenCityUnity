# OpenCityUnity

The OpenCity desktop client in Unity 6.3 LTS (6000.3.27f1) with URP 17.3 (Forward+, Render Graph, GPU Resident
Drawer). The browser build ([kblood/OpenCity](https://github.com/kblood/OpenCity)) stays the concept lab and the only
city generator: the city is exported from its JS generator, never ported. The first goal is parity with what works in
the browser build. The plan is [docs/SLICE_PLAN.md](docs/SLICE_PLAN.md).

MIT licence. Engine-free C# kits live in [GameSystems](https://github.com/kblood/GameSystems) under `unity/`.

## Playing

Starting `OpenCity.exe` with no arguments starts the game: the downtown slice of the city streams in and the player stands
on the sidewalk, with pedestrians, traffic with signals, the three cars (Mote, Vireo, Halden) at the kerb, a bicycle and a
motorcycle just north of them, and Corner Courier's ring across the street.

1. Take the newest `Builds/win64-<sha10>.zip` of this checkout (made by the Windows build below), or build one:
   `node tools/unity-run.mjs -- -executeMethod OpenCity.EditorTools.Ci.BuildWindows -buildTarget StandaloneWindows64 -- --out Builds/win64`.
2. Unzip it into an empty folder, for example `C:\Games\OpenCity` (PowerShell:
   `Expand-Archive Builds\win64-<sha10>.zip C:\Games\OpenCity`).
3. Double-click `C:\Games\OpenCity\OpenCity.exe`, or start it from a terminal. Add
   `-screen-fullscreen 0 -screen-width 1920 -screen-height 1080` for a window instead of full screen.
4. The title screen comes first: Continue (the newest save), New game, Load game (the autosave and three slots), Quit to
   desktop; arrows or W/S, the d-pad or the left stick, Enter or A, Esc or B back (the mouse works too). Automated runs
   (batch mode, -runTests, --smoke, OPENCITY_DESKTOP) skip it and start straight into play.
5. Esc or P (Start on a gamepad) pauses: Resume, Save game, Load game, Quality (MINIMAL, LOW, MEDIUM, HIGH; kept for the
   next start), Settings (volumes per sound group, look sensitivity, invert Y, field of view; kept), Controls (rebind every
   key and pad button), Quit to desktop.

### Controls

Every key and pad button can be rebound on the pause menu's Controls page: up and down pick the action, left and right
the keyboard or the gamepad column, Enter or A then the new key or button (hold Shift, Ctrl or Alt, or LB, RB or LT,
first for a chord; Esc or Start cancels). A clash with another action in the same place (on foot, in a car, on a bike) shows
in red; Delete or X puts one back, "Reset to defaults" all of them. The bindings are kept in `settings.json` in the game's
data folder (never in a save game; automated runs neither read nor write it). The sheet, the tips and the prompts ("F  Enter")
always name the current keys.

F1 in play shows every key and pad button on one sheet (on a gamepad: Start, Controls, then Y). The table below is made from
the same data (`node tools/controls-sheet.mjs`). F8 in development builds hurts the player by 15.

<!-- controls:begin (made by node tools/controls-sheet.mjs from Assets/OpenCity/Session/Resources/OpenCityControls.json; F1 in the game shows the same) -->

| Keyboard and mouse | Gamepad | What it does |
|---|---|---|
| **On foot** | | |
| W A S D | left stick | walk (the stick: tilt further to jog) |
| mouse | right stick | look round |
| Shift (hold) | L3 (hold) | sprint |
| Caps Lock | - | jog on / off |
| Space | A | jump |
| G | Y | push a car on its side or roof upright |
| **Weapons (on foot)** | | |
| 1 / 2 / 3 | - | pistol / shotgun / rifle (again: holster) |
| mouse wheel | d-pad left / d-pad right | previous / next gun |
| right mouse (hold) | LT (hold) | aim over the shoulder (draws the last gun) |
| left mouse | RT | fire (from the hip the gun comes up first; hold: the rifle keeps firing) |
| R | LT + X | reload (while aiming, the pad's X only reloads, never a car door) |
| Q | R3 | swap the aiming shoulder |
| **Cars: in, out, doors** | | |
| F | X | get in at a door; get out (stopped); climb out of a tipped car |
| Shift+F | LB + X, X (hold) | ride as a passenger (front or back seat) |
| F at a locked car | X | break the window, then get in (a crime; may sound the alarm) |
| F at slow traffic | X | pull the driver out and take the car (a crime) |
| E | B | open or shut a door, the hood, the trunk or the fuel flap |
| **Driving** | | |
| W / Up | RT | throttle |
| S / Down | LT | brake, then reverse |
| A D / Left Right | left stick | steer |
| R (hold) | Y (hold) | reverse |
| Space | A | handbrake |
| H | L3 | horn |
| C (hold) | R3 (hold) | look back |
| mouse | right stick | look round |
| , / . | d-pad left / d-pad right | radio: previous / next station (off is on the dial) |
| Z / X | LB / RB | indicator left / right (again: off; it cancels itself after the turn) |
| B | LB + RB | hazard lights on / off |
| **Bicycle and motorcycle** | | |
| F | X | get on (a fallen bike: pick it up); get off |
| W / Up, S / Down | RT / LT | pedal or throttle / brake (stopped: walk it back) |
| A D / Left Right | left stick | lean and steer |
| Space | A | rear brake |
| Shift (hold) | L3 (hold) | pedal harder (bicycle) |
| Q / E | LB / RB | gear down / up (motorcycle) |
| R | Y | stand the bike up |
| C (hold) | R3 (hold) | look back |
| **Police and crime** | | |
| E (within 4 m) | B | stop a witness calling the police |
| aim at the caller | LT | that stops the call too (a smaller crime) |
| F (mash) | A (mash) | struggle out of the cuffs |
| | | *Out of sight and out of the circle on the minimap the stars cool; new clothes or a respray break the description.* |
| **Shops and services** | | |
| E at Wren Corner Market | B | the counter: first aid $25, vest $60 (not while wanted) |
| E at a wardrobe | B | change clothes, $40 |
| drive into Slant's bay | - | Slant Motor Works: repair $90, respray $120 (E / B: again) |
| arrows or W S, Enter or Space, Esc or Backspace | d-pad, A, B | in a shop: choose, buy, leave |
| **Map and GPS** | | |
| M | Back | the city map (the game pauses); M, Esc, B or Start shut it |
| drag, W A S D, arrows | left stick | pan |
| wheel, Q / E, - / +, PgDn / PgUp | LT / RT | zoom out / in |
| click, Enter, Space | A | set the waypoint (again on it: clear); the GPS line runs to it |
| **Missions, weather, lamps** | | |
| J | LB + d-pad right | start a mission at its ring; after a fail, try again (on foot at a ring d-pad right does too) |
| Y | LB + Y | bring the next weather in (clear, overcast, rain; a convenience) |
| L | d-pad up | the lamps of your car or bike (on by themselves in gloom) |
| **Game** | | |
| Esc or P | Start | pause: save, load, quality, settings, controls (rebind keys and buttons), quit |
| F1 | Start, Controls, Y | this sheet |
| F5 / F9 | LB + d-pad up / LB + d-pad down | quick-save / quick-load (no save while wanted or on a mission) |
| Backspace | d-pad down | hide a tip |

<!-- controls:end -->

### What is in the game

- **On foot and guns.** Walk, run, jog, jump. A pistol, a shotgun and a rifle, aimed over the shoulder; three ammunition
  boxes near the start. Rounds stop in the first person they hit: people flinch, fall, or die and lie a while. A gunshot
  sends walkers running and drivers speeding off. No shooting from a car or a bike.
- **Mugging and cash.** Keep an aimed gun (right mouse / LT) on a pedestrian within 10 m: their hands go up, and after
  about 1.5 s most drop their cash (a small amount by the person and the district) and run; a student runs without paying,
  a regular squares up and swings (only within 2 m), a shopper pays and phones it in once she has run off. Witnesses call it
  in like any crime (E stops the call). Lower the gun and they go. Dropped cash, and the wallet a dead pedestrian leaves,
  glows faintly on the ground: walk over it to pick it up ("+$" by the cash); it is gone after 35 s.
- **Cars and bikes.** Get in at a door, pull a driver out of slow traffic, break into a locked parked car, ride as a
  passenger. Cars take damage (smoke, engine fire, an explosion, a burnt-out wreck; tyres burst). Five live radio stations
  in a car. A bicycle and a motorcycle with gears.
- **Wanted level and police.** Witnesses phone in what they see (E near them or an aimed gun stops a call). The police know
  only what they see and hear: units go to the report, search the wanted area (the circle on the minimap) and look for
  the description (your car and clothes; change them unseen to break it). Out of the area and unseen, the stars cool.
  Officers fight back; roadblocks with spike strips from three stars, a helicopter with a spotlight at five. An arrest needs
  an officer to cuff you on foot (mash F to break free); busted costs $150 bail at the police station.
- **Health.** Health and armour bars; car crashes, rounds and blasts hurt. At zero you wake at the nearest hospital ($75,
  the wanted level cleared, guns kept).
- **Shops.** Wren Corner Market (first aid $25, a vest $60), wardrobes (new clothes $40), Slant Motor Works in Ledger
  Heights (repair $90, respray $120, which loses the police when no officer sees it).
- **Garages and your cars.** Three lock-ups by the start (Seagrape Lock-ups with two bays, Seagrape End and Cinder Row
  Garage with one each; magenta squares on the map). Drive a car in and stop: the door comes down and the car is yours, with its
  colour and damage, and the game autosaves. Not a stolen police car ("They'd find it here"), a burning wreck or with the
  police after you. Your cars are blue on the minimap and the map. One you leave in the street waits where you left it and
  comes back as you come near; left in a traffic lane or during a chase it is towed, and the police station's impound
  delivers it into a free garage bay or leaves it on the station lot for $150 (E at the station's door). A car that blows up is gone.
- **Wren Flat Motors.** A used-car lot by the start (an orange dot on the map). At the booth buy a used Mote for $240,
  a Vireo for $560 or a Halden for $720; the car on the stand is yours and the game autosaves. Drive a car onto the amber
  bay and stop to sell it: 60% of the list price less wear and damage, half that for a stolen car with no papers. Never a
  police car, a wreck, or while the police want you.
- **Cash on the street.** Dropped cash (a mugging, a dead pedestrian's wallet) shows as a small green dot on the minimap
  until it is picked up or gone.
- **Map, GPS and missions.** M opens the city map; a waypoint draws a GPS line on the minimap (else to the mission
  objective). Missions start at their rings with J.
- **Weather.** A seeded cycle of clear, overcast and rain, each change blended in over about a minute (Y brings the next).
  Rain falls on every tier, the street runs wet with less grip, and lamps come on in the gloom.
- **First-run tips.** Short tips under the prompts for cars, guns, the wanted level, the map and the shops, each once per
  save; Backspace or the d-pad's down hides one. Never in automated runs.
- **Not yet:** interiors. The city is a 23-tile slice of the export; at its edge stands a wall ("The city ends here").

HUD: top right the FPS, tier and position, the cash, the health and armour bars and the wanted stars; on foot with a gun
out, its ammunition. In a car the speedometer also shows the car's health, the engine and the four tyres. Bottom left the
minimap; prompts (F Enter, E Shop, ...) above the centre of the bottom edge.

Saves: JSON files in `%USERPROFILE%\AppData\LocalLow\<company>\<product>\saves`: `auto.json` (F5 and every mission passed
write it) and `slot1-3.json` (the pause menu's Save game). A save keeps where the player stands, cash, health, armour, guns
and ammunition, the missions passed, the car he drove last and where it stands, the cars he owns (in their garages, in the
street or impounded, with colour and damage), and the tips already shown; not the traffic, the
people or a running mission. A save is refused while wanted or on a mission. Automated runs never touch these files.

A smoke that plays the same start with real input: `--smoke play-session` (F1's sheet, walk, car, past traffic, motorcycle
for 2 km, Corner Courier, police, shops, weather; its JSON has the frame cost per system), and `--smoke plain-start`, which
only watches what a plain start makes (it is the one smoke that does not set its own scene up; through gpu-run like any smoke).

The route runs in groups of legs, and only through `tools/play-smoke.mjs` (see [Which tests to run](#which-tests-to-run)):

| Group | Legs |
|---|---|
| `core` | start, the controls sheet (F1), the Controls page (get-in rebound to G, used through the drive, then the defaults back), system costs, walk and settings, quick-save, weapons, harm, the mugging and its cash, polish, deaths (ragdolls close up), the drive with the map, car upright, death, the weather |
| `bike` | the crossing and the 2 km motorcycle ride |
| `mission` | the drive to the far kerb, then Corner Courier with its save checks |
| `objectives` | Glass Invoice's guard taken down, Last Address's follow (and Neri lost and retried), survive, rival and lose-the-police |
| `police` | witness call, carjack, police, evading, escalation, the helicopter's rotor, a crew shot down, a car taken on the move |
| `vehicles` | driver reactions, the wreck, parked cars, doors and passengers, indicators, a car stored in a garage, loaded back and driven out, the new car models (Linden, Skarv, Tolvan) |
| `street` | smashed street furniture (bin, hydrant, lamp), a lamp solid to the player on foot, tree trunks (car stops, traffic clear), a bicycle into a bin, a car over a fallen lamp |
| `shops` | Slant Motor Works' repair and respray, Wren Corner Market's counter, Wren Flat Motors (a used Mote bought, a dented stolen SUV sold, a cash blip) |

Every run prints the seconds of each leg. No new legs: `docs/SMOKE_LEGS.md` proposes which eight stay and which become photo spots.

## Which tests to run

The end-to-end play-session smokes run **once per new game version, by the coordinator**. They are no lane gate.

```sh
# a lane: the tests its diff needs, a reason for each, and the commands (EditMode always runs whole)
node tools/tests-for.mjs [--base origin/main]
# a lane that changed what a player sees: its own leg, HIGH, once
node tools/play-smoke.mjs --legs=dealer --build=Builds/win64-<sha10>.zip       (--list: the legs; --counts: runs per lane)
# the coordinator, several lane branches merged together: only the tests where their changes meet, once
node tools/batch-check.mjs --base=origin/main [--build] [--dry-run]
# the coordinator, a new version: everything (full suites, build, all groups on HIGH and MINIMAL); goes on where it stopped
node tools/version-run.mjs [--status]
```

- `tests-for` follows the code: who names a changed type, within the assembly references, two steps out. A file many use, a file
  nobody is known to use and project settings widen the choice up to the whole suite. What it left out is listed by name.
- `play-smoke` refuses several groups, a second tier and a repeat on the same files; the player itself refuses the route without it.
- `unity-run` starts nothing when the same files already passed the same job on this machine, whichever lane ran it. After a failure it runs
  the failed tests once more, to tell a flake from a fault, and then refuses until the code changes. `--again=REASON` overrides both.
  Each test's result, seconds and commit are kept 14 days in `C:/UnitySlots/.passed/runs/`.
- A PlayMode test takes at most 20 s. Slower ones are listed after each run, and over 40 s on a PC that is not loaded the run fails
  (exit 4). A slower test carries `[Category("Full")]` with its reason and leaves a fast case behind. Full tests run only with `--full`,
  which the version run uses.

## Layout

```
Assets/OpenCity/
  Runtime/            OpenCity.Runtime asmdef: Smoke/ (the --smoke harness), Tiers/ (quality tiers), City/ (tile
                      components, CityManifest, CityStreamer, FloatingOrigin, the city smoke routes)
  Runtime/CityData/   OpenCity.CityData asmdef, engine-free: export reader, placement, tile meshes, measurements
                      (tested by dotnet in tools/dotnet/OpenCity.CityData.Tests)
  Session/            OpenCity.Session asmdef: the playable session a plain start makes (PlaySession: city, player, cars, bikes,
                      street life, missions, HUD, pause), the routes play-session and plain-start, and the city's edge
  Runtime/CrowdData/  OpenCity.CrowdData asmdef, engine-free: the crowd's street (walk graph, solids, carriageways, signals
                      with pedestrian calls) read from the export for the GameSystems.Crowd kit, and the crowd tiers
                      (tested by dotnet in tools/dotnet/OpenCity.Crowd.Tests: the ten-minute soak of every tier)
  Editor/             OpenCity.Editor asmdef: Ci/ (batchmode entry points, ProjectSetup), CityImport/ (CityImporter)
  Tests/EditMode/     OpenCity.Tests.EditMode
  Tests/PlayMode/     OpenCity.Tests.PlayMode
  Scenes/TestScene    bootstrap scene: ground, sun with shadows, procedural sky, blocks, camera, global Volume
  Settings/Tiers/     MINIMAL / LOW / MEDIUM / HIGH: URP Pipeline Asset + Universal Renderer + Volume profile each
  Art/Bootstrap/      materials for the test scene
  Imported/CityExport~/  the OpenCity city export (fetched, gitignored; "~" keeps Unity from importing it)
  Generated/          the city import output: tile scenes, meshes, manifest (gitignored, rebuilt by Ci.ImportCity)
Packages/com.gamesystems.*/  GameSystems kits as embedded packages (fetched, gitignored)
Assets/AssetStore/    the owner's Asset Store packages, local only, gitignored (ASSET_STORE.md)
tools/
  unity-run.mjs       run an editor job (tests, build, Ci.*) headless in a warm slot (C:/UnitySlots/s1..s2)
  check-asset-store.mjs  pre-commit + CI: no Asset Store content or references, no file over 5 MB
  fetch-kits.mjs      fetch the GameSystems kits pinned in kits.lock.json into Packages/
  fetch-opencity.mjs  fetch the OpenCity city export pinned in opencity.lock.json
  fetch-vehicles.mjs  fetch the GameSystems carkit cars (Mote, Vireo, Halden, Linden, Skarv, Tolvan GLBs) pinned in vehicles.lock.json
  vehicles/           U5: car-lap.mjs (the drive smoke's lap from the browser's lane graph), browser-lap.mjs (the
                      browser reference), engine-recordings.py (the CC0 engine recordings cut into rpm loops),
                      engine-audio-compare.py (offline old-vs-new spectra), engine-audio.mjs (WAV writer, retired synth)
  locked-content.mjs  shared by both and by unity-run: list, verify, copy and prune the pinned files
  make-meta.mjs       stable-GUID .meta files for new scripts, asmdefs and folders
  city-golden.mjs     the anchor round-trip golden (tools/golden/city-anchors.json) from the pinned export
  minimap-compare.mjs the top-down overlay check against OpenCity's minimap raster (U1)
  hooks/pre-commit
  traffic/            export-cars.mjs: the traffic car meshes from the full GameSystems models (cars.lock.json;
                      --check verifies)
  tests/              node --test tools/tests/*.test.mjs
docs/SLICE_PLAN.md    the vertical-slice plan
```

## Git setup (once per clone)

```sh
git config core.hooksPath tools/hooks
# Unity's smart merge for scenes, prefabs and assets (.gitattributes names the driver). The wrapper finds the
# project's UnityYAMLMerge and runs it on a private desktop with a time limit: on a merge it cannot resolve,
# UnityYAMLMerge shows an error dialog, which must never land on the user's desktop (an agent's rebase did that).
git config merge.unityyamlmerge.name "Unity SmartMerge"
git config merge.unityyamlmerge.driver "node tools/unity-yaml-merge.mjs %O %B %A %A"
git config merge.unityyamlmerge.recursive binary
```

Never point the driver at UnityYAMLMerge.exe directly. A merge it cannot resolve leaves the file conflicted after
`UNITY_YAML_MERGE_TIMEOUT_S` (60 s); resolve it by hand.

The driver lives in each clone's local git config, never in the repo.

## Fetched content (once per clone, and after a lock changes)

Two lock files pin content the repo does not commit, file by file, by sha256:

```sh
node tools/fetch-kits.mjs                     # kits.lock.json: GameSystems packages -> Packages/com.gamesystems.*/
node tools/fetch-opencity.mjs                 # opencity.lock.json: city export -> Assets/OpenCity/Imported/CityExport~/
node tools/fetch-vehicles.mjs                 # vehicles.lock.json: car GLBs -> Assets/OpenCity/Imported/Vehicles/Resources/CarModels/
node tools/fetch-kits.mjs --check             # verify only (exit 1 on any missing or different file)
node tools/fetch-opencity.mjs --from <OpenCity checkout>   # export from a local checkout at the pinned commit
# Re-pin (review the lock diff like code):
node tools/fetch-kits.mjs --update <GameSystems ref> com.gamesystems.core
node tools/fetch-opencity.mjs --update --from <OpenCity checkout at the new commit>
node tools/fetch-vehicles.mjs --update <GameSystems ref>   # also rewrites Assets/OpenCity/Vehicles/Resources/CarData/*.json
```

The kits are embedded packages, so `Packages/manifest.json` does not change. The city export is OpenCity's
`tools/city-export.mjs` output (schema `opencity.city-export.v1`, JS frame: Unity x = -JS x, yaw = -JS yaw); its hash is
stable across runs and machines. `unity-run` copies the pinned files from this checkout into the slot or throwaway checkout
and verifies them before the editor starts, so fetch here first.

## Project settings

Force Text serialization, Visible Meta Files, Enter Play Mode without a domain reload (tests reset their own statics),
Input System only, Linear colour, IL2CPP for Standalone (when the MSVC C++ build tools are installed), D3D12 then
D3D11 on Windows, Vulkan on Linux, frame timing stats on, run in background, static batching off, BatchRendererGroup
variants kept (GPU Resident Drawer). Four Quality levels, MINIMAL, LOW, MEDIUM (default) and HIGH, each with its own URP
asset ([docs/SLICE_PLAN.md](docs/SLICE_PLAN.md) 3.1). `OpenCity.EditorTools.ProjectSetup` writes all of this, so a
setting changes in code, not by hand: `node tools/unity-run.mjs -- -executeMethod OpenCity.EditorTools.Ci.SetupProject`
(tier assets that exist are kept; `-- --reset-tiers` rebuilds them).

## Headless jobs

Agents never start `Unity.exe` themselves.

```sh
# EditMode tests (results under test-results/unity-run/<job>/results.xml)
node tools/unity-run.mjs -- -runTests -testPlatform EditMode       (--full: also the [Category("Full")] tests)
# Windows player build; zipped into Builds/win64-<sha10>.zip in this checkout (imports the city first; --no-city skips it)
node tools/unity-run.mjs -- -executeMethod OpenCity.EditorTools.Ci.BuildWindows -buildTarget StandaloneWindows64 -- --out Builds/win64 [--dev]
# City import alone (tile scenes under Assets/OpenCity/Generated; skipped when its stamp matches the export, --force redoes it)
node tools/unity-run.mjs -- -executeMethod OpenCity.EditorTools.Ci.ImportCity -- [--force] [--district downtown] [--ring 1]
```

City smoke routes (player, through gpu-run like any smoke): `--smoke city-street` (the spawn), `--smoke city-topdown --ppm 4`
(also writes `<shot>-topdown.png`, compared with `node tools/minimap-compare.mjs` against OpenCity
`tools/city-minimap.mjs --rect=-48,-48,720,528 --ppm 4`), `--smoke city-rebase` (keyboard-driven walker across the 768 m
floating-origin rebase; exit 8 on a jump over 1 mm). Each writes `city.json` with the tile load times.

Traffic: `--smoke traffic-city` (a signalled junction), `--smoke traffic-drive` (a real-key drive that waits at a red), and
`--smoke traffic-look`, which shoots every traffic car (near and far mesh, seven views) and every signal lamp close up and
exits 7 when a lamp's pixels are off its colour. `--night 1 --hour 22` for the night, `--parts cars,lamps,cost` to pick parts
(`cost` pairs the shipped meshes with those in `--cost-dir`), `--cars-dir` to shoot other car files.

Driving (U5): `--smoke car-drive -- --car mote_hatch|vireo_coupe|halden_suv [--night 1]` drives the downtown lap and a 30 mph
wall run with real keys and writes `car-drive.json` (lap time, contact depth, dent, physics ms). To drive yourself, run a
windowed player with `-- --smoke car-drive --interactive [--car ID]`: W/A/S/D or arrows (or a gamepad: triggers, left
stick), Space handbrake, R reverse, C look back, mouse or right stick orbits, F puts the car back on its wheels, 1/2/3
switch cars, L toggles the lamps, Esc ends.

Getting in and out (U5e): `--smoke car-entry -- [--cars mote_hatch,vireo_coupe,halden_suv] [--passes driver,passenger,live]
[--no-seq]` walks the player to each car, gets in with F, drives, and gets out, at both doors and with blocked doors; it
writes `car-entry.json` (body against car overlap, foot slide, hand, seat and camera errors) and the stills and frame
sequences. `-- --interactive` hands you the player: W/A/S/D and the mouse, F at a door gets in, F at standstill gets out.
`--smoke mission-drive` plays Corner Courier with the drive leg: J, walk to the parked car, F, drive to the drop, F.

`unity-run` snapshots the checkout (uncommitted work included) to a local ref, takes one of 2 slots
(`C:/UnitySlots/s1..s2`, FIFO), checks the snapshot out there with `Library/` kept warm, runs the editor, and copies
`test-results/` back. It refuses to start with less than 50 GB free on the slot disk. See the header of
`tools/unity-run.mjs`.

Automated runs are silent (`Assets/OpenCity/Runtime/Audio/AutomationMute.cs`, 2026-12-15: a hidden PlayMode editor played
game audio into the user's headset). An editor or player in batch mode, with `-runTests`, `--smoke`, `-opencity-mute`,
`OPENCITY_MUTE=1` (unity-run sets it for every editor) or `OPENCITY_DESKTOP` (set by `private-desktop.ps1`, so every
gpu-run player on a private desktop) gets `AudioListener.volume = 0` before the first scene, on every scene load and on
entering Play Mode; `OPENCITY_MUTE=0` or `-opencity-unmute` opts a run out. A person who starts the game or the editor
normally still hears it, and so does `-- --smoke --interactive` in a window (not batch mode, not on a private desktop).
The editor's master mute (`EditorUtility.audioMasterMute`) is never written: it is one per-user registry value shared by
every Unity editor, so a killed or concurrent test editor would leave the user's own editors muted. Game code sets the
master volume only through `AutomationMute.SetMasterVolume` (an EditMode test refuses direct `AudioListener.volume`
writes; `AudioListener.pause`, the pause menu, is fine).

The editor never touches the user's desktop: it runs `-batchmode -nographics` on a private desktop
(`tools/private-desktop.ps1`). Three guards keep an out-of-date copy from doing otherwise:
- `tools/launcher-version.mjs` is the editor launcher marker (bump it with any change to how the editor is started).
  unity-run fetches origin/main at most every 5 min and refuses (exit 2, nothing started) when origin/main's marker is
  newer than its own, or when the lane checkout it snapshots has an older marker: rebase and run that checkout's own
  unity-run. Only the markers are compared, not commits: a checkout behind origin/main whose marker equals origin/main's
  runs (it starts the editor the same way). When git cannot read origin/main's marker within 10 s, unity-run (and
  OpenCity's gpu-run) uses the last version it read from this repo (`~/.opencity/launcher-origin.json`); with none
  cached it refuses with a retry message. The check fails closed, it is never skipped.
- Every slot carries the slot guard, a git reference-transaction hook (`C:/UnitySlots/.guard/hooks`, set as each slot's
  `core.hooksPath` by unity-run). It refuses to check out a snapshot without the private-desktop launcher, so even an
  old unity-run that checks nothing fails at the slot checkout before any editor starts. git has already written the
  snapshot's files when the hook refuses the HEAD move, so the guard (v3, `SLOT_GUARD_VERSION`) then puts back exactly
  the files that differ between the slot's HEAD and the refused snapshot, and the slot stays clean. It leaves them alone
  when an editor's `Temp/UnityLockfile` is in the slot.
- OpenCity's broker fast-forwards this repo's main checkout to origin/main (clean tree only) every 5 min.

When the editor cannot reach the Package Manager ("Could not connect to IPC stream ... after 30 seconds"), unity-run
retries once (`--upm-retries=N`, `UNITY_RUN_UPM_RETRIES`), keeping `editor-attempt1.log` and `upm-attempt1.log`; the
Package Manager log is `upm.log` in the job folder.

## Player smoke

The player has a smoke harness that is off unless `--smoke` is on the command line. Players render, so every run goes
through the GPU lock or farm (OpenCity's `scripts/gpu-run.mjs`, job kind `unity-player`; see OpenCity
`docs/GPU_FARM.md`):

```sh
cd <this checkout>
node C:/Devstuff/GameDev/OpenCity/scripts/gpu-run.mjs --lane=u0 --artifact=Builds/win64-<sha10>.zip --   OpenCity.exe -screen-fullscreen 0 -screen-width 2560 -screen-height 1440 -force-d3d12   -logFile test-results/smoke/high/player.log -- --smoke --tier=HIGH --warmup 300 --frames 1200   --out test-results/smoke/high --shot high
```

It sets the tier, warms up, records FrameTimingManager (CPU main, render thread, GPU) p50/p95/p99/max and hitches,
ProfilerRecorder memory (System Used, GC Reserved, Gfx Used) and render counters (draw calls, batches, SetPass,
triangles; development builds give the full set), writes `results.json` and a PNG, and quits: 0 pass, 2 bad arguments,
3 black screenshot, 4 too few frames, 5 timeout, 6 nothing drawn (window hidden or minimized), 7 no GPU frame time, 8 a city-rebase check failed, 9 the city is missing from the build.

**Development builds stay off the network.** A development player's `boot.config` asks for a listening player
connection (editor attach, profiler) on every interface plus multicast, and on the owner's PC that showed a Windows
Firewall "allow access" prompt for each new build (2026-12-11). `Assets/OpenCity/Editor/Ci/PlayerConnectionGuard.cs`
(a build postprocessor) rewrites it to `player-connection-listen-address=127.0.0.1`, `player-connection-multicast=false`,
`player-connection-debug=0`, `wait-for-managed-debugger=0` and drops the `player-connection-ip` lines; OpenCity's
gpu-run and farm runners do the same to older builds before they run (launcher v5) and refuse player arguments that
open the connection or a debugger. Attach to player and the profiler still work from this PC; for a profile without a
live connection pass `-profiler-enable -profiler-log-file test-results/<x>/profile.raw` to the player.

### Headless and windowed smokes

A smoke runs in one of two display modes; `results.json` names it under `display.mode`.

- **Headless (the default through gpu-run on this PC).** gpu-run adds `--offscreen` to every player step and starts the
  player on a private desktop (OpenCity's `scripts/lib/private-desktop.ps1`: a desktop named `OpenCitySmoke-<pid>` in
  the user's window station). Windows keeps the foreground per desktop, so no window shows, nothing appears on the
  taskbar and the user's foreground window keeps the focus, also on an idle desktop where any process may take the
  foreground. On that desktop `SmokeDesktop` sees the name and the player renders exactly as windowed (shown window,
  back buffer, present, real `ms.gpu`): headless shots are the windowed pixels. `display.desktop` names the desktop.
- **Headless fallback (`--offscreen` on the user's desktop,** a farm runner on older code or
  `OPENCITY_PRIVATE_DESKTOP=0`). The player is started hidden (SW_HIDE). `SmokeWindowGuard` drops the show the player
  does after its first frame and refuses activation (`display.guard`), and `SmokeDisplay` points every camera at an
  off-screen render texture of `-screen-width` x `-screen-height` in the tiers' HDR format (URP renders a camera into
  its target's format, so an 8-bit target clamped highlights before bloom and tonemapping), encodes it to sRGB and reads
  it back; Screen Space Overlay canvases move onto the top camera. On an idle desktop this fallback can still leave the
  user with no foreground window while the player runs: Unity takes the foreground before the guard's refusal. Set
  `OPENCITY_SMOKE_OFFSCREEN=rt` to force this render path on a private desktop (to test it).
- **Windowed (`--windowed` after `--`).** A normal, shown window; shots come from the back buffer. Use it for perf
  benches that measure present, frame pacing or GPU time. It takes the focus when it opens. Headless and windowed steps
  go in separate gpu-run jobs.

Input works the same in both: the harness sets the Input System's background behaviour to `IgnoreFocus`, so the device
events a route queues (the rebase walker's W key) are processed although the player never has the focus.

Never pass `-batchmode`, `-nographics` or `-headless`/`--headless` to a smoke (the player reads the last one even
after `--`): a Unity 6 player in batch mode logs `Forcing GfxDevice: Null` and
draws nothing (the harness exits 2, the farm refuses it). Never start a windowed smoke hidden: a hidden window's render
loop draws nothing (exit 6).

`node tools/window-watch.mjs --match=<build sha256> --out=<file.jsonl>` samples, every 100 ms, the player's top-level
windows (EnumWindows, IsWindowVisible) and the foreground window while a job runs, and fails when a player window was
visible or took the foreground. Start it before the gpu-run job.

## Unity Asset Store content

The owner's Asset Store packages are imported locally only, under `Assets/AssetStore/<Publisher>/<Package>/`, which is
gitignored. The public game must run on CC0 fallbacks; Asset Store content may only be an optional local override.
The pre-commit hook and CI (`tools/check-asset-store.mjs`) fail on any tracked Asset Store file and on any committed
reference to an Asset Store GUID. Builds that include it are never published. Details and the licence notes are in
[ASSET_STORE.md](ASSET_STORE.md).

## Licences

Code: MIT. Committed assets: CC0, MIT, Apache or CC-BY with credit only (never NC or ND); new assets are CC0. Unity
packages are pulled by `Packages/manifest.json` under the Unity Companion Licence and are never vendored.
