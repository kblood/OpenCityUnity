# The playable session: evidence

Record: section 6.15 of [`docs/SLICE_PLAN.md`](../../SLICE_PLAN.md). One IL2CPP build, `0c53479`, RTX 3080 Ti, 1920x1080, headless on a private desktop, real input through the Input System.

| Picture | Run | Shows |
|---|---|---|
| `high-on-foot-and-car.jpg` | `jmxoydgs3ea72` (HIGH) | The start on the sidewalk, the walk, the pause menu, the walk to the Mote's door, the drive past traffic, out of the car |
| `high-motorcycle.jpg` | `jmxoydgs3ea72` (HIGH) | Across the street (the car against him is an open point), "F Ride" at the Basalt, on it, the 2.1 km ride, off |
| `high-corner-courier.jpg` | `jmxoydgs3ea72` (HIGH) | The mission ring, to the car, in it, the drive to the drop, "Mission passed", out |
| `high-session.jpg`, `medium-session.jpg`, `low-session.jpg`, `minimal-session.jpg` | `jmxoydgs3ea72`, `jmxoz8qgd872d`, `jmxoztwsed1d1`, `jmxp0bz9db0d1` | Every shot of `play-session` on each tier, in order (`play-00-city-only` is the city with every system off, taken during the cost windows) |
| `plain-start.jpg` | `jmxp0uqip84d6` (MINIMAL) | What a plain start shows: the loading screen, the player at the start, the pause menu, playing |

## Route groups (lane polish-3)

The route outgrew one 1800 s job on HIGH. It now runs in groups, `--groups=core` by default (the owner build's smoke), or
`bike`, `mission`, `police`, `vehicles`, `shops`, a list of them, or `all`. The groups and their legs are listed in the top-level
README and in `PlaySessionRoute.Groups`. The legs keep their order whatever is chosen. `mission` drives the hatch to the far
kerb first, and `bike` without the drive sets the player down on the far sidewalk, so the crossing runs as well.
