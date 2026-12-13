# Traffic look: whole car meshes, lamp colours, the wait at the red (2026-12-13)

The record is [SLICE_PLAN 6.12](../../SLICE_PLAN.md). Player under test: IL2CPP from `180c1ae`; later commits only touch docs.
The base of every comparison is main's player, `12abf2f`. Cars are built from GameSystems `763c4ec` (branch `lane/traffic-look`) with gamesystems-lod-kit 0.6.1.
Every player run: RTX 3080 Ti, 2560x1440, headless through OpenCity `scripts/gpu-run.mjs --local`, one at a time. Other lanes and the owner's programs shared the PC.

## Pictures

| File | Shows |
|---|---|
| `cars-near-{high,medium,low,minimal}.jpg` | The near mesh of the three cars, old over new, from the front, both sides, the rear, two corners and above |
| `cars-far-{high,medium,low,minimal}.jpg` | The same for the far mesh, at the same close range. In the game it is only used beyond 32 m |
| `lamps-day-night.jpg` | Every signal lamp and brake lamp on four tiers, day and night |
| `signals-before-after.jpg` | The same junction signals in main's player and in this one, cut from the `traffic-city` shots |
| `city-high-before-after.jpg` | Two `traffic-city` HIGH shots, main's player on the left |

In the `cars-*` sheets both rows come from the new player: "before" loads main's car files with `--cars-dir`, so the mesh is the only difference.
The lamps before are in the other two sheets.

## Where the panels were lost

| Step | Finding |
|---|---|
| GameSystems source, `export/vehicles/<model>.glb` (LOD0) | Whole on all three cars, but for one point of the Mote's rear bumper (below) |
| OpenCity's `*_lod2.glb`, the old exporter's input | Broken. Old copies from an earlier decimation: the Halden's rear door skins and part of its tailgate were already gone, the Mote's rims too |
| `tools/traffic/export_cars.py` (Blender) | Broke more: it drew double-sided panels from one side only, turned the Vireo's tail lamps into trim, and its Decimate pass tore the far meshes along their split vertices |
| `occar.py`, the OCCAR1 files, `TrafficMeshes` | Lost nothing. What Unity draws is the file's triangles |

So the traffic cars are now built from the full model by `tools/traffic/export-cars.mjs`, with the new `shell` levels of gamesystems-lod-kit: what can be seen from outside, as one closed mesh per level. `export_cars.py` and `occar.py` are gone. `cars.lock.json` holds the GameSystems commit and the hash of every input and output.

The notch in the Mote's rear bumper is in the source model: one point of the lower edge stands 4.4 cm too high. A `move` rule in `car-parts.json` puts it right for the traffic cars. The player's Mote still has it.

## How much was lost

The check draws the traffic mesh and the full model in nine views (front, rear, both sides, above, four corners) with back faces culled, and counts what the full model covers and the traffic mesh does not.
"Lost" is the worst view's share, "piece" the largest connected hole, "through" what can be looked through from one side to the other.

| Mesh | Old triangles | Old lost % | Old piece cm² | New triangles / vertices | New lost % | New piece cm² | New through cm² |
|---|---|---|---|---|---|---|---|
| Halden near | 7,685 | 17.54 | 6,264 | 11,975 / 14,329 | 0.21 | 36 | 0 |
| Mote near | 7,701 | 2.47 | 196 | 11,999 / 13,130 | 0.30 | 16 | 4 |
| Vireo near | 7,355 | 1.15 | 48 | 11,999 / 11,859 | 0.28 | 32 | 0 |
| Halden far | 1,004 | 34.34 | 6,796 | 2,000 / 2,129 | 0.03 | 12 | 0 |
| Mote far | 948 | 10.19 | 1,620 | 2,000 / 2,136 | 0.08 | 12 | 8 |
| Vireo far | 1,004 | 21.15 | 2,520 | 2,000 / 2,429 | 0.35 | 36 | 8 |

A finer pass (4 mm pixels) finds what can be looked through: old near 4,063 / 1,131 / 1,178 cm² (Halden / Mote / Vireo) and old far 5,973 / 2,890 / 5,722; new near at most 10 / 30 / 32 and new far at most 6 / 60 / 122, all of it beside the wheels.

**The automated check.** The exporter refuses to write a mesh over its limits. `NoCarLostAPanel` (dotnet) and `TrafficCarTests` (EditMode) repeat the check on the checked-in files against `tools/traffic/reference/*.coverage.bin`, so a broken file fails without GameSystems at hand. `TheCoverageCheckSeesALostPanel` takes a panel away, turns it inside out, cuts a hole, gives it the wrong part and opens a slit, and the check must fail each time. `traffic-cars.test.mjs` compares the files with the lock.

## Lamp colours

`traffic-look` reads the median pixel of each lamp. The rules: red within hue 345-15 degrees, amber 28-50, green 110-165, left arrow 60-90, brake 345-18, with a least saturation and brightness for each; by day a lit lamp must be at least twice as bright as the same lamp unlit. The route exits 7 when one fails. All 8 runs passed.

At the same pixels of the `traffic-city` shots, by day:

| Lamp | main `12abf2f` | new |
|---|---|---|
| Red signal, HIGH / MEDIUM / LOW / MINIMAL | `#ffc7a6` / `#ffc7a6` / `#ffc4a3` / `#ffc7a3` | `#f34c3c` / `#f34c3d` / `#f34c3e` / `#f3503d` |
| Green signal, MEDIUM / LOW | `#e9fbed` / `#e8faec` | `#4ec472` / `#4ec472` |
| Brake lamp, HIGH | `#ffaf80` | `#f1322d` |

The new player at close range (lit / unlit by day):

| Lamp | HIGH day | MEDIUM day | LOW day | MINIMAL day | Night, HIGH / MEDIUM / LOW / MINIMAL |
|---|---|---|---|---|---|
| Red, sunlit, 4 m | `#f44035` / `#200f1d` | `#f44036` / `#200f1d` | `#f44135` / `#200f1c` | `#f44538` / `#221421` | `#e81e15` on all |
| Amber, sunlit, 4 m | `#eba241` / `#211921` | `#eba242` / `#211921` | `#eaa241` / `#211921` | `#eaa345` / `#241d25` | `#e18e18` / `#e18d18` / `#e08d17` / `#e08c17` |
| Green, sunlit, 4 m | `#4ec677` / `#0e2328` | `#4ec678` / `#0e2328` | `#4fc478` / `#0e2327` | `#53c779` / `#14272b` | `#1bb656` / `#1bb656` / `#1db558` / `#1db558` |
| Left arrow, sunlit, 4 m | `#c1d763` / `#20302e` | `#c1d763` / `#20302e` | `#c1d663` / `#20302e` | `#c1d662` / `#25322d` | `#afcb35` / `#afcb35` / `#b0c935` / `#b0c935` |
| Red, sunlit, 25 m | `#f34f45` / `#2d2431` | `#f35046` / `#2e2532` | `#f45045` / `#2d2531` | `#f45345` / `#302830` | `#e71e16` / `#e71e16` / `#e81f16` / `#e81e15` |
| Green, sunlit, 25 m | `#57c77b` / `#1a2f32` | `#58c77b` / `#1c3134` | `#59c77c` / `#1b3135` | `#5bc77b` / `#203232` | `#19b556` / `#1ab556` / `#1cb556` / `#1bb556` |
| Mote brake, near | `#f23a39` / `#611322` | `#f23937` / `#611321` | `#f33b3b` / `#631324` | `#f33934` / `#5d121d` | `#e4111a` / `#e4111a` / `#e4121a` / `#e41119` |
| Mote brake, far mesh | `#f23d37` / `#5d1820` | `#f23d37` / `#5d1820` | `#f34a41` / `#61262b` | `#f13731` / `#57101a` | `#e41019` / `#e4111a` / `#e4111a` / `#e41119` |
| Vireo brake, near | `#f23a34` / `#44141c` | `#f13a34` / `#46141c` | `#f13c35` / `#47171d` | `#f13b32` / `#451519` | `#e41019` / `#e41119` / `#e41119` / `#e41119` |
| Halden brake, near | `#f23a34` / `#53131d` | `#f23a35` / `#53131e` | `#f13a35` / `#54131d` | `#f13a33` / `#53141e` | `#e41119` on all |

Tail lamps at night: `#990e0d` to `#9b0f0e` on every car, mesh and tier. Signals in the shade are within 20 units of the sunlit ones. All values are in `results/look-*.json`.

**Cause.** The signals emitted four times their colour and the brake lamps three times. ACES turns a colour that bright into cream, as it did with the left arrow (`12abf2f`). Each lamp now has its own fixed emission that lands on its colour after tone mapping. One more thing washed out a brake lamp: on LOW by day the far Mote's lamp measured `#f1735d` and failed the check (`jmxm1i8rn5346`, exit 7). The paint was 0.4 metallic, so its flat tail panel mirrored the sun and LOW's wide bloom spread that over the lamp beside it. The paint is now a clear coat (metallic 0.1); the check was not changed.

## Cost

Paired inside one run: the cars switch between the old and the new meshes in the order A B B A, 16 pairs, at the junction camera. Differences are the median of the pairs (quartiles in `results/cost-*.json`).

| Tier | Cars (near) | Car triangles old -> new | GPU ms old -> new | GPU difference | Main thread difference | Render thread difference | Draws old -> new |
|---|---|---|---|---|---|---|---|
| HIGH | 26 (7) | 71,923 -> 121,945 | 2.552 -> 2.582 | +0.028 | -0.09 | -0.04 | 1,229 -> 1,212 |
| MEDIUM | 18 (6) | 57,306 -> 95,946 | 1.766 -> 1.778 | +0.010 | +0.01 | +0.03 | 1,174 -> 1,172 |
| LOW | 10 (5) | 42,705 -> 69,971 | 1.442 -> 1.427 | -0.007 | -0.07 | -0.02 | 796 -> 792 |
| MINIMAL | 6 (4) | 32,450 -> 51,972 | 0.860 -> 0.870 | +0.009 | -0.07 | -0.05 | 442 -> 434 |
| HIGH, four times the cars | 104 (27) | 280,521 -> 477,757 | 2.635 -> 2.724 | +0.093 | -0.07 | +0.03 | 1,234 -> 1,231 |
| MEDIUM, four times | 72 (23) | 222,543 -> 373,809 | 1.812 -> 1.863 | +0.057 | +0.02 | +0.03 | 1,185 -> 1,183 |
| LOW, four times | 40 (18) | 158,086 -> 259,838 | 1.433 -> 1.487 | +0.047 | +0.09 | -0.01 | 795 -> 795 |
| MINIMAL, four times | 24 (17) | 135,677 -> 217,863 | 0.836 -> 0.864 | +0.033 | +0.01 | -0.00 | 437 -> 432 |

The quartiles of every main and render thread difference include zero. A car is one draw call with one material, before and after; SetPass calls are equal in every pair, and the draw counts differ only by what else is in view. The six mesh files are 1,369 KB, before 951 KB.

`traffic-city`, whole player against whole player, in the order base, new, new, base (LOW six runs of each, because one of the first four was noisy):

| Tier, median (range) | Runs | Frame p50 ms | Frame p95 ms | Main p50 ms | GPU p50 ms | GPU p95 ms | Draws |
|---|---|---|---|---|---|---|---|
| HIGH, main | 2 | 5.08 (5.07-5.09) | 7.61 (7.38-7.83) | 3.47 (3.47-3.47) | 2.50 (2.49-2.50) | 2.56 (2.56-2.57) | 1,249 |
| HIGH, new | 2 | 4.85 (4.83-4.86) | 6.72 (6.70-6.75) | 3.16 (3.14-3.17) | 2.56 (2.55-2.57) | 2.63 (2.63-2.63) | 1,225 |
| MEDIUM, main | 2 | 4.81 (4.52-5.11) | 6.55 (6.06-7.04) | 3.46 (3.23-3.69) | 1.77 (1.74-1.81) | 1.86 (1.81-1.92) | 1,138 |
| MEDIUM, new | 2 | 4.69 (4.61-4.77) | 6.62 (6.47-6.76) | 3.31 (3.28-3.34) | 1.77 (1.76-1.79) | 1.84 (1.83-1.85) | 1,143 |
| LOW, main | 6 | 3.96 (3.69-4.04) | 5.78 (5.10-6.45) | 2.96 (2.73-2.99) | 1.38 (1.37-1.47) | 1.61 (1.46-1.66) | 789 |
| LOW, new | 6 | 3.85 (3.63-5.11) | 5.55 (5.17-44.79) | 2.79 (2.63-2.99) | 1.42 (1.33-1.76) | 1.54 (1.44-5.24) | 781 |
| MINIMAL, main | 2 | 2.78 (2.63-2.93) | 4.02 (3.74-4.29) | 2.00 (1.86-2.15) | 0.95 (0.88-1.02) | 1.06 (1.02-1.09) | 436 |
| MINIMAL, new | 2 | 2.74 (2.74-2.74) | 3.92 (3.87-3.97) | 2.00 (1.99-2.02) | 0.97 (0.95-0.99) | 1.06 (1.04-1.08) | 432 |

The traffic CPU mean (ms, main / new): HIGH 0.163 / 0.159, MEDIUM 0.141 / 0.142, LOW 0.106 / 0.107, MINIMAL 0.086 / 0.094.

Two more routes whose first run on the new player looked slow (frame p95 28.20 ms and 13.17 ms), repeated as interleaved pairs with no other job of this lane running. The first runs are in the table:

| Median (range) | Runs | Frame p50 ms | Frame p95 ms | Main p50 ms | GPU p50 ms | GPU p95 ms | Draws |
|---|---|---|---|---|---|---|---|
| car-drive Mote HIGH, main | 6 | 5.76 (4.68-6.34) | 7.17 (6.49-8.26) | 3.21 (2.72-4.06) | 2.62 (2.58-2.66) | 2.69 (2.65-2.72) | 710 |
| car-drive Mote HIGH, new | 7 | 5.97 (4.43-12.31) | 9.93 (5.97-28.20) | 3.84 (2.87-6.52) | 2.65 (2.61-4.10) | 2.72 (2.69-5.07) | 728 |
| traffic-drive MEDIUM, main | 4 | 5.71 (4.52-6.59) | 9.11 (8.85-39.01) | 4.42 (3.27-4.95) | 2.29 (2.25-2.35) | 2.46 (2.35-3.37) | 922 |
| traffic-drive MEDIUM, new | 5 | 5.97 (4.78-7.42) | 9.29 (6.60-13.17) | 3.91 (3.52-5.64) | 2.26 (2.25-2.76) | 2.38 (2.34-2.92) | 900 |

The differences are not significant (exact Mann-Whitney on frame p95: `traffic-city` LOW p = 0.94, `car-drive` p = 0.37, `traffic-drive` p = 0.91). `car-drive` has no traffic: it draws no traffic car and no signal and runs none of this lane's code, so its spread is the PC's. Most of these runs had one or two Unity editors of other lanes beside them. Spikes over 33 ms came on both players: 193 frames in one `traffic-city` LOW run and 56 in one `traffic-drive` MEDIUM run on the new one, 85 in one `traffic-drive` MEDIUM run on main's. Every run is in `results/runs.json` with its job id.

## Waiting at the red

`waitedAtRedS` added 2/120 s per decision of the drive route, whatever time had passed. The route decides once per rendered frame with at least two 120 Hz steps in it, so above 60 frames per second the sum was nearly right and below it time was lost. The run in the report had 12.07 s of 21.99 s. `WaitClock` now adds the real game time between decisions, and only while the car stands at the red. Tests: `TheWaitAtARedIsTimeNotDecisions` and `TheWaitClockAddsSeparateWaitsAndIgnoresTheRest`.

| `traffic-drive` | Waited s | Red s | Decisions | The old sum, s | Entered on red | Impacts | Closest gap m | Job |
|---|---|---|---|---|---|---|---|---|
| HIGH | 19.815 | 19.815 | 1,177 | 19.62 | no | 0 | 1.397 | `jmxm3elqz2750` |
| MEDIUM | 25.516 | 25.516 | 1,400 | 23.33 | no | 0 | 1.397 | `jmxm3gxtcd4a8` |
| LOW | 25.298 | 25.298 | 1,502 | 25.03 | no | 0 | 1.397 | `jmxm3itu608d1` |
| MINIMAL | 12.712 | 12.712 | 753 | 12.55 | no | 0 | 1.397 | `jmxm3kh937155` |

## Tests

| Check | Result |
|---|---|
| EditMode | 101 of 101 (`umxm4338r5644`) |
| PlayMode | 81 of 81 (`umxm4567w5028`) |
| dotnet Traffic / CityData / Smoke / Crowd, Release | 41 of 41 / 8 of 8 / 8 of 8 / 13 of 13 (`umxm4foh4912a`, `umxm4ga2y1f2f`, `umxm4grc172c5`, `umxm4h4chd2c8`) |
| node tools tests | 63 of 63 |
| GameSystems lod-kit tests | 86 of 86 at `763c4ec` |
| IL2CPP `Ci.BuildWindows` | exit 0, `win64-180c1ae380.zip`, 192.4 MB (`umxm2vu10d2e2`) |

## Player runs

| Runs | Exit | Jobs |
|---|---|---|
| `traffic-look` day, HIGH / MEDIUM / LOW / MINIMAL | 0 | `jmxm43m27af24`, `jmxm4g0mz7f46`, `jmxm4j4jk0dbd`, `jmxm4m0pr35b8` |
| `traffic-look` night, HIGH / MEDIUM / LOW / MINIMAL | 0 | `jmxm46z92a02e`, `jmxm4h01l8b78`, `jmxm4lbcl566d`, `jmxm4qwwa32a4` |
| `traffic-look --parts cost`, HIGH / MEDIUM / LOW / MINIMAL | 0 | `jmxm31ldj8442`, `jmxm33i6md576`, `jmxm362on8d1b`, `jmxm37a780e1f` |
| `traffic-look` with main's car files (the "before" rows) | 0 | `jmxm4v1249777`, `jmxm4ybkd8edf`, `jmxm4z1xk6d31`, `jmxm50dl6f30b` |
| `car-drive` Mote HIGH: lap 71.77 s, dent 63.0 cm | 0 | `jmxm3mcx04df6` |
| `car-drive` Halden HIGH: lap 73.89 s, dent 28.1 cm | 0 | `jmxm3vqgxd9c6` |
| `car-drive` Vireo LOW: lap 72.98 s, dent 19.2 cm | 0 | `jmxm40c8054d6` |

## What is still not right

- The far meshes are coarse up close: roof rails and a spoiler edge are jagged, the rim is painted spokes on a flat disc, and the Mote has a pale patch in a front wheel arch. Beyond 32 m they are a few pixels.
- The Mote's windscreen shows a short dark line, the top edge of the inside mirror.
- The notch in the Mote's rear bumper and the body-coloured sheet inside its front wheel arches are still in the GameSystems model, so the player's Mote has both.
- No run on Linux (it needs a linux64 build) and none on an RTX 5090.
