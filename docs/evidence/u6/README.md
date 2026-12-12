# U6 evidence: traffic in Unity

The record is in `docs/SLICE_PLAN.md` §6.9. Every run was an IL2CPP release build on the RTX 5090 farm runner through `gpu-run`. The JS reference is `tools/traffic/traffic-reference.mjs` -> `js-reference.json` (the real-traffic-sim rules over the exported lane graph). The observer is the signalled junction nearest the spawn (`j:152.24:252.679`), the same in JS and Unity.

## Build `80d166b` (follow-up, 2560x1440)

- `results/city-<tier>.json` and `city-<tier>-{junction,far,later}.jpg`: the `traffic-city` route. It has city dressing, signal heads, cars, the junction camera and 600 timed frames. `later` is taken after the signals have changed.
- `results/drive-<tier>.json` and `drive-<tier>-*.jpg`: the `traffic-drive` route. The player drives the Mote with real Input System keyboard events and U5's chase camera. The shots, in order:
  1. `approach`: 70 m out.
  2. `line`: waiting at the red.
  3. `line-rear`: the same moment from ahead of the car, looking back at the queue.
  4. `junction`: in the junction.
  5. `after`: past the junction.
  6. `hold`: stopped after the exit, from ahead, with the car queued behind.

  The notes in each `results/drive-<tier>.json`:
  - `waitedAtRedS`, `queuedBehindAtRed`: the wait at the red line and the cars queued behind.
  - `minBoxGapM`: the closest gap between the oriented footprints (the check is >= 0.5 m).
  - `impacts`, `holdQueuedMax`, `redTrigger`.
- Blob check: the share of pure-white pixels is 0.000-0.018 % in every shot.

## Build `93a56f2` (first pass)

- `results/sim-*.json` and `results/soak-high.json`: the headless `traffic-sim` route (TrafficRun on the export graph).
  - `sim-*`: each tier with seeds 7, 1704 and 20261210, 240 s each.
  - `soak-high`: 600 s, seed 1704, 35 cars in total, at most 15 of them near.
- `city-high-35-*` and `results/city-high-35.json`: the 35-car run.
- `city-high-night-*` and `results/city-high-night.json`: midnight.
- These are HIGH shots from before the car-mesh normal repair. STP had hidden the NaN on HIGH.
