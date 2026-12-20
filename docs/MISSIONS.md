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
still refuses the other three: Night Manifest's Tolvan box truck (`tolvan_box`) is in the build and drivable since lane car-models,
but the mission is held back (`CarVehicleLeg.HeldBack`, the same "its car is not in this build" refusal) until BACKLOG 25 builds it, and
Glass Invoice and Last Known Address need guards, a contact or police ("its people are not in this build").
