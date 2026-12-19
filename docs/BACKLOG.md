# OpenCity Unity backlog

Date: 2026-12-15. Unity 6.3 desktop is the main game. This list covers what the web version (or a GTA-like game) has that Unity still lacks.

**How to use**
- Lanes take the top item that is not blocked (every "depends on" is done or running). Run 2-3 lanes in parallel.
- Set Status when you start (`running: lane/<name>`) and when the work reaches main (`done <sha>`). Do not renumber; add new items at the end with a rank note, or move a row and say why in the commit.
- Breadth first: ship a small playable version of an item (one weapon, one police car, one shop), then deepen it later.
- Rank order: 1) the core GTA loop (walk, drive, steal, shoot, wanted/police, missions, money), 2) world believability the owner notices when playing, 3) parity with the web version, 4) polish and extras.
- Sizes: S = under a day for one lane, M = 1-2 days, L = 3-5 days, XL = a week or more, or split it.
- "Lane x" in "depends on" means a lane that is running now (see below).

| # | Feature | Area | Unity | Size | Depends on | Why this rank | Status |
|---|---|---|---|---|---|---|---|
| 1 | Player health + armour (HP 100, armour 40, damage split, HUD bars) | health | missing | S | - | Shooting, dying and busting all need it; tiny | done 66d35ed |
| 2 | Wallet cash counter on HUD (start $350, mission credits) | economy | partial | S | - | Money is part of the core loop and already exists in memory; just show it | done 66d35ed |
| 3 | Vehicle HUD: car health, engine, damage zones, tyres | hud | missing | S | - | Damage already exists but the player cannot see it; cheap | done 66d35ed (zones as one CAR %) |
| 4 | Over-shoulder aim camera, crosshair, scope overlay (hold RMB) | aiming | missing | M | - | First step to guns, which the owner asked for | done lane/aim-weapons (RMB/LT aim, crosshair, Q/R3 shoulder swap; no scope overlay yet, it comes with a scoped weapon) |
| 5 | Weapon catalog import + slots 1/2/3 (start with pistol, shotgun, rifle; all 25 later) | weapons | missing | L | - | Guns need data and models; 26 GLBs already in GameSystems | done lane/aim-weapons (3 of 25; GameSystems weapons 0.1.0; the other 22 via tools/weapons/import-weapons.mjs --ids) |
| 6 | Firearms: hitscan, pellets, spread/recoil, reload, ammo, muzzle flash, tracers | weapons | missing | L | 4, 5 | The owner's "guns" request | done a08adf9 (pistol/rifle hitscan, 9 shotgun pellets, GameSystems weapons 0.2.0 ammo/recoil/cone; R or X-while-aiming reload; flash, tracers, sparks, scorch decals by tier; ammo on the HUD; no damage to people yet: BACKLOG 8) |
| 7 | Weapon poses/IK on the player (hold, draw, aim, recoil, reload) | weapons | missing | L | 5 | Guns must look held; can run beside 6 | done 6cc7b02 (per-weapon grip/support/muzzle sockets from GameSystems weapons 0.3.0, two-handed long guns with left-hand IK, aim/carry/reload poses, spring recoil, muzzle-socket flash and tracers, outlined crosshair with spread and hit marker, gun hidden in vehicles, F9 dev-only with release fade-respawn, courier limit 340 s) |
| 8 | NPC damage: hit reactions, ragdoll/knockdown, blood/gore tiers | combat | missing | L | - | "NPC reactions" to guns; car hits need it too | done 0ccf973 (com.gamesystems.hitreact 0.1.0: 100 health, head x1.6, pistol 38 / rifle 47 a round, so 3 chest hits; analytic hit capsules on the nearest drawn walkers (10-32 by tier), the downed too; the first person on the round's line takes it and the tracer ends there; torso flinch, stagger, knock-down, death; a ragdoll for the dead within the tier's budget (0 on MINIMAL: a fall about the feet), bodies capped per tier and gone out of sight; a small dark stain once a body settles (none on MINIMAL), no gore; panic 40 m on a death, 16 m on a hurt; hurts and kills go to CrimeReporter.Hit; rifle and shotgun shouldered when aiming, hip carry otherwise. Later: a downed person shot dead falls procedurally, not as a ragdoll) |
| 9 | NPC cower and hands-up poses on crowd rigs | NPC reactions | partial | S | - | Sim mode exists; only the poses are missing | done 0ccf973 (the cower crouch, hands over the head, eased in and out, standing again when it ends; hands-up comes with 12) |
| 10 | Crowd panics and flees from gunshots and explosions | NPC reactions | partial | S | 6 | Flee is ported; wire gunfire as a danger source | done a08adf9 (gunshots within the weapon's loudness radius; about 1 in 4 cower, sim mode only until BACKLOG 9; nearby drivers flee 12 s, reckless 6 s; explosions later) |
| 11 | Layered gunshot audio (player, NPC, police; limiter) | weapons | missing | S | 6 | Silent guns feel broken | done a08adf9 (GameSystems CC0 crack/body/mech/tail takes, GunshotMix distance model and tier voice limits; NPC and police shots use the same path once they shoot) |
| 12 | Traffic drivers react to guns: floor it, bail out and run, hands up when aimed at | NPC reactions | missing | M | 6, 9, lane carjack, lane traffic-motion | Owner asked for driver reactions to guns | done 33fa513 (DriverReactions: a gun aimed at a driver or a shot within 14 m: hands up, bail out (car left in the road, engine running, F gets in without a pull) or floor it; a hard hit by the player's car: honk and get out angry with a fist shake, or drive off; drivers report menacing/vandalism/carjack through CrimeReporter as victims "driver:<id>"; reacting drivers capped 3/2/1 by tier, left cars capped at 6; a reacting driver's car is a standing obstacle for the traffic; left cars nobody drove are towed after 15 s once out of view and 30 m off, since the traffic cannot drive round them) |
| 13 | Pedestrians hit by cars: knockdown, injured, killed; hit-and-run heat | pedestrians | partial | M | 8 | Walkers only dodge now; running people over is core GTA | done 0ccf973 (the player's car and traffic near him knock down a walker above 2.5 m/s, damage min(115, 4.9 v): 50 km/h is 68 and a fall, a kill from 73 km/h; the traffic driver stops 3.5 s; walkers who see a fast car coming step out of its way (half can); down ones get up and run; a hit by the player is an assault through CrimeReporter.Hit) |
| 14 | Player death (Wasted screen) + hospital respawn, $75 fee | death | missing | M | 1, 2 | Closes the combat loop | done 33fa513 (all builds: "DOWN" screen 1.8 s (browser DEATH_DELAY), fade, nearest of the browser's 4 hospitals (tools/hospitals.mjs -> Resources hospitals.json, hospital-1 = export anchor), $75 bill as a partial spend, wanted cleared and police stood down, guns kept as in the browser; playerstate 0.2.0 HospitalRules; replaces the dev revive and the release spawn fallback, F9 stays dev-only; on foot the player goes over forward in 0.7 s under the DOWN title, no prompts over it) |
| 15 | Ammo pickups | weapons | missing | S | 6 | Keeps shooting going without shops | done a08adf9 (the browser's three boxes by the spawn, a magazine per gun; not saved yet) |
| 16 | Witness reporting (phone call delay, report pose) | NPC reactions | partial | S | - | Sim mode ported but unused; feeds wanted | done fb665bb (walkers within 30 m with a line of sight, or who hear a shot, stop, point and phone it in: 1.25-1.9 s, the pulled-out driver 2.05 s; CrimeReporter.Report/Carjack/Gunfire/Hit) |
| 17 | Wanted level: heat per crime, 5 stars, witness-delayed reports, cool-down/escape radius, HUD stars | wanted | missing | M | 16 | Core loop; nothing punishes crime yet | done fb665bb (com.gamesystems.wanted 0.1.0: the browser's heat and stars, search and cool-down; carjacks and gunfire reported, hits on people have the hook; HUD stars blink while a call is made, grey while cooling; police API: CrimeReporter.Stars/State/LastSeenEngine/Units, Level events) |
| 18 | Locked parked cars: break-in, glass, car alarm, heat | carjacking | missing | M | 17 for heat | Stealing parked cars; Glass Invoice and Night Manifest need it | done lane/parked-cars (about two in three parked cars locked: F at the driver's door breaks the window, generated glass sound and shards, an alarm on some (lamps flash, two-tone horn, 20 s, stops soon after he drives off), break-in and alarm reported through the witnesses for a star; unlocked ones open as normal; GameSystems parking 0.1.0) |
| 19 | Police patrol dispatch + pursuit driving (lights, siren, run reds) | police | missing | L | 17, lane traffic-motion | Wanted stars without police mean nothing | done 40e75ee (com.gamesystems.police 0.1.2: patrol cars in traffic, 1+ stars dispatch to the last sighting with lights, siren, reds run, priority; lost when unseen; stuck units send the officer to run); polish (police 0.2.0, traffic 0.6.0): within 120 m a unit closes in on the road graph (any lane, either way, sidestepping what is in the way) and pulls up 9-20 m from the player; officers on foot follow the streets round buildings and cars (OfficerNav, no navmesh); brighter, bigger light bar; police 0.2.2: a unit pulled up at a stale sighting goes on to the player when he is 35-70 m off (LOW smoke stood 40 m off forever) |
| 20 | Sirens + police scanner audio | police | missing | S | 19 | Pursuit needs sound to feel real | done 40e75ee (synthesised wail/yelp/hi-lo siren with doppler, 3D to 70 m, scanner beeps; silent in tests); siren heard to 120 m |
| 21 | Busted: officer drags player from stopped car, $150 bail, police-station respawn, screen | arrests | missing | M | 14, 19 | Other end of the wanted loop; reuses car exit | done 40e75ee (officer pulls the player out of a stopped car via car exit or arrests on foot, $150 bail, police-station respawn, BUSTED banner); fade to black and back, respawn on the pavement outside the export's real station building facing the street (PoliceStation, Resources stations.json from tools/police-stations.mjs) |
| 22 | Foot officers: guard brain (engage, search, flank, reload) with pistols | police | missing | XL | 6, 8, 19 | Police must shoot back at 2+ stars | done lane police-combat (GameSystems police 0.3.0 OfficerBrain: by the stars an officer shouts and cuffs at 1, draws, aims and orders "Drop it" at 2 and fires at a threat, a fleeing car or after a 5 s warning, fires on sight from cover behind cars at 3+; one with no line of fire (his own car, a corner) goes round to a spot that has one; pistol, shotgun for every other officer at 3+; the browser's reaction 0.38 s, telegraph 0.6 s, 0.55 s cadence, 12-round magazine and reload, distance/speed spread; rounds through the player's Vitals and armour; officers shot and killed like walkers (PeopleHits, hit reactions, ragdoll or fall, bodies by BodyRules), shooting one turns the force hostile, a kill is 3 stars at least; police cars take the player's rounds (vandalism, then assault on police and a dead engine that halts and smokes); runtime NavMesh (AI Navigation) round the player with buildings as obstacles and standing cars carved; bark subtitles, scanner lines, synthesised whistle and calls) |
| 23 | Mission objective types in Unity: follow, eliminate, survive, escape, heat, lose wanted | missions | partial | L | 8, 17 | Runner core has them; unlocks 3 exported missions | todo |
| 24 | Car models: Linden saloon, Skarv GT, Tolvan box (van, fire truck) | car models | partial | M | - | Only 3 of 6 models; Tolvan blocks a mission and police heavies | todo |
| 25 | Night Manifest mission | missions | missing | S | 18, 24 | Cheap once Tolvan and break-in land | todo |
| 26 | Glass Invoice mission | missions | missing | M | 3, 6, 18, 23 | Second story mission; shows guns + break-in | todo |
| 27 | Last Known Address mission | missions | missing | L | 19, 23 | Finishes the 4 web missions | todo |
| 28 | Save slots, minimal GTA-style: player, wallet, owned cars + where parked, story progress | saves | missing | M | 2 | Progress must survive a restart; no migration work | done lane/saves-title (autosave + 3 slots, JSON v1 under persistentDataPath/saves; GameSystems saves 0.1.0; no car ownership yet, so the last driven car and where it stands) |
| 29 | Mission autosave on pass | saves | missing | S | 28 | One call once saves exist | done lane/saves-title |
| 30 | Parked cars along every kerb, lot and driveway (district density, varied models/paint, taken/broken-in) | parking | partial | L | 24 | Empty kerbs are the most visible gap; also supply for stealing | done lane/parked-cars (5469 slots from the export by tools/parking-slots.mjs: kerbs, driveways, shop/motel/apartment lots, clear of junctions, crossings, bus stops, hydrants and ramps; fill by district and hour, 3 models x 8 paints, never above 90%; pooled static cars round the player (HIGH 150 m/160, MINIMAL 60 m/36, lowest LOD and no lamps on LOW/MINIMAL), the nearest 2-4 real stealable cars on foot; a taken car joins the session's cars. Not yet: bullet damage on the static cars, map blips) |
| 31 | Audio mixer buses + volume sliders + mute | audio | missing | S | - | Radio, guns and ambience need levels | done lane/audio-mix (OpenCityMix mixer: Master / Music+radio / SFX / Vehicles / Ambience / Voice, every source routed; levels 100/70/90/80/70/100 % and mute on the pause menu's Settings page, PlayerPrefs; automated runs stay silent: listener 0 and the mixer master at -80 dB; GameSystems soundscape 0.1.0) |
| 32 | Car audio: engine by rpm/gear/damage, skid, impact, glass, scrape, doors; traffic cars audible | vehicle audio | partial | M | 31 | One engine loop only; driving feel | engine done, landed from lane/engine-audio 2026-12-16 after 90e416b (CC0 recordings layered by rpm and load, starter/shutdown, per-car idle and pitch; motorcycle loops recorded too; docs/evidence/engine-audio/); damage, skid, impact, glass, scrape, doors, traffic cars still todo |
| 33 | Horn (H) | vehicle audio | missing | S | 31 | Tiny, players press it at once | done lane/audio-mix (H or L3 held; CC0 recordings: hatch high, coupe/sedan dual-tone, SUV/van/truck deep) |
| 34 | City ambience, rain loop, thunder | audio | missing | M | 31 | The city is silent apart from the car | done lane/audio-mix (CC0 loops: traffic hum by district and hour, birds by day, insects at night, rain with the weather, muffled in a car; thunder per lightning strike with the sound's delay) |
| 35 | Running day/night clock (1 game min per s, day length) + clock on HUD | day/night | missing | S | - | Lighting is done; time just does not move | todo |
| 36 | Weather changes in game: seeded schedule, blends, Y cycles | weather | missing | S | - | Rain visuals exist but only at load | todo |
| 37 | Wet grip for vehicles in rain | weather | missing | S | 36 | Cheap and felt at once | todo |
| 38 | Population follows time and weather (fewer at night, faster in rain) | pedestrians | missing | S | 35, 36 | Cheap believability | todo |
| 39 | Traffic lamps follow weather (lights on in rain) | lights | partial | S | 36 | Small believability fix | todo |
| 40 | Tyre punctures and deflation (shots, spike strips) | damage | done | S | 6 | Data exists; needs a trigger | done lane/police-escalation: CarTyres on the player's car; a round along a wheel hub or a spike strip punctures it, it deflates to flat (lower grip, pulls to that side, squashed tyre, synthesised CC0 rim scrape); police from 3 stars aim every third shot at a front tyre |
| 41 | Engine damage stages, misfire, smoke; fuel-tank leak, engine fire, explosion, wreck | damage | partial | L | 6 | Shooting cars is GTA staple; kit has Fire/Wreck stages | done 9f43fcf (lane car-damage: CarBurn stages white/black smoke, misfire, tank leak, fire fuse, explosion falloff, 60 s wreck; police folded in) |
| 42 | Grenades/throwables (ballistic, fuse, explosion falloff) | weapons | missing | M | 6, 41 | Second weapon class after guns | todo |
| 43 | Push a tipped car upright (G) | vehicle interaction | missing | S | - | Players get stuck without it | done lane/audio-mix (on foot at a car on its side or roof: "G  Push upright", pad Y) |
| 44 | Open/close doors, hood, trunk, fuel flap (E) | vehicle interaction | missing | M | - | Pivots exist; web parity | todo |
| 45 | Ride as passenger (Shift+F), rear seats, tipped-car exits | passengers | missing | M | lane carjack | Needed for taxi and NPC drivers | todo |
| 46 | Board/jack a moving car (<=18 km/h); dive and roll out at speed | carjacking | missing | L | 8, lane carjack | Action-movie stealing; web parity | todo |
| 47 | Cover system in Unity (player first, NPCs later) | combat | partial | XL | 4 | Kit core done with tests; gunfights need it | todo |
| 48 | Lock-on / soft auto-aim for gamepad | aiming | missing | M | 4 | Gamepad shooting is hard without it | todo |
| 49 | Melee: fists, melee weapons, combos, takedowns, block, stagger | melee | missing | XL | 8 | Fights without guns; arrests and social need it | todo |
| 50 | Police melee arrest at 1 star, resisting arrest | arrests | missing | M | 21, 49 | Low-star police response | done lane police-combat (no instant bust: the officer reaches the player on foot, pulls him out of a stopped car first, grabs him and cuffs over 2.5 s, hands behind the back; "Mash F to break free" bar: free shoves the officer down for 2.2 s and adds a star for resisting arrest (wanted 0.3.0 ResistingArrest), else BUSTED, bail and the station; sprinting away before the grab also works) |
| 51 | Archetype dispositions (commuter reports, student flees, regular fights back, shopper pays) | NPC reactions | missing | M | 49 | Makes crowd reactions varied | todo |
| 52 | Mugging pedestrians at gunpoint, cash drops | crime | missing | M | 6, 9, 17, 51 | Quick money crime | todo |
| 53 | Cash pickups (dropped wallets, 35 s expiry) | economy | missing | S | 2 | Small reward loop | todo |
| 54 | Suspect description (car model/colour), "description broken", minimap search circle | wanted | missing | M | 17 | Makes escaping a skill | done lane/police-perception (com.gamesystems.wanted 0.4.1 knowledge mode: reported / pursuit / search / cooling, a growing wanted area, car + clothes in the description, "Description broken"; police 0.4.0 perception (sight cones, line of sight, hearing, 0.5-1.5 s recognition) and area search; minimap zooms out to show the area; traffic 0.7.1: a closing or searching unit stops for the player's car by its real pose, never drives into it) |
| 55 | Repair + respray shop Slant Motor Works ($90 / $120, respray clears wanted if unseen) | shops | missing | M | 2, 17 | Classic GTA escape and money sink | todo |
| 56 | Roadblocks (2 cars, heavy Tolvan at 4 stars) + spike strips (3 stars) | police | done | M | 19, 24, 40 | Star escalation | done lane/police-escalation: GameSystems police 0.6.0 RoadblockPlanner on the lane graph ahead of the believed heading (never in view, never by the player); 2 SUVs at 3 stars, 3 SUVs or a generic box van at 4 (stands in for the Tolvan, which has no model yet); lanes closed for traffic, officers posted behind and shooting under the star rules, spike strip across the lanes |
| 57 | Box and PIT manoeuvres | police | missing | L | 19 | Pursuits that end in crashes | todo |
| 58 | Police helicopter with spotlight at 5 stars | police | done | M | 17 | Top-star escalation | done lane/police-escalation: original helicopter (rotor, generic livery) from 5 stars, flies to the last known position through PolicePerception, spotlight cone; in the beam the player is identified at once; no shadow on MINIMAL, leaves below 4 stars |
| 59 | Minimap dynamic blips: police, search radius, crime, shops, hospital | minimap | partial | S | 19 | Blip kinds ported; only missions fed | partial 40e75ee (police blips, blinking while wanted; search radius/crime/shops/hospital still todo); the wanted area circle done lane/police-perception (red in pursuit, flashing grey/blue searching; the map zooms out to fit it); crime/shops/hospital still todo; lane/map-gps: shops, hospitals, the police station, parked cars and the last car on the minimap (only inside its circle) and the pause map; crime blips still todo |
| 60 | Pause map: full city, pan/zoom, waypoint, legend, pad | map | done | M | - | Players get lost in a real-size city | done lane/map-gps: M / pad Back opens the whole city (tools/city-map.mjs from the export: roads by class, blocks, water, district names, out-of-reach dimmed), paused like the pause menu; drag/WASD/stick pan, wheel/Q E/triggers zoom; click or A sets the waypoint, a click on it clears it; legend, player arrow, every blip, the wanted area |
| 61 | GPS route to waypoint/objective (lane graph, reroute, ground line) | map | done | M | 60 | Lane graph exists | done lane/map-gps: GameSystems traffic 0.8.0 GpsPlanner (A* over the lane graph, one-way lanes, closed edges) and GpsTracker (rerouted past 25 m, arrival clears the waypoint); line on the minimap and the map (purple to a waypoint, yellow to the mission objective), a ground ribbon on LOW and up (off on MINIMAL) |
| 62 | Interaction dialog UI kit (shop/ATM/garage dialogs, keyboard/pad) | menus | missing | M | - | All shops and garages need it | todo |
| 63 | Interaction prompts for all actions + gamepad glyph swap | hud | partial | S | - | Teaches new verbs as they land | todo |
| 64 | Notifications/toasts (saved, radio station, rest) | hud | partial | S | - | Feedback for many features | todo |
| 65 | Controls sheet (F1/Tab), context hint bar, first-run tips | onboarding | partial | M | - | Controls live only in README | todo |
| 66 | Gun store Latch & Lead + workbench (parts, finishes, preview); shut when wanted/at night | shops | missing | L | 2, 5, 62 | Money sink for guns | todo |
| 67 | Wren Corner Market counter (first aid, vest) | shops | missing | M | 1, 2, 62 | Heal/armour loop; counter at the door, walk-in later (#118) | todo |
| 68 | Safehouse Wren Flat: save ring, cot rest +6 h | properties | missing | M | 28, 35 | Where the player saves | todo |
| 69 | Wren Flat Garage: buy used Mote $240, register driven car, sell parked car | properties | missing | M | 2, 28 | Owned cars, as the owner wants in saves | todo |
| 70 | Quick-save/quick-load checkpoint | saves | missing | S | 28 | Testing and player convenience | done lane/saves-title (F5 / F9 through the autosave slot; refused while wanted or on a mission; the debug hit moved to F8) |
| 71 | Phone: contacts to start missions, quick-save, abandon mission | phone | missing | M | 28 | Missions now start only at rings | todo |
| 72 | Title screen + New game / Continue / Load | menus | missing | S | 28 | Game boots straight into play | done lane/saves-title (keyboard, pad and mouse; automated runs skip it) |
| 73 | Settings page: mouse sensitivity, invert Y, FOV, shake, resolution, window, vsync, frame cap | settings | missing | S | - | Desktop basics | partial lane/audio-mix (pause menu Settings page: volumes, mute, look sensitivity, invert Y, FOV in PlayerPrefs; still to do: shake, resolution, window, vsync, frame cap) |
| 74 | Settings: weather pick, day length | settings | missing | S | 35, 36 | Web parity | todo |
| 75 | Automatic quality tier from frame time | LOD | missing | S | - | Web parity; manual tier only | todo |
| 76 | Key rebinding via Input System actions | controls | missing | M | 73 | Input is hard-coded key reads | todo |
| 77 | Accessibility: reduced motion, colour-blind map, HUD scale, subtitles toggle | accessibility | missing | S | 73 | Web parity | todo |
| 78 | Ambient crime world: NPC carjacks, muggings, police response, foot chases | crime world | missing | XL | 13, 19, 22, lane carjack | Living city with crime | todo |
| 79 | Store holdup (aim at clerk, bag fills, alarm; clerk complies/calls/heroes) | crime | missing | M | 6, 17, 67 | Big money crime | todo |
| 80 | Bodied traffic cars that crash, dent and get shoved | traffic | missing | L | lane traffic-motion | Crashes into traffic feel fake with kinematic proxies | todo |
| 81 | Runtime paint scratches, wear, grime, glass crash marks | damage | partial | M | - | Kit exists; only used at import | partial 9f43fcf (bullet dents + glass cracks at runtime; no scratches/grime yet) |
| 82 | Turn indicators / hazard lights | lights | missing | S | - | Small believability extra | todo |
| 83 | LOD: building LODs, octahedral impostors, dithered cross-fade | LOD | partial | L | - | Popping is visible; far detail per realism goal | todo |
| 84 | Landmarks (Ledger Needle, Brindle Hoist, Cinder Twins) as silhouettes + map markers | far field | missing | M | - | Skyline orientation | todo |
| 85 | Smashable props (lamps snap, hydrant spray, bins tumble, bollards stop cars) | street furniture | missing | L | - | Crashing into furniture is a GTA staple | todo |
| 86 | Idle activities: phone, hail, bench sitters, gesturing pairs | pedestrians | partial | M | - | Crowd looks busier | todo |
| 87 | Voice barks + captions (original voice pack) | conversations | missing | M | 31 | Prereq for all NPC speech | todo |
| 88 | Voiced walking pairs and NPC-NPC conversations | conversations | partial | M | 87 | Kit runs talks silently | todo |
| 89 | NPC voices about cars (carjacked lines, yells) | passengers | missing | M | 87, lane carjack | Carjack payoff | todo |
| 90 | NPC look variety (wardrobe catalog, outfits, faces) | pedestrians | partial | M | - | 8 casts repeat visibly | todo |
| 91 | Player social verbs (greet/compliment/insult, keys 4/5/6) | conversations | missing | L | 49, 87 | Web parity | todo |
| 92 | Talk key (7) dialogue: ask the way, tips, small talk | conversations | missing | L | 61, 87 | Web parity | todo |
| 93 | Whole city playable: stream all sections, drop the wall | streaming | partial | XL | building archetypes per district, streaming at scale | Real-size city is the goal; big | todo |
| 94 | Distinct districts dressed (Alderbank, Brindle Quay, Cinderworks, Mallowmere Park) | districts | partial | XL | 93 | Only Ledger Heights is dressed | todo |
| 95 | Highway Outer Reach (ramps, deck, barriers) | city | missing | L | 93 | Fast driving space | todo |
| 96 | More weather: cloudy, overcast, storm with lightning, fog, snow cover | weather | partial | L | 36 | Kit has kinds; look uses clear/rain only | todo |
| 97 | Cats and dogs (approach, feed/pet E, flee, hit reactions) | animals | missing | L | - | Web parity | todo |
| 98 | Pigeon flocks, gulls, perched cats, walked dogs | animals | missing | L | 97 | Web parity | todo |
| 99 | Fuel, fuel types, gauge, refuel at Brindle Fuel | economy | missing | M | 2, 44 | Web parity | todo |
| 100 | Bank account + ATMs | economy | missing | M | 2, 62 | Web parity | todo |
| 101 | Taxi side job (Shift+J, fare, tip, streak) | activities | missing | L | 2, 45, 61 | First side activity | todo |
| 102 | Street races Survey Mile / Foundry Dash (AI opponents) | activities | missing | L | 2, 61 | Web parity | todo |
| 103 | Stunt jumps (6 ramps, payout, airborne camera) | activities | missing | M | 2 | Web parity | todo |
| 104 | Collectibles: 24 atlas tabs with milestone pay | activities | missing | S | 2, 28 | Web parity | todo |
| 105 | Stats page | menus | missing | S | 101-103 | Web parity | todo |
| 106 | Emergency services: ambulances to injured, fire trucks to burning cars; paramedic/firefighter shifts | emergency | missing | L | 8, 20, 24, 41 | Web parity | todo |
| 107 | Business kit: 11 lots, hours, staff, customers, food vitals (port com.gamesystems.business) | shops | missing | XL | 2, 62, 99 | Web parity; outdoor lots first | todo |
| 108 | Clothing outfitter + barber, saved look | shops | missing | L | 2, 90 | Web parity | partial lane/police-perception (minimal only: jacket/trousers colourways at 3 wardrobe points, $40, for the police description; outfitter shop, barber and saved look todo) |
| 109 | City buses on timetable, stops, shelters | transit | missing | XL | bus model | Web parity; big | todo |
| 110 | Ride bus/train as passenger, fares, skip-stop fast travel | transit | missing | L | 2, 109 | Web parity | todo |
| 111 | Drive bus/train shift (J) + driver-seat view (B) | transit | missing | L | 109 | Web parity | todo |
| 112 | Metro trains | transit | missing | XL | rail geometry in export | Web parity; big | todo |
| 113 | Owned garages: store cars, buy/upgrade, insurance, valet | garages | missing | XL | 69 | Web parity beyond Wren Flat | todo |
| 114 | Crash replay (V) + photo mode | menus | missing | L | - | Web parity; polish | todo |
| 115 | Drive-by shooting | weapons | missing | M | 6 | GTA extra, not in web | todo |
| 116 | Health/armour pickups, weapon wheel, SWAT/military escalation | combat | missing | M | 1, 22 | GTA extra | todo |
| 117 | Gangs and turf | gangs | missing | XL | 22, 51 | GTA extra; big | todo |
| 118 | Walk-in shop interiors (market, armory, outfitter, barber) | interiors | missing | XL | building kit interiors | Polish over counters | todo |
| 119 | Enterable safehouse interior (save/sleep) | interiors | missing | M | 28 | Polish | todo |
| 120 | Multi-floor enterable buildings (lobbies, lifts, rooftops) | interiors | missing | XL | building kit interiors | Extra | todo |
| 121 | Property purchase, more safehouses, rentals with income | properties | missing | L | 2, 28, 118 | Extra | todo |
| 122 | Pedestrian daily schedules (commute, lunch, nightlife) | pedestrians | missing | L | 35 | Extra | todo |
| 123 | Umbrellas and shelter-seeking walkers in rain | pedestrians | missing | M | 36 | Extra | todo |
| 124 | Street scenarios (vendors, buskers, workers, joggers) | pedestrians | missing | L | - | Extra | todo |
| 125 | Seasons | weather | missing | L | 96 | Extra | todo |
| 126 | Real radio content (music, DJ, ads) | audio | missing | L | lane small-fixes (radio) | Placeholders today | todo |
| 127 | Tow truck / impound lot | parking | missing | M | 19, 28 | Extra | todo |
| 128 | Vehicle tuning/mod shop | shops | missing | L | 55 | Extra | todo |
| 129 | Cockpit / first-person driving camera | driving | missing | M | car interiors | Extra | todo |
| 130 | Boats | boats | missing | XL | water system | Extra; big | todo |
| 131 | Player-flyable helicopters/aircraft | vehicles | missing | XL | - | Extra; big | todo |
| 132 | More story missions + mission select/replay | missions | missing | XL | 23 | Content after systems | todo |
| 133 | Voiced dialogue, subtitles, cutscenes for missions | missions | missing | L | 87 | Polish | todo |
| 134 | Phone apps: texts, call-a-car, map, settings | phone | missing | M | 71 | Extra | todo |
| 135 | Vigilante/paramedic/firefighter side missions | activities | missing | L | 19, 106 | Extra | todo |
| 136 | Achievements / 100% tracker | menus | missing | M | 28, 105 | Extra | todo |
| 137 | Localization | menus | missing | M | - | Extra | todo |
| 138 | Accessibility extras: text size, hold/toggle, high contrast, rumble toggle | accessibility | missing | M | 73 | Extra | todo |
| 139 | Stoppable witness calls: react, phone out, call (6-12 s, driver 5-8 s); marker over the caller, red minimap pulse, HUD call bar; E within 4 m or a gun aimed stops it, a hit cancels it, out of sight before the phone means no call | wanted | partial | S | 16, 17 | Owner feedback: 1-2 s calls gave no chance to stop the police being called (ranked with 16/17, added at the end) | done 788d6d3 (com.gamesystems.wanted 0.2.0: calls staged react, phone out, talk, 6-12 s, a pulled-out driver 5-8 s; up to 3 callers, the first through counts, later ones add 15%; phone marker over the caller (a cheap unlit disc on every tier), red minimap blips, blinking stars and a WITNESS CALLING bar; E within 4 m or a gun aimed stops a call (aiming is menacing others can see), a hit stops it and is reported as a new crime, out of sight before the phone means no call; police reports cannot be stopped) |
| 140 | Polish-1: ammo boxes olive with a yellow band (URP Lit material assets, no magenta in builds); "E  Stop call" prompt within 4 m of a caller, E / pad B only on foot outside the pause menu; call marker just above the caller's head bone; a hit from cover is called in by those who see the victim fall and heard the shot (slower, no car or heading described); the pulled-out driver is the real carjack victim, not the last walker to join | wanted | done | S | 139 | Player-visible fixes from playing 139 | done f1d192d |
| 141 | Traffic keeps a real gap from the player's two-wheeler and from each other at junctions: the player's vehicle seen by its outline (not its centre), 0.6 m pass/lane-change clearance, no junction entry across the moving bike, a body still in the junction or a red-runner | traffic | partial | S | - | Smokes failed on traffic cars 0.15-0.18 m into the bike; a MINIMAL run had a bike/car junction crash and a car crossing into another | done a96fcf1 (com.gamesystems.traffic 0.7.0; the test rider no longer runs wide into cars waiting at the line) |

## Running now

- lane/carjack: F at a slow traffic car pulls the driver out and takes it; driver walks off (the carjack is reported to the wanted level since #17).
- lane/traffic-motion: traffic cars as bicycle bodies, brake for the player, no sideways slide.
- lane/small-fixes: walkers avoid bus shelters (committed); car radio port (stations, schedule, muffle) and bicycle chain sound in progress.
- lane/junction-signals: pedestrian walk/don't-walk lights, concurrent phases (no commits past main yet).
- lane/silent-tests: mute game audio in unity-run editors and smoke players (AutomationMute).

## Done in Unity

- Driving: player car physics (chassis, tyres, handbrake, reverse), chase camera + look back, get in/out of parked cars, mission drive legs, speedometer + speed-zoomed minimap, player lights + headlight beams.
- Damage: dents, parts open/crack/fall off, crash health/crumple.
- Bikes: Tallow bicycle and Basalt 650 (ride, lamps, audio, crash).
- Traffic: lane-graph sim (IDM/MOBIL, signals, tier budgets, near/far meshes), reacts to the player with solid proxies, actuated signals with lit heads, pedestrian push-button calls.
- Crowd: sidewalk walkers with destinations and crossings, tier density with near/mid/far bands, spacing and yielding, flee from fast cars.
- City: deterministic export import, tile streaming + floating origin, far field (masses, land, sea, night lights, haze), district label on HUD.
- Look: sun/moon/night sky/exposure, streetlights, window and business-hours lights, rain visuals and puddles, glass doors, interior-mapped facades, street furniture and trees.
- Missions: runner, start rings, J start/retry, Corner Courier end to end, mission HUD.
- Menus/HUD: pause menu, loading screen, FPS/quality/position strip, minimap with mission blips.
- Police knowledge (lane/police-perception): units and officers see (cones, line of sight) and hear; reports send units to the place, they search the wanted area; only an identification is a pursuit; car and clothes in the description, broken when changed unseen; wardrobe outfit change.
