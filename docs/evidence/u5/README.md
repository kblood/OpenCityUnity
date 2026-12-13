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

## Polish: lane `u5-polish` (2026-12-12)

This pass checks `main` after the U5 follow-up and U8 landed together untested, then works through the follow-up's open
items. The records are under `polish/`. Each run keeps its `results.json` and `car-drive.json`. The player logs are left
out because they name the user, and the full-size PNGs stay outside the repo.

### Main as merged (`928f024`)

The release build `win64-928f0244ef.zip` passed all three smokes on the RTX 5090. Nothing in the merge broke.

| Smoke | Result | Record |
|---|---|---|
| `car-drive` Mote HIGH | exit 0. Lap 71.95 s, wall delta-v 12.0 m/s, health 0.835, `Physics.Simulate` max 0.70 ms | `polish/main-merged/car-drive-mote-high.*` |
| `player-city` HIGH | exit 0. Frame p99 7.2 ms. One frame takes 157 ms (153 ms on the GPU), cause not identified | `polish/main-merged/player-city-high.results.json` |
| `mission-city` HIGH | exit 0. Corner Courier passed in 85.6 s, 9 HUD elements, no overlaps, frame max 10.4 ms | `polish/main-merged/mission-city-high.results.json`, `mission-and-city-high.jpg` |

### Builds and runs

All smokes are `car-drive` farm jobs at 2560x1440, headless and one at a time, on the RTX 5090 (DESKTOP-N09QOSU) unless
noted. Each was
run through `scripts/gpu-run.mjs` from this repo's worktree with `--lane=u5p`.

| Build | Commit | GameSystems `vehicles` | Runs | Records |
|---|---|---|---|---|
| `win64-5158697c00.zip` | `5158697` | 0.5.0 | 4 tiers x 3 cars | `polish/p1/` |
| `win64-1105499dbe.zip` | `1105499` | 0.5.1 | HIGH x 3 cars | `polish/p2-0.5.1/` |
| `win64-76ddee9da4.zip` | `76ddee9` | 0.5.2 | 4 tiers x 3 cars | `polish/p3-0.5.2/` |
| `win64-7f8c9bd3a0.zip` | `283c643` | 0.5.3 | HIGH x 3 cars | `polish/p4-0.5.3/` |
| `win64-6f06a5c0df.zip` | `6f06a5c` | 0.5.5 | 4 tiers x 3 cars, a HIGH re-run, and the 3080 Ti HIGH runs | `polish/p7-0.5.5/` |

The 0.5.4 build (`win64-9bf7cc4b3e.zip`) only added the contact-face log, and was used for one Mote HIGH diagnosis run.

The browser references are `polish/browser/browser-lap-high.json` and `browser-lap-minimal.json`, driven by
`tools/vehicles/browser-lap.mjs` against the browser OpenCity at `fa1938ff` on the RTX 5090.

### 1. Where a wall crash lands (findings 2 and 6)

The follow-up left these open: Unity got 2–3 crumple hits against the browser's 4, its health after the wall was
0.825–0.845 against 0.77–0.79, and its damage parts were not the browser's. This pass found two causes.

- **A street prop:**
  - On the wall run, the browser car clips a street prop (a `prop-1` crumple and its damage report, 0.042–0.046 health at 0.44 m height on
    the front right). That prop accounts for 2 of the browser's 4 dent hits.
  - The same prop also drops the browser's front bumper, through the low dent it leaves.
  - Unity's street props have no colliders, so the Unity car never touches it.
  - `browser-lap.mjs` now splits the prop's reports out (`propHits`, `propDamage`, `wallOnly`). Health from the wall
    alone is 0.817–0.833 in the browser and 0.824–0.845 in Unity.
- **The contact point was 0.17–0.22 m too high:**
  - Up to 0.5.3, Unity put the crash at y 1.15–1.18 m on the Mote, against the browser's 0.99 m, and at 1.03 m on the
    Vireo, against 0.81 m. So the dent reached the windshield, which the Mote dropped on the 0.5.1–0.5.3 HIGH runs while
    the browser kept it.
  - The 0.5.4 contact log (`crash.contacts`) shows why. The city wall is one 11 m x 23 m quad of two triangles in a
    merged tile `MeshCollider`. PhysX reports a point at the bottom and the top of the cabin box's edge, plus one
    where the edge crosses the quad's diagonal (Mote: 0.902, 1.131 and 1.46 m).
  - Jolt's mesh shape makes each triangle a sub-shape with its own manifold, and physics-jolt.js reports the fastest
    one.
- **The fix, step by step in GameSystems `vehicles`:**
  - 0.5.1: the centroid of each chassis box's points within 0.02 m of its deepest (Jolt's speculative distance). Mote
    1.149 m, no change.
  - 0.5.2: the box's supporting corner, edge or face, clipped to the other collider's bounds. Mote 1.181 m: the whole
    edge.
  - 0.5.3: clipped to the bounds of the face the points lie on. No change, because both triangles have the quad's
    bounds.
  - 0.5.5: clipped to the triangle itself in its plane, with manifolds within 0.01 m/s of each other treated as a tie
    (the first PhysX listed stands).

| Car (HIGH) | Browser wall point y | Unity 0.5.0 | 0.5.5 | Browser parts | Unity 0.5.5 parts |
|---|---|---|---|---|---|
| Mote | 0.989 | 1.149 | **1.013** | bumper, bonnet and both head lamps off | bonnet and both head lamps off (windshield kept) |
| Vireo | 0.810 | 1.028 | **0.931** | bonnet open, windshield cracked, bumper and both head lamps off | bonnet and both head lamps off |
| Halden | 1.079 | 1.188 | **1.022** (1.069 on the re-run) | bonnet and right head lamp off, windshield and sunroof cracked | bonnet and right head lamp off |

Every Unity crash point is now within 0.12 m of the browser's (0.02 m on the Mote). The Mote keeps its windshield on
every 0.5.5 run. The missing front bumpers on the Mote and Vireo are the street prop's work. The Vireo's bonnet still comes
off where the browser's opens. Unity crumples over three ticks (Mote HIGH: delta-v 5.6, then 10.9, then 12.0), while Jolt
applies the wall impact in one crumple at 12.4. The three crushes add up at the bonnet. That is left open.

Crumple hits: Unity 2–4 per wall run on 0.5.5. The browser has 3–4, of which 2 come from the prop.

### 2. Dents (finding 1) and seams (finding 3)

- `compare/dent-browser-unity-high.jpg` shows the three cars on HIGH: the browser on the left, Unity 0.5.5 on the right.
  - With the crash at the right height, the crush sits on the wing and bumper corner, not on the bonnet and windshield.
  - The bright light-blue shards on the 0.5.0 Mote were the windshield and upper wing crushed from too high. They are
    gone.
  - Some light inner faces still show on the Vireo's wing.
  - The browser darkens crushed metal with its crash marks (crumple.js's `crumple` vertex attribute and the paint
    haze). Unity does not port them, which needs a paint Shader Graph change (open).
- `compare/seams-minimal.jpg`:
  - Top: the browser MINIMAL idle frame and Unity's MINIMAL frame.
  - Bottom: Unity's road and kerb edges at 1:1.
  - MINIMAL now keeps the browser's pixel budget (`quality.js`: 0.8 pixels, 1.4 M budget pixels). At 1440p that is a
    render scale of 0.616, against the asset's 0.5. The player log confirms it: `tier MINIMAL: render scale 0,616,
    MSAA 4x`.
  - No dashes show along the kerbs or lane edges in that frame.

### 3. Physics spikes and frame maxima (findings 4 and 5)

- **`Physics.Simulate` on the 5090:**
  - 46 `car-drive` runs across every build in this pass: `Simulate` p99 0.20–0.58 ms. On 44 of them the max is 0.56–1.63 ms.
  - Two steps went above 2 ms: 2.36 ms on the 0.5.3 Halden HIGH run, and 3.28 ms on the p7 Mote HIGH run.
  - The p7 Mote HIGH step came at lap tick 2522. The p7 Mote HIGH run had 3.28 ms at lap tick 2522, with no contact,
    no GC and no teleport. The same run's frames were twice as long as usual (clean max 22 ms), so the farm machine was
    probably busy.
  - The Mote HIGH re-run on the same build: max 1.02 ms, p99 0.35 ms.
  - The follow-up's 2.5–6.7 ms steps came back only as those two.
- **The whole-frame maxima of 160–190 ms are the screenshots:**
  - Every frame that took a screenshot is tagged in `attribution.worstFrames` (`shot:<name>+gc`). The synchronous
    capture, PNG encode, file write and the GC they trigger land in the next frame's dt.
  - `physics.frameDtMs` now leaves out the 7 capture and teleport frames. `frameDtRawMs` keeps them all.
  - Clean frame max on the p7 5090 runs: 6.5–14.3 ms, except two runs:
    - Mote HIGH: 22 ms (the busy run above).
    - Halden LOW: 121.6 ms (below).
- **Halden LOW:** one frame of 113–122 ms in every build (p1, p3, p7), mid-way through the wall approach. It carries no
  screenshot, teleport or GC tag, and the other cars on LOW do not have it. A first-use shader or PSO compile is the
  likely cause, but it is not proven (open).
- **RTX 3080 Ti (DESKTOP-4CE4B1R, Ryzen 7 5700G), HIGH, 1440p, build `6f06a5c`:**
  - The machine was not quiet. A game and several browsers were running, and the GPU was at 36–69% load from other
    work.
  - The records are `p7-0.5.5/3080ti-<car>-high.*`.

| Car | Lap | Health | Hits | Dent | `Simulate` p99 / max | Physics per 60 Hz frame, p99 / max | Worst dent frame | Clean frame max |
|---|---|---|---|---|---|---|---|---|
| Mote | 71.97 s | 0.835 | 2 | 64.2 cm | **0.77** / 10.47 ms | 1.44 / 10.90 ms | 2.24 ms | 23.1 ms |
| Vireo | 72.82 s | 0.824 | 2 | 79.9 cm | **1.11** / 5.10 ms | 1.82 / 5.65 ms | 1.13 ms | 27.1 ms |
| Halden | 73.88 s | 0.829 | 2 | 27.8 cm | **1.11** / 7.20 ms | 1.97 / 7.68 ms | 6.45 ms | 44.9 ms |

`Simulate` p99 is at or below 2 ms on all three runs. The maxima of 5–10 ms are single mid-lap steps with no contact,
no GC, no teleport and no dent work. The clean frame maxima of 23–45 ms show how busy the machine was. A run on a
truly quiet 3080 Ti is still to do.

### 4. Browser reference laps (finding 7)

`browser-lap.mjs` now records each static-geometry scrape (`run.scrapes`) and re-runs a lap that scraped. On MINIMAL the
Mote and the Vireo scraped on their first attempts and were re-run clean (attempt 1). Every reference in `polish/browser/`
has `scrapes: []`.

| Tier | Mote | Vireo | Halden |
|---|---|---|---|
| HIGH | 71.76 s | 72.47 s | 73.65 s |
| MINIMAL | 71.85 s (re-run) | 73.09 s (re-run) | 74.03 s |

The Unity 0.5.5 laps are within 0.6% of these:

| Tier | Mote | Vireo | Halden |
|---|---|---|---|
| HIGH | 71.91 s (+0.21%) | 72.79 s (+0.44%) | 73.88 s (+0.31%) |
| MINIMAL | 72.03 s (+0.25%) | 72.93 s (−0.22%) | 73.63 s (−0.54%) |

### 5. Tools (finding 8)

Build jobs in `tools/unity-run.mjs` now default to a 180-minute editor timeout (`f2b8fb6`). The builds in this pass ran on
the warm slot s1 and took 2–4 minutes each.

### Lane head after merging main (`f646543`)

origin/main (U7b crowd) was merged into the lane. `kits.lock.json` pins GameSystems `04f5847`, which already contains GameSystems
`main` (crowd 0.3.13) next to vehicles 0.5.5. The release build `win64-f646543919.zip` was smoked on the 5090. Every run exits 0.
Records: `polish/merged-f646543/`.

| Run | Result |
|---|---|
| `car-drive` Mote HIGH | lap 71.97 s, health 0.835, crash y 1.013, 66.1 cm dent, `Simulate` max 1.11 ms, clean frame max 10.4 ms |
| `car-drive` Vireo HIGH | lap 72.82 s, health 0.824, crash y 0.931, 80.3 cm dent, `Simulate` max 0.89 ms, clean frame max 12.8 ms |
| `car-drive` Halden HIGH | lap 73.80 s, health 0.825, crash y 1.050, 31.7 cm dent, `Simulate` max 1.02 ms, clean frame max 10.8 ms |
| `car-drive` Halden MINIMAL | lap 73.58 s, health 0.836, 8.4 cm dent, `Simulate` max 0.52 ms, clean frame max 6.6 ms |
| `player-city` HIGH | frame p99 3.37 ms. One frame takes 162 ms (158 ms on the GPU), like main's single 157 ms frame; the cause is not identified |
| `mission-city` HIGH | Corner Courier passed in 85.7 s, 9 HUD elements, no overlaps, frame max 10.0 ms |

EditMode passed 77 of 77 (`u5pedit09`), and PlayMode passed 70 of 70 (`u5pplay09`), both at `f646543`.

### Left after the polish

- **Street props have no physics in Unity.** The browser clips one on the wall run, which costs 0.043 health, adds 2 dent
  hits and drops the Mote's and Vireo's front bumpers.
- **The Vireo's bonnet comes off** where the browser's opens, and Unity cracks no windshield on the Vireo or Halden.
  Unity crumples in three steps where Jolt applies the impact in one.
- **Crash marks are not ported:** crumple.js's `crumple` attribute and the paint haze. Without them, crushed metal stays
  bright, and some light inner faces still show on the Vireo's wing.
- **One 113–122 ms frame on Halden LOW** in every build, unexplained. Also one 157–162 ms frame on `player-city` HIGH, on main and on the lane head alike; that route does not tag its frames.
- **Single `Simulate` steps above 2 ms:** 2.36 and 3.28 ms on 2 of 46 runs on the 5090 (the Mote re-run stays at
  1.02 ms), and 5–10 ms maxima on the loaded 3080 Ti, where p99 stays 0.77–1.11 ms. The quiet-3080 Ti run is
  still to do.
- The paint reads lighter in Unity, and the items carried over from U5 are still open: skid audio, tilt guard, U5e,
  U6 and the export lag.

## Polish 2: lane `u5-polish2` (2026-12-13)

Lane `lane/u5-polish2` from main `6316970`. GameSystems `lane/u5p2-vehicles` takes `com.gamesystems.vehicles` from 0.5.5
to 0.6.2. Records: `polish2/`. Every Unity run below is the IL2CPP release build on the RTX 5090, headless through
OpenCity's `gpu-run`, with `--prop-replay` (the browser's street-prop hit replayed before the wall run, item 4). The browser
references in `polish2/browser/` are OpenCity master's `browser-lap` records on the same machine, one per tier.

### Builds and runs

| Build | Lane commit | GameSystems vehicles | Runs and records |
|---|---|---|---|
| `win64-ef62a29e1e` | `ef62a29` | 0.6.0 (`94383d6`) | Vireo MEDIUM, wall-onset timing |
| `win64-4ac4a95f44` | `4ac4a95` | 0.6.0 (`94383d6`) | 4 tiers x 3 cars (`p1-0.6.0/`); 7 laps Vireo MEDIUM (`laps/laps7-1-*`) |
| `win64-a9a4325fa2` | `a9a4325` | 0.6.1 (`0e99395`) | Vireo HIGH and MEDIUM (`p2-0.6.1/`) |
| `win64-5add7ba289` | `d452b8c` | 0.6.2 (`2211005`) | 4 tiers x 3 cars (`p3-0.6.2/`); 2 x 7 laps Vireo MEDIUM (`laps/laps7-2-*`, `laps7-3-*`) |

Every run exits 0. A 20-lap job did not fit the farm's step timeout, so the long runs are 7 laps each (`car-drive --laps 7`):
the lap and the wall run are driven 7 times with a fresh car, and every PhysX step goes into `car-drive.json`'s `repeat`.

### 1. `Physics.Simulate` at wall-contact onset

The reported spike: 14.58 and 14.47 ms steps on Vireo MEDIUM at ticks 9824–9825, at the onset of the wall contact.
In vehicles 0.5.5, `VehicleRig.OnCollisionEnter/Stay` did all the contact work inside `Physics.Simulate` (Script mode
calls them from the step): for each contact point it cast a ray into the city tile's mesh collider and opened the tile's
mesh with `Mesh.AcquireReadOnlyMeshData` to read the triangle it hit.

- **vehicles 0.6.0 (`94383d6`):** `OnCollisionEnter/Stay` only copy the contact. `AfterSimulate` reports it (the face manifold
  and the crash estimate) after the step. Mesh colliders are read through cached `AcquireReadOnlyMeshData` views, opened once
  per mesh and not per contact.
- **Timing (`ae6c661`, `4ac4a95`):** each measured step records its wall time and the main thread's and the process's CPU time
  (`CpuClock`), the time the contact reports take after the step, the touching pairs, GC count and dent work.
  `car-drive --laps N` pools N laps.

The wall-onset step (Vireo MEDIUM, tick 9823) now takes 0.62 ms, and its contact report 0.45 ms after the step.

PhysX steps measured on the 5090 (`car-drive.json` `repeat`; "contact work" is the contact report after the step, which
is no longer inside `Simulate`):

| Build | Runs | Laps | Steps | `Simulate` p99 ms | `Simulate` max ms | Steps > 1 ms | Steps > 2 ms | Contact work max ms |
|---|---|---|---|---|---|---|---|---|
| 0.6.2 | 7 laps Vireo MEDIUM (`laps7-2`) | 7 | 71,330 | 0.36 | 1.07 | 1 | **0** | 1.21 |
| 0.6.2 | 7 laps Vireo MEDIUM (`laps7-3`) | 7 | 71,293 | 0.36 | 0.69 | 0 | **0** | 1.12 |
| 0.6.2 | 4 tiers x 3 cars, 1 lap each (`p3-0.6.2/`) | 12 | 121,494 | 0.21–0.38 | 0.94 | 0 | **0** | 1.99 |
| **0.6.2, all** | | **26** | **264,117** | | **1.07** | **1** | **0** | |
| 0.6.1 | Vireo HIGH and MEDIUM (`p2-0.6.1/`) | 2 | 20,445 | 0.41–0.53 | 1.81 | 10 | 0 | 0.42 |
| 0.6.0 | 7 laps Vireo MEDIUM (`laps7-1`) | 7 | 71,276 | 0.35 | 1.06 | 1 | 0 | 1.22 |
| 0.6.0 | 4 tiers x 3 cars, 1 lap each (`p1-0.6.0/`) | 12 | 121,458 | 0.21–0.64 | 2.98 | 14 | 1 | 0.96 |
| 0.6.0 | Vireo MEDIUM, `ef62a29` | 1 | 10,225 | 0.35 | 0.62 | 0 | 0 | 0.45 |

On the 0.6.2 build on the 5090, 26 laps and 264,117 steps give no step above 2 ms (the shared 3080 Ti does not repeat this: see
[Verify corrections](#verify-corrections-2026-12-13)), and one above 1 ms: 1.07 ms with a GC and dent
work in the same tick, and 0.29 ms of main-thread CPU. Mote HIGH and MEDIUM each have one tick with 1.98–1.99 ms of contact
work, after the step and outside `Simulate`.

The single step above 2 ms (2.98 ms, 0.6.0 Vireo HIGH, tick 2646) is mid-lap, with no contact, no GC and no dent work,
and the main thread used 1.0 ms of CPU in it: the thread was preempted.

### 2. Dent shape

- **Vireo HIGH/MEDIUM spike (`927f2bc`):** OpenCity's `tools/sync.mjs` splits `Bumper_Front` and `Bumper_Rear` out of the
  GameSystems export's fused body before the game loads a car. The Unity import took the raw export, so the damage rig found
  no bumper, and the crushed bumper corner stood out past the wing as a spike. `fetch-vehicles` now runs the same split
  (ported unchanged into `tools/vehicles/rig/`), and `vehicles.lock.json` pins the split files. Before and after, with the
  browser on the left: `compare/vireo-medium-bumper-split.jpg`.
- **Sheets:** `compare/dent-<tier>.jpg` (rows Mote, Vireo, Halden; browser left, Unity right) and 1:1 crops of the crushed
  corner in `compare/crop-<car>-<tier>.jpg`, all from the 0.6.2 runs.
- **Light inner faces** still show at the crushed corner on all three cars at HIGH (Mote, Vireo and Halden). The Mote's wing
  crush darkens partly (item 3), and its HIGH front bumper hangs open or falls off from run to run.
- **Seam lines:** light dashed lines are strong on Halden MEDIUM. They were there before this lane.
- **Cracked glass** reads much more strongly in Unity than in the browser's shots, where the cracked windshields are hard
  to see.

### 3. Crash-mark darkening

`SG_CarPaint` (written by `tools/look/make-assets.mjs`) with `OpenCityCarPaint.hlsl` is URP Lit's paint plus the browser's
`ocCrash` marks. GameSystems `DentBinding` (0.6.0) streams crumple.js's `markCrumple` marks (x is the crush facing the hit,
y the bend) as `TexCoord3` UNorm8 x4, uploaded with the dented positions. The GLB importer gives every wear material this
graph on every tier, and `_OC_CarPaint` carries the detail tier. In the HIGH and MEDIUM sheets the crushed metal is darker
than on main, but it mostly stays paint-coloured where the browser's is near-black: partial, not browser-level. The LOW and MINIMAL dents (8–18 cm) leave little to darken, and their corners look like the browser's.

### 4. Damage parts

The browser's wall run clips a street prop 2.5 s before the wall. Its front-zone damage (1.35 x 0.042–0.046) takes the Vireo's
and Halden's front zones past the 0.26 that cracks their glass. Wall-only front zones are 0.231 / 0.252 / 0.242 (Mote,
Vireo, Halden), below it. `PlayerCar.PropImpact` ports vehicles' `propImpact`, `tools/vehicles/lap-props.mjs` writes the
browser's prop hits into the lap's `wall.props`, and `car-drive --prop-replay` replays them (`b4b79dc`). Unity has no prop
colliders, so this replay stands in for them.

Unity's crumple ran over three ticks where Jolt's runs in one. That was fixed in three steps:

- **vehicles 0.6.0 (`94383d6`):** `CollisionEstimate` ports Jolt's `EstimateCollisionResponse`, and `CrashTracker` bounds a
  crash's delta-v by (1 + e) x speed for a static other, as physics-jolt.js does. PhysX spreading the stop over three ticks
  no longer crumples three times.
- **vehicles 0.6.1 (`0e99395`):** Jolt merges a body pair's manifolds whose normals agree within 5°
  (`mContactNormalCosMaxDeltaRotation`) before the contact listener runs, so a box edge across a wall quad's diagonal is one
  manifold and one `EstimateCollisionResponse`. `VehicleRig` estimated each triangle on its own and summed them, so every
  wall crash reached its delta-v cap (12.80–12.87 m/s on the 0.6.0 runs) and opened bonnets that the browser leaves shut
  (Halden LOW and MINIMAL).
- **vehicles 0.6.2 (`2211005`):** PhysX finds the contact about 16 mm early and lets the corner close that gap in the step,
  so 1.5 m/s is still closing on the next tick. Estimating that again topped the crash up to its cap with a second crumple.
  Each pair now keeps its last tick's smallest gap, and the next tick's estimate takes gap / dt off the closing velocity.

Now each car's wall hit is one crumple, as in the browser. `tools/vehicles/crumple-sim.mjs` (`a9a4325`) runs the browser's
crumple and `crushMode` offline on a slice car GLB, from a Unity record, a browser record or a hits file (records in
`polish2/sim/`).

Results, build `win64-5add7ba289` (vehicles 0.6.2), browser in brackets:

| Car | Tier | Lap s (browser) | Health (browser) | Wall delta-v (browser) | Crash y (browser) | Dent cm | Parts, Unity | Parts, browser | Simulate p99 / max ms | Clean frame max ms |
|---|---|---|---|---|---|---|---|---|---|---|
| Mote | HIGH | 72.03 (71.82) | 0.805 (0.786) | 11.95 (12.36) | 1.017 (0.989) | 63.3 | Bumper Front open, Hood off, Lamp L off, Lamp R off | Bumper Front off, Hood off, Lamp L off, Lamp R off | 0.36 / 0.69 | 11.8 |
| Mote | MEDIUM | 72.08 (71.80) | 0.806 (0.789) | 11.94 (12.36) | 1.003 (0.989) | 56.3 | Bumper Front open, Hood off, Lamp R off | Bumper Front open, Hood off, Lamp R off | 0.36 / 0.62 | 13.3 |
| Mote | LOW | 72.02 (71.80) | 0.806 (0.789) | 11.94 (12.36) | 1.002 (0.989) | 12.4 | Hood open, Lamp R off | Hood open, Lamp R off | 0.31 / 0.53 | 10.1 |
| Mote | MINIMAL | 72.03 (71.80) | 0.806 (0.789) | 11.94 (12.36) | 1.003 (0.989) | 12.2 | Hood open | Hood open | 0.21 / 0.46 | 6.5 |
| Vireo | HIGH | 72.86 (72.87) | 0.790 (0.768) | 12.28 (12.58) | 0.931 (0.810) | 74.8 | Bumper Front off, Hood off, Lamp L off, Lamp R off, Windshield cracked | Bumper Front off, Hood open, Lamp L off, Lamp R off, Windshield cracked | 0.38 / 0.94 | 113.6 |
| Vireo | MEDIUM | 72.93 (72.80) | 0.790 (0.780) | 12.27 (12.52) | 0.924 (0.810) | 74.1 | Bumper Front off, Hood off, Lamp L off, Lamp R off, Windshield cracked | Bumper Front off, Lamp L off, Lamp R off, Windshield cracked | 0.36 / 0.83 | 11.6 |
| Vireo | LOW | 72.83 (72.80) | 0.789 (0.780) | 12.29 (12.52) | 0.933 (0.810) | 18.0 | Hood off, Lamp R off, Windshield cracked | Lamp R off, Windshield cracked | 0.32 / 0.64 | 9.5 |
| Vireo | MINIMAL | 72.81 (72.72) | 0.790 (0.780) | 12.27 (12.52) | 0.924 (0.810) | 9.2 | Hood off, Windshield cracked | Lamp R off, Windshield cracked | 0.22 / 0.48 | 6.7 |
| Halden | HIGH | 74.03 (73.88) | 0.795 (0.779) | 12.26 (12.48) | 1.023 (1.079) | 28.1 | Hood off, Lamp R off, Sunroof cracked, Windshield cracked | Hood off, Lamp R off, Sunroof cracked, Windshield cracked | 0.36 / 0.69 | 14.5 |
| Halden | MEDIUM | 73.67 (73.58) | 0.794 (0.787) | 12.29 (12.46) | 1.033 (1.079) | 19.5 | Hood open, Sunroof cracked, Windshield cracked | Hood open, Sunroof cracked, Windshield cracked | 0.36 / 0.69 | 12.3 |
| Halden | LOW | 73.63 (73.38) | 0.794 (0.783) | 12.28 (12.49) | 1.029 (1.079) | 9.7 | Sunroof cracked, Windshield cracked | Sunroof cracked, Windshield cracked | 0.32 / 0.60 | 119.6 |
| Halden | MINIMAL | 73.64 (73.53) | 0.794 (0.787) | 12.29 (12.46) | 1.034 (1.079) | 8.4 | Sunroof cracked, Windshield cracked | Sunroof cracked, Windshield cracked | 0.21 / 0.45 | 6.6 |

- **Halden:** parts as in the browser on all four tiers, windshield and sunroof cracked included.
- **Mote:** parts as in the browser on MEDIUM, LOW and MINIMAL. On HIGH they flip from run to run: here the front bumper hangs
  open where the browser's comes off, and in the verify run it came off too. The wall delta-v is 11.94 m/s against the browser's 12.36.
- **Vireo:** the windshield cracks on every tier (the coupé has no sunroof). The bonnet still comes off, where the browser's opens (HIGH) or stays shut.
  Unity's crash point is 0.924–0.933 m up the car, the browser's (Jolt's manifold) 0.810. The bonnet sits on a knife edge
  there: with Unity's hits moved to crash height y, `crumple-sim` gives the bonnet no crush up to y 0.915 and 0.65 crush
  (off) from 0.92 (`sim/vireo-medium-crash-y-sweep.json`).
- **Health:** Unity is 0.9–2.9% above the browser. The browser's crash gains 0.1–0.2 m/s of delta-v after its first tick,
  and Unity's 0.6.2 crash stops at the first.

### 5. Long frames

`worstCleanFrames` now carry the frame's process and main-thread CPU time, FrameTimingManager's render-thread, GPU and
present-wait times, and tags for frames after a crash, a parts sync or dent work (`b4b79dc`, `4ac4a95`).

| Run | Frame | Main thread | Render thread | GPU | Present wait | Process CPU |
|---|---|---|---|---|---|---|
| Halden LOW, 0.6.2 | 119.6 ms | 3.5 ms | 0.8 ms | 0.5 ms | 118.4 ms | 397 ms |
| Vireo HIGH, 0.6.2 | 113.6 ms | 4.5 ms | 1.0 ms | 0.9 ms | 111.3 ms | 355 ms |

Neither the main thread, the render thread nor the GPU is busy. The frame waits on present while the process burns
355–397 ms of CPU across its threads. Both frames fall in the wall run, after the run starts and before the wall-hit shot
(Vireo HIGH 63 frames before it, Halden LOW about 2,500), and neither carries a tag. The pattern fits a driver compiling
pipeline states on its own threads, probably for the first draws of the damaged look, but this has not been confirmed. The
Mote LOW 133 ms frame (0.6.0) is mid-lap, with no burst. The next step is to prewarm those states (a
`GraphicsStateCollection` traced on a damaged car). Not fixed.

### Results, build `win64-5add7ba289` (`d452b8c`, vehicles 0.6.2)

All 12 runs (4 tiers x 3 cars) and both 7-lap runs exit 0 on the 5090.

| Check | Result |
|---|---|
| Lap within 5% of the browser | −0.01% to +0.39% on all 12 runs |
| Dent ≥ 3 cm | 8.4–74.8 cm on every run |
| Physics ≤ 2 ms per step | 5090: `Simulate` max 0.45–0.94 ms on the 12 runs, and 0.69–1.07 ms over the 14 laps of the two 7-lap runs. Shared 3080 Ti: 68 of 354,612 steps above 2 ms, all host stalls. Whole physics ticks reach 3.0–3.6 ms (verify corrections) |
| One wall crumple per hit, as in the browser | 12 of 12 (wall delta-v 11.94–12.29 m/s; browser 12.36–12.58) |
| Parts as in the browser | Halden 4 of 4, Mote 3 of 4, Vireo 0 of 4 (the bonnet) |
| EditMode | 78 of 78 (`umxla5xj64167`) |
| PlayMode | 76 of 76 (`umxla7h8r9d84`) |
| `node --test --test-concurrency=3 tools/tests/*.test.mjs` | 36 of 36 |
| GameSystems `GameSystems.Vehicles.Tests` (`dotnet test`, `2211005`) | 61 of 61 |

### Left after polish 2

- **Vireo bonnet:** Unity's crash point is 0.11 m higher than Jolt's, across the bonnet's crush edge, so the bonnet comes off
  where the browser's opens or stays shut.
- **Light inner faces** at the crushed corner on all three cars at HIGH. **Mote HIGH:** parts flip from run to run.
  The Mote's wall delta-v is 3% below the browser's.
- **Street props have no physics in Unity.** `--prop-replay` replays the browser's hit, and the live game has no prop hit.
- **Long frames** (111–118 ms of present wait with a CPU burst) in the wall run: pipeline-state prewarm is to do.
- Unity's health is 0.9–2.9% above the browser's (no top-ups on the ticks after the first). Cracked glass reads more
  strongly than in the browser.
- `SG_CarPaint` and the bumper split (`tools/vehicles/rig/`) belong upstream in GameSystems. The clearcoat is not ported.
- A faint dashed line shows along the Mote's bumper seam in the LOW crop (`compare/crop-mote_hatch-low.jpg`).
- `unity-run` ran with `--min-free-gb=36`. C: had about 40 GB free.

### Verify corrections (2026-12-13)

- **Item 1, "no step above 2 ms":** holds on the 5090 runs above. On the RTX 3080 Ti (35 laps, 354,612 steps; the 5090 had lost its D3D12 device and ran on the Basic Render Driver) 68 steps took over 2 ms (max 123 ms) and 440 over 1 ms. None of them had a contact or a touching pair, and all had main-thread CPU of 0.45 ms or less, so they are host stalls on a shared PC, not the wall contact. Contact work max 2.08 ms, after the step. Whole physics ticks (`physics.tickMs`, contact work included) reach 3.0 to 3.6 ms on both machines.
- **Item 2, dent shape:** the Vireo spike is gone. Light inner shards at the crushed corner show on Mote, Vireo and Halden HIGH, not only the Mote. Light dashed seam lines are strong on Halden MEDIUM (and the Mote at MINIMAL); they were already in the previous lane's Halden MEDIUM shot.
- **Item 3, crash marks:** PARTIAL, not FIXED. The crush is clearly darker than on main, but at 1:1 the crushed metal stays mostly paint-coloured with highlights where the browser's is near-black (HIGH, MEDIUM).
- **Item 4, parts:** Mote HIGH flips from run to run (the verify run detached the bumper as the browser does). Vireo crash height 0.924 to 0.953 m against the browser's 0.810.
- **Quit crash:** the verify saw 2 of 12 players crash with an access violation in `D3D12Core.dll` / `nvwgf2umx.dll` after `[smoke] pass` (Vireo LOW, Vireo MINIMAL). A/B on the 3080 Ti before the merge, Vireo LOW `car-drive --prop-replay`, gpu-run `--local`, one run per job: main's build `win64-3c2dc0b86d` 6 of 6 exit 0, this lane's `win64-0c8e7577c8` 6 of 6 exit 0, no dump on either (jobs `jmxlgnvso56ee` ... `jmxlhbvhkeaa2`). Not reproduced and not blamed on the lane; it stays an open item.
- **Merge:** GameSystems `lane/u5p2-vehicles` was merged into GS main (`691f28d`, after traffic 0.2.1 at `85dff71`; a one-row README conflict), and OCU main pins `691f28d` for every kit (vehicles 0.6.2, traffic 0.2.1, crowd 0.3.13).
