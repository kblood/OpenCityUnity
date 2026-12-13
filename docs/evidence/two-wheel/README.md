# Two-wheelers: the Tallow bicycle and the Basalt 650

`tallow_city` (city bicycle) and `basalt_roadster` (650 twin motorcycle), both original designs made for this repo (CC0, `tools/blender/two-wheel/`). Physics: GameSystems `com.gamesystems.twowheel/v0.1.1` (`c59c8f6`). Record: `docs/SLICE_PLAN.md` 6.11.

- `smoke/`: the player's view in the final smokes (below). `rider/`: the rider's poses from the `bike-rider-poses` route. `assets/`: the models. `audio.md`, `audio.jpg`: the synthesised sounds.

Run a smoke (from a worktree, through the farm client; `--local` is this PC):

```
node <OpenCity>/scripts/gpu-run.mjs --lane=two-wheel --local --artifact=Builds/<zip> -- OpenCity.exe -screen-fullscreen 0 \
  -screen-width 1920 -screen-height 1080 -force-d3d12 -logFile test-results/smoke/<run>/player.log -- \
  --smoke bike-ride --tier=high --bike basalt_roadster --night 1 --timeout 900 --out test-results/smoke/<run>
```

`bike-track` (proving ground, both bikes): flat out, full stop, three held circles, the wall, up and on again. `bike-ride` (city): walk to the parked bike, F, a lap, stop, off and on, over the kerb into a building, up and on again. All input is real devices through `InputSystem.QueueStateEvent`.

## Proving ground (HIGH, build `77533db`, job `jmxm2m196e57d`)

![track](smoke/track.jpg)

| | Tallow | Basalt 650 | limit |
|---|---|---|---|
| Top speed | 26.64 km/h | 174.78 km/h | about 27 / near 175 |
| 0-100 km/h | | 4.39 s | |
| Braking from top speed | 7.4 m/s in 4.0 m | 48.55 m/s in 140.5 m | |
| Steady circles, lean against atan(v²/gR), worst of 3 | 0.48 % | 0.02 % | 5 % |
| Hand off the grip, foot off the pedal or peg, worst frame | 0.01, 1.05 cm | 0.01, 0.68 cm | 2 cm |
| Hip pop | 0.36 cm | 0.62 cm | 5 cm |
| Wall | 6.05 m/s | 31.77 m/s | |
| Past the wall's face | 0.1 cm | 0.8 cm | 2 cm |
| On his feet again after | 6.8 s | 3.7 s | |

## City, 2 bikes x 4 tiers x day and night

![Tallow HIGH](smoke/tallow-high-day.jpg)
![Basalt HIGH](smoke/basalt-high-day.jpg)
![Tallow HIGH night](smoke/tallow-high-night.jpg)
![Basalt HIGH night](smoke/basalt-high-night.jpg)

MEDIUM, LOW and MINIMAL, a day and a night row each; corner and side view, Tallow left, Basalt right:

![tiers](smoke/tiers.jpg)

RTX 3080 Ti, 1920x1080. The Tallow HIGH runs are build `77533db`, the others `5d2baf0`: between the two only the probe's arithmetic, a test and `unity-run` changed. Hands at most 0.01 cm off, no NaN, 0.0 cm past the wall in every run.

| Bike | Tier | Light | Lap | Foot cm | Hip pop cm | Contact cm | Wall m/s | Up after s | Job |
|---|---|---|---|---|---|---|---|---|---|
| Tallow | HIGH | day | 545.8 m, 98.9 s | 0.79 | 1.77 | 0.10 | 5.96 | 3.74 | `jmxm2dc6340fc` |
| Tallow | HIGH | night | 545.8 m, 98.8 s | 0.78 | 1.96 | 0.10 | 5.96 | 3.75 | `jmxm2hqki02a2` |
| Tallow | MEDIUM | day | 545.9 m, 98.8 s | 0.82 | 2.91 | 0.10 | 5.96 | 3.76 | `jmxlx5dgqd0a2` |
| Tallow | MEDIUM | night | 545.2 m, 98.7 s | 0.81 | 2.62 | 0.10 | 5.96 | 3.90 | `jmxlx8s2uc33a` |
| Tallow | LOW | day | 545.8 m, 98.7 s | 0.82 | 2.30 | 0.10 | 5.96 | 3.78 | `jmxm0m5f509e2` |
| Tallow | LOW | night | 545.2 m, 98.9 s | 0.87 | 2.49 | 0.10 | 5.96 | 3.81 | `jmxm0prs5f5e1` |
| Tallow | MINIMAL | day | 545.9 m, 98.8 s | 0.85 | 2.19 | 0.10 | 5.96 | 3.74 | `jmxm1d2z18199` |
| Tallow | MINIMAL | night | 545.8 m, 98.7 s | 0.78 | 3.82 | 0.10 | 5.96 | 3.74 | `jmxm1hgj3791e` |
| Basalt | HIGH | day | 555.9 m, 64.0 s | 0.50 | 1.05 | 0.11 | 13.51 | 3.77 | `jmxlwxw1k3f02` |
| Basalt | HIGH | night | 555.2 m, 63.5 s | 0.53 | 1.13 | 0.15 | 13.51 | 3.75 | `jmxlwvb6z85ad` |
| Basalt | MEDIUM | day | 555.1 m, 63.5 s | 0.51 | 1.43 | 0.13 | 13.52 | 3.75 | `jmxlx0efl80c3` |
| Basalt | MEDIUM | night | 555.9 m, 64.0 s | 0.49 | 0.94 | 0.13 | 13.52 | 3.74 | `jmxlx2v4zadba` |
| Basalt | LOW | day | 557.1 m, 65.0 s | 0.60 | 1.46 | 0.11 | 14.50 | 3.96 | `jmxm0yjbedf9a` |
| Basalt | LOW | night | 555.5 m, 63.9 s | 0.49 | 1.05 | 0.11 | 13.51 | 3.77 | `jmxm1272o6355` |
| Basalt | MINIMAL | day | 555.4 m, 63.7 s | 0.48 | 0.49 | 0.19 | 13.51 | 3.74 | `jmxm156bua1a3` |
| Basalt | MINIMAL | night | 555.6 m, 64.0 s | 0.52 | 1.32 | 0.20 | 13.51 | 3.74 | `jmxm18ixf7495` |

"Hip pop" is the largest frame-to-frame jump of the hips that the motion does not explain (a change of speed beyond 60 m/s²), from the first walk to the bike to the last ride. A jump in the 25 ms before a crash is the wall's own stop and is recorded apart (`impactCm`, 0 to 8 cm). "Contact" is the deepest any of the bike's boxes went into anything.

## Runs that failed on the way, and why

| Job | Failure | Cause |
|---|---|---|
| `jmxlvn3q55183` track HIGH | "could not reach the bike"; 17.5 cm pop | The walk's progress was counted from before the bike was picked up a step aside; fixed. The pop was a 333 ms frame, of which the bike's clock takes 0.25 s: the probe now uses the clock's time |
| `jmxlwksaq3c9c` Basalt HIGH night | "stop: not within 8 s" | The route held S past the standstill (a long frame stepped over it), which walks the bike back; the route now takes a bike going backwards as stopped |
| `jmxm1lq7t2284`, `jmxm1q893aa71` Tallow HIGH | 16.1 and 6.9 cm pop, on foot | The frame after a jump was measured against the jump's own velocity: a 3.8 cm step in 6 ms counted as 16 cm in the 31 ms frame after it. `BikeProbe.Pop` now counts a jump once, at its own size; a test covers it. The limit is unchanged |
| `jmxlxc8yn5d2a`, `jmxlxprk3559e` Tallow LOW | timeout after 900 s | Another lane's cold shader build had 13.5 of 16 cores and the player 0.01; rerun after it, both pass |

Earlier failures of this lane (a crashed bike that stayed upright, the player lifted onto or flung by the fallen bike, a rider jumping 5 cm into a wheelie) are in the commit messages from `8f25c1b` on.
