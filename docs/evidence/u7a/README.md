# U7a evidence: player locomotion and foot IK on the stub scene (2026-12-10)

These are the records behind the U7a acceptance record in [`docs/SLICE_PLAN.md`](../../SLICE_PLAN.md) §6. They were copied
from `test-results/` after each job. Player and editor logs are left out because they name the user. The full-size PNGs
stay outside the repo; `smoke/<tier>-shots.jpg` are reduced contact sheets of every shot of a run (cropped to the player).

- **Player:** Unity 6000.3.27f1, URP, IL2CPP release player built from `lane/u7a-locomotion` at `18fd62b` (main merged
  in) with `Ci.BuildWindows --no-city` (no city tiles), unity-run job `umxhtrefv2891`, zip `win64-8c767cbd09.zip` (81 MB;
  the build id is unity-run's snapshot of the tree, which adds only these untracked evidence files and a line-ending-only
  change). D3D12, 2560x1440 windowed, vsync off.
- **Machine:** all four smokes ran as farm jobs on one machine, the RTX 3080 Ti, one job at a time: HIGH `jmxhum902ba39`,
  MEDIUM `jmxhung126ba2`, LOW `jmxhuoz0oec0a`, MINIMAL `jmxhuqf9kbf76`.
- **Command** (per tier, through OpenCity's `scripts/gpu-run.mjs`, never Chrome or the player directly):
  `gpu-run.mjs --lane=u7a --artifact=Builds/win64-8c767cbd09.zip -- OpenCity.exe -screen-fullscreen 0 -screen-width 2560
  -screen-height 1440 -force-d3d12 -logFile test-results/smoke/player-<tier>/player.log -- --smoke player-walk
  --tier=<TIER> --out test-results/smoke/player-<tier> --shot <tier>`

## What was built

The browser build's player, not a new one:

- **Character:** the browser's player avatar exported from CharacterCreator (MIT snapshot) and MakeHuman CC0 parts
  (`tools/character/export-player.mjs`), turned into a Humanoid FBX by Blender (`tools/character/build_player.py`), with
  the textures (`extract-textures.mjs`) on URP Lit materials. 52 mapped bones; Avatar valid on all three FBX files.
- **Clips:** the browser's own locomotion clips (GameSystems `extensions/avatar/clips.js`: idle, walk_slow, walk, jog,
  sprint, fall) baked frame by frame from the JS source (`tools/character/bake-clips.mjs`), with the clip generator's own
  foot-contact windows written as the float curves `FootL` / `FootR`. Licences are in `asset-ledger.json` (all CC0).
- **Tuning:** the browser's speeds (walk 1.95 m/s, sprint 4.55 m/s), grip, jump, capsule and the on-foot follow camera
  (`src/game/camera.js`: 4.65 m boom, 0.82 m shoulder, 59 degree field of view) ported one to one. Added: a jog toggle
  (3 m/s, Caps Lock), a turn in place before moving off, and a playback rate per speed that keeps planted feet still
  (`GaitTable`, from the clips' stride and cycle).
- **Foot IK:** Mecanim's humanoid IK pass (`FootIK`, `OnAnimatorIK`) with ground rays, foot locking from the contact
  curves, a pelvis drop for slopes and stairs, a stepper for standing turns, and catch-up steps (below). Tiers: MINIMAL one
  ray per foot without ground alignment, LOW one ray with alignment, MEDIUM and HIGH two rays (ankle and ball of foot).
  The Animation Rigging package was not needed: it would be a `Packages/manifest.json` change (§4.4) for what the built-in
  humanoid IK already does.
- **Stub scene:** `LocomotionStub` builds a flat grid, a 15 degree ramp up, a plateau, a 25 degree ramp down, and eight
  0.18 m by 0.28 m steps up to a landing and eight down, at runtime (no scene asset).

## The drift measure, and what it found

The acceptance item is "planted-foot world drift during stance ≤ 5 cm". The first measure looked only at frames where
the foot was pinned. That reads 0 by construction: when a pin let go (the leg went straight, or the pose left the pin
30 cm behind), the stance ended, and the foot then slid along with the animation for the rest of its contact window,
unseen. The measure now used, `contactDrift`, follows every **contact window**: from the frame the clip's contact curve
says a foot is planted (or the foot is pinned while standing) to the frame it lifts, steps, or is planted anew, whether
the pin holds or not. Per window it records the largest horizontal move of the ball-of-foot bone (the final, post-IK
bone) from where the window began. The pinned-frames measure is still logged as `drift`.

With the honest measure, PlayMode found slides of up to 106 cm (a turn in place), 67 cm (a stop) and 47 cm (walking out
of a turn after a 1/3 s frame). The fixes (commit `7b32540`):

- a pin the pose has left more than 30 cm behind is lifted to the pose in a 0.16 s **catch-up step**, not slid;
- a pin that would need a straight leg (more than 8 cm of extra pelvis drop) is lifted the same way;
- standing, a loose foot steps down where the idle pose wants it instead of gliding with the pose;
- a stepping foot no longer pulls the pelvis down (that had dipped it to the 40 cm clamp on the flat).

A catch-up step is a visible lift (an arc), so it ends the window. The frame on which a straight-leg step starts still
counts, because that frame's output is still the pin.

That frame is where the merged build's first MINIMAL smoke failed (exit 10): 6.6 cm on the stairs up. The stairs-up
screenshot is a 0.18 s frame (PNG encode) in a run at about 300 fps, so the hips moved 35 cm in one frame, the pinned rear
leg went straight, and on the step's first frame the hips no longer dropped for that foot. Since `3378a7c` the hips still
reach the pin on that frame. PlayMode `LongFramesOverTheCourse` puts a 0.19 s or 1/3 s frame about every 0.38 s over the
whole course at 60 and 240 fps; without the fix it measured 4.43 cm (HIGH, 240 fps, 1/3 s), with it 0. What is left in the
smokes (3.0 to 3.2 cm on LOW and MINIMAL, the same stairs-up frame) is where the needed drop passes the 40 cm pelvis
clamp.

## Player smokes: `player-walk` on 4 tiers (real input)

The route drives the player only through Input System device events (`InputSystem.QueueStateEvent` on the keyboard and
mouse): idle with a mouse look, walk (W), jog (Caps Lock), sprint (Shift), stop, a 180 degree turn (S from standing) and
a walk back, a 90 degree turn (D), then the course: ramp up, plateau, ramp down, stairs up, landing, stairs down. It fails
(exit 10) when a contact window or a pinned stance drifts more than 5 cm, when the player does not get over the course,
or when a gait or a turn in place did not happen.

| Tier | Contact windows | Worst drift (cm) | Animation alone (cm) | Pinned stances / worst (cm) | Steps / let go (straight leg) | Walk / jog / sprint (m/s) | Max y / z (m) | Turn in place | Unfocused frames | Frame p50 / GPU p50 (ms) |
|---|---|---|---|---|---|---|---|---|---|---|
| HIGH | 96 (21 let go) | 0.00 | 36.88 | 111 / 0.00 | 47 / 36 (29) | 1.95 / 3.00 / 4.55 | 2.16 / 66.5 | yes | 0 / 7897 | 4.35 / 1.13 |
| MEDIUM | 96 (16 let go) | 0.00 | 37.68 | 111 / 0.00 | 42 / 31 (24) | 1.95 / 3.00 / 4.55 | 2.16 / 66.5 | yes | 0 / 8187 | 4.43 / 0.89 |
| LOW | 96 (20 let go) | 3.22 | 37.08 | 112 / 0.00 | 48 / 35 (28) | 1.95 / 3.00 / 4.55 | 2.16 / 66.5 | yes | 0 / 10871 | 3.17 / 0.58 |
| MINIMAL | 95 (20 let go) | 3.01 | 37.08 | 111 / 0.00 | 48 / 36 (29) | 1.95 / 3.00 / 4.55 | 2.16 / 66.5 | yes | 442 / 11293 | 3.10 / 0.45 |

- "Animation alone" is the same window measured on the animated pose before IK: what the feet would do without locking.
- "Let go" counts windows in which the pin let go at some point (followed by a catch-up step).
- Records: `smoke/<tier>.player.json` (the route's own summary, also under `player` in `results.json`),
  `smoke/<tier>.results.json` (frame timing, memory, counters), `smoke/high.player-trace-every6th.csv` (pose, speed,
  playback rate, contact curves, pelvis per frame, every sixth row).
- Each of the 14 shots costs one 170–200 ms frame (PNG encode on the main thread). Those are the frames over 33 ms in
  `results.json` (the timed window holds 2 or 3 of them). The stairs-up one is the frame behind LOW's and MINIMAL's 3 cm.
- The MINIMAL run lost the window focus for 442 frames to another job's window and still passed: since commit `d26fffd`
  the route keeps the input devices live without focus (see "Problems found and fixed").
- The frame p50 is about 0.7 ms higher on HIGH and MEDIUM than on the pre-merge build (`d26fffd`: 3.66 and 3.69 ms); the
  GPU p50 is unchanged (1.15 and 0.86 ms then).

### Every screenshot was read

[high-shots.jpg](smoke/high-shots.jpg), [medium-shots.jpg](smoke/medium-shots.jpg), [low-shots.jpg](smoke/low-shots.jpg),
[minimal-shots.jpg](smoke/minimal-shots.jpg): look, idle, walk, jog, sprint, stop, stop settled, turn 180, turn 90, turn
settled, ramp up, ramp down, stairs up, stairs down.

- Where the feet are in view they are on the ground in every stance shot, on the flat, on the ramp up and on the treads;
  no visible foot sinks into a ramp or a riser. The ramp-down shot is taken at the crest and the stairs-down shot on the
  landing edge, so the descent itself is behind the edge from the chase camera.
- The look shot shows the camera orbit from the mouse (the grid turns, the player does not). The turn shots show the body
  turned over planted feet, and the stop-settled and turn-settled shots show the feet back under the hips.
- MINIMAL's shadow is soft and blobby (its shadow resolution); that is U2/U3's look, not locomotion.
- The tiers look the same apart from shadow softness; the foot IK quality difference (one or two rays) is not visible
  at chase-camera distance on this course.
- Known look issue at the time (fixed by the stair gait, see the follow-up below): on the stairs the hips sat low (pelvis
  24–33 cm down on average). The flat walk clip has a 0.81 m step, which spans three 0.28 m treads, so the rear foot was
  planted up to three risers below the front foot and the legs bent deeply.

## Against the browser build's walking shots

The browser's own shots of this player (r7-7b-2 "walk") show it standing, so a mid-stride reference was captured from
the browser with `tools/character/browser-walk-shots.mjs` (copied into an OpenCity checkout at `9e43a27b` and run through
`gpu-run.mjs --local`, farm job `jmxhth2jg4ae9` on the 3080 Ti, 1600x900, HIGH and MINIMAL). Real keys through the game's
own input on a straight downtown sidewalk, the game's own chase camera at its neutral view (yaw behind the player, pitch
0.17), shots while the keys are held. Records: [compare/browser-walk.json](compare/browser-walk.json).

[compare/compare-high.jpg](compare/compare-high.jpg) puts them over the Unity HIGH smoke shots (both cropped to the same
part of the frame): idle, walk, sprint, stop, stop settled, turn 180 and turn settled.
[compare/browser-minimal.jpg](compare/browser-minimal.jpg) is the browser at MINIMAL.

- **Same:** the camera (boom, shoulder offset and pitch put the player at the same size and place in the frame), the
  character and its textures, the clips (stride, arm swing and lean of walk and sprint), and the speeds: the browser's
  own pose reads 1.95 m/s walking and 4.55 m/s sprinting, as the Unity route measures.
- **Different on purpose:** pressing S from standing, the browser turns the body round at once and walks toward the
  camera (yaw 3.14 at the first shot, already at 1.95 m/s); Unity turns in place over planted feet first (the lane's
  turn-in-place item), then walks. Unity's jog (Caps Lock, 3 m/s) has no browser counterpart.
- **Not comparable here:** in the browser the HUD's objective panel covers the feet at this camera, so foot contact can
  only be judged in the Unity shots. The browser's HIGH sprint ran into a bus shelter on this sidewalk (speed 0 at the
  third sprint shot); the first two sprint shots are mid-stride.
- The first capture moved the mouse after the pointer lock, which pitched the browser camera to its upper clamp and made
  the framing look different; the script now starts from the game's neutral view.

## Editor tests

- **PlayMode** `PlayerLocomotionTests` ([editor/playmode.txt](editor/playmode.txt)): the gaits on the flat, the turn in
  place on all 4 IK qualities at 60, 15 and 3 fps, a 1/3 s frame walking out of a turn on all 4 qualities, the ramps
  and stairs on all 4 qualities at 60 and 30 fps, and long frames over the course (above). Every test asserts both drift
  measures ≤ 5 cm per segment. The full PlayMode (43) and EditMode (32) suites pass at `18fd62b`. The `[contact]` and
  `[drift]` lines print with the editor's locale (a decimal comma).
- **EditMode** `PlayerAssetsTests` and the rest of the EditMode suite ([editor/editmode.txt](editor/editmode.txt)): the
  Avatars are valid Humanoids, the clips carry loop flags and contact curves that follow the stance windows, the blend
  tree's gaits sit at their speeds, the gait rate keeps planted feet still at the clip speeds, the prefab has the motor
  and the foot IK, and the stub course heights are right.
- [editor/player-assets-build-log.txt](editor/player-assets-build-log.txt): what `Ci.BuildPlayerAssets` made.

## Problems found and fixed in this lane

- **The pinned-frames drift measure could not see slides.** See above.
- **Smoke input was dropped when the window lost focus.** The Input System's default background behaviour disables the
  keyboard and mouse when the player window loses focus, and drops the queued events. On a shared GPU machine another
  job's window can take the focus: a MINIMAL run never moved and a MEDIUM run stopped at z 13 m. The route now sets
  `backgroundBehavior = IgnoreFocus` and `runInBackground`, and records unfocused frames. The events still go through the
  whole Input System path. Other routes that drive input (U1's `city-rebase`) have the same exposure.
- **Long frames.** A farm machine once ran the LOW and MINIMAL smokes at 3 fps for seconds. The turn-in-place and
  long-frame tests run at 15 and 3 fps and with a single 1/3 s frame, and a step that starts and ends inside one long frame
  is a new plant, not a slide.

## Follow-up: the city walk, the stair gait and ramp re-stepping (2026-12-10)

Records are in [`followup/`](followup/). The player is IL2CPP, built with the city from `lane/u7a-locomotion` at
`e6b1fa0` (origin/main merged in) by unity-run job `umxi0vsn01caa` (`win64-e6b1fa0287.zip`, 91 MB). The 8 smokes
(`player-city` and `player-walk` on 4 tiers) ran as farm jobs on the 3080 Ti, one at a time, headless through gpu-run (its default
`--offscreen`), at 2560x1440 on D3D12. The command is the one above, with `--smoke player-city` for the city. The jobs:

| Tier | `player-city` | `player-walk` |
|---|---|---|
| HIGH | `jmxi2h2sx7966` | `jmxi2hzxfe42a` |
| MEDIUM | `jmxi2j6710fbd` | `jmxi2k3tl34a8` |
| LOW | `jmxi2mw1re86d` | `jmxi2dck5d74a` |
| MINIMAL | `jmxi2ledca06e` | `jmxi2fqt4e470` |

Six runs were made twice, and the records here are the second runs:

- City and stub HIGH and MEDIUM, and city LOW during its load, first overlapped another lane's editor build on the same
  PC. City HIGH had a frame p50 of 40 ms, and city LOW took 46 s to dress its tiles. They were rerun alone.
- The farm first sent city MINIMAL to another machine (the RTX 5090). It was rerun on the 3080 Ti with `--local`.

### The city walk (`player-city`)

`player-city` loads `CityBoot` and streams every tile, then waits for U2's look to dress the 12 core tiles. It puts the
player on the browser's walking spot: the downtown-street sidewalk spawn, heading south. Real keys only:

1. idle;
2. walk south along the sidewalk;
3. step down the 16 cm kerb onto the zebra of street u2, cross, and step up the far kerb;
4. sprint;
5. release until the speed is under 0.05 m/s (a real stop), then settle;
6. turn 180 degrees (S from standing);
7. on the plaza in front of the Wren Corner Market: a short walk and a stop.

Both kerbs are also filmed side on at 30 fps. The route fails on drift over 5 cm, no step down onto the crossing or
back up, no sprint, no stop, or no turn in place.

The imported city has no stair flights: its colliders are road, sidewalk, median, building and ground, so its only
steps are kerbs. Flights are covered on the stub (below).

| Tier | Contact windows (let go) | Worst drift (cm) | Animation alone (cm) | Pinned stances / worst (cm) | Steps / let go (straight leg) | Kerb: lowest y on the crossing / y after the far kerb (m) | Stop / plaza stop (s) | Tiles dressed, load (s) | Frame p50 (ms), frames over 33 ms |
|---|---|---|---|---|---|---|---|---|---|
| HIGH | 64 (1) | 0.01 | 36.9 | 79 / 0.01 | 9 / 2 (1) | 0.02 / 0.18 | 0.13 / 0.06 | 12/12, 0.40 | 5.34, 4 |
| MEDIUM | 64 (1) | 0.01 | 31.7 | 79 / 0.01 | 9 / 2 (1) | 0.02 / 0.18 | 0.13 / 0.06 | 12/12, 0.49 | 7.20, 4 |
| LOW | 64 (1) | 0.01 | 37.3 | 79 / 0.01 | 9 / 2 (1) | 0.02 / 0.18 | 0.13 / 0.06 | 12/12, 0.47 | 5.57, 4 |
| MINIMAL | 64 (1) | 0.01 | 37.1 | 79 / 0.01 | 9 / 2 (1) | 0.02 / 0.18 | 0.13 / 0.06 | 12/12, 0.45 | 3.80, 4 |

- **Drift.** The worst contact window moves 0.01 cm on every tier; the same windows on the pose before IK move 32 to
  37 cm.
- **Kerbs.** The player drops to 0.02 m on the crossing and is back at 0.18 m after the far kerb (sidewalk 0.16 m plus
  the capsule's skin).
- **Stops.** Unity stops 0.13 s after the key is released, and 0.06 s on the plaza after its short walk. The
  browser stops in 0.14–0.20 s (`city/browser-walk.json`).
- **Let-go steps.** Pins let go 2 times per run (once from a straight leg), and 1 contact window per run lets go. That
  window starts in the sprint and runs into the stop, and `letGoLead` files it at its 1.5 s cap: the foot let go while
  the player was coming to a stand, not in a walking stance. Before this follow-up, the HIGH run at `e8b7762` let go 14
  times.

**The browser on the same route.** `tools/character/browser-walk-shots.mjs` was copied into an OpenCity checkout at
`9e43a27b` (the parity reference) and run through `gpu-run.mjs` as farm job `jmxhziyiv8eb0` on the 3080 Ti: 1600x900, 4
tiers, every check passed. It uses the same spot, keys and shot names, with these settings:

- the HUD, objective panel and minimap hidden;
- no traffic, crowd or animals;
- noon and a clear sky.

Its "stop" shot waits until the speed reads 0 (0.14 to 0.20 s after the release), and the position does not change
between "stop" and "stop-settled", so it is a real stop.

[city/sbs-high.jpg](followup/city/sbs-high.jpg), [sbs-medium](followup/city/sbs-medium.jpg),
[sbs-low](followup/city/sbs-low.jpg) and [sbs-minimal](followup/city/sbs-minimal.jpg) put browser | Unity side by
side for each of the 18 poses. Every row was read.

- **Same:**
  - the place, kerb and crossing in every pose: the same tree, signal pole and zebra, and the market front on the plaza;
  - the player's size and place in the frame while walking;
  - the gait at walk and sprint;
  - the stride on the zebra and over the kerbs.
- **Different:**
  - The browser has parked cars and passers-by on this street (the run turns traffic and the crowd off, but parked
    cars and a few walkers stay). Unity has neither yet: those are U6 and U7b.
  - After the stop, the browser's chase camera closes in on the standing player (on MINIMAL it is still close at the
    turn shots). Unity's keeps its walking distance.
  - The turn differs on purpose. The browser turns the body at once and is already walking toward the camera at
    "turn-180". Unity turns in place over planted feet, so its "turn-180" is mid-turn. Both face the camera at
    "turn-settled".
  - Unity's look trees have no colliders, so its chase camera would not pull in for a trunk. No shot on this route
    has a trunk between the camera and the player, in either build.
- **Kerb sequences.** [city-high-kerb-down](followup/sequences/city-high-kerb-down.jpg) shows one clean step off the
  kerb, with the lead foot landing on the road (frame 23) and no dip of the hips. In frames 7–10 a pole is in front of the body,
  but the feet stay in view. [city-high-kerb-up](followup/sequences/city-high-kerb-up.jpg) shows a long double-support
  stride across the kerb (the rear foot still on the road), then walking on the sidewalk.

### The stair gait (stub, `player-walk`)

| Tier | Contact windows (let go) | Worst drift (cm) | Pinned stances / worst (cm) | Steps / let go (straight leg) | Ramp up: windows let go | Straightest stance leg: stairs up / stairs down / whole run | Treads per foot step up / down | Ball on the tread, up / down (cm from its near edge) | Toe / heel under the tread line, stairs up / down (cm) | Frame p50 (ms) |
|---|---|---|---|---|---|---|---|---|---|---|
| HIGH | 111 (7) | 0.00 | 133 / 0.00 | 60 / 21 (12) | 3 of 10 | 0.928 / 0.849 / 0.975 | 2,2,2,2,2,2,2,1 / 1,2,2,2,2,2,2,2 | 16-16 / 24-24 | 1.8, 0.0 / 0.0, 0.0 | 3.49 |
| MEDIUM | 111 (7) | 0.00 | 132 / 0.00 | 59 / 21 (12) | 3 of 10 | 0.928 / 0.850 / 0.975 | 2,2,2,2,2,2,2,1 / 1,2,2,2,2,2,2,2 | 16-16 / 24-24 | 1.7, 0.0 / 0.0, 0.0 | 3.47 |
| LOW | 111 (10) | 0.00 | 133 / 0.00 | 61 / 24 (15) | 6 of 10 | 0.928 / 0.851 / 0.970 | 2,2,2,2,2,2,2,1 / 1,2,2,2,2,2,2,2 | 16-16 / 24-24 | 1.8, 0.0 / 0.0, 0.0 | 3.41 |
| MINIMAL | 112 (9) | 0.00 | 134 / 0.00 | 58 / 21 (13) | 5 of 10 | 0.928 / 0.851 / 0.970 | 2,2,2,2,2,2,2,1 / 1,2,2,2,2,2,2,2 | 16-16 / 24-24 | 1.8, 0.0 / 0.0, 0.0 | 2.91 |

- **Tread by tread.** Every foot step on a flight lands on a tread. The motor slows the walk on a flight to two treads
  (0.36 m up, about 0.56 m along) per foot step, at the walk clip's cadence, and FootIK plans each swing onto a safe tread
  span. The first step down and the last step up take one tread.
- **Hip to foot.** On the flights the straightest stance leg is 0.928 leg lengths going up and 0.85 going down. In
  the whole run it is 0.970 to 0.975 (on the flat landing). The route fails above 1.0.
- **No toe in a step edge.** Heels never go under the tread line, and nothing goes under it going down. Going up, the
  sole line's toe tip reads 1.7 to 1.8 cm under while the heel is raised: this is the line model, which reads 8.8 to
  11.1 cm on the flat walk for the same reason. The side-on frames show no toe in a riser or a nosing.
- **The stairs-down chase shot shows the descent.** The camera pitches down from the landing, and the player steps
  down onto the top treads, which are in view in front of its feet
  ([stub/high-shots.jpg](followup/stub/high-shots.jpg), last row).

### Sequence sheets, read frame by frame (24 consecutive frames at 30 fps, fixed side camera)

- [stub-high-stairs-up](followup/sequences/stub-high-stairs-up.jpg): a real climb. The knee lifts the swing foot over
  the nosing, the foot lands two treads up, and the rear heel rises before toe-off. The torso stays upright. No
  shuffle.
- [stub-high-stairs-down](followup/sequences/stub-high-stairs-down.jpg): it steps down tread by tread, with each lead
  foot placed on a lower tread while the rear foot holds. **Honest look issue:** the knees stay bent the whole way
  (the straightest stance leg is 0.85), so the descent reads crouched, nearly a squat, rather than a stance leg
  straightening over each step. Taking two treads (36 cm) per step makes this worse.
- [stub-high-ramp-up](followup/sequences/stub-high-ramp-up.jpg) (and
  [stub-minimal-ramp-up](followup/sequences/stub-minimal-ramp-up.jpg)): discrete steps. The rear heel rises late in
  stance and the foot then swings through. The stride is long: for about 5 frames (0.17 s) both feet are down with
  the rear leg stretched back, but the rear foot stays planted until it swings. No foot lifts and sets down again
  within a stance. See "Ramp re-stepping"
  below for what the numbers say.
- [stub-high-turn-in-place](followup/sequences/stub-high-turn-in-place.jpg): the body turns about 180 degrees over
  0.8 s. The hips turn first over planted feet, then two or three pivot steps lift each foot about 7 cm and set it
  down turned, with no drift. No shuffle.
- MINIMAL's sheets show the same gait as HIGH's (`sequences/stub-minimal-*.jpg`).

### Ramp re-stepping

Before this follow-up, the rear foot on the 15 degree ramp up often let go of its pin before the clip lifted it. Its
leg went straight, and the catch-up step re-placed it: 4 of 11 ramp stances in PlayMode, and 7 of 10 in the HIGH smoke
at `e8b7762`. The fix (`627342e`): walking, a pinned foot whose leg would go straight first raises its heel about the
ball, up to 25 degrees, which keeps the ankle in reach. Only past that does the pin let go. The hips also sit 2.5 cm
higher on the ramp.

- **PlayMode** (`RampsAndStairs`): at 60 fps no ramp stance lets go, on any quality. At 30 fps, 3 of 11 let go on
  MEDIUM and HIGH. `LongFramesOverTheCourse` at 240 fps: 1 to 4 of 10 or 11.
- **Smokes (about 290–340 fps):** 3 of 10 ramp stances let go on HIGH and MEDIUM, 6 on LOW and 5 on MINIMAL (7 of 10
  on HIGH at `e8b7762`).
- **`letGoLead`** (new in `4c37ca9`) records, for each let-go, how long before the clip's own lift it came:
  - every ramp let-go: 5 to 9 ms, which is 2 or 3 frames at the smokes' rate;
  - the one let-go on the flat course: 7 ms;
  - the one on the landing at the top of the flight: 51 to 113 ms;
  - the one in the stop: the 1.5 s cap, as the player stands.
- **Verdict: no shuffle.** The ramp let-gos are a toe-off 2 or 3 frames early, not a re-step: no foot sets down again
  within a stance. The 30 fps sheets of HIGH and MINIMAL show discrete steps. The count is left as it is (below).

### Also fixed in this follow-up

- **Shots no longer crouch the player.** A screenshot's PNG encode is a 0.17–0.33 s frame. The frame after it moved the
  player up to 0.65 m with its feet pinned, and the hips dropped to the 40 cm clamp in the next shot (seen in walk and
  sprint shots). The frame after a shot now advances by a normal frame's time.
- **Kerbs.** The capsule rides a kerb edge on its round bottom over about 5 frames. The flat pelvis used to drop once
  for the feet and again with the root (8 cm under standing on kerb-down). It now keeps its height in the world while
  the root moves and the ground under it does not.
- **Straight-leg catch-up steps** start from the foot's output rotation (with its heel rise), not the one it was
  pinned with.
- **A tapped S turns all the way round:** a turn in place now finishes after the key is released (PlayMode
  `TapTurnsRound`).
- The kerb sequences film from the left. From the right, the signal pole hid the step off the kerb itself.

### Editor tests

PlayMode 47 of 47 and EditMode 37 of 37 pass at `e6b1fa0` ([editor/playmode.txt](editor/playmode.txt),
[editor/editmode.txt](editor/editmode.txt)). The stair cases in PlayMode measured the following, on all 4 qualities at
60 and 30 fps:

- rise per foot step 36 cm (two treads);
- the ball lands 16 cm into the 28 cm tread going up, and 20–24 cm going down (measured from the tread's near edge in
  the walking direction);
- the straightest stance leg is 0.961.

### Left

- **Stairs-down look** (done in [Follow-up 2](#follow-up-2-walking-down-stairs-ramp-stride-kerb-framing-2026-12-11)). The descent is crouched (above). The likely fix is to let the stance leg straighten on the
  upper tread while the swing foot reaches down (a stance-side hip target instead of the tread-middle line), and to
  take one tread per step going down.
- **Ramp let-go count.** 3 to 6 of 10 ramp stances let go 5 to 9 ms before the clip's lift. It does not show, but the
  count would read 0 if a pin whose clip contact is already falling waited for the lift instead of letting go.
- **City extras** for later lanes: parked cars and walkers (U6, U7b), and the chase camera's close-in after a stop (a
  camera parity item).

## Follow-up 2: walking down stairs, ramp stride, kerb framing (2026-12-11)

In the first follow-up's stairs-down sheet the player looked like it was crouch-walking. The knees stayed bent all the
way down the flight, and the straightest stance leg was 0.85 of the leg (hip to ankle over thigh plus shin). This pass
makes the descent look like walking down stairs. It also shortens the stride up a ramp and reframes the kerb
sequences. Records are in [`stairs/`](stairs/).

### The reference: how people walk down stairs

Normal adult stair descent is foot over foot. Each foot moves two treads, from one tread above the other foot to one
tread below it, and the body drops one tread per footfall. The stair gait studies (McFadyen and Winter 1988, Riener et
al. 2002, Protopapadaki et al. 2007) describe each step like this:

- **Reach and land.** The leading foot reaches forward and down to the next tread with a nearly straight knee (10–20
  degrees of bend, about 0.98–0.99 of the leg). It lands on the forefoot.
- **Take the weight.** The heel lowers and the knee gives to 30–40 degrees (0.94–0.97 of the leg) as the weight comes
  on.
- **Hold, then lower.** That leg stays fairly straight while the body passes over it. Then it bends to 60–90 degrees
  (0.71–0.87 of the leg) to lower the body while the other foot reaches down past it.
- **Push off.** The trailing leg lifts off with a strongly bent knee.
- **Trunk and head.** The trunk leans about 5–10 degrees forward, and the head is bent to watch the treads.
- **Centre of mass.** It stays roughly level in early single support and drops in late single support and double
  support. The descent is stepwise, one tread per footfall.

Step-to, with both feet on every tread, is the cautious gait of someone unsure, carrying something, or impaired. It is
not the normal gait.

Going up, the knee is at about 60 degrees at contact and straightens to about 10–15 degrees at push-off. Up a 15
degree slope, people walk about 20% slower and take about 10% shorter steps.

No stair clip is used. The open clips this project reuses (the browser's procedural set, GameSystems
`extensions/avatar/clips.js`: walk, run, walk back, strafe) have no stair gait. The descent is procedural instead,
built on the walk clip in `FootIK`. There is no new asset, so there is no ledger entry.

### What changed

Commits `7213ac2`, `52d1405`, `5ef0996` and `3d03cbc`:

- **Hips follow the feet going down** (`FootIK.StairDownPelvis`, on when the flight is walked down):
  - Height: as high as the lowest planted leg allows at 0.955 of its length, so the stance leg straightens as the
    weight comes on. No higher than the walk's own height over the highest planted tread.
  - Swing: a swinging foot on its way down keeps the hips within 0.985 of the leg, so the hips drop through the swing,
    one tread per footfall.
  - Climb speed: no faster than 3 cm/s while the body passes over the stance foot (level, not vaulting), or 35 cm/s out
    of a crouch.
  - Smoothing: in the world, not against the root, which rides the nosings.
- **The landing heel lowers** as the weight comes on (120 degrees/s), and the swing reaches down from 15% of the swing.
- **Lean and look:**
  - The body pitches 5 degrees forward going down a flight and 7 degrees going up. The pitch scales with speed, so the
    player stands upright.
  - The head looks 1.6 m ahead at the flight's height, with weight 0.45 going down and 0.25 going up.
  - Trunk and head together lean about 9 degrees forward going down.
- **Slopes:**
  - The walk slows by 0.8 times the grade going up (0.78 on the 15 degree ramp) and by 0.3 times the grade going down.
  - On the 15 degree ramp that is 1.95 to 1.54 m/s. The blend's stride goes from 1.62 to 1.44 m (step 0.81 to 0.72 m).
- **Swing over a ramp.** The swing foot's height was eased toward the ground under it. That lagged 3 cm behind a 15
  degree ramp, so the toe scraped up the ramp through the whole swing and both feet looked planted.
  - The ramp's rise under the moving foot is now carried at once. Only a jump (a ray crossing a step edge) is eased.
  - A foot in the air is kept within 0.99 of the leg from its hip. Before, up the ramp, the rear foot lifting off was
    pulled to 1.06 of the leg, past straight.
- **Turning round on a flight.** A MEDIUM smoke found this: a focus change jumped the mouse and swung the camera round
  on the stairs. The hips sank to the 0.4 m drop limit over the foot left behind. Three changes fix it:
  - **Re-planning.** A planned stair step whose target is now behind the travel is re-planned, but only once the body
    has turned round since the step was planned.
  - **Catch-up steps.** A planted foot that the hips could only reach by dropping more than 0.3 m steps to beside the
    body. Only one foot does this at a time.
  - **Timing.** The step is timed to the clip's lift when that comes within 0.55 of a cycle. Otherwise it is a quick
    catch-up step.
  - PlayMode `StairsTurnBack` turns round mid-flight on all 4 qualities at 30 fps, straight and at 40 degrees.
- **Step-to as an option** (`PlayerMotor.stairDownStepTo`, off). Going down, each foot steps one tread, both feet land
  on every tread, and the walk goes at half the speed.
- **Kerb sequences** are framed on the kerb edge.
  - They start 1.1 m before it. The fixed side camera aims at the edge, 0.78 m above the sidewalk, from 3.8 m.
  - Before, the camera aimed ahead of the player, and the step down was at the frame's edge.
- **Stair sequences** are 36 frames (1.2 s, about three steps).

### Measured: the stance leg going down (PlayMode pose traces)

`PlayerLocomotionTests.RampsAndStairs` writes a trace of the final pose (after IK) every frame, to
`test-results/pose-trace-<quality>-<fps>.csv`. The 240 fps traces come from `LongFramesOverTheCourse`.

- Leg length is hip to ankle over thigh plus shin, so 1 is straight.
- For each pinned stance on the down flight, the table gives three things: the straightest the leg gets, its length at
  landing, and its length at take-off.
- Trunk pitch is the line from hips to neck, measured forward of vertical.

The 4 qualities agree to within 0.002.

| Stairs down | Straightest stance leg | Median stance's straightest | First stance | At landing (mean) | At take-off (mean) | Trunk pitch |
|---|---|---|---|---|---|---|
| Before (`e195301`), 60 fps | 0.830–0.835 | 0.823–0.827 | 0.778–0.783 | 0.82 | 0.69 | 0.7° |
| Before, 30 fps | 0.816 | 0.800 | 0.784 | 0.80 | 0.68 | 0.7° |
| **Now, 60 fps** | **0.980** | 0.962–0.964 | 0.934 | 0.961 | 0.875 | 9.2° |
| **Now, 30 fps** | **0.974** | 0.961–0.962 | 0.934–0.936 | 0.958 | 0.874 | 9.1° |
| Now, 240 fps | 0.976 | 0.952 | 0.887 | 0.930 | 0.828 | 9.0° |
| Step-to (HIGH, 60 fps) | 0.962 | 0.913 | 0.958 | 0.882 | 0.831 | 7.6° |

Against the reference:

- The leg lands at 0.96, a knee of about 30 degrees, after a reach at 0.98.
- It holds at 0.96–0.98 while the body passes over it.
- It leaves at 0.87 (about 60 degrees), lowering the body onto the next tread.
- The trunk leans about 9 degrees.
- The hips are level over the stance foot and drop through each swing, one tread per footfall. Each foot moves two
  treads (36 cm) past the other.

Before, the leg never got past 0.84 and left at 0.69 (about 92 degrees), with the trunk upright.

On the flights, hip to foot stays under 1.0:

- **Planted feet:** at most 0.980 going down and 0.930 going up.
- **Swinging feet:** at most 0.981 going down at every frame rate. Going up, the swinging foot reaches at most 0.950
  at 30 and 60 fps.
- **One exception (left below):** at 240 fps, the PlayMode test stalls for 0.34 s at the start of the up flight. After
  that stall, the swing foot reaches 1.04 for 83 ms.

PlayMode fails above 1.0 for any planted foot.

**Foot over foot against step-to.** Step-to makes 17 stances on the flight instead of 8 and takes twice as long. Its
straightest leg is 0.962, but its median stance only reaches 0.913. Its legs go down to 0.58 at take-off, a deep knee
bend from lowering 18 cm onto a bent leg with both feet together. On the sheet
([pose/high-stairs-down-stepto.jpg](stairs/pose/high-stairs-down-stepto.jpg)) it reads as cautious, not as walking.
Foot over foot matches the reference and stays the default. Step-to is kept as an option, for a slow or carrying
state later.

**Stairs up** gained a little from the same work:

| Stairs up | Straightest | Median | Trunk pitch |
|---|---|---|---|
| Before, 60 fps | 0.908–0.912 | 0.889–0.893 | 0.7° |
| Now, 60 fps | 0.928–0.929 | 0.920 | 8.5° |

The gait itself is unchanged: two treads per foot step, with the knee lifted over the nosing.

**Ramp up 15 degrees** (HIGH, 60 fps, rootZ 38.5–42.5 m):

| | Before | Now |
|---|---|---|
| Speed | 1.95 m/s | 1.54 m/s |
| Stride (two steps) | 1.62 m | 1.44 m |
| Swing toe, lowest over the ramp | -1.5 cm (scrapes) | 3.1 cm |
| Free leg, longest | 1.073 | 1.016 (1.027 at 30 fps) |
| Both feet pinned | 18% | 21% |
| Both feet on the ground, by eye (30 fps) | 53% (runs of 5 and 8 frames) | 39% (runs of 4 and 7 frames; 22% on the flat) |

With both feet pinned, double support is 3 frames at 30 fps, which is normal for walking at 1.54 m/s. By eye it is
longer, because the landing foot glides at ground level before its contact (see the sheets below). MINIMAL has no foot tilt, by tier
design. Its flat foot puts the toe bone under the slope line even when planted (-2.8 cm on average), and the swing toe
dips to -7.1 cm at 60 fps (it was -9.2 cm before). LOW casts no ball ray (MEDIUM and up do), and its lowest is -3.6 cm
(it was -4.4 cm).

**Turning round mid-flight** (`StairsTurnBack`, 4 qualities, straight and at 40 degrees, 30 fps):

- The lowest the hips get is 29 cm under the root. Before the fix it was 40 cm, which is the clamp.
- The straightest stance leg is 0.971 or less.
- Drift is 0.
- No frame has both feet in the air.

### Player smokes (`player-walk` and `player-city`, real input, 4 tiers)

The player is IL2CPP, built with the city from `lane/u7a-locomotion` at `4c48c96`. That is `3d03cbc` with origin/main
merged in, which changed docs only. The build was unity-run job `umxia0a4o1acf` (`win64-4c48c966b9.zip`, 92 MB). The 8
smokes ran through gpu-run, one at a time, headless, at 2560x1440 on D3D12. All exit 0. Records are in
[`stairs/stub/`](stairs/stub/) and [`stairs/city/`](stairs/city/).

| Run | Exit | Worst contact drift (cm) | Straightest stance leg: stairs down / up / run | Stairs hip-to-foot max | Ramp-up windows let go | Frame p50 (ms) | Farm job | GPU |
|---|---|---|---|---|---|---|---|---|
| walk HIGH | 0 | 0.00 (110 windows) | 0.974 / 0.933 / 0.974 | 0.974 | 1 of 11 | 15.9 | `jmxic7qb0288f` | 3080 Ti |
| walk MEDIUM | 0 | 0.00 (114) | 0.977 / 0.931 / 0.977 | 0.977 | 1 of 11 | 4.6 | `jmxicpt8yb82f` | 3080 Ti |
| walk LOW | 0 | 0.00 (106) | 0.974 / 0.889 / 0.974 | 0.974 | 0 of 11 | 14.8 | `jmxicrhhk5ba1` | 3080 Ti |
| walk MINIMAL | 0 | 0.00 (115) | 0.978 / 0.931 / 0.978 | 0.978 | 4 of 11 | 3.6 | `jmxicgmac9589` | 3080 Ti |
| city HIGH | 0 | 0.01 (62) | – / – / 0.974 | – | – | 18.2 | `jmxicwlk2a2e4` | 3080 Ti |
| city MEDIUM | 0 | 0.01 (63) | – / – / 0.977 | – | – | 37.7 | `jmxidri6sbd99` | 3080 Ti |
| city LOW | 0 | 0.01 (66) | – / – / 0.974 | – | – | 21.4 | `jmxie1qio8f7e` | 3080 Ti |
| city MINIMAL | 0 | 0.01 (64) | – / – / 0.974 | – | – | 1.0 | `jmxid414h7459` | 5090 |

- **Gait in the smokes.** At the smokes' frame rates the stairs-down straightest stance leg is 0.974–0.978 (0.85 in
  the first follow-up). Hip to foot stays under 1.0 on every flight.
- **Frame times are not judged here.** The 3080 Ti runs shared the PC with other lanes' three Unity editor builds. That
  load put city p50 at 18–38 ms and stub HIGH and LOW at 15 ms. City MINIMAL ran on the 5090 at 1.0 ms. No run lost
  focus (0 unfocused frames).

### Sequence sheets, read frame by frame (30 fps, fixed side camera)

The sheets are in [`stairs/sequences/`](stairs/sequences/). Each one below was read against the reference above.

- [stub-high-stairs-down](stairs/sequences/stub-high-stairs-down.jpg) and
  [stub-minimal-stairs-down](stairs/sequences/stub-minimal-stairs-down.jpg), 36 frames each. **The player walks down
  the stairs.**
  - The leading foot reaches forward and down past the stance foot, toe first, and lands on the next tread.
  - The stance leg is nearly straight as the body passes over it. It then bends to lower the body while the rear heel
    lifts.
  - The trunk leans forward a little, and the head is bent to the treads.
  - There is no crouch. Compare the first follow-up's sheet, where the knees stayed bent all the way down.
  - MINIMAL reads the same, with the feet flat (that tier does not tilt them).
- [stub-high-stairs-up](stairs/sequences/stub-high-stairs-up.jpg) and
  [stub-minimal-stairs-up](stairs/sequences/stub-minimal-stairs-up.jpg): a climb. The knee lifts the swing foot over
  the nosing, and the trunk leans in.
  - Both feet stay on their treads for about 9 frames (0.3 s) per two-tread step. That is long, but it reads as
    effort, not a shuffle.
- [stub-high-ramp-up](stairs/sequences/stub-high-ramp-up.jpg) and
  [stub-minimal-ramp-up](stairs/sequences/stub-minimal-ramp-up.jpg): discrete steps with an upright trunk and a shorter
  stride than before. The rear leg no longer goes past straight.
  - **Honest look issue:** in one double support per stride, both feet still look down for 6–7 frames (0.2 s). In the
    other it is about 4 frames. This is less of a lunge than the first follow-up's 8 frames with the body pitched
    forward, but it is still visible.
  - The traces show the cause. The landing foot drops to ground level about 4 frames before its contact and glides
    there. The walk clip does the same on the flat (5 frames on one side against 2 on the other).
  - Feet visually on the ground on the ramp (HIGH, 30 fps): both feet 39% of the time, against 53% before and 22% on
    the flat.
- [city-high-kerb-down](stairs/sequences/city-high-kerb-down.jpg) and
  [city-minimal-kerb-down](stairs/sequences/city-minimal-kerb-down.jpg) (and kerb up): **the step is now mid-frame.**
  - Frames 19–26: the lead foot steps off the kerb onto the asphalt, the rear foot pushes off the paving, and the
    kerb face shows between them.
  - Kerb up, frames 16–23: the knee lifts the lead foot onto the paving.
  - The signal pole crosses the player only in frames 12–17, on the flat paving.

The chase-camera shots of every run were read too ([stairs/stub/](stairs/stub/), [stairs/city/](stairs/city/)
`<tier>-shots.jpg`). The player is upright on the flights and the ramp, steps down the top treads in the stairs-down
shot, and is unchanged in the city.

### Editor tests

PlayMode passes 56 of 56 at `3d03cbc` (job `umxi8ept60e77`) ([stairs/editor/playmode.txt](stairs/editor/playmode.txt)).
EditMode passes 37 of 37 (job `umxi88d686331`) ([stairs/editor/editmode.txt](stairs/editor/editmode.txt)). It ran on a
tree that differs from `3d03cbc` only in 8 runtime lines of `FootIK.cs`. EditMode checks the prefab and assets, which
those lines do not touch.

- PlayMode gained `StairsTurnBack` (8 cases).
- `RampsAndStairs` now also requires a straightest stance leg of 0.95 or more going down.
- The drift cases still read 0.00 cm worst on all 4 qualities.

### Left

- **Stairs up** is unchanged in gait. Its straightest stance leg is 0.93, and double support is long on the two-tread
  steps.
- **A swing foot after a long stall** (240 fps PlayMode, first frame after a 0.34 s stall on the up flight) reaches 1.04
  of the leg for 83 ms. It was the same before this pass (`r4`). The `swingReach` clamp covers free feet only; extending
  it to planned stair swings would close this.
- **Ramp double support by eye.** One double support per stride still looks 6–7 frames long, because the landing
  foot reaches ground level about 4 frames before its contact and glides. Next: keep the landing foot clear of an
  up-slope until its clip contact begins (a slope-scaled lift on the free foot that fades into the landing).
- **Ramp free foot** reaches 1.016–1.027 of the leg at lift-off.
- **MINIMAL and LOW ramp toe:** the swing toe bone dips 3.6 cm (LOW) to 7.1 cm (MINIMAL) under the slope line. MINIMAL
  does not tilt the foot to the ground and LOW casts no ball ray (tier design).
- **Ramp let-go count** and the **chase camera's close-in after a stop** (camera parity) carry over from the first
  follow-up.


## Follow-up 3: the ramps, stairs up, swings after a hitch (2026-12-11)

Follow-up 2 left three things. Up the ramp, the walk still read as a wide-stance lunge. Up the stairs, the stance was
crouched. After a long frame on the up flight, the swing foot over-reached. This pass fixes all three. Going down the
25 degree ramp turned out to need the same kind of work: long steps, a rear knee folded past a right angle, and the
hips climbing onto each stance foot. Records are in [`followup3/`](followup3/).

### What changed

Commit `fec4383`, in `FootIK`:

- **The ramp landing** (`UphillClear`, `SwingClearFade`, `SettlePin`). Up a slope, a foot in the air is lifted so its
  sole stays 7 cm over the rising ground at 15 degrees, scaled by the grade (`uphillSwingClear`; 4 cm in `fec4383`,
  7 cm in `e5c15dc`).
  - The lift fades in over 0.1 s after the foot leaves the ground. It fades out over the 0.1 s before the clip lands
    the foot, so the foot lands where the walk puts it.
  - The ball and toe never go into the slope once the foot is off the ground. MINIMAL, which does not tilt the foot,
    dipped its toe 2 cm into the ramp the frame before it landed.
  - The heel is left alone. The clip's right foot lands toe up with the heel low, and lifting the heel out of the
    ramp held the whole foot 10 cm up in a trial run.
  - A foot that lands above the ramp is pinned where the swing left it and lowered onto the ramp as the clip rolls it
    flat, the heel staying on the ground.
- **The rear leg up the ramp.** Through the clip's toe-off (its contact curve falling) the heel may rise up to 40
  degrees, not 25, to keep the ankle in reach. The straight rear leg waits for the clip's lift instead of letting go.
- **Stairs up, the hips follow the feet** (`StairUpHips`, `StairUpPelvis`, `stairUpFollowsFeet`).
  - The hips rise until the leading planted leg (the higher tread) is 0.965 of its length. They rise at most 0.6
    m/s, and no higher than the walk's own height over that tread plus 2 cm.
  - The trailing foot's heel rises (up to 40 degrees) to keep that leg within 0.98. Only past that do the hips wait
    for it.
  - Before, the hips followed the tread line, and both knees stayed bent through each double support.
- **Stairs up, the swing is put down from above** (`stairUpArc`, `stairUpPlace`). The swing foot is carried 9 cm over
  its tread and put down in the last fifth of the swing. Before, it hung 3–6 cm over the tread for the last 40% of the
  swing (about 5 frames at 30 fps), so it looked down well before the clip landed it.
- **Every foot in the air is kept in reach** (`KeepInReach`). Once the pelvis is set each frame, a free foot, a
  planned stair swing or a catch-up step is kept within 0.99 of the leg from this frame's hip. The old clamp covered
  free feet only, against last frame's hips, so a planned swing after a long frame reached 1.04.
- **Foot heights over the root.** The ball and ankle heights a pinned foot is set at on a tread or a ramp were
  measured from the floor. The controller's skin holds the root 2 cm over the floor, so every tread pin stood 2 cm
  high. They are now measured over the root, as the walk places the feet on the flat.
- **A ramp-down sequence** joins the stub route's sequences.

Commit `e5c15dc`, in `PlayerMotor` and `FootIK`:

- **Shorter steps on a slope** (`PlayerMotor.StrideScale`, `slopeUpStride` 0.55, `slopeDownStride` 0.65;
  `FootIK.WarpStride`). On a slope each foot's animated position is drawn toward the body along the travel, and the
  clip plays faster by the same factor, so a planted foot does not slide. That is 0.85 up the 15 degree ramp (steps
  0.71 to 0.61 m at the same 1.53 m/s) and 0.70 down the 25 degree ramp. People take shorter, quicker steps on a slope
  rather than the same steps slower.
- **Slower down a steep slope** (`slopeDownSlow` 0.3 to 1.0). Down the 25 degree ramp the walk is 1.04 m/s, about the
  slowest clean gait (`walk_slow`, 0.98 m/s), instead of 1.68 m/s.
- **The hips down a slope** (`downhillCrouch` 0.12, `downhillGrade` 0.47, `downhillRiseRate` 0; `Downhill`,
  `DownhillHips`). Down a slope the pelvis drops up to 12 cm (at 25 degrees, scaled by the grade) and the hips may not
  climb in the world while the player walks down. Before, they rose 6 cm onto each stance foot and fell onto the next.
- **The player prefab picks up new script defaults** (`Editor/Characters/PlayerPrefabDefaults`). The player prefab does
  not serialize most `FootIK` and `PlayerMotor` fields, so its import result carries the defaults the scripts had when
  it was last imported. Changing only a default keeps the scripts' type trees, so Unity never reimports the prefab, and
  a warm editor slot kept running the old values (the 4 cm lift ran on after the code said 7 cm). An
  `AssetPostprocessor` whose version is the runtime assembly's build id reimports the prefab whenever that assembly
  changes.

Commit `9b5bcbc` (tests only): the ramp-down climb check reads the hips where the IK pass put them. It added the last
IK pass's hip height to this frame's body height, so after a long frame the body's 8 cm drop read as a dip and the next
frame as a 6–7 cm climb. The hips bone in the pose traces climbs at most 0.5 cm on every run, hitched or not.

New PlayMode checks:

- `StairsUpHitch` walks up the flight with a 1/3 s frame every 0.38 s, at 60 and 240 fps on all 4 qualities. It fails
  above `StairLegLimit` (1.0) on any frame.
- `RampsAndStairs` and `LongFramesOverTheCourse` log the longest leg on every segment. They fail above 1.0 up the ramp
  and on both flights, and below a straightest stance leg of 0.95 going up.
- The same two fail if the hips climb more than 1 cm in the world down the 25 degree ramp (after its first 0.6 s), or
  (without long frames) if the pelvis drops more than 22 cm there. The long-frame runs now write pose traces too
  (`pose-trace-<quality>-<fps>-hitch<ms>.csv`).

### Measured (PlayMode pose traces)

Before is `3d03cbc` (follow-up 2). Now is `e5c15dc`, from the full PlayMode run's traces. Both on the ground by eye means
the frames where both feet are pinned, or within 1.5 cm (toe) and 3 cm (ankle) of their pinned height, as in follow-up
2. The 4 qualities agree unless a row says otherwise.

**Ramp up 15 degrees** (rootZ 38.5–42.5 m, 30 fps):

| | Before | Now |
|---|---|---|
| Speed | 1.53 m/s | 1.53 m/s |
| Step | 0.71 m | **0.61 m** |
| Both on the ground by eye, HIGH, MEDIUM, MINIMAL | 39% HIGH and MEDIUM (runs of 7 and 4), 28% MINIMAL (runs of 4) | **27%** (runs of 3) |
| The same, LOW | 28% (runs of 4) | 32% (runs of 3 and 4) |
| The flat walk, for reference | 22% HIGH, 18% LOW | 25% HIGH, 20% LOW (runs of 1–5) |
| Both feet pinned | 17 of 79 frames | 21 of 79 frames (more, shorter steps) |
| Landing foot's toe under 4 cm before it is pinned | 3–4 frames on every left landing | **0 frames** (it holds about 9 cm up until 2 frames before) |
| Longest leg, either foot, any frame | 1.016–1.027 | **0.988** (0.983–0.994 at 60 and 240 fps) |
| Pins let go before the clip lifts the foot | 1–4 of 11 in the smokes | **0 of 14** on every quality at 30, 60 and 240 fps |

**Ramp down 25 degrees** (from rootZ 49.5 m, 30 fps):

| | Before | Now |
|---|---|---|
| Speed | 1.68 m/s | **1.04 m/s** |
| Step | 0.74 m (0.50–1.01) | **0.42 m** (0.42–0.45) |
| Hips climb in the world between footfalls | 6.0 cm | **0.4 cm** |
| Pelvis under the walk's height, mean and lowest | 10.9 and 22.7 cm | 13.1 and 18.0 cm |
| Most folded pinned leg | 0.58 | **0.64** (MINIMAL 0.61) |
| Median stance's most folded | 0.60 | **0.66** |
| Longest leg, either foot, any frame | – | 0.973 (0.971–0.986 at 60 and 240 fps) |
| Pins let go before the clip lifts the foot | – | 0 of 12 |

The rear leg still folds to about 0.65 of its length (a knee of about 100 degrees) at its toe-off, while the front foot
is still in the air. With 0.42 m steps down a 25 degree slope the front foot lands about 20 cm below the rear one, so the
rear knee has to bend that far for the hips to reach the front foot. See [high-ramp-down](followup3/pose/high-ramp-down.jpg)
against [before](followup3/pose/high-ramp-down-before.jpg).

**Stairs up** (8 two-tread steps, 30 fps):

| | Before | Now |
|---|---|---|
| Straightest stance leg | 0.929 | **0.971** (0.971 at 60 fps) |
| Median stance's straightest | 0.916 | **0.965** |
| Weakest full stance's straightest | 0.875 | **0.951** |
| Both feet pinned, per step | 3 frames | **1 frame** (3 on the last step) |
| Both feet on a tread, per step | 4–5 frames | **1–4 frames** (21 frames on the flight, was 38) |

The last stance on the flight reads 0.831 because it runs past the segment's end onto the landing. The double support
depends on the phase at which the walk reaches the flight. Here the right foot takes the first tread. A trial run of
this pass that reached the flight at another phase pinned both feet 3 frames per step. The stance leg's straightness
did not change.

**A long frame on the up flight** (`StairsUpHitch`, 7 hitches of 1/3 s each, 4 qualities):

| | Before | Now |
|---|---|---|
| Longest leg after a hitch, 60 fps | 1.02–1.04 for 50–80 ms | **0.988**, 0 frames over 1.0 |
| The same, 240 fps | 1.04 for 83 ms | **0.990**, 0 frames over 1.0 |

**Stairs down** is otherwise unchanged. The straightest stance leg is 0.972 at 30 fps (0.974 before) and 0.981 at 60
fps (0.980). The median stance is 0.956–0.958 (0.961–0.964). The player now reaches the flight at a different phase,
after the slower ramp.

**Drift** stays 0.00 cm worst on every segment, quality and frame rate.

### Player smokes (`player-walk` and `player-city`, real input, 4 tiers)

The player is IL2CPP, built with the city from `e5c15dc` (unity-run job `umxiye5s2d131`, `win64-5311aca5e5.zip`, 127
MB). The snapshot differs from `e5c15dc` in docs only. `9b5bcbc` changes a test only, so the player runs the same code.
The 8 smokes ran through gpu-run, one at a time, headless, at 2560x1440 on D3D12. All exit 0. Records and shot sheets
are in [`followup3/stub/`](followup3/stub/) and [`followup3/city/`](followup3/city/).

| Run | Exit | Worst contact drift (cm) | Straightest stance leg: stairs down / up / run | Stairs hip-to-foot max | Ramp-up windows let go | Frame p50 (ms) | Farm job | GPU |
|---|---|---|---|---|---|---|---|---|
| walk HIGH | 0 | 0.00 (121 windows) | 0.976 / 0.974 / 0.976 | 0.976 | 0 of 13 | 1.00 | `jmxj09fqk53f5` | 5090 |
| walk MEDIUM | 0 | 0.00 (121) | 0.976 / 0.974 / 0.976 | 0.976 | 0 of 13 | 1.00 | `jmxj0ljz78625` | 5090 |
| walk LOW | 0 | 0.00 (120) | 0.976 / 0.975 / 0.976 | 0.976 | 0 of 13 | 1.00 | `jmxj0tc91dcab` | 5090 |
| walk MINIMAL | 0 | 0.00 (121) | 0.976 / 0.974 / 0.976 | 0.976 | 0 of 13 | 1.00 | `jmxj0e5839962` | 5090 |
| city HIGH | 0 | 0.01 (64) | – / – / 0.974 | – | – | 2.15 | `jmxj0xlbw34e3` | 5090 |
| city MEDIUM | 0 | 0.01 (64) | – / – / 0.974 | – | – | 2.03 | `jmxj19gkq29d2` | 5090 |
| city LOW | 0 | 0.01 (64) | – / – / 0.974 | – | – | 1.42 | `jmxj1hhyb28c6` | 5090 |
| city MINIMAL | 0 | 0.01 (64) | – / – / 0.973 | – | – | 1.00 | `jmxj156xb5973` | 5090 |

- **Stairs up in the smokes:** the straightest stance leg is 0.974–0.975 on every tier. It was 0.889–0.933 in follow-up 2.
- **Ramp up:** 0 of 13 pins let go before the clip lifted the foot, on every tier. Follow-up 2 had 0–4 of 11.
- Hip to foot stays under 1.0 on every flight, and no run lost focus (0 unfocused frames).

### Sequence sheets, read frame by frame (30 fps, fixed side camera)

The sheets are in [`followup3/sequences/`](followup3/sequences/), from the HIGH and MINIMAL smokes. Each one was read
against follow-up 2's sheets and the reference in follow-up 2.

- [stub-high-ramp-up](followup3/sequences/stub-high-ramp-up.jpg) and
  [stub-minimal-ramp-up](followup3/sequences/stub-minimal-ramp-up.jpg): **the player walks up the ramp.** It no
  longer reads as a lunge.
  - The swing foot is carried clear over the ramp (frames 02–05) and lands at 06–07.
  - Both feet are down about 4 frames per step (07–10, then 19–23). The last 2–3 of those are the rear foot's
    toe-off, its heel already up. Follow-up 2 had 6–7 frames in one double support per stride.
  - The trunk is upright and the steps are shorter. MINIMAL reads the same, with the feet flat (that tier does not
    tilt them).
- [stub-high-stairs-up](followup3/sequences/stub-high-stairs-up.jpg) and
  [stub-minimal-stairs-up](followup3/sequences/stub-minimal-stairs-up.jpg): **a climb with a straight stance leg.**
  - The knee lifts the swing foot over the nosing. The foot is carried over its tread (frames 06–11) and put down
    (12).
  - Both feet are down about 4 frames (13–16) while the rear heel rises, and the rear foot lifts at 17. Follow-up 2
    had about 9 frames.
  - The body rises over the planted leg, which straightens. The trunk leans in. There is no crouch.
- [stub-high-ramp-down](followup3/sequences/stub-high-ramp-down.jpg) and
  [stub-minimal-ramp-down](followup3/sequences/stub-minimal-ramp-down.jpg): **short, careful steps down the 25 degree
  ramp.** The knees stay soft, the trunk upright, and the body descends steadily with no bob onto each foot.
  - While the front foot reaches down, the rear knee bends deeply (Left, below). It reads as walking down a steep
    slope, not as a crouch.
- [stub-high-stairs-down](followup3/sequences/stub-high-stairs-down.jpg) and
  [stub-minimal-stairs-down](followup3/sequences/stub-minimal-stairs-down.jpg): unchanged from follow-up 2.
  - Foot over foot, the lead foot reaching down toe first.
  - The trunk leans a little, and the head is bent to the treads.
- [city-high-kerb-down](followup3/sequences/city-high-kerb-down.jpg) and
  [city-minimal-kerb-down](followup3/sequences/city-minimal-kerb-down.jpg): **the step off the kerb.**
  - Frames 16–17: the lead foot steps off the paving's edge and lands on the asphalt (18).
  - Frames 18–21: the rear foot pushes off the paving.
  - Frames 22–25: it swings down past the kerb face, then lands on the asphalt at 26–29.
- [city-high-kerb-up](followup3/sequences/city-high-kerb-up.jpg) and
  [city-minimal-kerb-up](followup3/sequences/city-minimal-kerb-up.jpg): **the step onto the kerb.**
  - Frame 15: the knee lifts the lead foot onto the paving, and it is planted at 16.
  - Frames 17–21: the body rises over it while the rear foot's heel comes up on the asphalt.
  - Frames 22–23: the rear foot lifts off.
  - **Seen on HIGH only:** in kerb-down frames 27–28, the swing foot passing low over a crossing stripe takes the
    stripe's paint on the shoe and the trouser hem (Left, below). MINIMAL draws the same frames clean.

The chase-camera shots of every run were read too (`<tier>-shots.jpg` in [followup3/stub/](followup3/stub/) and
[followup3/city/](followup3/city/)).

### Editor tests

PlayMode passes 64 of 64 at `9b5bcbc` (job `umxizqcr6b135`) ([followup3/editor/playmode.txt](followup3/editor/playmode.txt)).
EditMode passes 45 of 45 (job `umxj09eey9250`) ([followup3/editor/editmode.txt](followup3/editor/editmode.txt)). Both
ran on `9b5bcbc` plus the new evidence files and the SLICE_PLAN edit.

- PlayMode gained `StairsUpHitch` (8 cases), the longest-leg limits on the ramp and the flights, the stairs-up stance
  limit, and the ramp-down climb and pelvis checks.
- The first full run at `e5c15dc` failed 16 of 64, all in `LongFramesOverTheCourse`, on a 5.3–7.4 cm climb down the
  ramp. The pose traces showed the hips bone climbing 0.5 cm at most, so the check was reading the hips against the
  wrong frame's body height. `9b5bcbc` fixes the check (above), and the rerun passed 64 of 64.
- The drift cases still read 0.00 cm worst on all 4 qualities.

### Left

- **Ramp down 25 degrees, the rear knee.** At its toe-off the rear leg folds to about 0.65 of its length (a knee of
  about 100 degrees; 0.61 on MINIMAL) while the front foot is still in the air. The front foot lands about 20 cm lower
  with 0.42 m steps. Shorter steps would need a gait slower than `walk_slow`, and below it the blend goes toward idle.
- **Stairs-up double support depends on the phase at which the walk reaches the flight** (1 frame with both feet pinned
  per step here, 3 in a trial run that reached it at another phase). The stance leg's straightness did not change.
- **A long frame down the ramp.** The pelvis floor (22 cm) is checked only on runs without long frames. In the 1/3 s
  hitch runs the pelvis reads up to 22.9 cm under the walk's height for one frame. The hips do not climb (0.1 cm worst).
- **The clip's right foot lands toe up** with the heel low, so the uphill lift leaves the heel alone and the right
  landing rolls flat onto the ramp.
- **Crossing paint on the foot (HIGH, rendering, not the gait).** The road markings' decal projectors
  (`LookKit`, `DecalProjector` 0.3 m deep, centred on the ground, no rendering-layer mask) paint anything within 15 cm
  of a stripe. A swing foot passing low over a crossing stripe takes the stripe's paint on the shoe and the trouser
  hem (city-high-kerb-down frames 27–28). A shallower projector or decal layers that leave out the characters would
  fix it. MINIMAL draws markings as a mesh and is clean.
- **MINIMAL and LOW toe on ramps** (no foot tilt or ball ray, by tier design) and **camera parity** (the browser's chase
  camera closes in on a standing player) carry over from follow-up 2. Ramp let-gos are now 0 of 14 in PlayMode.

## Follow-up 4: the rear foot down the ramp, street paint on feet, stairs-down framing, ramp-up double support (2026-12-12)

Lane `lane/u7a-polish`. The four items the last U7a check left open:

1. Down the 25 degree ramp the pinned rear foot stood on its toes (heel about 47 degrees up) while its knee folded to
   about 0.65 of the leg.
2. On HIGH the crossing's paint showed on the swing foot and the trouser hem.
3. The stairs-down sequence cut the feet off.
4. Up the ramp, both feet were down for about 5–6 frames per step.

### What changed

- **`FootIK`, down a slope (item 1).**
  - **Heel limit.** A pinned foot's heel may rise at most `downhillHeelRise` (6 degrees) over the flat sole. While the
    other foot is also pinned (the toe-off) the limit is `downhillToeOffRise` (12 degrees). The limit eases between the
    two at `heelRiseRate`.
  - **Heel axis.** The heel is turned about the axis across the foot (`HeelAxis`). Taking the heading from the toe
    flipped it once the heel was far up, and the angle then read 88 or −22 degrees.
  - **Downhill settle.** Downhill locks now settle the ball onto the ramp, as uphill landings already did (`downhillSettle`).
    - A ball pinned high comes down. The clip lands the right foot toe up, 6 cm higher than the left down the ramp.
    - A ball pinned in the ramp rises at `settleRiseRate` (0.4 m/s). The left ball was 3 cm in the ramp, and lifting it
      at once popped the foot up in a single frame.
  - **Pin plane.** Every lock records its pin plane (`PinAt`/`PinN`). Before, only uphill locks did.
- **Decal layers (item 2).**
  - The road-marking projectors paint only the `StreetPaint` rendering layer, and only the street ground is on it. The
    player is on `Characters`.
  - Decal layers are on in the LOW, MEDIUM and HIGH renderers. MINIMAL has no decals: its markings are a mesh.
  - The bits are named in the tag manager (`Default`, `StreetPaint`, `Characters`), and `ProjectSetup` writes the names.
  - **Found in this pass:** URP masks every projector's layers with the *named* rendering layers
    (`DecalEntityManager` → `RenderingLayerUtils.ToValidRenderingLayers`). The first player of this lane (`c942a46`) had
    the bits but not the names, and it drew no road markings at all on LOW, MEDIUM and HIGH
    ([high-crossing-layers-unnamed-vs-named.jpg](polish/city/high-crossing-layers-unnamed-vs-named.jpg): left unnamed,
    right named). The EditMode test `MarkingDecalsPaintOnlyTheStreetGround` now also checks that both bits are named.
- **Sequence framing (item 3).** `PlayerRoute.Sequence` frames the vertical travel of the sequence: 42 degree field of
  view, a 1.85 m figure, and the ground found by a ray. The city route adds a 24-frame `crossing` sequence over the
  zebra.
- **Ramp up (item 4): checked, not changed.**
  - The pose traces show both feet pinned for 3 frames per step at 30 fps. The flat walk has runs of 2–3. By eye it is
    about 5 frames: the landing foot is within a centimetre of the ramp 1 frame before its pin, and the rear foot rolls
    onto its toe for 1–2 frames after.
  - I tried an early release at the clip's toe-off. It let 7–8 of 14 rear pins go early and moved the planted feet
    5.5 cm, over the 5 cm limit, so it was taken out.

### Measured (PlayMode pose traces, 25 degree ramp down)

From `RampsAndStairs` and `LongFramesOverTheCourse`, PlayMode job `umxjnjr35f199` (runtime as `60e8242`), and the
30 fps traces in [polish/pose/](polish/pose/). "Before" is follow-up 3's code (`ocu-u7a`'s traces). The pitch is the
foot's pitch over the flat sole, and `LankAbove` is the ankle's height over the ramp. A flat foot's ankle reads 0.077.

| | Before (HIGH) | After (HIGH) | Before (MINIMAL) | After (MINIMAL) |
|---|---|---|---|---|
| Pinned rear foot: heel over the flat sole, max | 47.6° | 12.3° | 22.6° | 12.1° |
| Pinned rear foot: ankle over the ramp, max | 0.127 m | 0.106 m (2.9 cm over a flat foot) | 0.157 m | 0.105 m |
| Most folded pinned leg | 0.643 | 0.648 (0.656–0.673 over the PlayMode cases) | 0.610 | 0.651 (0.659–0.673) |
| Contact drift | 0.00 cm | 0.00 cm | 0.00 cm | 0.00 cm |
| Left ball at landing | 3 cm in the ramp | settled onto it over 3 frames (0.072 → 0.077) | – | – |

- `RampsAndStairs` now requires the pinned rear heel to stay within `downhillToeOffRise` + 5 degrees, and the most folded
  pinned leg at ≥ 0.64 on every quality.
- **The knee is mostly geometry.** With 0.42 m steps the front foot lands about 20 cm lower, and the hips may not climb.
  So the rear leg still folds to about 0.65 at its toe-off, with the foot now flat-ish on the ramp instead of on its
  toes. MINIMAL improved most (0.610 → 0.651).
- **The front foot lands on its forefoot.** Its heel is up to 33–47 degrees over the flat sole at contact (the reach
  heel-up) and comes down as the body passes over it, in about 5 frames. This is the toe-first contact of a steep
  descent. The test checks the rear foot only.

### Player smokes (`player-walk` and `player-city`, real input, 4 tiers)

The player is IL2CPP, built with the city from `8d31750` (unity-run `umxjqbyxb9b60`, `win64-96b42926e4.zip`, 131 MB). The
snapshot adds only the evidence files. The 8 smokes ran through gpu-run, one at a time, headless, at 2560x1440 on D3D12,
all on the farm's RTX 5090. All exit 0, with 0 unfocused frames. Records and shot sheets are in
[polish/stub/](polish/stub/) and [polish/city/](polish/city/).

| Run | Exit | Worst contact drift, cm (windows) | Straightest stance leg: stairs down / up | Ramp up let go | Ramp down let go | Frame p50 (ms) | Farm job |
|---|---|---|---|---|---|---|---|
| walk HIGH | 0 | 0.00 (120) | 0.976 / 0.971 | 0 of 13 | 0 of 11 | 1.00 | `jmxjqmabud952` |
| walk MEDIUM | 0 | 0.00 (121) | 0.977 / 0.970 | 0 of 13 | 0 of 11 | 1.00 | `jmxjqnmlnee8f` |
| walk LOW | 0 | 0.00 (120) | 0.976 / 0.970 | 0 of 13 | 0 of 11 | 1.00 | `jmxjqoyoi9ff6` |
| walk MINIMAL | 0 | 0.00 (121) | 0.976 / 0.971 | 0 of 13 | 0 of 11 | 1.00 | `jmxjqqaug7c9c` |
| city HIGH | 0 | 0.01 (64) | – | – | – | 2.19 | `jmxjqf9fk8067` |
| city MEDIUM | 0 | 0.01 (64) | – | – | – | 2.01 | `jmxjqhnpe0d65` |
| city LOW | 0 | 0.01 (64) | – | – | – | 1.48 | `jmxjqkeki6e38` |
| city MINIMAL | 0 | 0.01 (64) | – | – | – | 1.00 | `jmxjqlcrpfc7b` |

The first player of the lane (`c942a46`, farm jobs `jmxjphbth6a01` to `jmxjps6ob30e9`, all exit 0) is the one that drew
no markings. Its gait numbers match the table.

### Sequence sheets, read frame by frame (30 fps, fixed side camera, 4 tiers)

The sheets are in [polish/sequences/](polish/sequences/) (`stub-<tier>-<ramp-up|ramp-down|stairs-up|stairs-down>.jpg`,
`city-<tier>-<crossing|kerb-down>.jpg`).

- **Ramp down** ([HIGH](polish/sequences/stub-high-ramp-down.jpg),
  [MINIMAL](polish/sequences/stub-minimal-ramp-down.jpg)): **the rear foot stays planted flat on the ramp.**
  - Frames 02–04: both feet are down, and the rear foot lies along the ramp.
  - Frames 05–09: the rear foot rolls up only at its toe-off, then swings. It no longer stands on its toes for the whole
    single support.
  - The front foot lands toe first and its heel comes down by frame 10 (above).
  - The rear knee bends deeply while the front foot reaches down. The trunk is upright. MEDIUM and LOW read the same.
- **Stairs down** (all 4 tiers): **the whole figure is in frame** in all 36 frames, head to treads, with the feet clear
  of the bottom edge. It is still foot over foot, with the lead foot reaching down toe first.
- **Stairs up** (all 4 tiers): **unchanged.** The knee lifts over the nosing and the stance leg straightens.
- **Ramp up** (all 4 tiers): the swing foot is carried clear, and both feet are down in frames 06–10 and again in 17–21
  (item 4 above). It reads as a slightly cautious uphill walk, with no lunge or shuffle.
- **Crossing** ([HIGH](polish/sequences/city-high-crossing.jpg), MEDIUM, LOW, MINIMAL): **the paint stays on the
  road.**
  - The zebra stripes are drawn on every tier, and the shoes and hems stay dark over them.
  - [city-high-crossing-feet.jpg](polish/sequences/city-high-crossing-feet.jpg) crops HIGH's feet at 0.68 scale.
    - Frames 00–03: the planted foot is on a stripe's edge.
    - Frames 18–21: the swing foot passes low over a stripe.
    - No white on either shoe or on the trouser hem.
- **Kerb down** (all 4 tiers): the lead foot steps off the paving onto the asphalt. Same as follow-up 3.

The chase-camera shots of every run were read too (`<tier>-shots.jpg`). The markings, the crossing and the plaza match
follow-up 3.

### Editor tests

- **PlayMode:** 64 of 64 at `8d31750` (job `umxjqc03kd6df`,
  [polish/editor/playmode.txt](polish/editor/playmode.txt)). It was also 64 of 64 at `60e8242` (job `umxjnjr35f199`), the
  run the numbers above come from.
- **EditMode:** 53 of 53 at `8d31750` (job `umxjpzw2cd2f4`, [polish/editor/editmode.txt](polish/editor/editmode.txt)).

### Left

- **Ramp down: the rear knee still folds to about 0.65 of the leg** at its toe-off. The foot is now flat-ish, so the fold
  comes from the 20 cm drop to the front foot with 0.42 m steps.
- **The front foot lands on its forefoot down the ramp** (heel 33–47 degrees up for about 5 frames).
- **Ramp-up double support** is 3 pinned frames per step, about 5 by eye.
- **MINIMAL and LOW tilt no feet on ramps** (by tier design), and **camera parity**. Both are carried over.
