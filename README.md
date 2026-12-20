# OpenCityUnity

The OpenCity desktop client in Unity 6.3 LTS (6000.3.27f1) with URP 17.3 (Forward+, Render Graph, GPU Resident
Drawer). The browser build ([kblood/OpenCity](https://github.com/kblood/OpenCity)) stays the concept lab and the only
city generator: the city is exported from its JS generator, never ported. The first goal is parity with what works in
the browser build. The plan is [docs/SLICE_PLAN.md](docs/SLICE_PLAN.md).

MIT licence. Engine-free C# kits live in [GameSystems](https://github.com/kblood/GameSystems) under `unity/`.

## Playing

Starting `OpenCity.exe` with no arguments starts the game: the downtown slice of the city streams in, the player stands on
the sidewalk on foot, with pedestrians, traffic with signals, the three cars (Mote, Vireo, Halden) parked at the kerb beside
him, a bicycle and a motorcycle on the sidewalk just north of them (another pair stands in the midrise district), and
Corner Courier's ring across the street.

1. Take the newest `Builds/win64-<sha10>.zip` of this checkout (made by the Windows build below), or build one:
   `node tools/unity-run.mjs -- -executeMethod OpenCity.EditorTools.Ci.BuildWindows -buildTarget StandaloneWindows64 -- --out Builds/win64`.
2. Unzip it into an empty folder, for example `C:\Games\OpenCity` (PowerShell:
   `Expand-Archive Builds\win64-<sha10>.zip C:\Games\OpenCity`).
3. Double-click `C:\Games\OpenCity\OpenCity.exe`, or start it from a terminal. Add
   `-screen-fullscreen 0 -screen-width 1920 -screen-height 1080` for a window instead of full screen.
4. The title screen comes first: Continue (the newest save), New game, Load game (the autosave and three slots), Quit to
   desktop; arrows or W/S, the d-pad or the left stick, Enter or A, Esc or B back (the mouse works too). Automated runs
   (batch mode, -runTests, --smoke, OPENCITY_DESKTOP) skip it and start straight into play.
5. Esc or P (Start on a gamepad) pauses: Resume, Save game (slots 1-3), Load game (autosave and slots 1-3), Quality (MINIMAL, LOW, MEDIUM, HIGH; left and right, or click either
   side; the choice is kept for the next start), Master volume and Music (radio) volume (10 % steps, kept) and Quit to
   desktop.

| Keyboard and mouse | Gamepad | What |
|---|---|---|
| W A S D, mouse | left stick, right stick | walk, look; steer, throttle and brake in a vehicle |
| Shift / Space | L3 / A | on foot: run / jump |
| F | X | get in a car, on a bike, out or off (the prompt shows at a door or a bike) |
| E | B | stop a witness calling the police (within 4 m) |
| E | B | at a wardrobe (the outfitter's door, the home desk, the fixture yard by the start): change clothes, $40 |
| E | B | at Wren Corner Market's door (on foot, not wanted): the counter, first aid $25 (+50 health), vest $60 (full armour) |
| drive in and stop, or E | B | in Slant Motor Works' bay (Ledger Heights, teal on the pavement): repair $90, respray $120 (a new colour; loses the police when no officer sees you) |
| arrows / W S, Enter, Esc, mouse | d-pad, A, B | in a shop dialog: choose, buy (then confirm), leave |
| Space | A | in a vehicle: handbrake |
| R / C / L | Y / R3 / d-pad up | reverse (a fallen bike: upright) / look back / lights |
| J | d-pad right | start a mission at its ring; after a failed one, try again |
| , / . | d-pad left / right | in a car: the radio, previous / next station (off is on the dial too) |
| 1 / 2 / 3, mouse wheel | d-pad left / right | on foot: pistol / shotgun / rifle (the same key again holsters) |
| right mouse / left mouse | LT / RT | aim over the shoulder / fire (from the hip the gun comes up first; the rifle fires while held) |
| R / Q | X while aiming / R3 | reload / swap the aim shoulder |
| M | Back (View) | the city map, paused: drag / W A S D / left stick pan, wheel / Q E / triggers zoom, click or A sets the waypoint (again on it clears it); the GPS line runs to it (else to the mission objective) on the minimap |
| Esc or P | Start | pause |
| F5 / F9 | - | quick-save into the autosave slot (not while wanted or on a mission) / quick-load it |
| F8 | - | debug (development builds): hurt the player by 15 (armour takes 65 % of it first) |

HUD: top right the FPS, tier and position, under them the cash ($350 at the start; a mission's pay pops up beside it and the
counter rolls up) and the health (100) and armour (40) bars. In a car the speedometer also shows the car's health, the engine
(OK, SMOKING, FAILING, ON FIRE, DEAD, OFF) and the four tyres seen from above. Only car crashes (from about 25 km/h of
delta-v, at most 40 points) and F8 hurt the player so far; at zero health the player is put back on full health after 3 s
(death and the hospital come later). On foot with a gun out, the ammunition (magazine / reserve) shows under the bars.

Saves: JSON files (version 1) in `%USERPROFILE%\AppData\LocalLow\<company>\<product>\saves` (Unity's
persistentDataPath): `auto.json` (F5 and every mission passed write it) and `slot1-3.json` (the pause menu's Save game). A save
keeps where the player stands (in a vehicle: on the street beside it), cash, health and armour, the guns and their ammunition,
the missions passed and the car he drove last with where it stands; not the traffic, the people or a running mission. A
save is refused while wanted or on a mission; loading one fades to black, ends a running mission and clears the wanted
level. Automated runs never touch these files.

Guns: three ammunition boxes lie near the start (beside it, behind it and across the plaza): walk over one for a magazine
for each gun. A gunshot sends the people within earshot running (some cower) and nearby drivers speed away; hits on people
do not hurt them yet. No shooting from a car or a bike.

Wanted: people who see a crime (within 30 m with a clear view) or hear a shot react (step back, or duck from a gun), take
the phone out and call: 6-12 s by the crime and the distance, the pulled-out driver 5-8 s, a guard at once. A phone marker
shows over a caller, a red dot pulses on the minimap and a "WITNESS CALLING" bar under the stars runs down. Stop a call: get
within 4 m and press E (gamepad B), or aim a gun at the caller (that is a smaller crime the others may report); hitting
them stops it too, but the hit is a crime of its own. Out of their sight before the phone is out, they make no call; once
it is out the call goes through. When the first call goes through the heat rises and stars light under the bars (carjack
1 star, more crimes more; a second caller adds little). While a call is being made the stars to come blink; out of sight and 123 m away from
where the player was last reported, after 12 s the stars turn grey and cool off. Carjacks and gunfire count so far.

Police: they know only what they see and hear. A report sends units to where it happened, not to the player; the wanted
area is a circle on the minimap round the last lead (red while an officer has the player, flashing grey and blue while they
search; it grows slowly and drifts the way he was heading), and the stars are hollow while they search. An officer or a unit
recognises the player by seeing him: an eye over it fills in 0.5-1.5 s (at once if he shoots or does the crime in its view;
60 m by day, 35 m at night, 8 m all round) and turns red once he is identified; the eye under the stars shows the closest call.
Only a player who matches the description inside the area is identified; the description is the car (model and colour, "Suspect
vehicle: blue hatchback") and the clothes. Into another car or other clothes where nobody sees him: "Description broken", and
from then on only a long close look gives him away (seen swapping, the new car is the wanted one). Shots, crashes and sprinting
close by are heard (shots and crashes move the area). Out of the area unseen for 12 s the stars cool, inside it they do not
(with the description broken they do after 18 s). Unseen, the units drive the area's roads slowly, sirens off, and now and then
an officer gets out and looks round; only an officer who identified the player himself arrests him.

Missions: walk into a ring (Corner Courier's is across the street from the start, beside the crossing) and press J; the HUD
says what to do next. In a car the radio plays (five stations, live: tune in and the track is already under way; the
station's name shows top left); on foot and on a bike it is off. The city is a slice of 23 tiles of the full export: where it ends there is a wall, and the HUD says
"The city ends here". Not in Unity yet, so not in the game: interiors.

Weather: it changes as you play, on a seeded cycle of clear (5-10 min), overcast (2.5-5 min) and rain (3-6 min), never
straight from clear to rain; each change blends the cloud, sun, sky, fog and rain in over 40-80 s (Y brings the next one in
20 s). Rain falls on every tier (a few streaks on MINIMAL), the street turns wet and puddles stand. In the gloom of overcast
and rain the street lamps, the traffic's lamps and the lamps of the car you drive switch on (L still toggles yours), and
off again once the sky clears. On a wet road cars and bikes have less grip: a soaked, puddled street brakes about a third
longer and slides sooner. Automated runs start clear with the cycle off.

People can be hurt: rounds stop in the first person on their line (the tracer ends there), a hit flinches them, enough
knocks them down or kills them (rifle: three chest hits); the dead lie where they fell (a small dark stain, none on MINIMAL)
until out of sight a while, the downed get up and run. Cars knock walkers down above walking pace and kill from about
73 km/h; traffic stops a moment after hitting someone. Cowering walkers crouch with their hands over their heads.

A smoke that plays the same start with real input: `--smoke play-session` (walk, car, past traffic, motorcycle for 2 km,
Corner Courier; its JSON has the frame cost per system), and `--smoke plain-start`, which only watches what a plain start
makes (it is the one smoke that does not set its own scene up). Run both through gpu-run like any smoke.

The whole play-session route runs past the 1800 s job limit on HIGH, so it runs in groups with `--groups=`:

| Group | Legs | HIGH, about |
|---|---|---|
| `core` (the default; the owner build's smoke) | start, system costs, walk and settings, quick-save, weapons, harm, polish, the drive with the map, car upright, death, the weather | 8 min |
| `bike` | the crossing and the 2 km motorcycle ride | 14 min |
| `mission` | the drive to the far kerb, then Corner Courier with its save checks | 10 min |
| `police` | witness call, carjack, police, evading, escalation, the helicopter's rotor | 5 min |
| `vehicles` | driver reactions, the wreck, parked cars, doors and passengers | 4 min |
| `shops` | Slant Motor Works' repair and respray, Wren Corner Market's counter | 2 min |

Add 1-3 min of start to each. Give several as a list (`--groups=core,police,vehicles`) or `--groups=all` (too long for one
job on HIGH). `--skip=` still leaves single legs out of the groups that run. A lane extends the group its feature belongs to.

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
  fetch-vehicles.mjs  fetch the GameSystems carkit cars (Mote, Vireo, Halden GLBs) pinned in vehicles.lock.json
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
node tools/unity-run.mjs -- -runTests -testPlatform EditMode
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
