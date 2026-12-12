# U5 evidence: driving in Unity (2026-12-12)

The lane `u5-followup` fixed the U5 verify findings. Its records are in [Follow-up](#follow-up-lane-u5-followup-2026-12-12)
at the end, and it corrects the Halden's browser lap in the tables below.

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
| Halden HIGH | 73.92 | 73.68 (corrected) | +0.32% | 552.2 | 13.44 / 12.76 | 0.00 | 0.00 / 0.00 | 0.825 |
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
  - Every lap is within 0.4% of the browser's.
  - **Corrected in the follow-up:** the Halden's browser lap was first given as 75.33 s. That lap had hit the traffic
    cars `aster-92` and `aster-42`, which slowed it. The re-run with a wider cleared yard gives 73.68 s on HIGH and
    73.50 s on MINIMAL, so this Unity lap is +0.32%. See [Follow-up](#follow-up-lane-u5-followup-2026-12-12).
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

## Follow-up: lane `u5-followup` (2026-12-12)

This pass fixes what the U5 verify found. The records are under `followup/`. Each run has its `results.json` and
`car-drive.json`, and `<run>-shots.jpg` is a contact sheet of every shot of the run. The full-size PNGs stay outside the
repo.

### Main as merged

U5 and the U7a polish landed on `main` together without a test run. At `e60ded3`:

- EditMode: 58 of 58 passed (unity-run `u5fedit01`).
- PlayMode: 64 of 64 passed (`u5fplay01`).
- The release build at `e60ded3` timed out in the editor (the shader compiler lost its connection), so there was no smoke
  of `main` itself. The lane's builds below contain `main` and cover both smokes, including `player-city`.

### Builds and runs

| Build | Commit | Used for |
|---|---|---|
| `win64-55b7b8c278.zip` | `55b7b8c` | all 4 tiers, the 3 cars, night, `player-city`, and the quiet 3080 Ti runs |
| `win64-0bb5146749.zip` | `0bb5146` | 2x MSAA on MINIMAL and LOW |
| `win64-a477a92e98.zip` | `a8ce083` (plus the uncommitted evidence files) | 4x MSAA on MINIMAL, headlight pools at twice the opacity |

- **Machine:** the smokes ran on the RTX 5090 (DESKTOP-N09QOSU) as farm jobs, headless, one at a time:

  | Run | Job |
  |---|---|
  | Mote HIGH | `jmxk9y2bm87dd` |
  | Vireo HIGH | `jmxka0e8v9729` |
  | Halden HIGH | `jmxka2lgdf802` |
  | Mote MEDIUM | `jmxka4qz8f492` |
  | Mote LOW | `jmxka6wfmb19d` |
  | Mote MINIMAL | `jmxka92tsa3da` |
  | Mote HIGH at night | `jmxkab8el750a` |
  | Mote MINIMAL at night | `jmxkadeiq09ba` |
  | `player-city` HIGH | `jmxkafjlqb4e6` |
  | Mote MINIMAL, 2x MSAA (`0bb5146`) | `jmxkagnxhab61` |
  | Mote LOW, 2x MSAA (`0bb5146`) | `jmxkaix5t424c` |
  | Mote HIGH at night, pools x2 (`a8ce083`) | `jmxkar3hh4228` |
  | Mote MINIMAL at night, pools x2 (`a8ce083`) | `jmxkatgb903b7` |
  | Mote MINIMAL, 4x MSAA (`a8ce083`) | `jmxkavnoqbdd7` |
  | Halden MINIMAL (`a8ce083`) | `jmxkaxv4s1c5f` |

- **Command:** the same as above, with `--lane=u5f`.
- **Quiet 3080 Ti runs:** local gpu-run jobs on this PC (RTX 3080 Ti), started with the GPU at 5–23% load. No editor
  slot was held, no other gpu-run job ran on this PC, and `OPENCITY_CPU_PERCENT=100` turned off gpu-run's 50% CPU cap. The jobs
  were `jmxk9qrum5af9` (Halden), `jmxk9sxx1c027` (Mote) and `jmxk9v4qjfe67` (Vireo). Records:
  `quiet/q41-<car>/`.

### 1. Browser reference: Halden lap

The first browser Halden lap (75.33 s) touched the traffic cars `aster-92` and `aster-42` at two corners. The
`vehicle-crash` fixture clears a yard only 4 m around the lap's box, and the Halden swings wide.

`tools/vehicles/browser-lap.mjs` now:

- widens the yard by `--margin` metres on every side (default 12 m), which clears 33 cars on HIGH and 17 on MINIMAL
- records every `vehicle:impact` of the lap car
- reports a lap that touches another vehicle as a failed reference (`run.problems`), never as a time

The re-run is at OpenCity `483e4de2` on the RTX 5090, 1600x900. The farm jobs were `jmxjzgcbu1299` (HIGH),
`jmxk020hu9872` (MINIMAL), `jmxk09jda2a0e` (HIGH at night) and `jmxk0cvdzbea6` (MINIMAL at night).

| Car | HIGH (s) | MINIMAL (s) | Night HIGH (s) | Night MINIMAL (s) | Problems |
|---|---|---|---|---|---|
| Mote | 71.77 | 73.14 | 71.73 | 71.83 | none |
| Vireo | 72.85 | 72.59 | | | none |
| Halden | **73.68** (was 75.33) | **73.50** (was 74.63) | | | none |

- The MINIMAL Mote lap is slow because the browser car scraped static geometry twice near (151, 310), at 2.5 and
  3.1 m/s, which cost about 1.4 s. It hit no vehicle. The Unity MINIMAL lap is compared with it below, and with the HIGH
  lap as well.
- Records: `followup/browser/browser-lap*.json`. Sheets: `followup/browser/browser-{high,minimal,night}.jpg`.

### 2. Crash onset

GameSystems `com.gamesystems.vehicles` 0.2.1 (`6000acd`): `CrashTracker.EndTick` now emits the onset `CrumpleEvent` on
the first crash tick whether or not that tick crumples or damages. A wall hit no longer logs `impactNormalMps` 0.0, and
`dotnet test` passed. Every run below reports the wall impact, at 12.79–12.87 m/s.

### 3. Dent write-back off the main thread

Before this pass, each crumple step wrote the dented meshes back on the main thread, which cost 19–82 ms in one frame.

How it works now (GameSystems `DentBinding`, vehicles 0.3.0 to 0.4.1):

1. **Crush on a worker thread.** The crumple maths runs on a worker thread against a copy of the rest pose, so the main
   thread only queues the hit.
2. **Upload in pieces within a time budget.** When the crush lands, the main thread uploads the changed vertex ranges
   with `Mesh.SetVertexBufferData`. Each upload is at most 8192 vertices, and uploads stop for the frame once
   `PlayerCar.DentBudgetMs` (2 ms) is used. The next frame carries on.
3. **Twin back faces stay in step.** The twin back faces of double-sided parts are uploaded in the same ranges.
4. **No allocation in the hit frame.** The staging buffers are made when the car is prepared (0.4.1). In 0.4.0 they
   were made in the hit frame, and one upload was a whole part, so a Halden frame took 4.56 ms on the 3080 Ti.

The dent and damage-part sync are timed together as the dent's frame cost. The figures are in `dent.async` in
`car-drive.json`.

**Quiet RTX 3080 Ti, build `55b7b8c`, HIGH, 2560x1440:**

| Car | Lap (s) | Dent main-thread worst frame (ms) | Dent worker (ms, off-thread) | Physics per 60 Hz frame p95 / p99 / max (ms) | `Physics.Simulate` max (ms) | Whole-frame dt p50 / p95 / p99 / max (ms) |
|---|---|---|---|---|---|---|
| Halden | 73.94 | **1.24** | 27.32 | 0.86 / 1.40 / **2.99** | 2.47 | 5.47 / 8.00 / 9.85 / 300 |
| Mote | 71.99 | **0.63** | 6.37 | 0.83 / 1.38 / **3.80** | 3.36 | 5.42 / 7.88 / 9.87 / 324 |
| Vireo | 72.88 | **1.75** | 11.36 | 0.93 / 1.57 / **6.66** | 6.18 | 5.45 / 8.19 / 10.05 / 309 |

How to read it:

- **The dent no longer stalls a frame by more than 4 ms.** The worst dent frame on the 3080 Ti is 1.75 ms, down from
  19–82 ms.
- **The physics maximum is above the 2 ms budget on every car.** p95 and p99 are inside it. Each maximum is a single
  frame whose `Physics.Simulate` took 2.5–6.2 ms, and it is not the dent (the dent frame is timed separately above).
  It is PhysX's own step, so it is left as an open item.
- **The whole-frame maximum (300–324 ms) is not explained.** The record does not tag which frame it was. The run writes 8
  full-size PNG shots, and those frames are the likely cause.

On the RTX 5090 the dent worst frame is 0.37–0.73 ms. The physics maxima there are 1.25–2.28 ms, and 5.64 ms on the
night MINIMAL run, from one `Physics.Simulate` spike of 5.11 ms.

### 4. Look

`compare/dent-browser-unity-high.jpg` shows the three cars' dent shots, browser beside Unity. `compare/night-browser-unity.jpg`
compares the night shots.

- **Shredded dents:** there were two causes.
  - **Inner faces.** The GLB importer drew double-sided parts with `Cull Off`, so the inside of a crumpled panel was lit
    like the outside and showed through as white tears. `GlbImporter` v4 gives those parts twin back faces with negated
    normals.
  - **Parts left on as slabs.** The browser's damage rig tears parts off: the bonnet, bumpers, panes and lamps open,
    crack or fall off. Unity kept them on as a crumpled slab and a hanging flap. GameSystems vehicles 0.4.0 `DamageParts`
    ports the browser's `rig.js`/`visuals.js` rules: a part takes the stronger of its zone damage and the crush at its
    centre. `DamagePartsBinding` applies them to the carkit nodes.
  - After the wall, the Halden loses its bonnet and right head lamp, as in the browser. The browser also cracks the
    Halden's windshield and sunroof, and Unity does not. The Mote MINIMAL bonnet opens, as in the browser.
- **Dotted seams on MINIMAL:** FSR 1.0 has no anti-aliasing of its own. MINIMAL renders at half resolution, so the car's
  sub-pixel panel gaps broke into dashes. The browser renders every tier with MSAA.
  - MINIMAL now uses 4x MSAA and LOW uses 2x. MEDIUM and HIGH use STP, which is temporal.
  - 2x left dashes on MINIMAL (build `0bb5146`), so MINIMAL went to 4x. With 4x, the seams in the Mote's MINIMAL
    dent shot are faint lines, mostly unbroken, like the browser's. See `compare/seams-minimal.jpg`: the browser and
    Unity with no MSAA, 2x and 4x.
  - The cost is small on the 5090. The MINIMAL whole-frame dt p95 is 1.25 ms with no MSAA, 1.24 ms with 2x and 1.28 ms
    with 4x. It has not been measured on a low-end GPU. LOW with 2x is 1.89 ms against 1.76 ms.
- **Tail lamps lit in daylight:** some lamp material slots sit outside the carkit's lamp nodes, so the lamp channels
  never switched them off, and they kept the GLB's own emission by day. `CarkitVisual` now holds them dark, which makes
  them dull like the browser's. `darkLamps` in `car-drive.json` counts them: 6 on the Mote, 2 on the Vireo, and 0 on the
  Halden, whose lamps are all lamp nodes. The lamp nodes light at night as before.
- **Per-car paint:** `CarkitVisual` applies the browser's per-car paint to the body material slots, as the browser's
  spawn does: `#396c6b` on the slice cars, on 6 body materials on the Mote and Vireo and 9 on the Halden (`body.paint`, `body.paintMaterials`).
- **Headlight beam at night:** the browser draws an additive ground wedge ahead of every lit car (beams.js) as well as
  the spot light. Unity had only the spot light (HIGH 4, MEDIUM 2).
  - Unity now draws the wedge on every tier, through the street pools' `SG_Pool` material: 4.6 x 12 m, 6 m ahead, colour
    `#fff0cc`.
  - At the browser's opacity of 0.36 the Unity pool was too faint. URP's linear blending makes the same opacity look
    weaker, so `CityLight.PoolGain` doubles it.
  - The measure is the mean grey of the road just ahead of the car in the chase shots: the box 0.43–0.57 across and
    0.47–0.52 down the frame. Browser, then Unity at 1x (`55b7b8c`), then Unity at 2x (`a8ce083`):

    | Shot | HIGH | MINIMAL |
    |---|---|---|
    | idle | 58.0 / 50.7 / **59.5** | 63.6 / 55.6 / **64.5** |
    | lap-2 | 86.1 / 73.7 / **79.8** | 125.5 / 98.9 / **102.8** |
    | lap-3 | 69.2 / 49.9 / **59.3** | 88.6 / 60.3 / **67.5** |

  - In the idle shot the car stands in the same place on both sides, and the pool now matches within 1 grey level. The
    lap shots are taken at the same fraction of the lap, but not at quite the same place, so the street lights around
    them differ. Those shots are still 6–23 levels darker in Unity, and the road around them is darker too: the road on either side of
    the box on MINIMAL is 88–91 in the browser and 63–71 in Unity. That is the street lighting, not the car's pool.
  - See `compare/night-browser-unity.jpg` (rows: browser, Unity at 1x, Unity at 2x) and `smoke/b09-mote-night-shots.jpg`.

### 5. Player car layer

Layer 8 is now named `Vehicle` (`PhysicsLayers.Vehicle`). `ProjectSetup` writes the name into the TagManager, and the
player car's colliders leave Ignore Raycast. The wheel and impact rays see every default layer and skip the car's own
body. Every run reports `body.layer` 8, `Vehicle`. Traffic (U6) and pedestrians (U7b) can sense the car on that layer.

### Results, build `55b7b8c`, RTX 5090

| Run | Lap (s) | Browser (s) | Δ | Impact (m/s) | Face / contact (cm) | Health | Dent max (cm) | Dent worst frame (ms) | Physics per 60 Hz frame p95 / p99 / max (ms) | Damage parts |
|---|---|---|---|---|---|---|---|---|---|---|
| Mote HIGH | 71.95 | 71.77 | +0.26% | 12.80 | 0.00 / 0.01 | 0.835 | 60.2 | 0.73 | 0.62 / 0.71 / 2.10 | windshield, bonnet, both head lamps detached |
| Vireo HIGH | 72.84 | 72.85 | −0.01% | 12.82 | 0.00 / 0.01 | 0.825 | 74.1 | 0.37 | 0.64 / 0.71 / 1.25 | bonnet, both head lamps detached |
| Halden HIGH | 73.91 | 73.68 | +0.30% | 12.83 | 0.00 / 0.01 | 0.829 | 55.2 | 0.70 | 0.63 / 0.71 / 2.14 | bonnet, right head lamp detached (browser: the same, and it also cracks the windshield and sunroof) |
| Mote MEDIUM | 72.01 | 71.77 | +0.34% | 12.82 | 0.00 / 0.00 | 0.845 | 80.8 | 0.51 | 0.67 / 0.80 / 2.25 | bonnet, both head lamps detached |
| Mote LOW | 71.93 | 71.77 | +0.23% | 12.82 | 0.00 / 0.00 | 0.845 | 71.2 | 0.39 | 0.59 / 0.69 / 2.28 | bonnet, right head lamp detached |
| Mote MINIMAL | 72.03 | 73.14 (HIGH 71.77) | −1.52% (+0.37%) | 12.82 | 0.00 / 0.00 | 0.845 | 62.7 | 0.42 | 0.41 / 0.49 / 1.26 | bonnet open (browser: same) |
| Mote HIGH night | 72.01 | 71.73 | +0.38% | 12.80 | 0.00 / 0.01 | 0.835 | 79.1 | 0.46 | 0.68 / 0.78 / 2.08 | bonnet, both head lamps detached |
| Mote MINIMAL night | 72.06 | 71.83 | +0.32% | 12.82 | 0.00 / 0.00 | 0.845 | 62.8 | 0.38 | 0.44 / 0.55 / 5.64 | bonnet open |

- All 8 runs exited 0. The tables and shots are in `followup/smoke/<run>/` and `followup/smoke/<run>-shots.jpg`.
- Every run reports layer 8 `Vehicle` and paint `#396c6b`. The night runs report `lamps.beamsOn` 1 on HIGH and
  `lamps.poolsOn` 1 on both tiers.
- `player-city` passed on HIGH (`followup/smoke/player-city/`).
- The whole-frame dt p50 is 1.0–2.0 ms on the 5090.

**Build `a8ce083` (4x MSAA on MINIMAL, pools x2), RTX 5090, all exit 0** (`followup/smoke/b09-<run>/`):

| Run | Lap (s) | Browser (s) | Δ | Health | Dent max (cm) | Crumple hits | Dent worst frame (ms) | Physics per 60 Hz frame p95 / p99 / max (ms) | Frame dt p95 (ms) |
|---|---|---|---|---|---|---|---|---|---|
| Mote HIGH night | 71.98 | 71.73 | +0.35% | 0.835 | 60.2 | 2 | 0.71 | 0.70 / 0.82 / 1.71 | 2.93 |
| Mote MINIMAL night | 72.04 | 71.83 | +0.30% | 0.845 | 61.4 | 3 | 0.35 | 0.42 / 0.52 / 2.71 | 1.52 |
| Mote MINIMAL | 71.97 | 73.14 (HIGH 71.77) | −1.60% (+0.28%) | 0.845 | 62.8 | 3 | 0.46 | 0.40 / 0.48 / 2.26 | 1.28 |
| Halden MINIMAL | 73.33 | 73.50 | −0.23% | 0.838 | 32.3 | 3 | 0.48 | 0.41 / 0.50 / 1.80 | 1.30 |

### Found in this pass

- **The Halden MINIMAL dent passes on some runs and fails on others.** The U5 record ran MINIMAL only on the Mote.
  - On build `f920fe4` the dent was 2.8 cm, below the 3 cm check (`smoke/halden-minimal`, exit 10). The U5 build
    `fba549a` gives 2.83 cm on the same run (`smoke/old-halden-minimal`), so this is not new.
  - Both of those runs got 2 crumple hits, the last with a 0.29 m radius over 301 vertices. On `a8ce083` a third
    crumple step fired, and the dent was 32.3 cm (exit 0, `smoke/b09-halden-minimal`).
  - The browser applies 4 hits over 3571 vertices. Whether the Halden's third step fires on MINIMAL varies from run to
    run, so it is left open.
- **The part test needed wall-speed hits:** the EditMode damage-part test first used a 6 m/s hit, which leaves the Vireo
  and Halden parts on. It now hits at head-lamp height with wall-speed hits until a part changes (EditMode 58 of 58,
  `u5fedit07`).

### Left after the follow-up

- **Single-frame physics maxima above 2 ms** (2.99–6.66 ms on the quiet 3080 Ti, 1.25–5.64 ms on the 5090): one PhysX
  `Simulate` step each, with p99 inside budget. The U5 record had maxima of 0.71–1.54 ms, so either the runs differ or
  something in this pass made PhysX's worst step slower. It wants a profiler capture.
- **The Halden MINIMAL dent can stay below 3 cm** when only 2 crumple steps fire (above). This predates the pass.
- **Fewer crumple hits than the browser:** 2–3 per wall run in Unity, 4 in the browser. Health after the wall is
  0.825–0.845 against the browser's 0.77–0.79.
- **Damage parts differ from the browser's on HIGH:**
  - The Mote loses its windshield in Unity, and the browser drops its front bumper instead.
  - The Vireo's bonnet falls off in Unity. In the browser it opens, the windshield cracks and the front bumper falls
    off.
  - The browser cracks the Halden's windshield and sunroof.
  - Unity reports no cracked panes on any run.
- **Paint reads lighter and more teal in Unity** under the same `#396c6b`. That is URP lighting, not the colour.
- **The browser's Mote MINIMAL reference lap scraped static geometry** (73.14 s). The HIGH lap is the cleaner
  comparison.
- **Main as merged had no smoke of its own:** the `e60ded3` build timed out. The lane builds contain it.
- Still open from U5: skid audio, a tilt guard, real car entry (U5e), parked cars and traffic (U6), and the city export
  lag.
