# Two-wheelers: the Tallow bicycle and the Basalt 650

`tallow_city` (city bicycle) and `basalt_roadster` (650 twin motorcycle), both original designs made for this repo (CC0, `tools/blender/two-wheel/`). Physics: GameSystems `com.gamesystems.twowheel/v0.1.2` (`ee4939f`). Record: `docs/SLICE_PLAN.md` 6.11.

- `smoke/`: the player's view in the final smokes (below). `rider/`: the rider's poses from the `bike-rider-poses` route. `assets/`: the models. `audio.md`, `audio.jpg`: the synthesised sounds.

Run a smoke (from a worktree, through the farm client; `--local` is this PC):

```
node <OpenCity>/scripts/gpu-run.mjs --lane=two-wheel --local --artifact=Builds/<zip> -- OpenCity.exe -screen-fullscreen 0 \
  -screen-width 1920 -screen-height 1080 -force-d3d12 -logFile test-results/smoke/<run>/player.log -- \
  --smoke bike-ride --tier=high --bike basalt_roadster --night 1 --timeout 900 --out test-results/smoke/<run>
```

`bike-track` (proving ground, both bikes): flat out, full stop, three held circles, the wall, up and on again. `bike-ride` (city): walk to the parked bike, F, a lap, stop, off and on, over the kerb into a building, up and on again; `--wall-mps V` meets the building at that speed. All input is real devices through `InputSystem.QueueStateEvent`.

## Proving ground (HIGH, build `a4ed199`, job `jmxmr86q92aa7`)

![track](smoke/track.jpg)

| | Tallow | Basalt 650 | limit |
|---|---|---|---|
| Top speed | 26.64 km/h | 174.78 km/h | about 27 / near 175 |
| 0-100 km/h | | 4.39 s | |
| Braking from top speed | 7.4 m/s in 4.0 m | 48.55 m/s in 140.5 m | |
| Steady circles, lean against atan(v²/gR), worst of 3 | 0.48 % | 0.02 % | 5 % |
| Hand off the grip, foot off the pedal or peg, worst frame | 0.01, 1.05 cm | 0.01, 0.68 cm | 2 cm |
| Hip pop, limb pop, thrown rider's pop | 0.18, 1.91, 0.15 cm | 0.30, 0.79, 0.66 cm | 5 cm each |
| Bars | 12.7 rad/s | 13.2 rad/s | 13.2 / 13.5 |
| Tyre into the road, over it | 0.04, 0.50 cm | 0.38, 0.98 cm | 2 cm |
| Tyre into the wall or road in the ticks the wall stops the bike (recorded apart) | 0 cm | 2.02 cm | |
| Wall | 6.05 m/s | 31.81 m/s | |
| Past the wall's face | 0 cm | 0 cm | 2 cm |
| On his feet again after | 4.1 s | 3.7 s | |

## City, 2 bikes x 4 tiers x day and night

![Tallow HIGH](smoke/tallow-high-day.jpg)
![Basalt HIGH](smoke/basalt-high-day.jpg)
![Tallow HIGH night](smoke/tallow-high-night.jpg)
![Basalt HIGH night](smoke/basalt-high-night.jpg)

MEDIUM, LOW and MINIMAL, a day and a night row each; corner and side view, Tallow left, Basalt right:

![tiers](smoke/tiers.jpg)

All 16 on the final build `a4ed199`, RTX 3080 Ti, 1920x1080. Hands at most 0.01 cm off, no NaN, 0.0 cm past the wall in every run.

| Bike | Tier | Light | Lap | Foot cm | Hip cm | Limbs cm | Thrown cm | Bars rad/s | Contact cm | Wall m/s | Bike up.y | Up after s | Job |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Tallow | HIGH | day | 545.6 m, 98.7 s | 0.83 | 0.35 | 0.92 | 0.92 | 12.7 | 0.17 | 5.96 | 0.26 | 3.73 | `jmxmsexfye4e0` |
| Tallow | HIGH | night | 545.8 m, 98.9 s | 1.03 | 0.38 | 1.58 | 0.90 | 8.5 | 0.17 | 5.96 | 0.26 | 3.91 | `jmxmsi83m93e0` |
| Tallow | MEDIUM | day | 545.5 m, 98.6 s | 0.79 | 0.24 | 1.34 | 0.04 | 12.7 | 0.16 | 5.96 | 0.26 | 3.75 | `jmxmsllq9fdf0` |
| Tallow | MEDIUM | night | 545.6 m, 98.6 s | 0.80 | 0.84 | 1.30 | 0.56 | 12.7 | 0.17 | 5.96 | 0.26 | 3.91 | `jmxmrh8rh6fdd` |
| Tallow | LOW | day | 545.6 m, 98.7 s | 0.86 | 0.68 | 1.05 | 0.78 | 12.7 | 0.16 | 5.96 | 0.26 | 3.74 | `jmxmsowu0eb3e` |
| Tallow | LOW | night | 545.9 m, 98.7 s | 0.75 | 0.90 | 0.96 | 0.49 | 12.7 | 0.17 | 5.96 | 0.26 | 3.91 | `jmxmss7irdecd` |
| Tallow | MINIMAL | day | 545.9 m, 98.7 s | 0.76 | 0.54 | 0.67 | 0.35 | 12.7 | 0.16 | 5.96 | 0.26 | 3.73 | `jmxmsviqkff87` |
| Tallow | MINIMAL | night | 545.6 m, 98.7 s | 0.76 | 0.31 | 0.83 | 0.51 | 12.7 | 0.17 | 5.96 | 0.26 | 3.90 | `jmxmsyspga5c6` |
| Basalt | HIGH | day | 555.0 m, 63.4 s | 0.53 | 0.68 | 1.34 | 0.87 | 12.9 | 0.09 | 13.52 | 0.12 | 3.74 | `jmxmt22am9332` |
| Basalt | HIGH | night | 555.9 m, 63.9 s | 0.51 | 0.68 | 1.99 | 0.63 | 12.0 | 0.11 | 13.52 | 0.12 | 3.74 | `jmxmt4fqe948f` |
| Basalt | MEDIUM | day | 555.2 m, 63.4 s | 0.47 | 0.52 | 1.44 | 0.70 | 12.9 | 0.11 | 13.52 | 0.12 | 3.73 | `jmxmrevvhe7ca` |
| Basalt | MEDIUM | night | 555.4 m, 63.6 s | 0.50 | 0.48 | 1.39 | 0.82 | 12.9 | 0.09 | 13.52 | 0.13 | 3.74 | `jmxmt6vge0714` |
| Basalt | LOW | day | 555.5 m, 63.7 s | 0.51 | 0.61 | 3.18 | 0.55 | 12.9 | 0.09 | 13.52 | 0.14 | 3.74 | `jmxmt9a08f6b8` |
| Basalt | LOW | night | 555.6 m, 63.6 s | 0.52 | 0.49 | 1.95 | 0.48 | 12.0 | 0.13 | 13.52 | 0.09 | 3.74 | `jmxmtbnm14c52` |
| Basalt | MINIMAL | day | 555.0 m, 63.3 s | 0.49 | 0.45 | 0.91 | 0.41 | 12.9 | 0.11 | 13.52 | 0.12 | 3.74 | `jmxmte19ye9a2` |
| Basalt | MINIMAL | night | 555.4 m, 63.5 s | 0.54 | 0.40 | 1.19 | 0.54 | 12.6 | 0.13 | 13.52 | 0.10 | 3.75 | `jmxmtgdoqc530` |

- **Hip** and **limbs**: the largest frame-to-frame jump of the hips (world) and of a hand, foot or the head (in the bike's frame) that motion does not explain (a change of speed beyond 60 m/s²), from the first walk to the bike to the last ride. **Thrown**: the same for the rider in the air after the crash. Limit 5 cm each. The wall's own stop is recorded apart (`impactCm`).
- **Bars**: the fastest the bars turn as shown; limit 12.9 rad/s (Tallow) and 13.5 (Basalt).
- **Contact**: the deepest any of the bike's boxes went into anything.
- **Bike up.y**: 1 is upright, 0 is flat on its side, when the rider is on his feet again.
- **Tyres** (not gated in the city): over a 16 cm kerb the drawn tyre cuts up to 11.9 cm (Tallow) and 8.7 cm (Basalt) into the edge, and hangs up to 16.2 cm over the gutter for a moment. On even ground the proving ground holds them to 2 cm.

### Into the wall at 25.7 m/s

The speed at which the Basalt used to stay standing (`--wall-mps 25.7`, HIGH, job `jmxmrkk7rec70`): the bike lies on its side (up.y 0.09), the rider flat on the ground, up after 3.74 s and riding again.

![fast crash](smoke/basalt-fast-crash.jpg)

The PlayMode tests cover 46 crashes a run from 5.2 to 45 m/s, 0 to 45 degrees, box and mesh colliders: none is left standing, and the lying rider is at most 1.7 cm over the ground.

## Frame time against the build before the lane

Same PC, order base, new, new, base, new, base, base, new; base is `180c1ae` (same assets as main), new is `a4ed199`. `player-crowd` HIGH, medians over 4 runs each of the mean over the gated views:

| | base | new |
|---|---|---|
| Frame p50 | 8.75 ms | 8.95 ms |
| Frame p95 | 13.69 ms | 13.69 ms |
| Main thread work p50 | 5.36 ms | 5.21 ms |
| GPU p50 | 3.05 ms | 3.01 ms |

No difference beyond the noise; one run on each side was far slower (p95 17.6 and 21.1 ms) while the PC was busy. **All 8 runs fail the route's 16.6 ms gate** in some views, the base ones as well (the open item from 6.10). `traffic-city` HIGH, two runs each: frame p95 7.83 and 6.06 ms base, 6.58 and 6.73 ms new.

## Runs that failed on the way, and why

| Job | Failure | Cause |
|---|---|---|
| `jmxlvn3q55183` track HIGH | "could not reach the bike"; 17.5 cm pop | The walk's progress was counted from before the bike was picked up a step aside; fixed. The pop was a 333 ms frame, of which the bike's clock takes 0.25 s: the probe now uses the clock's time |
| `jmxlwksaq3c9c` Basalt HIGH night | "stop: not within 8 s" | The route held S past the standstill (a long frame stepped over it), which walks the bike back; the route now takes a bike going backwards as stopped |
| `jmxm1lq7t2284`, `jmxm1q893aa71` Tallow HIGH | 16.1 and 6.9 cm pop, on foot | The frame after a jump was measured against the jump's own velocity: a 3.8 cm step in 6 ms counted as 16 cm in the 31 ms frame after it. `BikeProbe.Pop` now counts a jump once, at its own size; a test covers it. The limit is unchanged |
| `jmxlxc8yn5d2a`, `jmxlxprk3559e` Tallow LOW | timeout after 900 s | Another lane's cold shader build had 13.5 of 16 cores and the player 0.01; rerun after it, both pass |
| `jmxmepp98a5b5`, `jmxmf1e8990dd` Tallow | hips 34 and 41 cm, foot 7 cm | On foot beside the lying bike the stair sense took it for steps, and the foot that comes up over a kerb let go at once. Both fixed, with tests |
| `jmxmglqvf8596`, `jmxmmw6hc135d` track HIGH | tyre 2.0 cm in, limit 2 | Measured in the tick the wall stops the bike. Those ticks are now recorded apart (`tyreCrashM`); a first hip jump of 5.6 cm came from the gait dropping from a walk to a stand in one frame and is fixed |
| `jmxmogw0s348e` Tallow MEDIUM night | left foot 5.4 cm | The planted foot's heel raise and hip shift let go in one frame. Fixed; the old code fails 6 of 8 new tests |
| `jmxmp352q9599` Basalt MEDIUM day | bars 13.8 rad/s, limit 13.5 | The probe divided the last physics tick's angle by the frame's time, and a frame can hold a tick more than its length: the same ride reads 7.3 rad/s at 60 fps and 10.9 at 90. It now reads the angle the frame shows (7.3 at both). Limit unchanged |

Earlier failures of this lane (a crashed bike that stayed upright, the player lifted onto or flung by the fallen bike, a rider jumping 5 cm into a wheelie) are in the commit messages from `8f25c1b` on.

## Seen in the pictures, not fixed

In the close-up of the lying rider (`rider-lying`, a test camera 2 m off) his hair and eyebrows are missing in the Tallow runs; the chase view a moment earlier has them. Probably the culling bounds of those small meshes stay behind when the body lies down; not yet measured.
