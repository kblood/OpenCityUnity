# U5 evidence: driving in Unity (2026-12-12)

These are the records behind the U5 acceptance record in [`docs/SLICE_PLAN.md`](../../SLICE_PLAN.md) §6.6. They were
copied from `test-results/` after each job. The player logs are left out because they name the user. The full-size PNGs
stay outside the repo. `smoke/<run>-shots.jpg` are reduced contact sheets of every shot of a run, and
`dent/<run>-before-after.jpg` are crops of the fixed dent camera.

- **Player:** Unity 6000.3, URP, an IL2CPP release player built from `lane/u5-driving` at `fba549a` with the city
  (unity-run `u5build02`, slot s3, `win64-fba549abc1.zip`, 143.6 MB). GameSystems is pinned at `28a3fea`
  (`com.gamesystems.vehicles` 0.2.0). D3D12, 2560x1440 windowed, vsync off.
- **Machine:** all 7 smokes ran as farm jobs on the RTX 5090 (DESKTOP-N09QOSU), headless on a private desktop, one at a
  time:

  | Run | Job |
  |---|---|
  | Mote HIGH | `jmxjnn74w9d6f` |
  | Vireo HIGH | `jmxjnpsy5bc53` |
  | Halden HIGH | `jmxjnu6972d97` |
  | Mote MEDIUM | `jmxjnxpn5e154` |
  | Mote LOW | `jmxjo1u6u051c` |
  | Mote MINIMAL | `jmxjo4gi23411` |
  | Mote HIGH at night | `jmxjo98py5984` |

- **Command:** run from this repo's worktree, through OpenCity's `scripts/gpu-run.mjs` (never the player directly):
  `gpu-run.mjs --lane=u5 --machine=DESKTOP-N09QOSU --artifact=Builds/win64-fba549abc1.zip -- OpenCity.exe
  -screen-fullscreen 0 -screen-width 2560 -screen-height 1440 -force-d3d12 -logFile test-results/smoke/<run>/player.log
  -- --smoke car-drive --car <id> --tier=<TIER> [--night 1] --out test-results/smoke/<run> --shot <name>`
- **Browser reference:** `tools/vehicles/browser-lap.mjs` at OpenCity `b557d566`, on the RTX 5090 at 1600x900.
  - HIGH: farm jobs `jmxjk6ynic9ca` (Mote) and `jmxjkb8i1f8d8` (Vireo, Halden).
  - MINIMAL: one job for all three cars.
  - Records: `browser/browser-lap.json`, `browser/browser-lap-minimal.json`.
  - Sheets: `browser/browser-high.jpg`, `browser/browser-minimal.jpg`.

## What was built

This is the browser build's driving, not a new design. The numbers come from the browser and GameSystems sources, read
or exported by committed scripts.

### Cars

- Mote, Vireo and Halden come from GameSystems `export/vehicles` (MIT).
- The GLBs are pinned by sha256 in `vehicles.lock.json` and fetched by `tools/fetch-vehicles.mjs`. They are 5 to 16 MB
  each, over the repo's 5 MB cap, so they are gitignored.
- `GlbImporter` (a ScriptedImporter) brings them in with:
  - the JS-to-Unity mirror (x negated, winding reversed)
  - URP Lit materials
  - glass
  - the lamp emission extras
- The car data is committed in `Resources/CarData/<id>.json`: the resolved chassis tuning, dimensions, wheel and lamp
  facts, and the display name from the browser catalog. `--update` writes it by running GameSystems' own
  `dynamics-tuning.js`, so the numbers are the browser's.

### Rig

The rig is `com.gamesystems.vehicles` 0.2.0, `Runtime/Unity`. `VehicleRig` is a Rigidbody driven by the ported solver:

- raycast suspension, anti-roll, gearbox and torque curve, Pacejka-lite tyres
- checked against the JS goldens with `dotnet test`

It uses these parts:

- **`ChassisShape`:** the chassis boxes and inertia.
- **`CrashTracker`:** turns contacts into crashes (index.js onContact).
- **`DentBinding`:** the crumple maths on the imported meshes.
- **`CarkitVisual`:** wheel poses and lamp emission.

The player car uses the browser's dynamics tiers: high on HIGH, medium below.

Collision is `ContinuousDynamic`. In addition, the chassis boxes' contact offset grows with each tick's travel (see
"Found and fixed").

### Controls

`DrivingInput` and `DrivingControls` are the browser's `drivingControls` (interaction.js).

| Action | Keyboard | Gamepad |
|---|---|---|
| Throttle | W or Up | Trigger |
| Brake | S or Down | Trigger |
| Steer | A, D | Left stick |
| Reverse | R | |
| Handbrake | Space | |
| Look back | C | |
| Orbit the camera | Mouse | Right stick |

Reverse engages under 1 m/s. With `--smoke car-drive --interactive` a person can drive the car. In that mode, F puts
the car back on the road and Esc ends the run.

### Camera

`CarChaseCamera` is camera.js drive mode and the vehicle orbit, one to one:

- Boom: (6.7 + 3.2 chase) m.
- Pivot: 1.28 m.
- Pitch: 0.19.
- Look target: 1.55 m ahead.
- Field of view: 59 + 13 chase.
- The boom is swept against the city and stops 2.5 cm short of a hit.
- Mouse or right-stick orbit uses the browser's recentre delays and rates.

### Lamps

- Head, tail, brake and reverse lamps light up as emission on the model's lamp materials (`LampChannels`, from the
  browser's lamp state).
- The head lamp beams borrow pooled spot lights from U2's `CityLight` beam pool (`IBeamSource`, nearest first). The pool
  size depends on the tier.

### Engine sound

- The clip is `Resources/CarAudio/engine-loop.wav`. `tools/vehicles/engine-audio.mjs` generates it from the browser's
  own engine synthesis (sound/city.js). It is CC0 and has a ledger entry.
- Gain is (0.23 + 0.27 × load) × the car's gain, with a 0.12 s dip on a gear change.
- Rate is clamp(rpm / 820, 0.8, 7). The clip is pitched 4x above the browser buffer because Unity's AudioSource pitch
  stops at 3.

### Route and smoke

- `CarDriveRoute` runs the route (`--smoke car-drive`).
- `tools/vehicles/car-lap.mjs` builds the lap from the browser's lane graph (laneLap, buildingAhead).
- `tools/vehicles/browser-lap.mjs` produces the browser reference.

## Timestep

The whole PhysX scene steps at **120 Hz**. That is the browser's `FIXED_STEP` and the solver's own step. Each tick is
one solver tick and one PhysX step, as in the browser's Jolt loop, with no sub-stepping and no second clock.

While a player car is enabled, physics runs in `SimulationMode.Script` and `PlayerCar` owns the clock. Each tick runs in
this order, matching the browser (solver, step, read back), and the PhysX step is timed on its own:

1. The solver computes the forces for the coming step.
2. `Physics.Simulate(1/120)`.
3. The crash bookkeeping and dents.

Catch-up is capped at 0.25 s a frame (the browser's cap). The model is interpolated between the last two ticks.

The mode is set from code at runtime, and `ProjectSettings` (fixed timestep 0.02) is not changed (§4.4).

§3 also offered PhysX at 50/60 Hz with the solver sub-stepped 2x. It was not needed: the 120 Hz cost below is a
fraction of the budget.

## Results

The lap is `downtown`: 552.3 m around one block with four right-angle corners, from the browser's lane graph. After it,
a run of 55.5 m into the side of a 10.8 m building, aiming for 30 mph (13.41 m/s).

The driver is scripted and uses real input only: keyboard device events through `InputSystem.QueueStateEvent`. Lap
times are in solver ticks (÷120), the same clock as the browser record.

Lap and wall:

| Run | Lap (s) | Browser (s) | Δ | Odometer (m) | Wall approach / impact (m/s) | Face penetration (cm) | Deepest PhysX contact, lap / wall (cm) | Health after |
|---|---|---|---|---|---|---|---|---|
| Mote HIGH | 71.98 | 71.81 | +0.24% | 546.9 | 13.45 / 12.80 | 0.00 | 0.00 / 0.01 | 0.835 |
| Vireo HIGH | 72.82 | 72.55 | +0.37% | 549.2 | 13.46 / 12.82 | 0.00 | 0.00 / 0.01 | 0.824 |
| Halden HIGH | 73.92 | 75.33 | −1.87% | 552.2 | 13.44 / 12.76 | 0.00 | 0.00 / 0.00 | 0.825 |
| Mote MEDIUM | 72.00 | 71.81 | +0.27% | 546.4 | 13.45 / 12.82 | 0.00 | 0.00 / 0.00 | 0.845 |
| Mote LOW | 71.99 | 71.81 | +0.26% | 546.5 | 13.45 / 12.82 | 0.00 | 0.00 / 0.00 | 0.845 |
| Mote MINIMAL | 71.98 | 71.77 (MINIMAL) | +0.29% | 546.4 | 13.46 / 12.87 | 0.00 | 0.00 / 0.00 | 0.845 |
| Mote HIGH night | 72.00 | 71.81 | +0.27% | 546.9 | 13.45 / 12.80 | 0.00 | 0.00 / 0.01 | 0.835 |

Dent and physics cost:

| Run | Dent max (cm) | Physics per 60 Hz frame, p95 / max (ms) | PhysX step p95 (ms) |
|---|---|---|---|
| Mote HIGH | 63.1 | 0.60 / 1.18 | 0.270 |
| Vireo HIGH | 75.4 | 0.61 / 1.54 | 0.272 |
| Halden HIGH | 67.3 | 0.61 / 1.36 | 0.276 |
| Mote MEDIUM | 80.8 | 0.60 / 1.26 | 0.278 |
| Mote LOW | 70.3 | 0.54 / 1.48 | 0.249 |
| Mote MINIMAL | 61.3 | 0.36 / 0.71 | 0.168 |
| Mote HIGH night | 62.6 | 0.62 / 1.34 | 0.279 |

How to read the tables:

- **Lap:** the browser figure is that car's lap at OpenCity `b557d566` with the same route, start and driver.
  - Every lap is within 1.9% of the browser's.
  - The Halden is quicker than the browser's on HIGH. Its own MINIMAL browser lap is 74.63 s (−0.95%).
- **Face penetration:** how far the deepest chassis-box corner went past the wall's face plane, read every tick through
  the hit. The face is found by a ray at bumper height.
- **Deepest PhysX contact:** the most negative `ContactPoint.separation` the car reported on the lap and on the wall run.
- **Dent max:** `DentBinding`'s largest vertex displacement from the rest pose, over all deformable meshes. There are 3
  crumple hits per run: the onset, then 2 crumple steps as delta-v grows.
- **Physics per 60 Hz frame:** the cost of two 120 Hz ticks: solver, `Physics.Simulate` and the crash and dent
  bookkeeping. The dent's own mesh write-back is outside this figure: it costs 16 to 42 ms once, in the frame of the hit
  (`dent.ms`).
- The physics numbers are on the RTX 5090 machine.
- Every run logs about 81,000 suspension rays on high dynamics and about 40,600 on medium.

### Night and lamps

The night run (`--night 1`) lights:

- the tail lamps, lit in every lap shot
- the head lamp emission
- one pooled head lamp beam from the city pool on HIGH (`lamps.beamsOn` 1), visible on the road in the dent shots

See `smoke/mote-night-shots.jpg`.

### Browser | Unity

`compare/sbs-high.jpg` (all three cars) and `compare/sbs-minimal.jpg` (Mote) put the browser's idle, lap-end and wall-hit
shots next to Unity's.

What matches:

- the place
- the chase framing
- the car models
- the wall
- where each car stops against it

What differs:

- **Paint:** the browser paints the slice cars teal, and Unity shows the GLB's own paint (see "Left").
- **The browser yard has parked cars out of shot:** they are cleared from the route's box.
- **The Unity city has no parked cars or traffic yet** (U6).

### Dent

The `dent/<run>-before-after.jpg` crops use a camera fixed to the car, with the same framing before and after the hit.

- The front corner that met the wall folds in, and the bonnet buckles up by the windscreen.
- The Halden's grille and bumper fold back.
- `mote-minimal` shows that the dent works on the lowest crumple tier.

## Found and fixed in this pass

- **Pass-through (first run, `jmxjlpb443620`, exit 10):** a chassis corner went **2.17 cm** past the wall's face (the
  limit is 2 cm).
  - Linear CCD does not cover the corner that swings in as the car yaws and pitches on impact. With the 1 cm default
    contact offset, PhysX made the contact after the corner had crossed.
  - **Fix:** `VehicleRig` now grows the chassis boxes' contact offset with each tick's travel, linear plus the farthest
    corner's swing: × 1.25 + 1 cm, between 2 and 30 cm (GameSystems `28a3fea`). PhysX now makes the contact before the
    face is crossed. Face penetration is 0.00 cm on all 7 runs, and the deepest contact is 0.01 cm.
  - Contacts inside the offset that carry no impulse are not reported as crashes. The first one that pushes is the
    crash onset, so grazing a kerb wall does not count as an impact.
  - The lap times did not change: the Mote's HIGH lap was 72.00 s before the fix and 71.98 s after.
- **Halden car data had no display name:** the EditMode test `SliceCarsHaveDataAndModels` failed on it.
  `fetch-vehicles.mjs` now writes the browser catalog's names: Mote Hatch, Vireo Coupé, Halden SUV.
- **The browser reference was blocked by parked and kerb cars:** every car timed out, and the wall run hit a parked car.
  `browser-lap.mjs` now spawns through the browser's `vehicle-crash` fixture, which:
  - clears the lap's box, the wall run and 12 m beyond
  - closes the lanes
  - records `run.cleared`
- **A problem message used the machine's decimal comma** ("2,2 cm"). The car-drive failure messages are now
  invariant-culture. This change is after the evidence build and touches only the message text.

## Left

- **Paint tint:** the GLBs show their own paint, and the browser's per-car paint is not applied yet.
  Shader User Value is planned (§3 Draw cost).
- **Damage per hit is lower than the browser's:** health after the wall is 0.82–0.85 in Unity and 0.77–0.79 in the
  browser, at the same impact speed (12.8 m/s).
  - The crash impulse comes from PhysX's `Collision.impulse`. The browser derives it from Jolt's contact.
  - The dent clears 3 cm by far, but the damage scale wants a look when U5e or U8 use health.
- **Skid audio:** only the engine loop is ported.
- **Ground beam pools:** the head lamp beam is a pooled spot light only. The browser's cheaper ground pools for cars
  without a beam are not ported.
- **Tilt guard:** no righting help after a roll yet.
- **Real car entry:** the smoke spawns the player in the car. U5e does entry and exit.
- **No parked cars or traffic in the Unity city** (U6).
- **The city export lags OpenCity master:** the city is exported at `6a3255b`, and the lap and browser reference are at
  `b557d566`. On this route they agree: every car finished the lap and hit the same wall face. A re-export would remove
  the gap.
- **The dent mesh write-back costs 16–42 ms once:** this happens in the frame of a crumple step, on the main thread.
  A Burst job (§3 Deformation) would spread it.
