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
- Known look issue, not an acceptance item: on the stairs the hips sit low (pelvis 24–33 cm down on average, see the
  PlayMode figures). The flat walk clip has a 0.81 m step, which spans three 0.28 m treads, so the rear foot is planted
  up to three risers below the front foot and the legs bend deeply. A stair gait (shorter stride on stairs, or stride
  warping) is the fix; it belongs with the city walk (U7a in the city, or U7b's shared locomotion).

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
