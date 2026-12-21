# Missions in the Unity client

The mission layer lives in `Assets/OpenCity/Missions` (assembly `OpenCity.Missions`) and plays the browser build's missions with the
GameSystems missions kit (`com.gamesystems.missions`). Record of the slice: [`SLICE_PLAN.md` 6.7](SLICE_PLAN.md).

## Pieces

- `MissionContent` reads `Resources/OpenCityMissions/`: `missions.json` (OpenCity's `tools/mission-export.mjs`, schema
  `opencity.missions-export.v1`), `mission-places.json` (where each anchor stands in the real city, `tools/mission-places.mjs` there),
  `mission-routes.json` (on-foot routes for the smoke, `tools/mission-routes.mjs`), `districts.json` (the HUD's district label,
  `tools/mission-districts.mjs`) and the minimap base (`minimap-base.json` plus `minimap-base.png.bytes`, `tools/minimap-base.mjs`).
  `mission-districts.mjs` takes the polygons from the pinned export but the names from the browser's `districts.js`, which names
  the real world's districts only since OpenCity `7edc1aa5` (after the pinned `6a3255b9`). Run it with
  `--opencity <OpenCity clone> --ref origin/master`, with `--opencity <a master checkout>`, or with `--fetch` (shallow-fetches master
  into the pinned checkout); with no option it tries the pinned checkout, then `../OpenCity`, and says what is missing.
- The HUD text (`HudView`) draws with a font asset it holds and loads each new text's glyphs with their kerning before the text is
  measured (Unity 6.3 measures a text's new glyphs without kerning, so a one-line box could be a fraction too narrow and wrap its last
  word). `HudTextMeasureTests` checks the generated text, not only the layout, on a cold font atlas.
- `MissionDirector` steps the kit's runner by frame time, keeps the wallet and fills the HUD model. `MissionHost` owns the director,
  the world markers, the HUD (`OpenCity.Hud`, UI Toolkit) and the J key. All positions are in the JS frame (x east, z south; Unity x is -x).

## The drive leg

`IMissionVehicleLeg` (`VehicleLeg.cs`) is the missions' plug for cars, and `MissionHost.Create` takes it as a parameter. A scene
without cars gets `NoVehicleLeg`, which refuses every mission that needs one. A scene with cars uses `CarVehicleLeg`
(`Assets/OpenCity/MissionCars/`, lane U5e): any car the player entered with F (`OpenCity.Vehicles.CarEntry`) counts as driving.

| Member | Contract |
|---|---|
| `Refusal(mission)` | null when the mission can be started, else the reason the start prompt shows |
| `BeginMission(mission, at)` | put the mission car (the export's model) at the vehicle anchor `at` (JS frame); called when J starts a mission |
| `EndMission()` | the mission ended (passed or cancelled): remove its car, unless the player still sits in it |
| `Target()` | the mission car's id and position, for follow, chase and enter objectives; null when there is none |
| `Driving()` | the car the player is driving (id, speed in m/s), null on foot; also drives the speedometer |
| `Facts()` | the mission car's health (0..1) and destroyed flag for the failure rules; null when there is no car |
| `Hud()` | the door prompt or refusal, the gear and the car's heading for the minimap |

Corner Courier needs no car of its own, but its drop can be driven to: smoke `mission-drive` does that end to end. `CarVehicleLeg`
refuses a mission whose car model is not in the build ("its car is not in this build"). A mission
car the export marks locked (Glass Invoice's Vireo, Night Manifest's Tolvan box truck) is parked locked, so the player breaks in
(`CarBreakIn`). Night Manifest plays through since lane night-manifest (BACKLOG 25): go, break in, 970 m to the crossroads in 150 s,
round and 500 m back in 90 s, stop at the drop; the play-session leg `night-manifest` (mission group) drives it.

## The cast: people, the rival, the police (lane mission-objectives, BACKLOG 23)

`IMissionCast` (`MissionCast.cs`) is the plug for everything else an objective needs, the way `IMissionVehicleLeg` is for cars.
`MissionHost.Create(..., cast:)` takes it; without one `NoCast` refuses the missions with people ("its people are not in this
build"). The play session's is `SessionCast` (`Assets/OpenCity/Session/SessionCast.cs`).

| Member | Contract |
|---|---|
| `Refusal(mission)` | null when its people can be played here |
| `Enter(mission, objective, index, retry, places)` | an objective begins (or is retried): place its actor at `places.At`, or (follow) walk it from `places.From` to `places.Goal`; set a rival car on the player for an objective with `rival` |
| `Alarm(stars)` | the browser's `crime('storeRobbery')`: the player reported, at least `stars` stars (a `heat` objective, a retry of one with `heatOnRetry`) |
| `Clear()` | the objective or mission is over: let its people and its car go |
| `Facts()` | down, busted, the stars, the actor and the car (placed, present, alive, running, arrived, where, a label for the HUD) |

`IMissionCheckpoint` (optional, on the cast): `Capture()` when an objective begins, `Restore()` before its retry. The session's
clears the wanted level and stands the police down (the browser's restore), so a heat-on-retry alarm starts from nothing.

How each objective plays (the rules are GameSystems missions 0.2.0: `Objectives.Evaluate`, `MissionOutcomes.Failure` and
`ObjectiveWatch`):

| Objective | Passes | Fails | HUD, map |
|---|---|---|---|
| `follow` (Last Address: Neri) | the player within the radius (11 m) of the contact while she stands within 2 m of the corner | "You lost Neri." (more than max(45 m, 3 x radius) away for 8 s), "The mission contact is unavailable." (killed, or never placed in 6 s), the time limit | "Neri · 6 m", "Too far from Neri · catch up · 5s"; a yellow marker over her, a yellow blip and the "Stay close" ring round her on the minimap and the map; no objective blip (she is the way) |
| `eliminate` (Glass Invoice: the guard) | the guard dead (a body the crowd took away still counts) | "The guard got away." (running from the player and more than 95 m off for 3 s) | "The guard is running · 20 m", "The guard is getting away · 120 m · 2s"; a red marker over him and a red blip |
| `survive` (Last Address, `heat`) | alive and free for `seconds` | down, busted | the seconds left, "Wanted · 2 stars" |
| `escape` (Last Address: the rival car, `rival`) | within 18 m of the point with the rival more than the radius (52 m) away | the time limit, down, busted | "The rival · 80 m", "The rival is on you · 20 m"; a red marker over it, a red blip, the "Rival's reach" ring round it; the point's blip |
| `heat` (no exported mission yet) | the stars reach `stars` (1-5, default 1) | down, busted | "Wanted 1 / 3 stars"; no goal |
| `loseWanted` (Last Address) | no stars, having been wanted since the mission began or its last alarm | down, busted | "Wanted · 2 stars", "Wait for the police to notice you" |

Every objective also fails on "You were hospitalized." (down) and "You were arrested." (busted); J retries it from its checkpoint.
A guard runs (`MissionWalkers.RunFrom`) once a shot is heard within 40 m of him or a gun is aimed at him within 35 m. The guard and
the contact are ordinary crowd walkers pinned to the mission (`MissionWalkers`, `Assets/OpenCity/Runtime/Crowd/`: never recycled,
no witnesses, no mugging victims); the rival is a traffic car of role "rival" that comes from out of view and rams
(`MissionRival`, `Assets/OpenCity/MissionCars/`).
