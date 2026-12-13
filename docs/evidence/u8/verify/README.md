# U8 follow-up: independent verification (2026-12-13)

Checked `lane/u8-follow` at `9eeadf0` (code `6da1b15`) in a new worktree. The kits, the city export and the vehicles were fetched and verified against the locks. Every editor job ran through `tools/unity-run.mjs`, and every player and browser job ran through OpenCity `scripts/gpu-run.mjs` from an OpenCity master worktree at `ddb9ede7`. All jobs were headless.

C:/UnitySlots had 45.3 GB free, which is under the 50 GB guard, so every unity-run job here used `--min-free-gb=40`. Most of that space is used by the local farm artifact cache (`~/.opencity/gpu-farm/artifacts`, 59 GB, 144 unpacked builds, never pruned).

## Tests

| Job | Code | Result |
|---|---|---|
| `u8fvplay2` | branch | PlayMode 81 of 81. `HudLayoutTests` 12 of 12, `HudTextMeasureTests` 5 of 5 (prompt 292.017 px in a 293 px box at 2560x1440) |
| `u8fvedit1` | branch | EditMode 78 of 78 |
| node | branch | `tools/tests/*.test.mjs` 38 of 38. `mission-districts.mjs --check` is up to date with `--ref origin/master`, with `--opencity <master worktree>`, and with no pinned cache (it falls back to the sibling checkout) |

### Mutation runs (local scratch commits, not pushed)

| Job | HudView.cs | HudTextMeasureTests |
|---|---|---|
| `u8fvmut928b` | `928f024` (pre-U8-fix). Also needed the 928f024 `HudLayoutTests.cs` and a `TextOverflows()` stub so the project compiles | FAIL at all 5 sizes on behaviour: the prompt is laid out for 1 line but generates 2 |
| `u8fvmutmain` | `origin/main` (U8-fix) | FAIL at all 5 sizes. Only 2560x1440 fails on behaviour (292.017 px line in a 292 px box). The other 4 sizes fail only on the structural assert "no font asset the HUD holds" |
| `u8fvmutnopw` | branch with `Prewarm()` turned off; the HUD still owns its font asset | FAIL at 2560x1440 only (292.017 px line in a 292 px box); the other 4 sizes pass. This isolates the root cause: the kerning prewarm is what fixes the overrun |

## Player smokes (`mission-city`, build `win64-9eeadf0de5`, unity-run `u8fvbuild2`, RTX 5090, 2560x1440 D3D12)

| Tier | Job | Passed / payout / time | HUD el / overlaps / overflows | District | p50 / p95 ms | GPU p50 ms |
|---|---|---|---|---|---|---|
| HIGH | `jmxl6g50f8d8c` | yes / $115 / 85.6 s | 9 / 0 / 0 | Ledger Heights | 1.63 / 2.29 | 0.72 |
| MEDIUM | `jmxl6kpvaffca` | yes / $115 / 85.6 s | 9 / 0 / 0 | Ledger Heights | 1.52 / 2.30 | 0.49 |
| LOW | `jmxl6p5txf7b7` | yes / $115 / 85.6 s | 9 / 0 / 0 | Ledger Heights | 1.27 / 1.88 | 0.33 |
| MINIMAL | `jmxl6tseb6940` | yes / $115 / 85.5 s | 9 / 0 / 0 | Ledger Heights | 1.00 / 1.22 | 0.24 |

The shot poses are the same on all 4 tiers and match the lane's report to within 0.01 m. The table compares them with the poses from the fresh browser run below.

| Shot | Unity x / z, yaw | Browser x / z, yaw | Off by |
|---|---|---|---|
| hud-02/03/04 | 310.25 / 272.75, 3.140–3.141 | 310.25 / 272.68, π | 0.07 m |
| hud-05 | 310.80 / 169.60–169.61, 3.142 | 310.80 / 169.62 | 0.01 m |
| hud-06 | 366.68–366.70 / 122.41–122.42, 1.595 | 366.60 / 122.19, π/2 | 0.24 m, 1.4° |
| hud-07 | 455.39–455.40 / 87.62–87.63, 3.114 | 456.03 / 87.76 | 0.64 m |
| hud-08 | 455.58 / 21.57–21.58, 3.143 | 455.48 / 20.00, π | **1.58 m** (still open) |

The first two HIGH tries on the 5090 (`jmxl5j7u5cb49`, `jmxl65x97dfaa`) crashed 3 s after start in `UnityMain` (0xC0000005), and both used the same artifact sha `1108acd3…`. Three other runs passed:

- The lane's own zip on the 5090 (`jmxl6689x01f1`).
- The same zip of this build on this PC's 3080 Ti (`jmxl6c0vj98ce`).
- The same files repacked into a new zip (sha `2f8a84ff…`) on the 5090.

So the 5090 runner probably holds a broken unpacked copy of `1108acd3…`, possibly because the first claim was cut off mid-unpack. The build itself is fine.

## Browser reference (all 4 tiers, job `jmxl6yj4m7180`, OpenCity master `ddb9ede7`, 3080 Ti, 1920x1080)

8 shots on each tier, 0 page errors, 0 problems. MINIMAL hud-08 now shows "Mission passed · Corner Courier · $115", so the lane's open item 3 is fixed by this run. The record is in `browser-hud.json`.

## Sheets, as looked at

`sheets/compare-<tier>.jpg` has Unity on the left and this browser run on the right. On all 4 tiers and in all 4 rows (prompt, objective, halfway, passed), both sides look the same way: north (yaw π) at the start ring and at the drop, and east (π/2) at halfway. The buildings, trees, crossings and road markings line up.

The player stands at about the same place on screen in both. hud-08 is framed from about 1.6 m further south in Unity, so the near tree and pole sit differently, but the view direction is the same. The browser shows traffic and pedestrians; Unity does not yet.

`banner-crops.jpg` shows the start prompt "J · Start mission · Corner Courier" and "Mission passed · Corner Courier · $115" each on one line, on every tier (HIGH, MEDIUM, LOW, MINIMAL from top to bottom).
