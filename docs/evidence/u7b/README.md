# U7b evidence: the crowd, near, mid and far on the sidewalk graph (2026-12-11)

These are the records behind the U7b acceptance record in [`docs/SLICE_PLAN.md`](../../SLICE_PLAN.md) §6.6. They were copied
from `test-results/` after each job. Player and editor logs are left out because they name the user. The full-size PNGs stay
outside the repo; the sheets here are reduced.

- **Player:** Unity 6000.3.27f1, URP, IL2CPP release player built from `lane/u7b-crowd` at `bccc5f5` (origin/main merged in
  at `a23ad7b`) with `Ci.BuildWindows` (the city and its look), unity-run job `umxij105raedc`, zip `win64-bccc5f5ed5.zip`. D3D12,
  2560x1440 windowed, vsync off.
- **Machines:** the RTX 5090 box (Ryzen 9 9950X3D) for the four tiers, the HIGH repeats and the A/B runs. The RTX 3080 Ti
  box (Ryzen 7 5700G), the machine §3.1's budgets are written for, ran HIGH only, and it was shared with other lanes, so
  its numbers are not a quiet bench (see Runs). One farm job at a time.
- **Command** (per run, through OpenCity's `scripts/gpu-run.mjs`): `gpu-run.mjs --lane=u7b --machine=<runner>
  --artifact=Builds/<zip> -- OpenCity.exe -screen-fullscreen 0 -screen-width 2560 -screen-height 1440 -force-d3d12
  -logFile test-results/smoke/<run>/player.log -- --smoke player-crowd --tier=<TIER> --timeout 1200 --out
  test-results/smoke/<run> --shot <tier> [A/B switch]`

## What was built

- **Engine-free core:** GameSystems `com.gamesystems.crowd` 0.2.0 (tag `com.gamesystems.crowd/v0.2.0`, kits pinned at
  `5cfde58`), ported from the browser's `src/systems/population`, the civilian walkers of `src/game/combat/pedestrians.js`,
  `src/game/people/appearance.js` and `src/game/city/districts.js`: the walk graph, spawn and recycle, itineraries, walk
  lines with corners and portals, signal-gated crossings with jaywalking, separation and sidestep, the knee-ray step-back
  and stall count, follower pairs, plaza spots and idles, district densities, per-band update rates, conversations, the
  seeded looks and a reseed round a teleport. `Runtime/Core` has no UnityEngine reference. Goldens against the JS:
  `unity/dotnet/GameSystems.Crowd.Tests` (`Goldens/generate.mjs` runs the JS modules and writes `units.json` and
  `scenario.json`).
- **The street:** `CrowdCity` reads the OpenCity export (walk graph 744 nodes and 1112 edges; 4197 solids: trees, lamps,
  signal poles, hydrants, bins, benches and the shelter, kiosk and bollard boxes; carriageways; 43 actuated walk signals),
  baked into the player at build time. The crowd steps on a worker thread at the tier's rate; the main thread draws.
- **Near band:** the browser's eight `PEDESTRIAN_CAST` rigs, exported from CharacterCreator by `CrowdCastBuilder` (ledger:
  two CC0 entries), plus the player body as a stand-in. They run the player's Animator controller through each cast's
  Humanoid avatar and U7a's `FootIK` (the tier's quality for the nearest, Minimal beyond). Each rig's ten skinned meshes
  are merged at load into two (the body, and the face parts only the near band shows) with their Mesh LOD levels
  (`CrowdMerge`). A near rig no camera drew last frame skips its pose and foot IK and re-plants when it is seen again.
- **Mid band:** instanced figures baked from each cast on a finer Mesh LOD level (×4 / ×3 / ×2 / ×2 the far figure's
  triangles; 16 / 12 / 10 / 10 walk frames a cycle), shadows on HIGH.
- **Far band:** instanced figures, 8 or 6 walk frames a cycle plus standing, about 2.4k triangles. Each figure's look is
  one row of a tint buffer written once a frame. These do the plan's "far (VAT)" job with baked pose meshes instead of a
  vertex-texture shader.
- **Smoke route** `player-crowd`, real keys through the Input System: downtown, 40 s of settle and cost windows, a look
  round, a walk over the zebra and a stop; then a jump to the Wren Corner Market plaza and the same again. An anchor's
  crowd cost is its main-thread work with the crowd on minus a window with the crowd paused and hidden, with the drift logs
  off as they ship. After each stop a fixed side camera films the nearest walking near walker, 30 frames at 30 fps.

## Runs

| Run | Machine | Farm job | What |
|---|---|---|---|
| `g13a-high`, `g13b-high`, `g13c-high` | RTX 5090 | `jmxim7pi800aa`, `jmximiqel87df`, `jmximtrmkbab6` | HIGH, build `bccc5f5`, three repeats |
| `g13a-nocull-high`, `g13b-nocull-high` | RTX 5090 | `jmximf1jza157`, `jmximmno2bb5a` | HIGH, `--crowd-near-cull=off` |
| `g13-medium`, `g13-low`, `g13-minimal` | RTX 5090 | `jmximzs3e5f56`, `jmxin3isy99cf`, `jmxin4yb07b76` | The other three tiers |
| `f12a-high`, `f12b-high`, `f12c-high` | RTX 5090 | `jmxiipoe52341`, `jmxiisfn7950c`, `jmxiiv0zf942f` | HIGH, build `4b5ae06` (merged meshes, before the near cull). `f12c` exits 10: 3.10 ms downtown, over the route's 3 ms check |
| `f12a-nomerge-high`, `f12b-nomerge-high` | RTX 5090 | `jmxiir4yneba6`, `jmxiitpcnb9ec` | The same build, `--crowd-merge=off` |
| `b7-high`, `b7-midrigs-high` | RTX 5090 | `jmxifjjo50b6a`, `jmxifoad94f15` | HIGH, build `70e31f4` (before the merge, cost windows with the drift logs on): the mid band as figures, and as rigs (`--crowd-mid=rigs`) |
| `l13a-high`, `l13a-nocull-high` | RTX 3080 Ti | `jmxin8a2i6d51`, `jmxin9s8h1530` | HIGH, build `bccc5f5`, on the shared box. Both exit 10 on the route's 3 ms check |
| `l13b-high`, `l13b-nocull-high` | RTX 3080 Ti | `jmxince4y8cdc`, `jmxio5xmbe243` | HIGH, while Unity editor jobs held two or three slots: audit only, not timing |

Each run's `results.json` is in `runs/` (the route's own record is its `player` key). `smoke/` keeps the four 5090 tier
runs' `results.json` and `player.json` under the tier's name.

Bench runs on the 3080 Ti box logged the editor slots before and after each run. `l13a-high` and `l13a-nocull-high` started and ended with no slot held. `l13b-high` ended with two slots held by other lanes' editor jobs (frame p50 106 ms). `l13b-nocull-high` ran with them held, and with this lane's own PlayMode run in the third slot: frame p50 123 ms. The box also runs other lanes' agents and builds, and an nvidia-smi sampler (every 2 s from 08:13, so not over the `l13a` runs) found the card in P5 or P8 in 585 of 600 samples during `l13b-high` and 592 of 601 during `l13b-nocull-high`. None of the 3080 Ti runs is a quiet bench, so they show the order of the cost there, not a verdict.

## Results

### Visible walkers (settled windows)

| Tier | Machine | Run | Cap (near/mid/far) | Downtown mean (min) | Plaza mean (min) | Near / mid / far min | Ratio (mean, min) |
|---|---|---|---|---|---|---|---|
| HIGH | RTX 5090 | `g13a-high` | 1860 (60/300/1500) | 1858 (1857) | 1858 (1855) | downtown 58/298/1496 ; plaza 60/291/1497 | 99.9%, 99.7% |
| MEDIUM | RTX 5090 | `g13-medium` | 1040 (40/200/800) | 1038 (1038) | 1039 (1038) | downtown 39/200/797 ; plaza 40/199/799 | 99.9%, 99.8% |
| LOW | RTX 5090 | `g13-low` | 425 (25/100/300) | 424 (423) | 420 (415) | downtown 24/100/295 ; plaza 25/99/289 | 98.9%, 97.6% |
| MINIMAL | RTX 5090 | `g13-minimal` | 275 (15/60/200) | 275 (274) | 275 (274) | downtown 14/60/196 ; plaza 15/59/199 | 99.9%, 99.6% |
| HIGH | RTX 3080 Ti (shared box) | `l13a-high` | 1860 (60/300/1500) | 1858 (1856) | 1857 (1850) | downtown 60/296/1493 ; plaza 60/291/1496 | 99.9%, 99.5% |

### Crowd main-thread cost on HIGH (crowd on minus crowd paused and hidden)

| Machine | Run | Switch | Near cull | Downtown ms | Plaza ms | Foot IK ms (run mean) | Near rigs off screen (mean) | Frame p50 / p95 (run) |
|---|---|---|---|---|---|---|---|---|
| RTX 5090 | `b7-high` | none | not built | 5.92 | 6.93 | 2.366 | - | 2.52 / 9.12 |
| RTX 5090 | `b7-midrigs-high` | `--crowd-mid=rigs` | not built | 7.25 | 8.65 | 2.339 | - | 2.11 / 10.38 |
| RTX 5090 | `f12a-high` | none | not built | 3.33 | 2.44 | 1.66 | - | 4.61 / 6.73 |
| RTX 5090 | `f12b-high` | none | not built | 3.04 | 2.37 | 1.636 | - | 4.52 / 6.38 |
| RTX 5090 | `f12c-high` | none | not built | 3.10 | 2.81 | 1.661 | - | 4.58 / 6.38 |
| RTX 5090 | `f12a-nomerge-high` | `--crowd-merge=off` | not built | 4.07 | 4.74 | 1.697 | - | 5.22 / 6.71 |
| RTX 5090 | `f12b-nomerge-high` | `--crowd-merge=off` | not built | 4.58 | 4.96 | 1.726 | - | 5.44 / 7.11 |
| RTX 5090 | `g13a-high` | none | on | 2.67 | 2.41 | 0.828 | 30.2 | 4.35 / 6.13 |
| RTX 5090 | `g13b-high` | none | on | 2.72 | 2.23 | 0.829 | 29.8 | 4.57 / 6.08 |
| RTX 5090 | `g13c-high` | none | on | 2.63 | 2.53 | 0.828 | 29.9 | 4.38 / 6.14 |
| RTX 5090 | `g13a-nocull-high` | `--crowd-near-cull=off` | off | 2.78 | 2.00 | 1.621 | 0.0 | 4.42 / 6.16 |
| RTX 5090 | `g13b-nocull-high` | `--crowd-near-cull=off` | off | 2.99 | 2.38 | 1.617 | 0.0 | 4.46 / 6.47 |
| RTX 3080 Ti (shared box) | `l13a-high` | none | on | 5.29 | 4.69 | 2.312 | 29.2 | 17.74 / 37.69 |
| RTX 3080 Ti (shared box) | `l13a-nocull-high` | `--crowd-near-cull=off` | off | 5.09 | 4.27 | 4.086 | 0.0 | 15.79 / 32.59 |

### Frame time per tier (whole run, and the settled anchor windows with the crowd on)

| Tier | Machine | Run | Frame p50 / p95 | Main p50 / p95 | Render p50 / p95 | GPU p50 / p95 | Downtown window frame p95, main, render, GPU p50 | Plaza window | VRAM / RAM max MB |
|---|---|---|---|---|---|---|---|---|---|
| HIGH | RTX 5090 | `g13a-high` | 4.35 / 6.13 | 4.05 / 5.42 | 1.79 / 2.21 | 1.62 / 1.66 | 6.23, 3.93, 1.91, 1.63 | 6.16, 3.35, 1.36, 1.67 | 2345 / 1476 |
| MEDIUM | RTX 5090 | `g13-medium` | 3.70 / 4.98 | 3.45 / 4.43 | 1.50 / 1.82 | 0.87 / 1.00 | 4.96, 3.22, 1.55, 0.87 | 5.18, 3.13, 1.30, 0.88 | 2018 / 1228 |
| LOW | RTX 5090 | `g13-low` | 2.50 / 3.41 | 2.03 / 2.68 | 0.71 / 0.87 | 0.45 / 0.47 | 3.45, 1.67, 0.72, 0.45 | 3.19, 1.94, 0.66, 0.45 | 1654 / 1220 |
| MINIMAL | RTX 5090 | `g13-minimal` | 1.78 / 2.54 | 1.36 / 1.85 | 0.52 / 0.65 | 0.23 / 0.27 | 2.49, 0.90, 0.51, 0.26 | 2.14, 1.11, 0.47, 0.25 | 1486 / 1071 |
| HIGH | RTX 3080 Ti (shared box) | `l13a-high` | 17.74 / 37.69 | 11.66 / 26.90 | 6.33 / 11.99 | 3.94 / 8.61 | 42.47, 7.64, 7.08, 7.32 | 31.02, 7.12, 4.96, 4.20 | 2262 / 1439 |

§3.1 budget on the 3080 Ti: GPU p50 ≤ 3 / 4 / 6 / 9 ms (MINIMAL / LOW / MEDIUM / HIGH), frame p95 ≤ 16.6 ms, main thread ≤ 10 ms, render thread ≤ 8 ms. Every tier is inside it on the 5090. On the shared 3080 Ti box HIGH is not: frame p95 37.7 ms and main p50 11.7 ms; its GPU p50 (3.94 ms) is inside.

### Roads, solids and feet per run

| Run | Walker checks | In a road outside a crossing | In a solid | Near contact windows | Over 5 cm | Worst drift m | Pose before IK p95 m | Recycled / crossings / jaywalks / stalls |
|---|---|---|---|---|---|---|---|---|
| `g13a-high` | 11,772,651 | 0 | 0 | 1647 | 0 | 0.0001 | 0.2655 | 87 / 466 / 1 / 90 |
| `g13-medium` | 8,141,211 | 0 | 0 | 1165 | 0 | 0.0001 | 0.2666 | 121 / 219 / 1 / 44 |
| `g13-low` | 5,160,402 | 0 | 0 | 671 | 0 | 0.0001 | 0.2903 | 78 / 69 / 1 / 25 |
| `g13-minimal` | 5,155,380 | 0 | 0 | 445 | 0 | 0.0001 | 0.2627 | 64 / 34 / 1 / 14 |
| `l13a-high` | 3,270,626 | 0 | 0 | 1632 | 0 | 0.0001 | 0.2692 | 96 / 529 / 1 / 110 |
| `b7-high` | 8,662,517 | 0 | 0 | 3845 | 0 | 0.0001 | 0.2725 | 86 / 437 / 1 / 97 |
| `b7-midrigs-high` | 6,576,093 | 0 | 0 | 4046 | 0 | 0.0001 | 0.2642 | 87 / 432 / 1 / 101 |
| `f12a-high` | 9,997,117 | 0 | 0 | 3008 | 0 | 0.0001 | 0.277 | 86 / 438 / 1 / 99 |
| `f12b-high` | 10,102,368 | 0 | 0 | 2978 | 0 | 0.0001 | 0.2772 | 81 / 417 / 1 / 97 |
| `f12c-high` | 9,819,944 | 0 | 0 | 2901 | 0 | 0.0001 | 0.2721 | 80 / 419 / 1 / 102 |
| `f12a-nomerge-high` | 8,773,913 | 0 | 0 | 2962 | 0 | 0.0001 | 0.2745 | 86 / 415 / 1 / 101 |
| `f12b-nomerge-high` | 8,514,682 | 0 | 0 | 2950 | 0 | 0.0001 | 0.277 | 79 / 449 / 1 / 97 |
| `g13b-high` | 11,498,311 | 0 | 0 | 1600 | 0 | 0.0001 | 0.2558 | 85 / 432 / 1 / 103 |
| `g13c-high` | 11,624,045 | 0 | 0 | 1526 | 0 | 0.0001 | 0.2682 | 75 / 436 / 1 / 104 |
| `g13a-nocull-high` | 10,208,772 | 0 | 0 | 3003 | 0 | 0.0001 | 0.272 | 91 / 451 / 1 / 100 |
| `g13b-nocull-high` | 10,013,147 | 0 | 0 | 3065 | 0 | 0.0001 | 0.2782 | 83 / 451 / 1 / 104 |
| `l13a-nocull-high` | 3,512,516 | 0 | 0 | 3348 | 0 | 0.0001 | 0.2685 | 87 / 533 / 1 / 123 |
| `l13b-high` | 2,444,116 | 0 | 0 | 7234 | 0 | 0.0001 | 0.2706 | 335 / 2762 / 3 / 495 |
| `l13b-nocull-high` | 2,462,934 | 0 | 0 | 13987 | 0 | 0.0001 | 0.2767 | 340 / 3205 / 3 / 521 |

**Reading the cost.** An anchor's crowd cost is the main-thread work (frame time minus the wait for the GPU and vsync) in a
window with the crowd on, minus a window at the same spot with the crowd paused and hidden. It covers the director's
loop (reading the worker's snapshot, placing the bands), the near rigs' Animators and foot IK, the mid and far instanced
draws and the skinned-mesh submission. It does not cover the worker thread's simulation step (HIGH mean 1.44 ms on the
5090, off the main thread) or the render thread. The windows repeat at the same spot, but the people around the player
differ, so a run's number moves by about ±0.3 ms. Three runs a setting give the median. Over all 19 runs here: 147,710,745 walker checks, 0 in a road outside a crossing, 0 in a solid; 62,013 near contact windows, 0 over 5 cm.

**A/B switches on HIGH.** `--crowd-merge=off` draws each rig's ten skinned meshes as they come from CharacterCreator.
`--crowd-near-cull=off` poses every near rig every frame whether a camera draws it or not.

- Merging the meshes (build `4b5ae06`): downtown 4.07 and 4.58 ms unmerged against 3.04–3.33 merged; plaza 4.74 and
  4.96 against 2.37–2.81.
- Near cull (build `bccc5f5`): about 30 of the 60 near rigs are off screen at a time. Foot IK over the run drops from
  1.62 to 0.83 ms. Downtown is 2.63–2.72 ms with the cull and 2.78 and 2.99 without; the plaza windows sit inside the
  noise (2.23–2.53 against 2.00 and 2.38).
- Mid band as rigs (build `70e31f4`, cost windows with the drift logs on): 1.3 ms more downtown and 1.7 ms more at the plaza than the instanced figures.
- On the shared 3080 Ti box: 5.29 / 4.69 ms with the cull and 5.09 / 4.27 without (one run each).

## Sheets

All sheets were read.

- `sbs/sbs-<tier>.jpg`: the browser build (left) and Unity (right), nine poses a tier: downtown, side, walk, the crossing,
  the stop; the plaza, side, walk, the stop. Same anchors, keys and noon. The browser capture is
  `tools/character/browser-crowd-shots.mjs` at OpenCity `75d5a5be`, run locally through `gpu-run.mjs`. The browser draws
  at most 40 walkers on any tier (its `cap`), so its street is emptier; Unity draws the §3.1 bands. Both plazas are quiet
  next to the player at noon. The browser's parked cars are not in Unity yet (U6).
- `sequences/<tier>-<downtown|plaza>-near-walker.jpg`: 30 consecutive frames at 30 fps from a fixed side camera on the
  nearest near walker that walks straight, filmed after each stop. Heels plant and stay planted through the stance, the
  toe rolls off, and the free leg swings past. No T-pose, frozen or popping figures with the near cull on.

## Measures

- **Visible count:** walkers drawn in any band within the tier's draw radius, sampled every frame in the settled windows.
  The route fails (exit 10) below a mean of 95% or a minimum of 90% of the cap.
- **Roads and solids:** every simulated walker's centre, every frame of the run (`audit`). A walker in a carriageway that is
  not on a crossing edge, or inside a solid's box (trees, lamps, poles, hydrants, bins, benches, the shelter, kiosk and
  bollards), fails the route. The soak (`soak.txt`, `tools/dotnet/OpenCity.Crowd.Tests`) does the same every 15 ticks over
  ten simulated minutes per tier at 60 fps, plus each walker on its walk strip.
- **Feet:** a near walker's planted foot may move at most 5 cm in world space over a contact window (the clip's contact curve
  says planted), as in U7a. Off-screen near rigs skip the IK, so they are not measured; they re-plant when they come on
  screen.

## Left (first record; see follow-up 1 below)

- **Crowd CPU on the 3080 Ti box (item 2 not met there).** A quiet HIGH bench on that box (nothing else running, GPU clocks checked), then the lower tiers there. As measured on the shared box the crowd adds 5.1 to 5.3 ms downtown. Its own scripts are 2.45 ms of that (director 2.16, the IK pass 0.29); the rest is the 60 near rigs' Animators, skinning and culling. On that box the 5700G ran the crowd's scripts 2.4 times as slowly as the 9950X3D, so a quiet run will very likely still be over 3 ms. Next: the director's figure loop as a Burst job; one instanced draw per cast with a pose index; mid and far batches culled per cell rather than one bounds round the draw radius; a development-player profile of the Animator and skinning sync.
- **HIGH frame time on the 3080 Ti box:** frame p95 37.7 ms and main p50 11.7 ms as measured on the shared box (budget 16.6 and 10); GPU p50 3.94 ms is inside 9 ms. Re-measure quietly with the item above.
- Walkers keep the browser's 0.7 m separation, so shoulders brush in a crowd.
- The solid audit checks the walker's centre point, so a shoulder can graze a trunk or a pole.
- Cast 7's trenchcoat hem flares at full stride.
- Two departures from §3: the mid band is instanced figures, not a lower-rate Animator, and the far band is baked pose meshes, not VAT (item 5).
- No parked cars yet (U6); the browser sheets show them.
- Off-screen near rigs skip the IK, so they are not drift-measured; they re-plant when a camera draws them again.

## Follow-up 1 (2026-12-11)

The record is in [`docs/SLICE_PLAN.md`](../../SLICE_PLAN.md) §6.6, "U7b follow-up 1". The files are in `followup1/`.

- **Player.** Build 13: an IL2CPP release player from `lane/u7b-crowd` at `358dc34`, built with `Ci.BuildWindows`.
  - unity-run job `umxjgblv39938`, zip `win64-358dc346db.zip`.
  - GameSystems `com.gamesystems.crowd` 0.3.10 (tag `com.gamesystems.crowd/v0.3.10`), kits pinned at `6e679fa`.
- **Command.** The same as above, with `--timeout 1500 ... --shot <tier> --offscreen`. The steer-off A/B adds `--crowd-steer=0`.
  - Farm runs: `--machine=<5090 runner>`.
  - 3080 Ti runs: `--local`, on the private desktop. Each started only once unity-run held no editor slot, with `nvidia-smi` sampled every 2 s.
- **Mint.** No runs: it is a Linux runner, and the player is a Windows build.

### Runs (`followup1/runs/`)

| Run | Machine | Build | What it is |
|---|---|---|---|
| `n11-<tier>` | 5090 | 11 (`0809a02`) | Smooth glides (0.3.8), before the steer |
| `n12-<tier>` | 5090 | 12 (`13ee309`) | Steer (0.3.9). It made standing walkers shuffle (LOW pre-IK p95 6.48 cm) |
| `n13-<tier>` | 5090 | 13 (`358dc34`) | Steer with `Still` (0.3.10). The sheets and sequences are from these runs |
| `n13b-<tier>` | 5090 | 13 | Repeat |
| `n13off-<tier>` | 5090 | 13 | `--crowd-steer=0` |
| `t13-<tier>` | 3080 Ti, local | 13 | The four tiers on the owner's box, with `gpu-t13-<tier>.csv` |

**Run conditions on the 3080 Ti box.** The owner was working on the box, so these runs are not a quiet bench.

- The GPU spent most samples in P3, P5 or P8; P0 had only 8 samples on HIGH and 2 on each other tier.
- The crowd's cost windows dropped more frames for invalid timings than they kept.
- MINIMAL's median frame was 13.4 ms, against 1.56 ms on the 5090.

### Results, build 13

| | HIGH | MEDIUM | LOW | MINIMAL |
|---|---|---|---|---|
| Crowd cost on HIGH, downtown / plaza (ms), 5090 n13 / n13b / n13off | 2.76 / 2.48, 2.51 / 2.18, 2.66 / 2.55 | | | |
| Frame p50 / p95, whole run (ms), 5090 n13 | 4.17 / 6.01 | 3.70 / 5.10 | 2.48 / 3.30 | 1.56 / 2.16 |
| Frame p50 / p95, whole run (ms), 3080 Ti t13 | 5.96 / 27.66 | 12.96 / 49.40 | 15.25 / 42.50 | 13.45 / 35.22 |
| Crowd scripts, whole-run mean (ms), 5090 / 3080 Ti | 1.67 / 3.40 | 1.11 / 2.92 | 0.70 / 2.53 | 0.42 / 1.15 |
| Pre-IK slide p95 (cm), n13 / n13b / n13off / t13 | 5.26 / 5.43 / 5.92 / 5.02 | 3.20 / 3.33 / 3.24 / 3.33 | 5.10 / 4.44 / 4.44 / 4.09 | 5.85 / 6.31 / 6.21 / 3.24 |
| Pelvis drop p95 (cm), n13 / t13 | 2.25 / 2.25 | 1.75 / 1.75 | 3.0 / 2.0 | 2.75 / 2.75 |
| Hip height, median % of leg length, n13 / t13 | 105.5 / 105.5 | 105.0 / 105.0 | 106.0 / 105.5 | 105.5 / 105.5 |
| Feet: contact windows over 5 cm after IK, n13 / t13 | 0 of 1918 / 0 of 2204 | 0 of 1376 / 0 of 1431 | 0 of 836 / 0 of 864 | 0 of 590 / 0 of 592 |
| Capsule overlaps (simulation / drawn), n13; t13 | 0 / 0; 13 frames / 0 | 0 / 0; 0 / 0 | 0 / 0; 0 / 0 | 0 / 0; 0 / 0 |
| Route, n13 / t13 | exit 10 (pre-IK) / exit 10 (overlap) | exit 0 / exit 0 | exit 10 (pre-IK) / exit 0 | exit 10 (route stall) / exit 0 |

**Crowd scripts** is the sum of the loop, the figure draws, the near foot IK and the IK pass. **Visible counts:** settled means at least 99.1% of the cap on both boxes, minimums at least 98.3%. **Roads and solids:** 0 of 31.2 million checks (5090) and 0 of 7.5 million (3080 Ti). **Soak** (`followup1/soak.txt`): 0 of 8.2 million in a road, a solid or off the strip. Simulated walkers brushed only on MEDIUM, 5 times (closest 0.48 m), with 0 overlaps.

### New measures

- **Capsule audits.**
  - Simulated walkers are checked after every tick; drawn bodies (near rigs and figures) every frame.
  - Each walker is checked against every other walker in reach, the player and the solids.
  - An overlap fails the route. A brush is a pair under 0.5 m apart.
- **Pre-IK slide.**
  - What it is: how far a near walker's planted foot moves over a contact window on the animated pose, before foot IK.
  - The route fails at p95 ≥ 5 cm.
  - Each window is tagged (`walking`, `started`, `stopping`, `pushed`, `standTurn`, `blend` and others) so the tail can be traced.
- **Pelvis.**
  - The hips' drop below their walking height is limited to 5 cm at p95.
  - The hips' height is also logged as a share of the leg length.

### Sheets (`followup1/`)

All sheets were read.

- `sbs/sbs-<tier>.jpg`: browser | Unity at the same anchors and noon, from n13.
- `sequences/<tier>-<downtown|plaza>-near-walker.jpg`: 45 consecutive frames at 30 fps from a fixed side camera. They read as natural walking: heel strike, a planted stance, toe-off, arm swing, and neighbours clear of each other.
- `sequences/<tier>-<downtown|plaza>-coat-walker.jpg`: cast 7's trenchcoat over 45 frames. The hem follows the thighs, and the back panel follows a trailing calf with no calf through it.

### Editor (`followup1/editor/`)

- PlayMode: 64 of 64 at `358dc34` (job `umxjgmprh29d3`).
- EditMode: 49 of 49 (job `umxjgomva2ddd`).
- Also passing: GameSystems `com.gamesystems.crowd` 31 of 31 at `6e679fa`; `OpenCity.Crowd.Tests` 13 of 13; CityData 8 of 8; Smoke 8 of 8.

### Left after follow-up 1

- **Items 2 and 9 on the 3080 Ti box.** A quiet bench (owner off the box, GPU at P0/P2 for the run), then a development-player profile of the Animator and skinning sync. Near foot IK is 1.95 ms of the 3.4 ms crowd scripts on HIGH there.
- **Pre-IK slide on HIGH (both boxes) and MINIMAL (5090).** Plain walking windows are 3.0–4.0 cm at p95. The tail is in starts, stops, pushes and stand turns.
- **MINIMAL route on the 5090.** A walker near (-296, 261) on the downtown approach holds the player about 4 s, past the 15 s limit. The same happens with the steer off.
- **Simulation overlap on the 3080 Ti HIGH run.** A wanderer and a crosser were 0.43 m apart for 0.4 s at a crossing mouth (GameSystems `Bodies`). The drawn bodies stayed apart.

## Follow-up 2 (2026-12-12)

The record is in [`docs/SLICE_PLAN.md`](../../SLICE_PLAN.md) §6.6, "U7b follow-up 2". The files are in `followup2/`.

- **Player.** Build 18: an IL2CPP release player from the tree of `29f0c11` (unity-run job `umxjn4bxh54f6`, zip `win64-2cad8c1179.zip`).
  - GameSystems `com.gamesystems.crowd` 0.3.11 (tag `com.gamesystems.crowd/v0.3.11`), kits pinned at `5d455cf`.
  - The development player for the marker profile is build 15 (`win64dev-c424ab9d8c.zip`, `Ci.BuildWindows --dev`).
- **Command.** As in follow-up 1, with `--offscreen`. The anchor A/B adds `--crowd-anchor-blend=0`. The route now fails (exit 11) when the whole run's frame p95 is over `--frame-p95-budget` (16.6 ms by default).
- **Quiet bench on the 3080 Ti.** Each local run waited for no editor slot held, the GPU idle at P8 or P5, no other player, Chrome, Blender or Unity process and CPU under 35%, for at most 40 min.

### Runs (`followup2/runs/`)

| Run | Machine | Build | What it is |
|---|---|---|---|
| `q13-<tier>` | 3080 Ti, local, quiet | 13 (follow-up 1) | The quiet baseline before this follow-up, with `gpu-q13-<tier>.csv` |
| `m14-<tier>` | 5090 | 14 | Frame gate, yield (0.3.11), IK cap; before the upright lift applied (stance knee median 39.5°) |
| `m16-high`, `m16-minimal` | 5090 | 16 | `--crowd-upright=0.995` |
| `m16off-high` | 5090 | 16 | The same with `--crowd-anchor-blend=0` |
| `d15-high` | 5090 | 15, development | `markerCostMs`: the Animator, Director, IK and skinning markers, crowd on minus off |
| `n18-<tier>` | 5090 | 18 | The sheets and sequences are from these runs |
| `n18b-high`, `-low`, `-minimal` | 5090 | 18 | Repeat |
| `n18off-high`, `-low` | 5090 | 18 | `--crowd-anchor-blend=0` |
| `t18-<tier>` | 3080 Ti, local, quiet | 18 | With `gpu-t18-<tier>.csv`. MINIMAL ran later (`t18m`) after its first 40 min wait ran out |
| `d15t-high` | 3080 Ti, local, quiet | 15, development | `markerCostMs` on the 3080 Ti |

### Results, build 18

| | HIGH | MEDIUM | LOW | MINIMAL |
|---|---|---|---|---|
| Frame p95, whole run (ms), 3080 Ti: `t13` loaded / `q13` quiet / `t18` quiet | 27.66 / 13.40 / 16.54 | 49.40 / 12.15 / 13.86 | 42.50 / 11.08 / 9.33 | 35.22 / 6.50 / 6.62 |
| Frame p95, whole run (ms), 5090 `n18` | 5.72 | 4.92 | 3.50 | 2.19 |
| Crowd cost downtown / plaza (ms), 3080 Ti `t18` | 2.26 / 2.73 | 1.52 / 0.56 | 0.05 / 0.87 | -0.01 / 0.63 |
| Crowd scripts as shipped (ms), 3080 Ti `t18` / 5090 `n18` | 2.05 / 0.90 | 1.38 / 0.59 | 0.79 / 0.32 | 0.52 / 0.18 |
| Foot IK / smoke drift measure (ms), 3080 Ti `t18` | 0.17 / 1.82 | 0.11 / 1.21 | 0.07 / 0.88 | 0.04 / 0.61 |
| Pre-IK slide p95 (cm), `n18` / `n18b` / `n18off` / `t18` | 4.13 / 4.43 / 5.17 / 4.02 | 2.31 / – / – / 2.91 | 6.05 / 4.62 / 4.49 / 6.26 | 4.26 / 4.23 / – / 1.85 |
| Stance knee median (°), `m14` → `n18` | 39.5 → 27.0 | | | 39.5 → 27.0 |
| Hip height, median % of leg length, `q13` → `n18` | 106.0 → 109.5 | 105.5 → 108.5 | 106.0 → 109.5 | 106.5 → 108.5 |
| Capsule overlaps (simulation / drawn), every run | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| Feet: contact windows over 5 cm after IK, `n18` / `t18` | 0 of 1843 / 0 of 2017 | 0 of 1379 / 0 of 1373 | 0 of 903 / 0 of 850 | 0 of 563 / 0 of 627 |
| Route, `n18` / `t18` | exit 0 / exit 0 | exit 0 / exit 0 | exit 10 (pre-IK) / exit 10 | exit 0 / exit 0 |

**Crowd scripts as shipped** is the loop, the figure draws, the near foot IK, the IK pass and the drawn spacing, without the smoke's drift measure. **Soak** (`followup2/soak.txt`): 0 in a road, a solid or off the strip, 0 walker overlaps and 0 brushes on every tier; HIGH crowd CPU mean 1.16 ms.

### Sheets (`followup2/`)

All sheets were read.

- `sbs/sbs-<tier>.jpg`: browser | Unity at the same anchors and noon, from n18.
- `sequences/<tier>-<downtown|plaza>-near-walker.jpg`: 45 consecutive frames at 30 fps from a fixed side camera. The walk reads upright on every tier: a straight stance leg at mid-stance, heel strike and toe-off, and a modest stride on HIGH downtown. MINIMAL's plaza walker no longer walks with bent knees.
- `sequences/<tier>-<downtown|plaza>-coat-walker.jpg`: cast 7's trenchcoat over 45 frames.

### Editor (`followup2/editor/`)

- EditMode: 53 of 53 (job `umxjkdnh08194`). PlayMode: 64 of 64 at `a40db7a` (job `umxjl7okd666c`).
- Also passing: GameSystems `com.gamesystems.crowd` 32 of 32 at `5d455cf`; `OpenCity.Crowd.Tests` 13 of 13 (Release).

### Left after follow-up 2

- **LOW pre-IK slide** is 4.5–6.3 cm at p95 run to run, so LOW's route exits 10 in two of three build-18 runs. The tail is in starts, stops, standing turns and pushes.
- **The near rigs' Animator** is the next cost on the 3080 Ti: 1.82 ms of main-thread markers and 0.72 ms of skinning on HIGH (`d15t-high`).
- **HIGH on the 3080 Ti** passes the whole-run gate by 0.06 ms; the plaza anchor's frame p95 is 26 ms.

## Follow-up 3 (2026-12-12)

The record is in [`docs/SLICE_PLAN.md`](../../SLICE_PLAN.md) §6.6, "U7b follow-up 3". The files are in `followup3/`.

- **Players.** IL2CPP release players, built by unity-run:
  - Build 1: `win64-d44220c496.zip`, the tree of `3eb7f65`.
  - Build 3: `win64-692ff3a12f.zip`, the tree of `692ff3a`.
  - Build 4: `win64-ece8b194c5.zip`, the tree of `ece8b19` (job `umxk7jxr01d39`).
- **GameSystems.** `com.gamesystems.crowd` 0.3.13 (tag `com.gamesystems.crowd/v0.3.13`, `c456763`). Kits are pinned at `a2d879e` (branch `lane/u7b-crowd-f3-kit`): crowd 0.3.13 with vehicles kept at 0.2.0. 0.3.12 is also tagged (`aa19f73`).
- **Command.** As in follow-up 2 (2560x1440, d3d12, `--offscreen`). The LOW runs add `--crowd-trace-windows=0.05`. The route is gated on the whole run and on every view of 20 frames or more: p95 at most 16.6 ms, or exit 11.
- **3080 Ti runs.** Each local run (`--local --exclusive`) first waited for the quiet check: GPU under 10% at P8 or P5, no Unity, OpenCity, Chrome or Blender process, CPU under 35%. Each run's check is in `cond-<run>.txt`.
  - **The box was not quiet.** MTGA (Magic: The Gathering Arena) and a bot launcher for it had been running since 10:19 local time, before every build-4 run. Brave, Opera, Discord and Steam were also running. The quiet check does not look for these.
  - Before each run, the GPU showed 11–24% use at P8. The other lane's local player (u5f) ran right after `t4-high`.
  - The 3080 Ti numbers below therefore have an unknown amount of contention in them.
  - `gpu-t4-high.csv` and `gpu-t4b-high.csv` are the nvidia-smi samples (every 2 s). The sampler wrote empty files for the later runs, so they are not kept.

### Runs (`followup3/runs/`)

| Run | Machine | Build | What it is |
|---|---|---|---|
| `f3a-<tier>` | 5090 | 1 | HIGH, LOW (traces), MINIMAL |
| `f3aoff-low` | 5090 | 1 | The LOW fixes off (`--crowd-anchor-now=off --crowd-pull-pins=off --crowd-snap-pose=off`) |
| `f3acc-high`, `f3an40-high` | 5090 | 1 | Levers: `--crowd-cull-complete=on`, `--crowd-near=40` |
| `f3b-low`, `f3b2-low`, `f3b3-low` | 5090 | 3 | LOW three times, with the event films |
| `f3bnf-low` | 5090 | 3 | LOW without the event films (`--crowd-film-events=off`), comparable to `f3a-low` |
| `f3b-minimal` | 5090 | 3 | MINIMAL with the push carry |
| `f3c-<tier>` | 5090 | 4 | All four tiers on the final build. The sheets are from these runs |
| `t4-<tier>`, `t4b-high` | 3080 Ti, local | 4 | All four tiers, and HIGH again |
| `t4nm-high` | 3080 Ti, local | 4 | HIGH with the smoke's drift measure off (`--crowd-measure=off`) |

### Results

| | HIGH | MEDIUM | LOW | MINIMAL |
|---|---|---|---|---|
| Pre-IK slide p95 (cm), follow-up 2 (5090 `n18` / `n18b`, 3080 Ti `t18`) | 4.13 / 4.43 / 4.02 | 2.31 / – / 2.91 | 6.05 / 4.62 / 6.26 | 4.26 / 4.23 / 1.85 |
| Pre-IK slide p95 (cm), 5090, build 3 | | | 1.79 / 1.50 / 2.52 (`f3b`, `f3b2`, `f3b3`), 2.55 without films | 1.22 |
| Pre-IK slide p95 (cm), 5090, build 4 `f3c` | 2.46 | 0.98 | 1.50 | 1.15 |
| Pre-IK slide p95 (cm), 3080 Ti, build 4 `t4` / `t4b` | 2.60 / 1.88 | 1.11 | 1.37 | 1.51 |
| Frame gate, 5090 build 4: route p95 (ms), every view | 6.56, all pass | 6.52, all pass | 4.83, all pass | 2.74, all pass |
| Highest view p95 (ms), 5090 build 4 | plaza-look 9.38 | plaza-stop 10.15 | end 8.46 | plaza-look 3.52 |
| Frame gate, 3080 Ti build 4: route p95 (ms) | 38.26 (`t4`), 17.02 (`t4b`), 21.92 (`t4nm`) | 16.53 | 22.16 | 11.35 |
| 3080 Ti HIGH anchors, downtown / plaza (ms): `t18` → `t4` / `t4b` | 19.59 / 26.05 → 17.46 / 15.77, 15.46 / 16.05 | | | |

Per-view frame p95 on the 3080 Ti, build 4 (ms; **bold** is over 16.6):

| View | HIGH `t4` | HIGH `t4b` | HIGH `t4nm` (no drift measure) | MEDIUM `t4` | LOW `t4` | MINIMAL `t4` |
|---|---|---|---|---|---|---|
| downtown | **17.46** | 15.46 | **16.63** | 14.37 | **19.76** | 7.63 |
| downtown-look | 15.12 | 15.40 | 15.63 | 12.58 | 11.66 | 10.07 |
| downtown-walk | 16.41 | 15.05 | 15.77 | 13.74 | **25.69** | 10.34 |
| downtown-crossing | 16.30 | 15.39 | 15.21 | 13.93 | **23.21** | 7.38 |
| downtown-stop | **22.60** | 15.80 | 16.28 | 13.98 | **17.97** | 7.26 |
| downtown-events | **42.15** | 15.91 | 16.38 | 15.30 | **27.70** | 11.22 |
| plaza | 15.77 | 16.05 | **23.85** | **18.79** | 9.46 | **19.06** |
| plaza-look | **28.30** | **27.86** | **19.63** | **21.39** | 14.42 | 14.06 |
| plaza-walk | **29.91** | **22.09** | **19.96** | **21.53** | 14.92 | 10.29 |
| plaza-stop | **37.96** | **25.16** | 14.41 | **23.25** | 15.19 | 9.33 |
| plaza-events | **46.22** | **21.65** | **25.09** | **20.52** | 14.77 | 14.51 |
| end | **18.94** | **16.74** | 15.82 | **18.25** | 14.38 | 13.93 |

- **HIGH plaza views.** With the drift measure on, the plaza walk views' main-thread work is 17–26 ms p95 (`t4b`). With it off (`t4nm`) it is 7.4–9.5 ms. The smoke's measure is the largest main-thread cost there; a shipped build does not run it.
- **The frame–work gap.** Even with the measure off, frame p95 stays at 20–25 ms in three plaza views. Up to half of their frame timings are invalid (the present wait is as long as the frame), and frame p50 is about twice the main-thread work. The rest of the frame is not in the main thread's work.
- **LOW.** LOW's downtown views are over 16.6 ms while main-thread work is 5–7 ms. In follow-up 2's quiet `t18`, LOW's downtown anchor was 9.64 ms.

**HIGH levers on the 5090** (crowd cost, on minus off, downtown / plaza):

| Run | Frame (ms) | Main thread (ms) |
|---|---|---|
| `f3a-high` | 2.34 / 2.61 | 2.55 / 2.37 |
| `f3acc-high` (cull completely) | 2.27 / 2.50 | 2.39 / 1.85 |
| `f3an40-high` (40 near) | 1.97 / 2.47 | 1.99 / 1.94 |
| `f3c-high` (both, the new default) | 1.92 / 2.44 | 2.01 / 1.99 |

### Sheets

All sheets were read.

- **`sbs/sbs-<tier>.jpg`.** Browser | Unity at the same anchors, from `f3c-<tier>`.
- **`sequences/low-downtown-starting.jpg`, `low-downtown-turning.jpg`.** From `f3c-low` (build 4), 60 frames at 30 fps. The camera stays in one place and turns with the walker.
  - The starting walker goes from standing to a walk with its feet planted, then crosses behind a pole at the end.
  - `f3c-low` found no walker about to stop within 8 s.
- **`sequences/low-b3-downtown-{starting,stopping,turning}.jpg`.** From `f3b-low` (build 3), with the fixed camera.
  - The start reads from a stand to the walk.
  - The stopping walker walks out of the frame before it stops (hence the panning camera in build 4).
  - The turn is filmed from behind and to the side.
- **The plaza.** The plaza's event watch found no candidate within 9 m in 8 s, in any run.

### Editor (`followup3/editor/`)

- EditMode: 66 of 66 at `ece8b19` (job `umxkbcjs80c62`).
- PlayMode: 64 of 64 at `ece8b19` (job `umxkc8bssd090`).
- GameSystems `com.gamesystems.crowd` 0.3.13: 33 of 34. The one failure is `BodiesKeepWalkersApart`'s "mean crowd tick < 3 ms" timing assertion, at 3.0–3.2 ms on the loaded box.

## How to rerun

- Goldens: `dotnet test unity/dotnet/GameSystems.Crowd.Tests -c Release` in GameSystems (21 tests at `5cfde58`; 31 at `6e679fa`).
- Soak: `dotnet test tools/dotnet/OpenCity.Crowd.Tests -c Release` here.
- Editor suites: `node tools/unity-run.mjs --lane=u7b -- -runTests -testPlatform PlayMode`, then `EditMode`. The
  records are in `editor/`: PlayMode passes 56 of 56 (`editor/playmode.txt`). EditMode passes 44 of 44 (`editor/editmode.txt`).
- Player: `node tools/unity-run.mjs --lane=u7b -- -executeMethod OpenCity.EditorTools.Ci.BuildWindows`, then one smoke a run
  through OpenCity's `scripts/gpu-run.mjs` as above. A/B: append `--crowd-merge=off` or `--crowd-near-cull=off` after
  `--shot <tier>`. Follow-up 1 adds `--offscreen`, and `--crowd-steer=0` for the steer A/B.
- Sheets: `tools/character/side-by-side.py <browser dir> <unity run dir> <tier> <out.jpg> --width 560 --names ...` and
  `tools/character/sequence-sheet.py <unity run dir> <tier> <name> <out.jpg> --cols 10 --scale 0.4`.
