# Missions in the Unity client

The mission layer lives in `Assets/OpenCity/Missions` (assembly `OpenCity.Missions`) and plays the browser build's missions with the
GameSystems missions kit (`com.gamesystems.missions`). Record of the slice: [`SLICE_PLAN.md` 6.7](SLICE_PLAN.md).

## Pieces

- `MissionContent` reads `Resources/OpenCityMissions/`: `missions.json` (OpenCity's `tools/mission-export.mjs`, schema
  `opencity.missions-export.v1`), `mission-places.json` (where each anchor stands in the real city, `tools/mission-places.mjs` there),
  `mission-routes.json` (on-foot routes for the smoke, `tools/mission-routes.mjs`), `districts.json` (the HUD's district label,
  `tools/mission-districts.mjs`) and the minimap base (`minimap-base.json` plus `minimap-base.png.bytes`, `tools/minimap-base.mjs`).
- `MissionDirector` steps the kit's runner by frame time, keeps the wallet and fills the HUD model. `MissionHost` owns the director,
  the world markers, the HUD (`OpenCity.Hud`, UI Toolkit) and the J key. All positions are in the JS frame (x east, z south; Unity x is -x).

## The drive leg (what the car lane has to implement)

Corner Courier is on foot. The other three missions (Glass Invoice, Last Known Address, Night Manifest) need a car, and
`MissionNeeds.NeedsCar` refuses to start them while the leg is `NoVehicleLeg`. `IMissionVehicleLeg` (`VehicleLeg.cs`) is the plug:

| Member | Contract |
|---|---|
| `Available` | true once cars can be driven; car missions then start |
| `BeginMission(mission, at)` | put the mission car (the export's model) at the vehicle anchor `at` (JS frame); called when J starts a mission |
| `EndMission()` | the mission ended (passed or cancelled): remove its car |
| `Target()` | the mission car's id and position, for follow, chase and enter objectives; null when there is none |
| `Driving()` | the car the player is driving (id, speed in m/s), null on foot; also drives the speedometer |
| `Facts()` | the mission car's health (0..1) and destroyed flag for the failure rules; null when there is no car |

`MissionHost.Create` takes the leg as a parameter. The U5 car (`OpenCity.Vehicles.PlayerCar`, with U5e's entry and exit) is the
intended implementation; it is not wired yet.
