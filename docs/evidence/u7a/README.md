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
