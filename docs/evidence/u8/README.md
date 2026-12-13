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

## U8 follow-up (build `6da1b15509`, lane/u8-follow, 2026-12-13)

Everything under `unity/` and `sheets/` is from this reshoot. `browser/high-*.jpg` and the HIGH run in `browser/browser-hud.json` come from a fresh browser job (`jmxkyw59468cd`, OpenCity master, 1920x1080). The MEDIUM, LOW and MINIMAL browser shots are still from the earlier job `jmxk0led556c5`; each run in the json names its job.

- **Player:** IL2CPP release build `win64-6da1b15509` (unity-run `u8fbuild2`, 87 min on a cold shader cache).
- **Smokes:** `mission-city` on the RTX 5090 at 2560x1440 D3D12, one at a time: HIGH `jmxl44yyt1c97`, MEDIUM `jmxl4nshzcfa1`, LOW `jmxl4bjflf9fc`, MINIMAL `jmxl4fqxn3b23`. MEDIUM's first try was refused before it ran (no live 5090 runner at that moment) and was rerun.

### Camera yaw and positions against the browser

The smoke now walks to 1.6 m past the start ring centre, then onto the centre, and faces the browser's yaw π before hud-02. The marks are shot at the closest pass to the browser's `Along()` points.

| Shot | Unity x / z, yaw (all 4 tiers) | Browser x / z, yaw | Off by |
|---|---|---|---|
| hud-02/03/04 | 310.25 / 272.74–272.75, 3.141 | 310.25 / 272.68, π | 0.07 m |
| hud-05 underway | 310.80 / 169.61, 3.142 | 310.80 / 169.62 | 0.01 m |
| hud-06 halfway | 366.67–366.68 / 122.41–122.42, 1.595 | 366.60 / 122.19, 1.571 | 0.22–0.23 m, 1.4° |
| hud-07 near drop | 455.39 / 87.63, 3.114 | 456.03 / 87.76 | 0.65 m |
| hud-08 passed | 455.58 / 21.57, 3.143 | 455.48 / 20.00 | 1.57 m (open: the walk to the drop has a 3.5 s timeout) |

### "Courier" wrap: root cause

Unity 6.3 TextCore. When a measure adds new glyphs to the dynamic atlas, it only queues their font features (`RegisterFontAssetForFontFeatureUpdate`). The kerning pairs load at the next text generation. So the first layout measured the prompt without kerning (291.81 px). The mesh was then generated with kerning (292.017 px). The pixel-snapped box was 292 px, so the label wrapped "Courier" onto a second line.

**Fix:** `HudView` now owns a `FontAsset`: the theme's own asset, or one made from the theme's `Font` with the same settings UI Toolkit uses. `SetText` prewarms each new string with `TryAddCharacters(s, includeFontFeatures: true)`, so the kerning is there before the first measure. The `NoWrap` + 3 px padding guard from U8 fix stays.

**Test:** PlayMode `HudTextMeasureTests.ANewTextOnAColdAtlasGeneratesTheLinesItWasLaidOutFor`, at 5 screen sizes. It clears the atlas, sets new HUD texts, and then checks two things against the laid-out box: the generated mesh has the same line count, and its longest line fits.

| Run | Code | Result |
|---|---|---|
| `u8fmut928` | `928f024` view (before U8 fix) | FAIL: 2 lines at all 5 sizes |
| `u8fmutmain` | main's U8-fix view | FAIL: 292.017 px line in a 292 px box at 2560x1440, and no own font asset |
| `u8fmeasure4` / `u8fplay1` | this branch | PASS (e.g. 292.017 px line in a 293 px box) |

### Results

| Tier | Passed | Payout | Time from start | HUD elements / overlaps / text overflows | District | Frame p50 / p95 | GPU p50 | Exit |
|---|---|---|---|---|---|---|---|---|
| HIGH | yes | $115 | 85.6 s | 9 / 0 / 0 | Ledger Heights | 1.57 / 2.14 ms | 0.72 ms | 0 |
| MEDIUM | yes | $115 | 85.6 s | 9 / 0 / 0 | Ledger Heights | 1.56 / 2.34 ms | 0.49 ms | 0 |
| LOW | yes | $115 | 85.6 s | 9 / 0 / 0 | Ledger Heights | 1.74 / 3.16 ms | 0.34 ms | 0 |
| MINIMAL | yes | $115 | 85.5 s | 9 / 0 / 0 | Ledger Heights | 1.00 / 1.37 ms | 0.24 ms | 0 |

On every tier, the start prompt and "Mission passed · Corner Courier · $115" each draw on one line.

**Tests:** EditMode 78 of 78 (`u8fedit1`), PlayMode 81 of 81 (`u8fplay1`), node 38 of 38 (includes `tools/tests/mission-districts.test.mjs`).

**District tool:** `tools/mission-districts.mjs` now works with the pinned OpenCity `6a3255b9`. It tries, in order, the pinned working tree, a sibling working tree, and the sibling's `origin/master`, or a source given with `--opencity`, `--ref` or `--fetch`. The district names exist only since OpenCity `7edc1aa5`, so the pin's own tree cannot provide them; the header and `docs/MISSIONS.md` say which checkout to use.

### Sheets, as looked at

The framing matches the browser on all 4 sheets. The browser has traffic and pedestrians; Unity does not yet (U5 and U7 scope). The player stands slightly left of the browser's spot on screen.

The old browser MINIMAL hud-08 shot (job `jmxk0led556c5`) has no "Mission passed" banner. That is a capture-timing problem in the old browser run, not in Unity.
