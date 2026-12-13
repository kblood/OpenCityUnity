# Merge 2026-12-13: U6 traffic, U5 polish 2 and the U8 follow-up on main

Tree: main `6316970` + `lane/u6` (`ec87077`) + `lane/u5-polish2` (`65c2677`) + `verify/u8-follow` (`a5f856e`) + the left-arrow colour (`12abf2f`).
Kits: GameSystems main `691f28d` (traffic 0.2.1, vehicles 0.6.2, crowd 0.3.13). The player under test is built from `12abf2f`; later commits only touch docs.
Every player run: RTX 3080 Ti, 2560x1440, headless through OpenCity `scripts/gpu-run.mjs --local`. The PC was shared with the owner's programs and other lanes.

## Tests and build

| Check | Result |
|---|---|
| node tools tests | 38 of 38 |
| dotnet Traffic / CityData / Smoke | 19 of 19 / 8 of 8 / 8 of 8 |
| dotnet Crowd, `-c Release` (the documented way) | 13 of 13 (`m1213fdncrowdrel`) |
| dotnet Crowd, Debug, beside the IL2CPP build | 12 of 13: the HIGH soak's crowd CPU was 5.70 ms against its 3 ms wall-clock limit (`m1213fdncrowd`). The crowd kit is byte-identical to main's |
| EditMode (`m1213fedit`) | 80 of 80 |
| PlayMode (`m1213fplay`) | 81 of 81 |
| IL2CPP `Ci.BuildWindows` (`m1213fbuild`) | exit 0, `win64-12abf2f271.zip`, 192.2 MB |

## Smokes

| Smoke | Exit | Frame p95 ms | Result | Job |
|---|---|---|---|---|
| car-drive Mote HIGH | 0 | 9.59 | lap 71.98 s, deepest dent 63.6 cm | `jmxlpotdl44bb` |
| mission-city HIGH | 0 | 11.79 | Corner Courier passed, $115, 85.8 s of 160 s, HUD overlaps 0 | `jmxlosekqfb9a` |
| traffic-drive HIGH | 0 | 7.22 | waited 31.5 s of a 32.325 s red, entered on red: false, impacts 0, closest box gap 1.397 m | `jmxlpoyfh5fdf` |
| traffic-drive MINIMAL | 0 | 7.88 | waited 12.683 s of a 12.864 s red, entered on red: false, impacts 0, closest box gap 1.751 m | `jmxlpwuec4428` |
| traffic-city HIGH | 0 | 7.28 | left stage `x+=Red x-=Left z+=Red z-=Red (phase x:-1 green)`; 18 cars drawn (13 far); traffic CPU mean 0.168 ms | `jmxliy8qn9d9a` |

## Crowd gate A/B (player-crowd HIGH)

A is main's `win64-3c2dc0b86d`, B is `win64-12abf2f271`. 8 runs each, in the order of the table. Run B0, before the first pair, is left out (plaza-stop p95 23.74 ms, exit 11).

| ms, median (range) of 8 runs | main `3c2dc0b` | new `12abf2f` |
|---|---|---|
| plaza-stop p95 | 20.32 (14.39-35.56) | 18.43 (14.02-38.87) |
| plaza-stop mainWork p50 | 8.82 (7.36-10.53) | 8.34 (6.65-11.18) |
| plaza-stop mainWork p95 | 15.18 (12.19-20.29) | 15.67 (11.47-20.92) |
| plaza-stop gpu p95 | 4.95 (4.43-8.14) | 4.54 (4.15-8.44) |
| whole route p95 (the gate's own) | 16.18 (14.92-45.70) | 18.11 (12.98-34.28) |
| last 1200 frames: frame p95 | 15.33 (13.23-29.37) | 16.30 (12.58-25.77) |
| last 1200 frames: main p95 | 9.61 (7.84-10.35) | 9.00 (6.88-10.49) |
| last 1200 frames: gpu p50 | 2.62 (2.53-2.66) | 2.61 (2.58-2.67) |

Corrected 2026-12-13: the "last 1200 frames" rows (the harness's measured frames, `ms` in `results.json`) were called "route" here and in the per-run table below. The gate's own route p95 is `player.frameGate.route.p95`; exact Mann-Whitney on it, 8 against 8: p = 0.57.

| Run | Build | plaza-stop p95 | plaza-stop mainWork p50 | plaza-stop mainWork p95 | plaza-stop gpu p95 | gate route p95 | last-1200 p95 | last-1200 main p95 | last-1200 gpu p50 | Gated views over 16.6 | Exit |
|---|---|---|---|---|---|---|---|---|---|---|---|
| A1 | main | 35.56 | 8.58 | 17.14 | 8.14 | 45.70 | 29.37 | 10.12 | 2.63 | 12 | 11 |
| B1 | new | 21.80 | 11.18 | 20.92 | 5.05 | 18.54 | 16.14 | 9.99 | 2.67 | 9 | 11 |
| B2 | new | 18.32 | 9.45 | 17.85 | 4.34 | 18.87 | 16.46 | 10.49 | 2.59 | 8 | 11 |
| A2 | main | 19.46 | 9.25 | 15.87 | 4.82 | 17.10 | 15.59 | 10.35 | 2.60 | 6 | 11 |
| B3 | new | 20.80 | 10.39 | 16.72 | 4.79 | 20.93 | 17.10 | 8.50 | 2.58 | 11 | 11 |
| A3 | main | 14.68 | 7.74 | 12.34 | 4.62 | 14.92 | 16.04 | 9.82 | 2.64 | 3 | 11 |
| A4 | main | 14.39 | 7.36 | 12.19 | 4.54 | 15.72 | 15.08 | 9.40 | 2.63 | 3 | 11 |
| B4 | new | 16.95 | 8.11 | 14.70 | 4.31 | 15.53 | 15.86 | 9.50 | 2.67 | 6 | 11 |
| A5 | main | 18.01 | 9.06 | 14.50 | 4.43 | 14.93 | 14.78 | 9.38 | 2.61 | 4 | 11 |
| B5 | new | 17.44 | 7.84 | 12.42 | 4.26 | 12.98 | 12.58 | 7.19 | 2.63 | 2 | 11 |
| B6 | new | 38.87 | 6.65 | 11.47 | 8.44 | 34.28 | 24.72 | 6.88 | 2.59 | 12 | 11 |
| A6 | main | 21.37 | 9.89 | 20.29 | 6.61 | 16.64 | 14.23 | 8.48 | 2.53 | 5 | 11 |
| B7 | new | 18.55 | 8.56 | 16.64 | 4.74 | 15.96 | 12.69 | 7.39 | 2.63 | 3 | 11 |
| A7 | main | 21.18 | 7.62 | 12.66 | 5.36 | 19.62 | 16.24 | 9.90 | 2.60 | 7 | 11 |
| A8 | main | 21.96 | 10.53 | 18.70 | 5.07 | 15.62 | 13.23 | 7.84 | 2.66 | 5 | 11 |
| B8 | new | 14.02 | 6.83 | 11.88 | 4.15 | 17.67 | 25.77 | 10.31 | 2.58 | 3 | 11 |

The ranges overlap in every row and neither build is consistently ahead. Runs earlier the same morning: main's build passed once at 15.30 ms, and `4efd892` failed at 16.89 and 18.29 ms.

## Quit crash A/B (Vireo LOW, `car-drive --prop-replay`)

| Run | Build | Job | Exit |
|---|---|---|---|
| A1 | main | `jmxlk652sdda4` | 0 |
| B1 | new | `jmxlk89x7d04f` | 0 |
| B2 | new | `jmxlkaim586e8` | 0 |
| A4 | main | `jmxlkomd3d4b4` | 5 (smoke timeout under CPU load, clean shutdown, no dump) |
| A2 | main | `jmxlmaxsyc792` | 5 (smoke timeout under CPU load, clean shutdown, no dump) |
| A3 | main | `jmxlq233yfe44` | 0 |
| B3 | new | `jmxlq9q95b4d2` | 0 |
| B4 | new | `jmxlqbxri7376` | 0 |
| A5 | main | `jmxlqe6op4e4c` | 0 |
| A6 | main | `jmxlqgeuj7ad7` | 0 |
| B5 | new | `jmxlqomk98d25` | 5 (smoke timeout after 1500 s, clean shutdown, no dump; added 2026-12-13) |

New 4 of 5 and main 4 of 6 exit 0. The arms did not run the same workload: main's build has no `--prop-replay` and ignores it (its `car-drive.json` has no `propReplay` record), so only the new build took the street-prop hit.

Before the merge, `win64-3c2dc0b86d` and the lane's `win64-0c8e7577c8` each ran 6 of 6 with exit 0.
