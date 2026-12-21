# Play-session legs: which stay, which could be a photo spot (proposal)

Lane test-diet, 2026-12-22. A proposal only: no leg is deleted. The coordinator decides.

Why: 31% of the code commits of one week only repaired the scripted play-through (temp research "dev-flow", 2026-12-22). A leg is worth
keeping when it proves that systems work **together** in the real build. When a PlayMode test already proves the rule and the leg only
adds a picture, a fixed photo spot does the same job: place the scene, wait one second, take the picture, no walking or aiming.

## The eight critical legs

| Critical | Leg today | What only the built game shows |
|---|---|---|
| start | the route's start, `controls` | the city loads, the session is ready, nothing in the log |
| walk | `walk`, `settings` | real keys move him, the menu stops time |
| drive | `car`, `map` | get in, two blocks through live traffic, get out |
| steal | `jack` | a traffic car taken from its driver, the call goes through |
| shoot | `weapons` | draw, aim, fire, reload with real input |
| police | `police` | a unit comes, stops and arrests or shoots |
| mission | `mission` | Corner Courier from its ring to the pay-out |
| save | `save`, `mission-save` | the save written and read back by the built game |

A red critical leg blocks a version. Any other leg reports and does not block, until it is replaced.

## The other legs

| Leg | Its rule is tested in | Proposal |
|---|---|---|
| `rebind` | RebindPlayTests, PadConflictPlayTests | drop; photo of the Controls page |
| `costs` | nothing (it measures) | move to a performance run of its own |
| `harm` | NpcDamagePlayTests | drop |
| `mug` | MuggingPlayTests | drop |
| `polish` | nothing (pictures only) | photo spot |
| `deaths` | RagdollDeathTests | photo spot: two bodies placed at rest |
| `upright` | CarWreckTests in part | keep reporting until a PlayMode test rights a car on its roof |
| `death` | HospitalTests | photo of the DOWN screen |
| `weather` | nothing for the look | photo spot: clear, rain, night |
| `bike` | PlayerBikeTests, CarBikeTests, FloatingOriginTests | shorten to 300 m, or drop; it is the longest leg |
| `objectives` | MissionObjectivePlayTests | drop |
| `witness`, `evade` | WantedTests, PolicePerceptionTests | drop |
| `escalate`, `crew` | PoliceEscalationTests, PoliceTests | drop; photo of a five-star street |
| `rotor` | TyreAndRotorPlayTests | photo spot |
| `jackmove` | CarJackTests | drop |
| `drivers` | DriverReactionTests | drop |
| `wreck` | CarWreckTests | photo spot: a burnt-out car |
| `parked` | ParkedCarsTests | photo spot: a parked kerb |
| `doors`, `indicators` | CarDoorsPassengersTests | photo spot: doors open, indicator lit |
| `garages` | GarageTests | photo spot: the garage inside |
| `models` | CarModelsPlayTests | photo spot: every car model in a row |
| `smash`, `lampwalk`, `bike-smash`, `fallen-prop` | SmashPropPlayTests | drop; one photo of broken props |
| `trees`, `trees-traffic` | TreeCollisionPlayTests | drop |
| `shops`, `dealer` | ShopTests, CarDealerTests | photo spot: each counter and the car lot |

Before a leg is dropped, somebody checks that the named class covers what the leg asserts, and moves over what is missing.
Photo spots need one small new route (`--smoke photo-spots`); it is not written.
