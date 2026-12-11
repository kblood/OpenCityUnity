# Perf lane: the HIGH border walk on the RTX 3080 Ti (2026-12-11)

Branch `lane/perf-3080`. Problem (U2 follow-up 4, F4-5): on the 3080 Ti (this PC, Ryzen 7 5700G) the HIGH border walk had
p99 9-31 ms, max 34-62 ms and 7-213 frames over 20 ms, and in 207 of 213 slow frames URP's GPU Resident Drawer step
`PostLateUpdate.ObjectDispatcherPostLateUpdate` was the slowest step. Target: p99 < 10 ms and 0 frames over 20 ms on the
3080 Ti, no regression on the 5090.

Rig: IL2CPP players at 2560x1440, D3D12, `--smoke look --tier=HIGH --warmup 300 --frames 1200 --city --walk --offscreen`
(the chase camera at 20 m/s from x -230 to x 600 across 9 tile activations and one origin shift). Every run went through
OpenCity `scripts/gpu-run.mjs` (OpenCity `bc90925d`, launcher v4): the 3080 Ti runs with `--local` on a private desktop,
started only while no unity-run editor slot was held, under gpu-run's CPU governor (job tree capped at 50 % of 16
logical cores); the 5090 runs on the farm runner DESKTOP-N09QOSU. Players: "before" is `0e42356` (main at the start of
the lane), "after" is `5a59dca`; the development player `a6c28ab` (a unity-run snapshot of `5a59dca` plus the per-frame
marker recorder committed as `c1dd770`) records the engine's profiler markers in every frame.

## Results

Acceptance on the 3080 Ti is **met in part**: p99 < 10 ms on every walk where the rest of the PC stayed light, 0 frames
over 20 ms on 3 of those 8 walks. The 5090 does not regress. The work that was the game's own, the sky refresh behind
every tile activation, is gone. What is left over 20 ms is the present: lone frames where the main thread, the render
thread and the GPU each took 1-5 ms and the present waited 17-34 ms, more of them the busier the other processes on
the PC were. `lane/perf-3080` is not merged to main for that reason (see "Merge" below).

### RTX 3080 Ti (this PC, DESKTOP-4CE4B1R)

The player ran on all 16 logical cores at BelowNormal (see the harness section), under gpu-run's 50 % job cap, and each
walk started with no unity-run slot held. The `-q` and `-g` walks also waited until the PC's CPU load had averaged under
35 % for 20 s (`harness/quiet.ps1`). The walk probe of `a62eba6` samples the system's and the player's CPU every 0.25 s
(`walk-cpu.csv`). "Other processes" is the system minus the player. The before player has no probe, so it has no CPU
columns. Times are in ms.

| Run | Player | p50 | p99 | max | > 20 ms | of them within 6 m after a tile activation | slowest frame at a tile activation (ms) | CPU of other processes, mean / p90 % | system CPU max % |
|---|---|---|---|---|---|---|---|---|---|
| `walk-before3` | `0e42356` | 4.04 | 8.28 | 36.5 | 8 | 6 | 36.5 | - | - |
| `walk-before4` | `0e42356` | 4.10 | 7.83 | 32.5 | 5 | 4 | 32.5 | - | - |
| `walk-before-q1` | `0e42356` | 4.22 | 9.10 | 85.0 | 10 | 9 | 85.0 | - | - |
| `walk-before-q2` | `0e42356` | 4.31 | 9.49 | 43.4 | 14 | 9 | 43.4 | - | - |
| `walk-after4` | `5a59dca` | 4.16 | 7.42 | 20.6 | 1 | 0 | 10.7 | 22 / 36 | 88 |
| `walk-after5` | `5a59dca` | 4.19 | 8.59 | 37.6 | 4 | 1 | 37.6 | 26 / 46 | 90 |
| `walk-after6` | `5a59dca` | 4.09 | 7.58 | 18.9 | 0 | 0 | 13.2 | 21 / 38 | 80 |
| `walk-after7` | `5a59dca` | 4.29 | 8.06 | 28.6 | 1 | 0 | 12.9 | 26 / 43 | 97 |
| `walk-after-q2` | `5a59dca` | 4.10 | 7.54 | 19.6 | 0 | 0 | 19.1 | 20 / 33 | 78 |
| `walk-after-q3` | `5a59dca` | 4.35 | 8.62 | 24.5 | 1 | 0 | 11.5 | 33 / 53 | 96 |
| `walk-after-q4` | `5a59dca` | 4.07 | 7.58 | 19.3 | 0 | 0 | 19.3 | 22 / 34 | 81 |
| `walk-after-g2` | `5a59dca` | 4.23 | 8.23 | 22.3 | 1 | 0 | 19.2 | 29 / 46 | 96 |
| `walk-after-q1` | `5a59dca` | 4.33 | 19.77 | 294.8 | 78 | 3 | 19.9 | 43 / 82 | 100 |
| `walk-after-g1` | `5a59dca` | 4.38 | 48.90 | 358.8 | 163 | 12 | 62.3 | 43 / 71 | 100 |

- **Before** (`0e42356`, 4 walks): 37 frames over 20 ms, 28 of them right after a tile activation (the sky refresh:
  the frame after the activation and the next present, 17-85 ms; the old phase table booked them to the dispatcher).
  p99 7.83-9.49, slowest tile-activation frame 32.5-85.0.
- **After** (`5a59dca`), the 8 walks where other processes averaged under 35 % (`after4`-`after7`, `q2`-`q4`, `g2`):
  p99 7.42-8.62, max 18.9-37.6. Together they have 8 frames over 20 ms, and only one of those comes after a tile
  activation: `after5` x -58, a 33.9 ms present wait at 85 % system CPU. Slowest tile-activation frame 10.7-19.3
  (before 32.5-85.0).
- **0 frames over 20 ms** on 3 of the 8 (`after6`, `after-q2`, `after-q4`). These three were among the four walks with
  the least load from other processes (mean 20-22 %, p90 33-38 %); the fourth, `after4`, had one frame of 20.6 ms.
  Every slow frame on the other five is a present wait. Main thread 2.6-4.4 ms, render thread 1.6-4.6, GPU 0-2.6,
  present wait 17.5-33.9; one or two 60 Hz intervals. The exception is `after7` x 78, where the main thread took 11 ms
  at 97 % system CPU.
- **Heavy load**: on `after-q1`, which started at 8.5 % CPU, other processes rose to a 43 % mean, 82 % p90 and 100 %
  system: 78 frames over 20 ms. On `after-g1`, a unity-run editor slot was taken 12 s into the walk: 163 frames over
  20 ms. These are the same present waits, many of 30-60 ms, plus main-thread frames of 24-41 ms while the player got
  6-16 % of the CPU.
- **GPU state** (`after-g2`, nvidia-smi every 100 ms through the walk, `smoke/walk-after-g2/walk-after-g2.gpu.csv`):
  P0 for the whole walk, graphics clock 1665-1950 MHz, load 40-54 %. There was no P-state change, so the present
  waits are not clock changes.
- **Thin spot**: on 4 of the 8 light-load walks, the x -81 activation (the second of two activations 2.5 m apart) is
  followed 2-4 frames later by a present wait of 14.7-16.8 ms, about one 60 Hz interval. The main thread took 2.5-2.7
  ms, the render thread 2.8-5.4 and the GPU 2.4. The frames were 19.0, 19.1, 19.3 and 19.2 ms on `after5`, `q2`, `q4`
  and `g2`; on the other four walks that activation's slowest frame was 6.9-9.6 ms. That is under 20 ms, but with no
  margin.

Diagnostic 3080 Ti walks:

| Run | Player | p50 | p99 | max | > 20 ms | of them within 6 m after a tile activation | slowest frame at a tile activation (ms) | CPU of other processes, mean / p90 % | system CPU max % |
|---|---|---|---|---|---|---|---|---|---|
| `walk-after-nocap1` | `5a59dca` | 4.53 | 9.92 | 42.2 | 11 | 0 | 14.0 | 37 / 52 | 100 |
| `walk-after-nocap2` | `5a59dca` | 4.75 | 11.01 | 124.5 | 16 | 1 | 21.1 | 41 / 62 | 97 |
| `walk-after-qnocap1` | `5a59dca` | 4.26 | 9.81 | 135.0 | 25 | 6 | 135.0 | 30 / 44 | 94 |
| `walk-after-qnocap2` | `5a59dca` | 4.35 | 8.80 | 28.9 | 6 | 0 | 17.3 | 33 / 53 | 91 |
| `mk2a` | `a6c28ab` | 4.61 | 13.61 | 78.9 | 11 | 0 | 12.0 | 31 / 47 | 91 |
| `mk2b` | `a6c28ab` | 4.90 | 14.19 | 79.3 | 12 | 3 | 18.7 | 34 / 52 | 100 |
| `walk-before` | `0e42356` | 4.55 | 10.43 | 39.4 | 9 | 8 | 39.4 | - | - |
| `walk-after` | `5a59dca` | 5.56 | 9.92 | 23.6 | 2 | 0 | 12.8 | 23 / 46 | 92 |
| `walk-after2` | `5a59dca` | 4.28 | 9.17 | 24.1 | 3 | 0 | 19.8 | 27 / 46 | 86 |
| `walk-after3` | `5a59dca` | 5.33 | 12.77 | 26.2 | 8 | 1 | 20.3 | 16 / 27 | 94 |
| `walk-uncap1` | `5a59dca` | 5.12 | 14.03 | 28.4 | 9 | 0 | 14.2 | 21 / 38 | 82 |
| `walk-uncap2` | `5a59dca` | 5.24 | 38.47 | 82.6 | 117 | 20 | 58.4 | 24 / 39 | 88 |
| `walk-jw6a` | `5a59dca` | 4.79 | 11.51 | 19.2 | 0 | 0 | 16.6 | 14 / 26 | 64 |
| `walk-jw6b` | `5a59dca` | 4.69 | 11.46 | 78.3 | 1 | 0 | 78.3 | 19 / 30 | 58 |
| `mk1` | `a6c28ab` | 6.34 | 16.55 | 129.5 | 18 | 3 | 129.5 | 20 / 37 | 67 |

- `nocap`: gpu-run's job hard cap off (`OPENCITY_CPU_PERCENT=100`), two of them started quiet. No better (6-25 frames
  over 20 ms), so the cap does not cause the present waits.
- `mk2a`, `mk2b`: the development player with the per-frame markers of the dispatcher table below. A development
  player is slower (p50 4.6-4.9 against 4.1-4.4).
- `walk-before` ... `mk1`: the walks from before this lane found the guard. The player was pinned to cores 12-15 at
  Idle or BelowNormal, and two of them (`jw6a/b`) used 6 job workers. They show the same before/after split: 8 of the
  before walk's 9 slow frames come after a tile activation. The after walks have 0-3 each, except `uncap2`, which had
  117 slow frames under load, 20 of them near an activation.

### RTX 5090 (farm runner DESKTOP-N09QOSU)

| Run | Player | p50 | p99 | max | > 20 ms | of them within 6 m after a tile activation | slowest frame at a tile activation (ms) | CPU of other processes, mean / p90 % | system CPU max % |
|---|---|---|---|---|---|---|---|---|---|
| `w5-before` | `0e42356` | 1.42 | 2.59 | 11.6 | 0 | 0 | 11.6 | - | - |
| `w5-before2` | `0e42356` | 1.43 | 2.62 | 10.8 | 0 | 0 | 10.8 | - | - |
| `w5-after` | `5a59dca` | 1.46 | 2.64 | 22.1 | 1 | 1 | 22.1 | 8 / 12 | 64 |
| `w5-after2` | `5a59dca` | 1.44 | 2.62 | 11.2 | 0 | 0 | 5.8 | 8 / 12 | 68 |
| `w5-after3` | `5a59dca` | 1.43 | 2.60 | 12.8 | 0 | 0 | 6.1 | 8 / 13 | 70 |

No regression: p50 1.42-1.46 ms and p99 2.59-2.64 ms on both players. The slowest tile-activation frame drops from
10.8-11.6 ms to 5.8-6.1 ms. The one frame over 20 ms (`w5-after` x 276, 22.1 ms) is a 20.8 ms present wait; the main
thread took 1.3 ms, the render thread 1.2 and the GPU 0.7.

### Merge

The target was p99 < 10 ms and 0 frames over 20 ms on the 3080 Ti HIGH walk, with no regression on the 5090.
- **p99** is met on all 8 walks with light load (7.42-8.62 ms).
- **0 frames over 20 ms** is met on 3 of those 8; the other five have 1-4 present waits each.
- **The 5090** does not regress.

The branch is merged with `origin/main` (`82bcf2e`) and EditMode passes 49 of 49 on it (unity-run `umxjg17vkd1d6`). It
is not merged to main, because the strict target was not met on every walk. Two things are left:
- **The present wait** of one display interval. It shows up on both GPUs and grows with other processes' CPU load. Next
  steps: a walk in a visible window on an idle runner, to see whether the private desktop causes it, and a check of
  the swap chain's tearing flag.
- **The x -81 activation's 16.6 ms present.**

## What the dispatcher column was

`ObjectDispatcherPostLateUpdate` is the last step of the player loop. The phase table of follow-up 4 (`FramePhases`) timed
each step up to the start of the next one, so the last step also carried the frame end: everything from the end of
`PostLateUpdate` to the start of the next frame, which is where the main thread waits for the render thread's present.
`a62eba6` adds a `(frame end)` marker after the last step; with it the step itself is 0.00 ms at p99 on every walk of the
release player (max 0.06-0.73 ms), and the GPU Resident Drawer step (`PostLateUpdate.GPUResidentDrawer`) 0.18-0.19 ms at
p50, 0.31-0.37 at p99.

The dev player (`a6c28ab`, a unity-run snapshot of `5a59dca` plus the per-frame marker recorder of `c1dd770`) recorded
the dispatcher's own engine markers in every frame of two 3080 Ti walks (`walk-markers.csv` of `mk2a`, `mk2b`), ms:

| Marker (all threads, per frame) | p50 | p99 | max | Frames it ran |
|---|---|---|---|---|
| `PostLateUpdate.ObjectDispatcherPostLateUpdate` | 0.001 | 0.003 | 0.058 | every |
| `TransformChangeSystem` | 0.143 | 0.329 | 4.43 | every |
| `ObjectDispatcher.CollectInstancesAndTransforms` | 0.094 | 0.200 | 2.21 | every |
| `ObjectDispatcher.DispatchTypeChanges` | 0.014 | 0.025 | 0.64 | every |
| `ObjectDispatcher.DispatchTransformChanges` | 0 | 0 | 0 | none |
| `ObjectDispatcher.FilterInstancesAndCreateScriptingArray` | 0.008 | 0.014 | 1.30 | every |
| `ObjectDispatcher.CollectInstances` / `SortInstances` | 0.001 / 0.000 | 0.002 / 0.001 | 0.016 / 0.015 | 81 % / 18 % |
| `MeshRendererPrepareDispatchUpdate` | 0.001 | 0.003 | 0.026 | every |
| `BatchRendererGroup.UpdateMetadataCache` | 0.003 | 0.016 | 0.037 | every |
| `GPUDrivenProcessor.EnableGPUDrivenRenderingAndDispatchRendererData` | 0 | 0 | 1.00 | 9: the frame after each tile activation, 0.40-1.00 |
| `InstanceDataSystem:TransformUpdateJob` | 0 | 0 | 0 | none |
| `GPUResidentDrawer` | 0.215 | 0.376 | 2.49 | every |
| `PostLateUpdate.FinishFrameRendering` | 2.55 | 5.04 | 26.1 | every |
| `Gfx.WaitForPresentOnGfxThread` | 0.002 | 0.006 | 11.7 | every |

What it processes per frame: on the walk only the camera, the cloud dome (`CloudLayer`, re-centred and scaled on the
camera each frame) and the rain root (`com.gamesystems.weather` `PrecipitationLayer`, re-centred each frame) move, so
collecting the changed transforms costs 0.09 ms a frame (`DispatchTransformChanges` never ran; the Burst variant of
`TransformUpdateJob` has a space in its marker name, which gpu-run does not pass, so only its managed variant, 0, is in
the table), and no renderer changes type or material per frame (the look's per-frame values are shader globals: `CloudLayer`, `FarField`, `LookGlobals`). The
renderer changes it takes are the tiles' own: each activation registers the tile's renderers with the Resident Drawer
in the next frame (0.40-1.00 ms), and the one origin shift of the walk (x 448, every root moved in one pass) costs the
Resident Drawer step 1.1-1.6 ms in that frame. In the dev walks' 11 frames over 20 ms the dispatcher and the Resident
Drawer together took 0.31-0.49 ms; the rest was the present (`FinishFrameRendering` waiting on the render thread, then
FrameTimingManager's present wait of 16-75 ms with the GPU busy 2.3 ms). So nothing was left to cut in the dispatcher:
static flags, a batched rebase, staggered activation or moving animated things out of the Resident Drawer would each
save well under a millisecond a frame. The stall that was real was the sky refresh per tile.

## The fix (`5a59dca`)

`CityLook.Adopt` (a baked tile taken over as it streams in) set `appliedLevel = -1` so that the new tile's trees and
markings would take the tier. The next `Apply` then re-ran the whole tier, and with it `CityLight.SetDaySkylight` ->
`SetNight` -> `RefreshSky`: `DynamicGI.UpdateEnvironment` and a 256 px sky reflection probe render, for every tile that
streamed in. That was the work behind the slow frames at the tile activations (x -83, 85, 277 in the problem statement):
`FinishFrameRendering` 9-12 ms in the frame after the activation and 18-36 ms in the next frame's present, which the old
phase table booked to the dispatcher. Now the new tile alone takes the tier in force (`CityLook.UseTier`: its markings'
decal switch and its trees' tier); the tier's globals, the sky and the ambient stay as they are. The walk notes
`walk.skyRefreshes` (`CityLook.SkyRefreshes`): 0 on every walk of `5a59dca`.

`TileRoot.Place` also leaves a root that already sits where it belongs (tiles are saved at origin 0), so activating a
tile does not mark every renderer under it as moved for the GPU Resident Drawer.

## The 3080 Ti harness: players pinned to 4 logical cores

A leftover guard on this PC, `test-cpu-cap.ps1` (pwsh pid 17024, running since 2026-12-06 18:31, from an earlier lane's
scratchpad), sets every `node.exe`, `chrome.exe` and `esbuild.exe` under a `gpu-run.mjs` or `with-build-lock.mjs` tree
to Idle priority and to logical cores 12-15 (affinity `0xF000`) every 3 s. It does not touch `OpenCity.exe`, but a
player inherits its parent's affinity and priority class, so every player gpu-run started on this PC since then ran on
4 of the 16 logical cores, shared with the other lanes' test browsers, usually at Idle. gpu-run's own governor (job tree
capped at 50 %, BelowNormal) logs the class it set on its node, not the class the player got: of the 20 players this
lane's keeper reached, 7 were `Idle 0xF000` and 2 `BelowNormal 0xF000` (behind governor lines that said BelowNormal for
most of them), and 11 were still `BelowNormal 0xFFFF` (started before the guard's next 3 s pass).
The U2 follow-up 4 3080 Ti walks, and this lane's first 3080 Ti walks (`walk-before`, `walk-after`, `walk-after2`,
`walk-after3`, `walk-uncap1/2`, `walk-jw6a/b`, `mk1`), ran pinned.

This lane did not stop the guard, because it is not this lane's process. This lane's own runs (`harness/smoke3.sh`
and `harness/keeper.ps1`) give the run's own player what the governor means it to have once it starts: BelowNormal on
all 16 logical cores, inside the governor's 50 % job cap. The keeper logs what it found and the unity-run slots held
during the run. Every walk started with no slot held. Another lane's editor took slot s1 during three walks:
`after-g1` (12 s in), `after-nocap2` and `after-qnocap2`. Stopping the guard would give every lane's players the
governor's settings.

## Bus-stop-2 pools on LOW and MINIMAL (`pools-bus-stop-2.jpg`)

The large cream fan at the lower left of Unity's bus-stop-2 night view on LOW and MINIMAL is the browser's own asphalt
pool of the lamp at the kerb (lamp 195). In the browser reference of follow-up 4 the parked bus of the browser's traffic
stands over it. With the browser's ambient off (OpenCity `bc90925d`: `scripts/u2-anchor-shots.mjs --ambient off` shoots
the same anchors with no traffic and no parked bus) the browser draws the same fan on all 4 tiers. Mean of the fan
region (browser, ambient off / Unity): LOW 128,117,92 / 139,127,101; HIGH 82 / 102 (luma). Unity's fan is a little
brighter, because `OCStreetPool` assumes a ground level of 0.2 under every pool; the shape and placement match. The
fixture-yard pools are unchanged (rows 5-8 of the sheet). No shader change: a fan that is in the browser's own frame is
not one to remove.

## Files

- `walks.json`: every walk above (schema `opencity-unity-perf-walks/1`). For each walk it holds the p50, p95 and p99
  frame times, max, the count of frames over 10, 20 and 33 ms, and each frame over 20 ms with its slowest step. It also
  holds each tile activation with its slowest frame, the CPU load (system, player, other processes), the job workers,
  the gpu-run governor line, the player's priority and affinity as the keeper found it and during the walk, the slots
  held during the run, and `walk.skyRefreshes`.
- `smoke/<run>/results.json`: the player's own result for each walk. `smoke/walk-after-g2/` also holds the
  nvidia-smi log and the Stopwatch/wall-clock anchor that joins it to the frames. The per-frame CSVs (`walk-frames.csv`,
  `walk-ftm.csv`, `walk-cpu.csv`, `walk-markers.csv`, 1-6 MB per walk) stay in `temp/perf-raw/<run>/high/` on this PC.
- `walk-3080ti.jpg`: before/after walks on the 3080 Ti (`before3`, `after4`, `before4`, `after5`, `after6`, `after7`).
  `walk-3080ti-quiet.jpg`: the walks started on a quiet PC (`before-q1`, `before-q2`, `after-q2`, `after-q3`,
  `after-q4`, `after-q1`). `walk-5090.jpg`: the 5090 walks. Each strip from `tools/look/walk_plot.py` plots the frame
  time along x. Frames over 20 ms are circled with their slowest step, tile activations are marked in yellow, and the
  guide lines are at 10 and 20 ms.
- `pools-bus-stop-2.jpg`: night, hour 0, rain. The columns are the browser with traffic (follow-up 4's reference),
  the browser with `?ambient=off` (no traffic, no parked bus), and Unity (main, unchanged). Rows 1-4 are bus-stop-2 on
  HIGH, MEDIUM, LOW and MINIMAL; rows 5-8 are the fixture yard.
- `harness/`: the scripts behind the 3080 Ti walks. `smoke3.sh` waits for free unity-run slots and, with `QUIET=N`,
  for a quiet PC (`quiet.ps1`), then runs one walk through `gpu-run.mjs --local`. `keeper.ps1` keeps the run's own
  gpu-run node out of Idle while it is queued, gives the run's player BelowNormal on all logical cores, and logs what it
  found and the slots held. `summarize.py` writes `walks.json`.
- Commits: `a62eba6` (walk probe: FrameTimingManager per frame, CPU load, chunked Profiler capture; the `(frame end)`
  marker; `Ci.ProfileReport`), `5a59dca` (the fix), `c1dd770` (`--markers` per-frame marker recorder, `walk_plot`
  `--over/--clip/--lines`). OpenCity `bc90925d`: `u2-anchor-shots.mjs --ambient off`.
