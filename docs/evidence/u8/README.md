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

## U8 fix (build `b307afb094`, lane/u8-fix)

The Unity shots under `unity/` and the sheets are the fix reshoot; the browser shots are the earlier ones (job `jmxk0led556c5`), reused.

- Banner: the start prompt "J · Start mission · Corner Courier" now draws on one line inside its box (the box grows to a max width of 608; longer text wraps inside it). `HudView.TextOverflows()` checks measured text against its box.
- District: the label comes from the city export (`districts.json`, nearest-bbox rule, 450 ms debounce like the browser). All 4 smokes read "Ledger Heights".
- Start ring vs streetlight: no mismatch. Nearest lamp is 4.31 m from the ring centre, ring radius 1.15 m, ring uses the browser's own coordinates. The smoke now steps to the ring centre (310.2/272.2 vs the browser's 310.2/272.7).
- Smokes (jobs HIGH `jmxkrkrd041df`, MEDIUM `jmxkrniedd1f0`, LOW `jmxkrqfb9879b`, MINIMAL `jmxkrt8oh1099`): all passed, $115, 86.1 s from start, HUD elements 9, overlaps [], textOverflows [].

| Tier | Frame p50 / p95 | GPU p50 |
|---|---|---|
| HIGH | 1.62 / 2.21 ms | 0.75 ms |
| MEDIUM | 1.53 / 2.04 ms | 0.51 ms |
| LOW | 1.27 / 1.66 ms | 0.36 ms |
| MINIMAL | 1.00 / 1.20 ms | 0.20 ms |

Tests: PlayMode `HudLayoutTests` 12 of 12 (job `u8fixplay14`), EditMode pass (`u8fixedit3`).
