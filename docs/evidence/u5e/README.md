# U5e evidence: getting in and out of the cars

The record is in `docs/SLICE_PLAN.md` §6.11. All pictures come from IL2CPP players run through `gpu-run` on an RTX 3080 Ti at 1920x1080, with real key presses sent through the Input System. HIGH and the mission shots are from `0d79622`; MEDIUM, LOW and MINIMAL are from `24d0f8c`, which differs from it only in when the `mission-drive` route reads the HUD. The browser pictures are OpenCity's own game on the same tier (`tools/vehicles/browser-entry-frames.mjs`).

| File | What it shows |
|---|---|
| `compare-<tier>-<car>.jpg` | Browser and Unity side by side at the same nine moments: getting in, then getting out |
| `seq45-<tier>-<car>-{enter,exit}.jpg` | 45 frames in a row, driver's door, all four tiers |
| `seq45-high-<car>-{enter,exit}-p.jpg` | The same through the passenger's door (the driver's door is blocked), with the climb over the console |
| `chase-<tier>.jpg` | The player's own camera, browser above Unity: getting in, seated, getting out |
| `mission-drive-high-minimal.jpg` | Corner Courier with the drive: prompt, car door, seated, three times under way, passed, out again (HIGH above, MINIMAL below) |
| `results/car-entry-<tier>.json` | The measurements: three cars, three passes each |

The browser's chase pictures of the Vireo lack its body: it had not finished loading there. The `compare` strips show it whole.

## Passes of `car-entry`

1. `driver`: walk to the driver's door, F, sit, F, out of the same door. A press of F above walking pace is refused ("Stop the vehicle to exit.").
2. `passenger`: the driver's door is blocked, so F goes to the passenger's door, on the way in and on the way out. With both doors blocked the player stays seated ("Both exits are blocked.").
3. `live`: no fixed frame rate, with the game's own chase camera and a drive in between.

## Worst values per tier

| | HIGH | MEDIUM | LOW | MINIMAL | Limit |
|---|---|---|---|---|---|
| Body into car, getting in | 1.06 cm | 1.06 cm | 0.71 cm | 0.71 cm | 2 cm |
| Body into car, getting out | 0.82 cm | 0.82 cm | 0.82 cm | 0.82 cm | 2 cm |
| Frames measured | 5,944 | 7,140 | 7,241 | 7,590 | |
| Foot slide on the way to the door | 0.01 cm | 0.01 cm | 0.01 cm | 0.01 cm | 5 cm |
| Hand off the handle or the wheel | 0.10 cm | 0.11 cm | 0.10 cm | 0.10 cm | 2 cm |
| Off the seat when seated | 2.18 cm | 2.18 cm | 2.18 cm | 2.18 cm | 3 cm |
| Jump when walking takes over again | 0.37 cm | 0.36 cm | 0.36 cm | 0.36 cm | 5 cm |
| Camera, fastest move | 10.4 m/s | 10.4 m/s | 10.4 m/s | 10.4 m/s | 25 m/s |
| Camera, fastest turn | 102 deg/s | 102 deg/s | 103 deg/s | 103 deg/s | 400 deg/s |
| Job | `jmxmg9z6vfa36` | `jmxmenm5sbd67` | `jmxmesxjw0ef8` | `jmxmez15296ae` | |

"Body into car" measures 64 capsules fitted to the player's skin against the visible triangles of the car's outside, its doors and its roof lining, in every frame. The capsules do not cover the skin everywhere: it stands out of them by 0.8 cm or less on average, hands and arms by at most 1.4 cm, but at single points of the upper chest (4.9 cm) and the head (4.1 cm) by more. `coverageMm` in `player-body-capsules.json` has it per body part.
