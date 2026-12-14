# U5e evidence: getting in and out of the cars

The record is in `docs/SLICE_PLAN.md` §6.11. All pictures come from one IL2CPP player, `9278089`, run through `gpu-run` on an RTX 3080 Ti at 1920x1080, with real key presses sent through the Input System. The browser pictures are OpenCity's own game on the same tier (`tools/vehicles/browser-entry-frames.mjs`).

| File | What it shows |
|---|---|
| `hands.jpg` | Close-ups of the hand on all six doors: outside handle, pulling the door shut, unlatching, pushing it shut from outside |
| `from-ahead.jpg` | F pressed ahead of the door, facing away from the car: the prompt, the walk, the entry, at each door of each car, in the player's own camera |
| `compare-<tier>-<car>.jpg` | Browser and Unity side by side at the same nine moments: getting in, then getting out |
| `seq45-<tier>-<car>-{enter,exit}.jpg` | 45 frames in a row, driver's door, all four tiers |
| `seq45-<tier>-<car>-{enter,exit}-p.jpg` | The same through the passenger's door (the driver's door is blocked), with the climb over the console |
| `chase-<tier>.jpg` | The player's own camera, browser above Unity: getting in, seated, getting out |
| `mission-drive-high-minimal.jpg` | Corner Courier with the drive: prompt, car door, seated, three times under way, passed, out again (HIGH above, MINIMAL below) |
| `results/car-entry-<tier>.json` | The measurements: three cars, nine passes each |

The `chase` sheets are weak evidence for the comparison: the browser stands at another place, and its Vireo had not finished loading there (wheels and a door only). The `compare` strips show it whole.

## Passes of `car-entry`

1. `driver`: walk to the driver's door, F, sit, F, out of the same door. A press of F above walking pace is refused ("Stop the vehicle to exit.").
2. `passenger`: the driver's door is blocked, so F goes to the passenger's door, on the way in and on the way out. With both doors blocked the player stays seated ("Both exits are blocked.").
3. `from-ahead`, `from-behind`, `from-beside`, `from-lane`, `p-from-ahead`, `p-from-behind`: the same entry from other places and facings. `from-ahead` starts 1.35 m beside the car's middle and 2.0 m ahead of it.
4. `live`: no fixed frame rate, with the game's own chase camera and a drive in between.

## Worst values per tier

| | HIGH | MEDIUM | LOW | MINIMAL | Limit |
|---|---|---|---|---|---|
| Body into car, walk to the door | 0.57 cm | 0.59 cm | 0.00 cm | 0.00 cm | 2 cm |
| Body into car, getting in | 1.48 cm | 1.47 cm | 1.46 cm | 1.47 cm | 2 cm |
| Body into car, getting out | 1.57 cm | 1.64 cm | 1.50 cm | 1.68 cm | 2 cm |
| Frames measured | 18,928 | 18,855 | 19,563 | 20,063 | |
| Foot slide on the way to the door | 0.01 cm | 0.01 cm | 0.01 cm | 0.01 cm | 5 cm |
| Fingertips off the outside handle | 0.26 cm | 0.26 cm | 0.26 cm | 0.26 cm | 1 cm |
| Fingertips off the inside lever | 0.38 cm | 0.38 cm | 0.38 cm | 0.38 cm | 1 cm |
| Wrist off the take's grip (handles, wheel, door) | 0.14 cm | 0.14 cm | 0.14 cm | 0.14 cm | 2 cm |
| Turned from the car when the take starts | 1.8 deg | 1.8 deg | 1.8 deg | 1.8 deg | |
| Off the seat when seated | 2.18 cm | 2.18 cm | 2.18 cm | 2.18 cm | 3 cm |
| Jump when walking takes over again | 0.37 cm | 0.36 cm | 0.36 cm | 0.36 cm | 5 cm |
| Camera, fastest move | 15.4 m/s | 15.4 m/s | 15.4 m/s | 15.4 m/s | 25 m/s |
| Camera, fastest turn | 141 deg/s | 141 deg/s | 141 deg/s | 141 deg/s | 400 deg/s |
| Job | `jmxn2t0b4a12d` | `jmxn2z6f05ed7` | `jmxn35shmfaa5` | `jmxn3b5jf3630` | |

## What the numbers do and do not cover

- **Body into car** is 224 capsules, fitted to the player's skin, against the visible triangles of the car's outside, its glass, its doors and its roof lining, in every frame of the walk and the takes. The skin stands out of the capsules by at most 0.84 cm at any point (`coverageMm` in `player-body-capsules.json`, in mm). `CarEntrySkinTests` runs the skin itself, every second frame, from four starts at each door of each car: 1.3 cm at worst.
- **Interior parts are left out** of it: the body goes up to 22 cm into the Mote's seat and console, about 9 cm into the Vireo's and 8 cm into the Halden's (measured on the first version's takes, not measured again). Seats here are hard meshes with nobody's weight on them, and the passenger's side climbs over the console.
- **Fingertips** are the skin of the four fingertips, their mean in the worst frame, measured from the handle's bar or the lever while the take says the hand holds it: the outside handle from 0.43 to 1.15 s of the take, the inside lever from 4.40 to 4.63 s getting in and from 0.58 to 1.02 s getting out. Before 4.40 s the open door's lever is out of the seated player's reach, and the door starts to swing in by itself. The flat hand that pushes the door shut from outside is measured only offline: fingertips 0.5 cm off the metal on average, 1.7 cm at worst.
- **Foot slide** counts the stances the foot lock marks as planted. The turn on the spot at the end of the walk (29 deg in 0.37 s) is stepped, not locked.
