# U8 evidence: mission and HUD (2026-12-12)

- **Player:** Unity 6000.3.27f1, URP, IL2CPP release player built from `lane/u8` at `b116dc3` (origin/main `e60ded3` merged in) by unity-run `u8build3`, `win64-b116dc33be.zip` (148 MB).
- **Smokes:** `--smoke mission-city` on 4 tiers, farm jobs through `gpu-run.mjs`, headless on a private desktop, one at a time, all on the RTX 5090, 2560x1440 D3D12:
  HIGH `jmxk0h7mk4cb8`, MEDIUM `jmxk0lbfx9610`, LOW `jmxk0nyl9fc72`, MINIMAL `jmxk0xkhs525b`.
  Command: `gpu-run.mjs --lane=u8 --artifact=Builds/win64-b116dc33be.zip -- OpenCity.exe -screen-fullscreen 0 -screen-width 2560 -screen-height 1440 -force-d3d12 -logFile test-results/smoke/mission-<tier>/player.log -- --smoke mission-city --tier=<TIER> --out test-results/smoke/mission-<tier> --shot <tier>`
- **Browser reference:** `tools/hud/browser-hud-shots.mjs` (copied to OpenCity `scripts/u8-browser-hud.mjs`), through `gpu-run.mjs --local` on the RTX 3080 Ti, 1920x1080, job `jmxk0led556c5`, the 4 tiers, 8 shots each, 0 page errors. Anchors from OpenCity's `tools/mission-places.mjs`.
- Records: `unity/<tier>/results.json`, `browser/browser-hud.json`. Shots are 1280x720 JPEGs of the 2560x1440 captures. Sheets: `sheets/compare-<tier>.jpg` (Unity left, browser right; prompt, objective, halfway, passed).

## Corner Courier end to end

Real Input System keyboard and mouse events only: W and mouse-look along the committed on-foot route to the start ring, J, then Shift sprint 412.6 m to the drop.

| Tier | Passed | Payout | Time from start (limit 160 s) | HUD elements / overlaps | Frame p50 / p95 | GPU p50 | Exit |
|---|---|---|---|---|---|---|---|
| HIGH | yes | $115 | 85.6 s | 9 / 0 | 1.63 / 2.35 ms | 0.75 ms | 0 |
| MEDIUM | yes | $115 | 85.6 s | 9 / 0 | 1.55 / 2.11 ms | 0.51 ms | 0 |
| LOW | yes | $115 | 85.6 s | 9 / 0 | 1.16 / 1.52 ms | 0.28 ms | 0 |
| MINIMAL | yes | $115 | 85.6 s | 9 / 0 | 1.00 / 1.15 ms | 0.17 ms | 0 |

## Tests

- EditMode: 68 of 68 pass (includes `MissionTests`).
- PlayMode `HudLayoutTests`: 6 of 6 pass. With every HUD part showing, no two UI Toolkit element rects intersect and all lie inside the panel at 1920x1080, 2560x1440, 1280x720, 2560x1080 and 3840x2160.

## Notes

- Corner Courier is an on-foot mission, so it has no drive leg. The other three missions need a car; `NoVehicleLeg` still refuses them. The leg interface (`IMissionVehicleLeg`) is the plug for U5's `PlayerCar` plus U5e's enter and exit; not wired in this lane.
- The first Windows build with `--dev` hung in the shader compiler (IPC protocol errors) and was stopped at 90 minutes; the release build took 32 minutes.
