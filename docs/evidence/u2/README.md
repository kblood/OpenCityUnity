# U2 evidence: URP look and building kit (U2a + U2b on the look stub)

Player: Mono, built from `lane/u2` at `a43bee7` (`Builds/look-a43bee7803.zip`, unity-run job `u2build5`). Smokes: `--smoke look`
on the RTX 3080 Ti through OpenCity `scripts/gpu-run.mjs` (one 4-step job per run: HIGH, MEDIUM, LOW, MINIMAL), 2560x1440
windowed, D3D12, 300 warm-up + 1200 timed frames, static chase camera at each anchor.

Scene: the look stub (`Assets/OpenCity/Look/Resources/OpenCityLook/Stub/ledger-heights.stub.bytes` (gzipped JSON), schema
`opencity-unity.look-stub.v1`), dumped by `tools/look/look-stub.mjs` from the browser's own generator at OpenCity `f40eb8d6`
(its `src/` is identical to U1's pinned export commit `6a3255b9`) over U1's 12 core tiles (`[-48, -48, 720, 528]`):
61 sites, 321 street lamps, 2159 marking decals. The same look on U1's imported tile scenes is in [On U1's imported city](#on-u1s-imported-city---city-city) below.

## Results (`smoke/summary.json`, per-tier `smoke/*.results.json`)

| Run | Tier | GPU p50 / p95 ms | Frame p50 ms | Decals | Notes |
|---|---|---|---|---|---|
| day | HIGH | **2.46** / 2.82 | 3.31 | on | 7.08 M vertices in the scene, 2245 renderers |
| day | MEDIUM | 1.53 / 1.95 | 3.52 | on | |
| day | LOW | 0.90 / 1.18 | 2.21 | on | |
| day | MINIMAL | 0.49 / 0.53 | 1.43 | mesh fallback | |
| night 1, wet 1 | HIGH | **2.78** / 3.17 | 3.66 | on | lamp spots within 160 m |
| night 1, wet 1 | MEDIUM | 1.70 / 2.05 | 4.51 | on | 110 m |
| night 1, wet 1 | LOW | 1.03 / 1.30 | 2.39 | on | 70 m |
| night 1, wet 1 | MINIMAL | 0.55 / 0.58 | 1.41 | mesh fallback | 40 m |

Archetypes built in every run (route note `archetype.*`, the route fails with exit 8 if one is missing): house-real 21,
apartment-real 18, parking-garage-real 10, tower-real 8, storefront-row 3, safehouse-garage 1. These are all 6 archetype ids
of the slice's city export (EditMode test `StubHasEverySliceArchetypeOfTheCityExport`).

## Sheets

- `sheets/day-grid.jpg`: Unity day, 6 anchors x 4 tiers.
- `sheets/nightwet-grid.jpg`: Unity night factor 1 + wet factor 1, 6 anchors x 4 tiers.
- `sheets/compare-<tier>.jpg`: browser (left, `browser/shots.json`) vs Unity (right), day, per tier.
- `sheets/compare-night-wet-high.jpg`: browser at hour 0 in rain (`browser/shots-night.json`) vs Unity night 1 + wet 1, HIGH.

The browser shots come from OpenCity `scripts/u2-anchor-shots.mjs` (same anchors, same chase rig: boom 4.65 m, pitch 0.17,
shoulder 0.82 m, pivot 1.28 m, FOV 59). The browser has the player, cars and walkers; Unity's look route has none (U5, U6,
U7 own them). The police-station anchor's camera stands inside a storefront in the browser too.

## Gaps seen in the sheets (not acceptance items)

All three are fixed in the [follow-up](#follow-up-night-parity-ad-panes-light-pools-context-ring-dressing-over-frames-followup).

- Shop interiors at night: the browser lights a trading shop's stock through the glass (indoor fill per lit cell, light
  groups by kind and business hours); Unity's interiors are dark at night and the garage-ledger stair door reads too bright.
- The bus-shelter and pavement ad panels are blank (dark) in Unity; the browser draws a poster.
- The browser's forecourt light pools (additive floor decals) are not drawn; Unity relies on the lamp spot lights.

## On U1's imported city (`--city`, `city/`)

Player: Mono, built from `lane/u2` at `d5dedac` (`Builds/win64-d5dedace80.zip`, unity-run job `u2build7`, `Ci.BuildWindows`: the
Build Settings scenes plus U1's 23 imported scenes). Same machine, resolution, frames and anchors as above; the route is
`--smoke look --city` (day), and `--city --night 1 --wet 1`.

How it works: `CityLook` sits on CityBoot's `City` object (the importer writes it; importer version 3). Each core tile is dressed
when it loads. The tile gets its share of the street layer (`LookStub.Clip` over the tile's manifest rectangle: ground, roads,
slabs, markings, furniture, trees, lamps, structures). Each of U1's `BuildingSite` markers gets its site's building from the
stub by site id, hung under the marker, so U1's lot and yaw place it. The importer's flat-colour mesh is hidden on a dressed
tile; its colliders stay. The 11 context tiles keep the flat mesh, since the stub covers the core only. The shaders get the
floating origin (`_OC_Origin`), so window rooms and paving stay put across a rebase. U1's own `city-*` routes turn the dressing
off (`CityDressing`), so its minimap overlay check still sees the flat city (`smoke/u1-city-*-high.results.json`: both pass).

| Run | Tier | GPU p50 / p95 ms | Frame p50 ms | Notes |
|---|---|---|---|---|
| day | HIGH | **2.21** / 2.55 | 3.69 | stub run: 2.46 |
| day | MEDIUM | 1.42 / 1.48 | 3.25 | |
| day | LOW | 0.86 / 1.04 | 2.95 | |
| day | MINIMAL | 0.59 / 0.63 | 2.17 | mesh markings |
| night 1, wet 1 | HIGH | **2.44** / 2.77 | 3.70 | stub run: 2.78 |
| night 1, wet 1 | MEDIUM | 1.54 / 1.59 | 3.44 | |
| night 1, wet 1 | LOW | 0.90 / 1.10 | 3.04 | |
| night 1, wet 1 | MINIMAL | 0.57 / 0.60 | 1.97 | |

Every run (`city/smoke/summary.json`): 12 of 23 tiles dressed (the core), 61 of 61 site markers built, 0 missing, all 6
archetypes (same counts as above), the worst marker 0.504 mm and 0.0004° off the stub's lot (U1 rounds lots differently; the
route fails above 1 mm). The scene totals equal the stub run's: 7.08 M vertices, 2159 decals, 321 lamps. Dressing the 12
tiles takes 1.76 to 1.89 s in all (about 150 ms per tile, `dressMs`).

Sheets (`city/sheets/`):

- `stub-vs-city-day-high.jpg`, `stub-vs-city-nightwet-high.jpg`: the look-stub run (left) against the city (right). They are
  the same picture at every anchor.
- `browser-vs-city-day-high.jpg`, `browser-vs-city-nightwet-high.jpg`: the browser's shots against the city.
- `day-grid.jpg`, `nightwet-grid.jpg`: 6 anchors x 4 tiers.

Found on the way: the first city player (`ad9c304`) drew white ground, blank signs and untextured trees. `CityLook` loads the
texture arrays while CityBoot's single-mode load is still running `Resources.UnloadUnusedAssets`, and a texture that only
shader globals point at counts as unused. `LookGlobals` now holds them in a static list (fix `d5dedac`). The route fails
without them and notes `texturesReloaded` (0 in every run).

## Follow-up: night parity, ad panes, light pools, context ring, dressing over frames (`followup/`)

Player: Mono, built from `lane/u2` at `bb396dc` (`Builds/win64-4d1ee3d6bd.zip`: unity-run job `u2fbuild2`, whose snapshot
`4d1ee3d` has the same tree as `bb396dc`). Same machine, 2560x1440, D3D12, 300 warm-up + 1200 timed frames, anchors and rig
as above; `--smoke look --city --wide` (day, hour 12) and `--city --wide --night 1 --wet 1` (hour 0). The "before" column of
the sheets is the city run above (player `d5dedac`); the browser column is OpenCity `scripts/u2-anchor-shots.mjs` at the same
anchors (hour 12, and hour 0 in rain; `--views` and `--view-anchor` added on OpenCity `lane/u2-followup`, `2abec909`).

| # | Defect | Fix (commit) | Sheet |
|---|---|---|---|
| 1 | Night shop glass milky, stock hidden | Stub v2 carries the browser's light groups: every lit part (glass, details, lit panels, signs, pools) names its group, with the group's kind (`LIGHT_KINDS`) and its business's hours. `LightGroups` turns night factor and clock hour into a level per group in a small texture the shaders read (`_OC_Groups`). Shop glass is the browser's (opacity 0.42, metallic 0.35, glow by its group); a detail in a lit cell gets the indoor fill (`e4b3e47`) | `followup/item1-shop-glass.jpg` |
| 2 | Blown-out white block in the Wren Corner Market window | The fridge row's lit panel glowed at a fixed share of the night factor; it now glows by the shop's group and hours like the browser's (level x share x 2.4), and the glass in front is clear (`e4b3e47`) | `followup/item2-market-window.jpg` |
| 3 | garage-ledger stair core see-through by day, stair door too bright at night | Night: glass with no light group (the stair door) never lights, as in the browser; glass doors are the browser's `glassDoor` batch (door colour, opacity 0.38, no glow) (`e4b3e47`). Day: the door crop now matches the browser's. The view through the transom above the door is the browser's too: its generator puts no back wall on that core (a ray through the door meets nothing for 12 m) | `followup/item3-garage-stair.jpg` |
| 4 | police-station black rectangle | A shop sign's dark panel body, seen from inside the storefront. A sign with lettering is now only its single-sided face on the street side, 6 mm proud of its box, as the browser draws it (`e4b3e47`) | `followup/item4-police-sign.jpg` |
| 5 | Bus shelter ad panels black | The stub carries the bus stop panes (transit `stopPanes`, with the browser's serial for maps and adverts). `panes.png` is the browser's `SHELTER_ART` painted by `tools/look/build_signs.py` (ledger: MIT, Fira Sans OFL-1.1); map and adverts back-lit, timetable lit by the pole's lamp (`e4b3e47`) | `followup/item5-shelter-panes.jpg` |
| 6 | Forecourt light pools missing at night | The stub carries the browser's pools (`view.js` pools: floor, ceiling, wall); `SG_Pool` draws them additive, by their group (`e4b3e47`). They read dimmer than the browser's under the storefront canopy and at the garage deck | `followup/item6-light-pools.jpg` |
| 7 | Dressing about 150 ms per tile on the main thread | `CityLook.Dress` is a list of short steps run under a 6 ms budget per frame (`e4b3e47`), the steps split until none is long: site parts, mesh packing in 8192-vertex chunks, trees in 16s, markings in 64s (`bb396dc`) | walk table below |
| 8 | 11 context tiles undressed | The stub carries the street layer over the ring (`ContextRing 1`); `CityLook` dresses the context tiles with it: ground, roads, markings, furniture, trees, lamps (`e4b3e47`). The seams between core and ring tiles are continuous in the wide shots. The ring has no buildings yet: U1's importer writes no site markers on context tiles (the browser shows houses, a petrol station and flats there) | `followup/item8-context-ring.jpg` |
| 9 | Fresh-checkout breakages | Ledger hashes staged blobs (CRLF clones), `.gitattributes` pins licence texts to LF, `fetch-opencity` runs `npm ci` in its cache (`8452716`) | fresh-worktree run below |

The pavement is left as it is, as asked. It reads grittier than the browser's flat paving (see any day row of the sheets).

Static runs (`followup/smoke/summary.json`, per tier `followup/smoke/{day,nightwet}-<tier>.results.json`): all 8 pass; 23 of 23
tiles dressed (12 core, 11 ring), 61 of 61 site markers, 0 missing, all 6 archetypes. With the ring dressed the scene holds
10.28 M vertices (8.60 M of them trees), 3086 decals, 479 lamps and 250 light groups.

| Run | Tier | GPU p50 / p95 ms | Frame p50 ms | Before (city run above) |
|---|---|---|---|---|
| day | HIGH | **2.21** / 2.52 | 3.81 | 2.21 |
| day | MEDIUM | 1.42 / 1.69 | 3.70 | 1.42 |
| day | LOW | 0.84 / 1.45 | 3.65 | 0.86 |
| day | MINIMAL | 0.58 / 0.66 | 2.43 | 0.59 |
| night 1, wet 1 | HIGH | **2.43** / 2.74 | 3.95 | 2.44 |
| night 1, wet 1 | MEDIUM | 1.55 / 1.85 | 4.25 | 1.54 |
| night 1, wet 1 | LOW | 1.01 / 1.28 | 3.41 | 0.90 |
| night 1, wet 1 | MINIMAL | 0.79 / 0.90 | 2.95 | 0.57 |

Walking across tile borders (item 7): `--smoke look --city --walk` on HIGH walks the chase camera at 20 m/s from x -230 to
600 along z 0. That is 9 tile loads with dressing and one floating-origin shift, about 10 800 frames. A frame counts "from
dressing" when it is over 33 ms and dressing ran in it. `--dress-budget 1000` gives the old behaviour (a whole tile in one
frame).

| Player | Dressing | Frame p50 / p95 / p99 / max ms | Frames > 33 ms (from dressing) | Worst dressing in one frame |
|---|---|---|---|---|
| `e997af6` | whole tile per frame (`--dress-budget 1000`) | 3.82 / 5.43 / 7.10 / 223.84 | 7 (7) | 220.2 ms |
| `e997af6` | 6 ms budget, whole-site steps | 3.64 / 5.22 / 6.18 / 58.07 | 14 (14) | 54.7 ms (one tower-real site) |
| `bb396dc` | 6 ms budget, short steps | 3.64 / 5.50 / 8.69 / **31.70** | **0 (0)** | 9.7 ms |
| `bb396dc` | repeat, another lane's editor build running | 4.21 / 9.58 / 28.27 / 69.58 | 65 (**0**) | 11.2 ms |

The slowest steps of the quiet run: apartment-real walls 8.5 ms, parking-garage-real walls 7.5, tower-real glass 7.4, street
furniture 6.5 (`walk.slowDressSteps`). A tile's dressing now spreads over about 20 frames (182 frames with dressing for 9
tiles, 949 ms in all). The repeat ran while another lane's Unity build shared the CPU: its 65 slow frames had no dressing
over budget in them. A third run, during this lane's own fresh-worktree fetch (a git repack) and that build, is not counted:
686 ms max, 17 frames from dressing, one 180 ms mesh step. Frame times on this machine are only worth reading when nothing
else runs. `walk-*.results.json` hold every note.

Fresh worktree (item 9 and acceptance): a new `git worktree add` of `lane/u2` at `7bd9f24` (`bb396dc` merged with main), then
`node tools/fetch-kits.mjs` and `node tools/fetch-opencity.mjs` (a cold OpenCity cache: shallow checkout, `npm ci`, vendor,
export). All six CI steps of `.github/workflows/checks.yml` pass there (node tests 26 of 26), as do `fetch-kits --check` and
`fetch-opencity --check`. EditMode through unity-run (`u2ffresh1`, clean tree): 36 of 36 pass.

## Follow-up 2: ring buildings, sea and horizon, lamp pools, night tune, dressing at import, clouds (`followup2/`)

Player: IL2CPP, built from `lane/u2` at `26d1ac7` (unity-run job `umxig227l3b60`; its snapshot `4c0a7d7` is `26d1ac7` plus
these sheets). Same machine, rig and anchors as the follow-up: 2560x1440, D3D12, 300 warm-up + 1200 timed frames,
`--smoke look --city --wide` (hour 12, clear) and `--city --wide --night 1 --wet 1` (hour 0, rain). The "before" column of
the sheets is the follow-up's player (`bb396dc`); the browser column is the follow-up's browser shots (OpenCity
`2abec909`). No OpenCity change this time. Numbers below are means over fixed regions of the HIGH frames at 1920x1080
(browser / before / after); they only compare where the frames share the camera (the wide anchor, the plaza).

| # | Item | Change (commit) | Sheet |
|---|---|---|---|
| 1 | Context-ring buildings | The look stub carries every ledger site and structure over the whole street area (importer v4), so the 11 context tiles get their houses, petrol station and flats: 160 sites placed on HIGH, 0 missing, worst 0.52 mm off (`7df9fd4`) | `followup2/f2-item1-ring-buildings.jpg` |
| 2 | Sea, coastline, horizon | `tools/look/far-field.mjs` dumps the browser's far field (GameSystems `extensions/far-field`) into `far-field.stub`; `FarField` builds it per tier: region masses with the facade window grid, the land ring to 16 km, the sea and the bay (`SG_Water`: waves on MEDIUM and HIGH, a calm tilt on LOW, a flat shaded plane on MINIMAL), the night street and aviation lights, the tier's far plane and haze length. The tiles' ground stops at the bay's quay. Builds keep the exponential fog variants (stripping had dropped `FOG_EXP`, so players had no haze). The haze follows the weather's fog and the camera height like the browser's `applyFarFog` (`FarField.HazeDensity`); the night haze is the browser's warm grey (`CityLight.NightFog`). Day horizon band 165,182,194 / 192,203,207 / 172,189,199; day sea 111,148,158 / 156,157,143 (the ground plane) / 116,152,163; night band 45,41,39 / 26,36,42 / 46,43,39; night sea 26,25,27 / 22,30,35 / 31,30,27 (`133604c`, `5c67e29`, `a117027`) | `followup2/f2-item2-horizon.jpg` (wide anchor, hour 12 and hour 0) |
| 3 | Night lamp pools | Every lamp paints the browser's two additive pools at its level and tint, on every tier and at any distance (the browser's one pool batch, one draw). MEDIUM and HIGH light the lamps near the camera with spot lights and fade the pools in as the spots fade out, so no lamp is lit twice; MINIMAL and LOW have pools only, like the browser. Wide anchor, brightest 2% of the city: 111,99,81 / 70,72,71 / 116,109,91 (`133604c`) | `followup2/f2-item3-lamp-pools.jpg` |
| 4 | Tune toward the browser | Wet night ground: the night skylight is the browser's hemisphere at 0.2 plus its 0.08 ambient, blended from the day in linear (the old blend kept the day sky's blue); plaza ground 17,18,23 / 23,27,41 / 18,20,24. Plaza upper windows: the site glass's night glow x 0.6 (`_OC_Tune2.x`); brightest 20% 89,78,64 / 147,125,92 / 101,82,58. Fridge row: lit panels x 0.6; 99th percentile 198,190,178 / 222,227,229 / 189,198,200 (the browser's reads warmer). Police station glass by day: reflections scale with the glass's opacity; the view through the pane is 89,92,85 / 104,104,101 / 100,98,92, still greyer than the browser's (`133604c`, `5c67e29`, `a117027`, `26d1ac7`) | `followup2/f2-item4-tune.jpg` |
| 5 | Dressing baked at import | `CityImporter` v5 bakes each tile's dressing into its scene (`LookBaker`); run-time dressing stays only as the fallback for a tile with no bake. Walk table below (`133604c`) | `followup2/f2-item5-baked-dressing.jpg` (same look as run-time dressing) |
| 6 | Clouds from the weather kit | `CloudLayer`: the browser's one cloud layer (`three-dome.js`) on a dome round the camera, density from `com.gamesystems.weather` `CloudCover` (clear 0.06, rain 0.92), 4 octaves on HIGH, 3 on MEDIUM and LOW, none on MINIMAL, as the browser's tiers. Night clouds take the browser's `tintSky` grey and haze glow; the moon dims under cover. The dome stays where the haze leaves 1/16 of it, so the fog it takes back out stays invertible in rain (`133604c`, `a117027`). Night sky over the wide anchor 40,37,39 / 6,13,25 / 50,44,45 | `followup2/f2-item6-clouds.jpg` |

Calibration (`a117027`, `26d1ac7`), from flag runs on the wide anchor and the plaza against the browser frames:
`CityLight.NightFog` 80,69,60 (sRGB: URP fogs before the tone mapping, the browser after), `NightSkyGain` 0.9,
`LookGlobals.DefaultTune` (1, 0.3, 0.6, 0.25), `DefaultTune2.x` 0.6, `FarField.DefaultTune` (0.6, 1, 0.85),
`CloudLayer.NightGain` 1.8, day fog 0.68,0.775,0.85. The look route's flags (`--tune`, `--far-tune`, `--glass-glow`,
`--night-fog`, `--night-sky`, `--haze-gain`, `--cloud-gain`) override each one for a run.

Static runs (`followup2/smoke/summary.json`, per tier `followup2/smoke/{day,nightwet}-<tier>.results.json`): all 8 pass.

| Run | Tier | GPU p50 / p95 ms | Frame p50 ms | Before (follow-up) GPU p50 | Far masses | Far plane m | Haze density (street) |
|---|---|---|---|---|---|---|---|
| day | HIGH | **2.30** / 2.36 | 4.06 | 2.21 | 22 719 | 16 000 | 0.00041 |
| day | MEDIUM | 1.51 / 1.55 | 3.02 | 1.42 | 15 566 | 12 000 | 0.00051 |
| day | LOW | 0.87 / 0.91 | 2.31 | 0.84 | 5 160 | 8 000 | 0.00051 |
| day | MINIMAL | 0.62 / 0.66 | 1.80 | 0.58 | 3 741 | 7 000 | 0.00049 |
| night 1, wet 1, rain | HIGH | **2.50** / 2.57 | 4.57 | 2.43 | 22 719 | 16 000 | 0.00070 |
| night 1, wet 1, rain | MEDIUM | 1.62 / 1.75 | 4.58 | 1.55 | 15 566 | 12 000 | 0.00081 |
| night 1, wet 1, rain | LOW | 0.90 / 0.95 | 2.40 | 1.01 | 5 160 | 8 000 | 0.00082 |
| night 1, wet 1, rain | MINIMAL | 0.65 / 0.71 | 1.78 | 0.79 | 3 741 | 7 000 | 0.00080 |

Every run: 23 of 23 tiles, all 23 baked; 160 of 160 site markers, 0 missing; 11.5 M vertices, 479 lamps, 570 light
groups; about 25 600 far lights. Cloud cover 0.06 (clear) and 0.92 (rain). The haze density is the one the last shot's
camera (street level) gets; the wide anchor at 70 m gets less (the browser's `farGround` term).

Walking across tile borders on HIGH (item 5), as in the follow-up: 9 tile loads, one floating-origin shift. With the
dressing baked, a tile's dressing is one step of about 0.2 ms (`baked`).

| Player | Load | Frame p50 / p95 / p99 / max ms | Frames > 33 ms (from dressing) | Worst dressing in one frame |
|---|---|---|---|---|
| `bb396dc` (follow-up) | quiet | 3.64 / 5.50 / 8.69 / 31.70 | 0 (0) | 9.7 ms (time-sliced) |
| `26d1ac7` | quiet | 4.06 / 5.85 / 7.13 / 79.67 | 1 (**0**) | **0.15 ms** (baked) |
| `a117027` | quiet | 3.98 / 5.66 / 7.13 / 27.49 | 0 (**0**) | 0.22 ms |
| `a117027` | an EditMode run in another Unity editor | 4.50 / 7.04 / 9.24 / 26.90 | 0 (**0**) | 0.19 ms |
| `e588fc6` (unity-run snapshot of the item 2-6 work before `133604c`) | two other Unity jobs running | 36.28 / 113.09 / 253.91 / 1296.56 | 533 (**0**) | 0.98 ms |

`a117027` differs from `26d1ac7` only in the lit-room level, a shader global; the dressing is the same. The one slow frame
of the `26d1ac7` walk (79.7 ms at x 276 m) is the frame before a tile load, with no dressing in it; the same walk on
`a117027` had none. The last row (`followup2/smoke/walk-contended2-b2-high.results.json`) ran while two other Unity jobs
shared the CPU: hundreds of slow frames, none from dressing. Files: `followup2/smoke/walk-*.results.json`.

Fresh worktree (acceptance): `git worktree add --detach` of `lane/u2`, then the six CI steps of
`.github/workflows/checks.yml` (node tests 28 of 28) and EditMode through unity-run: 44 of 44 at `26d1ac7` (job
`umxig276s265b`). The first run, at `94a4a05`, failed 1 of 44 (`CloudsFollowTheWeatherCoverAndTheTiersOctaves` read the
night cloud gain as colour); `26d1ac7` fixes the test.

Left: the house pools glow cyan where the browser's are dim pale blue (the wide anchor's brightest pixels); the police
station's day glass and interior read greyer than the browser's bluish skylight indoors; the fridge row is as bright as the
browser's but cooler; the night towers' lit windows reach about 80% of the browser's (`towers` p99 115-125 against 143);
the plaza walls and flats read a little brighter at night (22,19,17 against 19,15,14).

## Follow-up 3: lamp pools, clean paving, rain, light levels, police by day, MINIMAL night sky, walk spike (`followup3/`)

Player: IL2CPP, built from `lane/u2` at `497d632` (unity-run snapshot `1043e51`, the same tree). Rig as before: 2560x1440,
D3D12, 300 warm-up + 1200 timed frames, `--smoke look --city --wide` (hour 12, clear) and `--city --wide --night 1
--wet 1` (hour 0, rain). The 8 static smokes and a HIGH walk ran on the farm's 5090 through gpu-run (OpenCity
`3fd635ec`, launcher v3); the HIGH walk and HIGH day and night + wet ran again on this PC's 3080 Ti, the machine of
the earlier numbers. The "before" column of the sheets is follow-up 2's player (`26d1ac7`). The browser column is new: the
same anchors on all 4 tiers, by day and at hour 0 in rain, shot on the 5090 through gpu-run with OpenCity's
`scripts/u2-anchor-shots.mjs` at `3fd635ec` (plus a boot wait, see Left). Numbers are means over fixed regions of the
frames at 1920x1080 (browser / before / after), HIGH unless a tier is named.

| # | Item | Change (commit) | Sheet |
|---|---|---|---|
| 1 | Street lamp pools | The near pools' share inside the spot lights' radius 0.6 -> 1.7 (`_OC_Tune2.y`), pool gain 1.6 -> 2.0 (`_OC_Tune2.z`). MINIMAL and LOW light no lamps, so their pools within 50 m of the camera take their own share, 2.4 (`LookGlobals.UnlitNearPoolShare`). Fixture-yard ground under the lamp: HIGH 169,144,112 / 88,65,43 / 162,146,116; MEDIUM 170,145,112 / 88,65,43 / 162,146,116; LOW 184,170,141 / 136,127,104 / 192,183,160; MINIMAL 198,187,156 / 136,127,103 / 192,183,160. The wide view does not blow out: its brightest 2% 121,115,99 / 130,129,114 / 132,124,103 (`0bf2bb6`, `497d632`) | `followup3/f3-item1-lamp-pools.jpg` |
| 2 | Clean pale paving | With grime off (`_OC_Tier.w` 0 on every tier) the asphalt and sidewalks are the block's plain colour at roughness 0.93, as the browser's `city` and `asphalt` materials; grime is the per-tier toggle that blends the textured, worn paving back. Plaza paving by day 205,199,190 / 198,189,174 / 205,196,180, fine grain (std of the frame minus a 6 px blur) 0.00 / 6.29 / 0.00; MINIMAL 206,197,181 / 199,190,174 / 205,196,181; wet plaza at night grain 0.50 / 2.37 / 0.08 (`0bf2bb6`) | `followup3/f3-item2-pavement.jpg` |
| 3 | Rain streaks | `RainLayer`: the browser's streaks (GameSystems `extensions/weather/three-precip.js`) from one static mesh placed in `SG_Rain`'s vertex stage, the weather kit's budget per tier (`WeatherBudget`: 0 / 520 / 1100 / 2000) scaled by the rain's intensity as the browser does: 0 / 342 / 724 / 1316 streaks at intensity 0.55 on MINIMAL / LOW / MEDIUM / HIGH. Gain 0.6 against the browser's downtown street; streaks fade in over 2-6 m from the lens. One draw, no per-frame CPU work but four globals (`0bf2bb6`) | `followup3/f3-item3-rain.jpg` |
| 4 | Light levels | House pools: the water light dimmed and desaturated (`_OC_Tune2.w` 0.15, `SG_Pool` too): pale blue pixels over the house rows 673 / 3537 / 52, mean 94,110,112 / 57,115,126 / 90,115,117 (no longer cyan; fewer than the browser's). Forecourt pools up with the pool gain: garage-ledger ground 16,17,21 / 14,16,19 / 15,16,19; bus-stop-2 35,34,34 / 15,16,19 / 48,46,41 (over). Fuel canopy fascia and pools 0.04 (`_OC_Tune3.x`, `.z`): canopy's brightest 5% 40,43,55 / 157,162,158 / 77,82,81 (the rest is its teal sign). Island tower: far window glow 0.6 -> 0.2 (`FarField.DefaultTune.x`), mean / brightest 10% 43,38,37 / 83,74,68 against 59,51,42 / 133,114,86 before and 51,46,40 / 80,66,50 after (`0bf2bb6`) | `followup3/f3-item4-light-levels.jpg` |
| 5 | Police station by day | The site glass keeps no sky reflection by day (`_OC_Tune3.y` 0): the clear pane of the browser. Through the glass 91,93,86 / 101,98,91 / 97,91,79. The floor 96,109,118 / 80,85,87 / 87,91,91 and the ceiling 128,139,144 / 109,111,110 / 109,111,110 stay greyer than the browser's: its indoor light is the sky's blue irradiance, Unity's ambient is a trilight with a warm ground colour (Left) (`0bf2bb6`) | `followup3/f3-item5-police-day.jpg` |
| 6 | MINIMAL night sky | MINIMAL draws no cloud dome, only a haze band at the horizon (`CloudLayer.DeckBand` 0.05 rad); above it the skybox's night blue shows. `CityLight.NightSkyDisplay` 1.8 shows the night sky brighter than it lights the city; the sky probe takes the inverse, so reflections keep their level. MINIMAL wide anchor, top / middle / low sky / horizon: 8,15,32 / 12,17,32 / 30,28,33 / 40,36,35 against 2,6,15 / 5,11,22 / 14,22,32 / 26,32,36 before and 6,14,29 / 12,22,38 / 26,38,51 / 47,45,42 after. On HIGH the rainy night's clouds are dimmer (`CloudLayer.NightGain` 1.8 -> 1.4): median 36,33,38 / 56,47,49 / 54,45,40, gaps between clouds (10th percentile luminance) 17 / 10 / 17 (`0bf2bb6`, `497d632`) | `followup3/f3-item6-minimal-sky.jpg` |
| 7 | Walk spike | `FramePhases` times every player-loop system; `walk-frames.csv` names each frame's two slowest systems, and `tools/look/walk_plot.py` plots the walks. A streamed tile activates in `EarlyUpdate.UpdatePreloading` the frame before `tile_loads` ticks; follow-up 2's 79.7 ms frame at x 276 m is that frame for tile 3_2. Its main-thread work was cooking the tile's mesh colliders: 5.9 ms at x 276 on the 5090 with them cooked at load (build 1). `PlayerSettings.bakeCollisionMeshes` cooks them at build time: 0.9 ms there on the 5090, 1.9 ms on the 3080 Ti. Walks below (`0bf2bb6`) | `followup3/f3-item7-walk.jpg` |

Calibration (`0bf2bb6`, `497d632`), from flag runs on the anchors against the browser frames: `_OC_Tune2` (0.6, 1.7,
2.0, 0.15), `_OC_Tune3` (0.04, 0, 0.04, 0), `FarField.DefaultTune` (0.2, 1, 0.85), `RainLayer.Gain` 0.6,
`LookGlobals.UnlitNearPoolShare` 2.4 within `UnlitPoolRadius` 50 m, `CityLight.NightSkyDisplay` 1.8,
`CloudLayer.DeckBand` 0.05 rad, `CloudLayer.NightGain` 1.4. New flags: `--tune2`, `--tune3`, `--rain-gain`,
`--unlit-pool-share`, `--night-sky-display`, `--deck A,B,H`.

Static runs (`followup3/smoke/summary.json`, per tier `followup3/smoke/{day,nightwet}-<tier>.results.json`, 5090): all 8
pass. The 5090 numbers do not compare with the follow-up 2 table's; the two 3080 Ti rows at the end do.

| Run | Tier | GPU p50 / p95 ms | Frame p50 ms | Rain streaks |
|---|---|---|---|---|
| day | HIGH | **0.80** / 0.80 | 1.26 | 0 |
| day | MEDIUM | 0.51 / 0.52 | 1.04 | 0 |
| day | LOW | 0.27 / 0.27 | 1.00 | 0 |
| day | MINIMAL | 0.16 / 0.16 | 1.00 | 0 |
| night 1, wet 1, rain | HIGH | **0.86** / 0.87 | 1.33 | 1316 |
| night 1, wet 1, rain | MEDIUM | 0.56 / 0.56 | 1.08 | 724 |
| night 1, wet 1, rain | LOW | 0.28 / 0.29 | 1.04 | 342 |
| night 1, wet 1, rain | MINIMAL | 0.16 / 0.17 | 1.00 | 0 |
| day, 3080 Ti | HIGH | **2.23** / 2.61 (follow-up 2: 2.30) | 4.29 | 0 |
| night 1, wet 1, rain, 3080 Ti | HIGH | **2.42** / 2.78 (follow-up 2: 2.50) | 5.43 | 1316 |

The 3080 Ti pair (`followup3/smoke/{day,nightwet}-3080ti-high.results.json`) ran once no editor was running on this PC.
A first pair ran while another lane's IL2CPP build compiled shaders here (frame p50 26.9 and 13.1 ms, GPU p50 9.81 and
3.44 ms); it is not used.

Every run: 23 of 23 tiles, all 23 baked; 160 of 160 site markers, 0 missing; 11.5 M vertices, 479 lamps, 570 light
groups, 22 719 far masses on HIGH. Cloud cover 0.06 (clear) and 0.92 (rain, intensity 0.55).

Walking across tile borders on HIGH (item 7): 9 tile loads, one floating-origin shift. `UpdatePreloading` is the tile
activation step at the x 276 load; "dispatcher" is the GPU Resident Drawer's `ObjectDispatcherPostLateUpdate`, the
largest near any load. Files: `followup3/smoke/walk-*.results.json`.

| Player | Machine | Frames | Frame p50 / p95 / p99 / max ms | Frames > 33 ms | `UpdatePreloading` at x 276 | Dispatcher near a load |
|---|---|---|---|---|---|---|
| `26d1ac7` (follow-up 2) | 3080 Ti | 9 913 | 4.06 / 5.85 / 7.13 / 79.67 | 1 | (not timed) | (not timed) |
| `d0dc4a5` (build 1: colliders cooked at load) | 5090 | 27 758 | 1.41 / 2.26 / 2.57 / 8.61 | 0 | 5.9 ms | 2.8 ms |
| `d0dc4a5` (build 1) | 3080 Ti | 6 922 | 5.66 / 10.87 / 14.09 / 25.97 | 0 | 3.5 ms | 21.0 ms |
| `0bf2bb6` (colliders baked) | 5090 | 27 669 | 1.43 / 2.25 / 2.53 / 9.20 | 0 | **1.0 ms** | 2.8 ms |
| `497d632` | 5090 | 27 517 | 1.42 / 2.27 / 2.55 / 8.37 | **0** | **0.9 ms** | 2.5 ms |
| `497d632` | 3080 Ti | 7 016 | 5.65 / 10.33 / 13.64 / 24.05 | **0** | **1.9 ms** | 12.9 ms |

The 3080 Ti walks of this follow-up run noisier than follow-up 2's (p99 about 14 ms against 7): launcher v3 runs the
job tree at Idle priority under its 50% CPU cap (follow-up 2's ran at BelowNormal), so other lanes' work on this PC
preempts the player; build 1 and `497d632` ran under the same conditions. Their frames over 16.7 ms are the GPU
Resident Drawer's dispatcher (14 of 19 on `497d632`) and the frame's end, at no particular load; the 5090 walks have no
frame over 16.7 ms. The 79.7 ms frame itself did not come back in any walk since (`a117027`'s max 27.5 ms, build 1's
26.0 ms); what was left of it at the tile activation is now 0.9-1.9 ms.

Checks: EditMode 45 of 45 at `497d632` (unity-run `umxiphdul5f54`; 44 of 44 at `0bf2bb6`, `umxinv473ed7c`), including
the new `UnlitTiersGiveTheNearStreetPoolsTheirOwnShare` and the MINIMAL deck band in
`CloudsFollowTheWeatherCoverAndTheTiersOctaves`; the six CI steps (node tests 28 of 28).

Left: the police station's interior (the browser lights it with the sky's blue irradiance; URP's trilight ambient has a
warm ground colour); the downtown paving has no joint pattern yet (fine grain 4.83 against the browser's 9.13); bus-stop-2's
forecourt pool overshoots (48,46,41 against 35,34,34) while the garage-ledger's is right; the rainy HIGH night's clouds
still read brighter than the browser's (median 54,45,40 against 36,33,38) and MINIMAL's horizon a little bluer, both
held by the night fog colour; the house pools now show fewer pale pixels than the browser's (52 against 673); the GPU
Resident Drawer's dispatcher costs up to 13-21 ms in a frame on the 3080 Ti under load; `RainLayer` is to move upstream
into the GameSystems weather kit; the browser shots need OpenCity's `u2-anchor-shots.mjs` boot wait (a still MINIMAL
day scene draws no frames until something wakes the loop), kept as a patch in this lane's OpenCity worktree.

## Follow-up 4: night pools, police by day, night sky, paving, the dispatcher, rain upstream (`followup4/`)

Player: IL2CPP, built from `lane/u2` at `0e42356` (`dfa82ea` merged with `origin/main`; unity-run `umxj4wkoj7dfc`).
Rig as before: 2560x1440, D3D12, 300 warm-up + 1200 timed frames, `--smoke look --city --wide` (hour 12, clear) and
`--city --wide --night 1 --wet 1` (hour 0, rain). The 8 static smokes and a HIGH walk ran on the farm's 5090 through
gpu-run (OpenCity `b89545f4`, launcher v4); the HIGH walks of item 5 ran on the 5090 and on this PC's 3080 Ti. The
"before" column of the sheets is follow-up 3's player (`497d632`). The browser column is follow-up 3's shots of the same
anchors on all 4 tiers (OpenCity `3fd635ec` plus the boot wait, now OpenCity master's `cb033771`). Numbers are means over
fixed regions of the frames at 1920x1080 (browser / before / after), HIGH unless a tier is named. The calibration ran on
two intermediate players (`5ab065d`, `fb5b4d5`) with the look route's flags.

| # | Item | Change (commit) | Sheet |
|---|---|---|---|
| 1 | Bus-stop-2 night pool on 4 tiers, fixture yard kept | The street pools are added in display space, as the browser adds them (`OCStreetPool`): the near share now scales the browser's alpha `min(glow x level, 1)`, not the scene light, so it dims a pool near white as much as at its edge. The sum `min(ground + colour x alpha, 1)` bends from 0.25 below `_OC_Tune4.y` (0.95) onto a line that reaches it at white, so each channel keeps its order (a cream centre, no grey ring) and the scene value stays under about 2 (no yellow blowout, no upscaler glow on the poles). Pool gain 0.85 (`_OC_Tune.w`), ground level 0.2 (`_OC_Tune3.w`), near share 1 on the lit tiers (`_OC_Tune2.y`) and 0.8 on the unlit ones (`LookGlobals.UnlitNearPoolShare`), the browser's level factors 1.7 and 3. Bus-stop-2 ground (bottom 30% of the frame): HIGH 35,34,34 / 48,46,41 / 38,38,36; MEDIUM 35,33,34 / 48,46,41 / 38,38,36; LOW 44,43,41 / 76,72,62 / 47,46,42; MINIMAL 56,57,55 / 76,72,62 / 47,46,42. Its left pool: LOW 71,66,57 / 132,123,99 / 77,73,60; MINIMAL 77,74,65 / 132,123,99 / 77,73,60. The fixture yard's pool stays matched: HIGH 169,144,112 / 162,146,116 / 163,147,115; MEDIUM 170,145,112 / 162,146,116 / 163,146,115; LOW 184,170,141 / 192,183,160 / 186,171,138; MINIMAL 198,187,156 / 192,183,160 / 186,171,138 (`b159fb8`, `dfa82ea`) | `followup4/f4-item1-pools.jpg` |
| 2 | Police station by day | The browser's skylight inside (`LookEnvironment.DaySkylight`): its rooms and shade read sky-blue, so the day trilight takes the browser's sky, equator and ground (0.694,1.0,1.513 / 0.66,0.80,0.96 / 0.351,0.323,0.254 x sky / pi on LOW and up; the hemisphere light's on MINIMAL). The glass's day glow is off (`_OC_Tune4.x` 0), so the view through it is neutral. The glass doors are leaves of their own (`LookDoor`) that open as the viewer comes within 2.4 m (sliding 2.6 m) at the browser's speeds; the anchor's player stands in the doorway, so the door is open as in the browser's frame. Floor 96,109,118 / 87,91,91 / 99,107,114; ceiling 128,139,144 / 109,111,110 / 127,136,143; doorway 88,91,94 / 59,62,62 / 91,100,105; MEDIUM the same. Through the glass 91,93,86 / 97,91,79 / 63,70,70: the warm cast is gone; the browser's region also holds its parked cars (`b159fb8`) | `followup4/f4-item2-police-day.jpg` |
| 3 | Rainy-night clouds and horizon | Night fog 64,57,55 (`CityLight.NightFog`), the clouds' night glow share 0.45 and gain 1.2 (`CloudLayer`), and the night haze fills the gaps between the clouds up to 0.1 rad over the horizon (`_OC_Tune4.z`; URP fogs no skybox, so the browser's fogged gaps showed as a blue band); MINIMAL's haze band 0.12 rad at 0.9 (`CloudLayer.DeckBand`, `DeckHorizon`). Sky median HIGH 36,33,38 / 54,45,40 / 39,32,34; LOW 34,32,37 / 54,45,39 / 38,33,34. Horizon HIGH 40,35,33 / 45,46,46 / 39,36,36; LOW 40,35,33 / 46,47,48 / 40,37,37; MINIMAL 40,36,35 / 47,45,42 / 42,37,33 (no longer blue). MINIMAL's sky stays 8,15,32 / 6,14,28 / 6,14,28 (`b159fb8`, `dfa82ea`) | `followup4/f4-item3-night-sky.jpg` |
| 4 | Downtown paving | No change needed: the browser's downtown sidewalk has no joint pattern and no grit (its `city` material is the block's plain colour). The plain paving: grain (std of the frame minus a 6 px blur) 0.07 / 0.03 / 0.07 on HIGH, 0.07 / 0.01 / 0.10 MEDIUM, 0.00 / 0.00 / 0.02 LOW, 0.00 / 0.00 / 0.00 MINIMAL; colour 208,202,193 / 205,196,180 / 206,199,188. The full frame's grain, 9.13 / 4.83 / 5.04, is the browser's player, parked cars and their shadows, which the look smoke does not draw | `followup4/f4-item4-paving.jpg` |
| 5 | GPU Resident Drawer dispatcher on the 3080 Ti | Measured, not fixed. `ObjectDispatcherPostLateUpdate` is an engine step that waits on the job workers; it costs 0.44 ms (median) on the 5090 and 1.4 ms on the 3080 Ti PC, and it is where other processes' load lands. Turning the GPU Resident Drawer off (`--grd off`, `GPUResidentDrawer.IsEnabled()` false) does not remove the step and is worse (5090: p99 6.71 against 2.63, max 35.4 against 13.8 ms), so it stays on. Fewer job workers (`--job-workers 5`, new) did not help. The 3080 Ti walks range from p99 9.05 ms (a quiet spell) to 47.98 ms (other lanes' builds running), with the same player; see the walks below (`dfa82ea`) | `followup4/f4-item5-walk.jpg` |
| 6 | Rain streaks upstream | `RainLayer` moved into GameSystems as `com.gamesystems.weather` 0.2.0's `PrecipitationLayer` (`Runtime/Unity`: the streak mesh, its shader and the per-tier budget from `WeatherBudget`; tag `com.gamesystems.weather/v0.2.0`, GameSystems `cf22246`), fetched through `kits.lock.json`. The look's own `RainLayer.cs` and `SG_Rain` are gone; the streak counts are unchanged: 0 / 342 / 724 / 1316 on MINIMAL / LOW / MEDIUM / HIGH (`b159fb8`) | `followup4/f4-item6-rain.jpg` |
| 7 | Anchor shots boot wait | OpenCity `cb033771` (master): `scripts/u2-anchor-shots.mjs` wakes the render loop while it waits for the boot, so a still MINIMAL day scene draws its frames | |

Calibration (`b159fb8`, `dfa82ea`), from flag runs on the anchors against the browser frames: `_OC_Tune` w 0.85,
`_OC_Tune2` y 1, `_OC_Tune3` w 0.2, `_OC_Tune4` (0, 0.95, 0.1, 0), `UnlitNearPoolShare` 0.8, `UnlitPoolLevel` 3,
`CityLight.NightFog` 64,57,55, `CloudLayer.NightGlowShare` 0.45, `NightGain` 1.2, `DeckBand` 0.12 rad, `DeckHorizon`
0.9, `LookEnvironment.EnvironmentSkylight` and `HemisphereSkylight` as above. New flags: `--tune4`,
`--unlit-pool-level`, `--day-ambient`, `--grd on|off`, `--job-workers N`.

Static runs (`followup4/smoke/summary.json`, per tier `followup4/smoke/{day,nightwet}-<tier>.results.json`, 5090): all 8
pass.

| Run | Tier | GPU p50 / p95 ms | Frame p50 ms | Rain streaks |
|---|---|---|---|---|
| day | HIGH | **0.80** / 0.81 | 1.26 | 0 |
| day | MEDIUM | 0.51 / 0.52 | 1.01 | 0 |
| day | LOW | 0.27 / 0.27 | 1.00 | 0 |
| day | MINIMAL | 0.16 / 0.16 | 1.00 | 0 |
| night 1, wet 1, rain | HIGH | **0.86** / 0.87 | 1.40 | 1316 |
| night 1, wet 1, rain | MEDIUM | 0.56 / 0.56 | 1.15 | 724 |
| night 1, wet 1, rain | LOW | 0.28 / 0.28 | 1.00 | 342 |
| night 1, wet 1, rain | MINIMAL | 0.16 / 0.17 | 1.00 | 0 |

Every run: 23 of 23 tiles, all 23 baked; 160 of 160 site markers, 0 missing; 11.5 M vertices, 479 lamps, 570 light
groups, 22 719 far masses on HIGH; the GPU Resident Drawer on. Cloud cover 0.06 (clear) and 0.92 (rain, intensity 0.55).

Walking across tile borders on HIGH (item 5), 9 tile loads each. "Dispatcher" is the median of
`ObjectDispatcherPostLateUpdate` over the frames where it is one of the two slowest systems. The priority and cap are
gpu-run's governor on this PC (a job tree at BelowNormal or Idle, capped at 50% of the 16 logical cores unless
`OPENCITY_CPU_PERCENT=100`). Files: `followup4/smoke/walk-*.results.json`, `followup4/smoke/walks.json`.

| Player | Machine | Condition | Frames | Frame p50 / p95 / p99 / max ms | Frames > 20 ms | Dispatcher ms |
|---|---|---|---|---|---|---|
| `0e42356` | 5090 | GRD on | 27 359 | 1.43 / 2.30 / **2.62** / **10.41** | **0** | 0.44 |
| `fb5b4d5` | 5090 | GRD on | 27 301 | 1.42 / 2.30 / 2.63 / 13.79 | 0 | 0.46 |
| `fb5b4d5` | 5090 | GRD off | 25 611 | 1.56 / 2.34 / 6.71 / 35.43 | 1 | 0.32 |
| `0e42356` | 3080 Ti | GRD on, BelowNormal, cap, quiet spell | 9 520 | 4.16 / 6.39 / **9.05** / 34.34 | 7 | 1.39 |
| `0e42356` | 3080 Ti | GRD on, BelowNormal, cap, other lanes busy | 7 675 | 4.67 / 7.52 / 21.07 / 67.41 | 87 | 1.43 |
| `0e42356` | 3080 Ti | GRD on, Idle, no cap | 7 605 | 5.13 / 9.77 / 12.41 / 32.11 | 12 | 2.81 |
| `0e42356` | 3080 Ti | GRD on, 5 job workers, Idle, cap | 5 974 | 5.21 / 14.73 / 47.98 / 77.40 | 196 | 2.78 |
| `0e42356` | 3080 Ti | GRD off, Idle, cap | 6 827 | 5.17 / 12.65 / 15.68 / 35.43 | 15 | 2.29 |

On the 5090 the walk meets the target (p99 under 10 ms, no frame over 20 ms). On the 3080 Ti one walk met p99 (9.05 ms)
and none met the 20 ms ceiling. In the quiet walk 7 frames passed 20 ms: three are the frame after a tile activates
(`EarlyUpdate.UpdatePreloading` one frame, then the dispatcher 18-20 ms the next, at x -83, 85 and 277), the other four the
dispatcher on its own (frames of 20.0, 34.3, 29.4 and 22.2 ms at x -48, 109, 134 and 523). The busy walk's 87 frames over
20 ms come in one burst of 30-65 ms frames (x -200 to -40) while other work ran on this PC. The dispatcher step's spread follows the PC's load, not the drawer: off, it still
spikes, and on the 5090 it stays under 1.3 ms at p99.

Checks: EditMode 49 of 49 at `0e42356` (unity-run `umxj4x8xv4b4a`; 49 of 49 at `dfa82ea`, `umxj2q22bc48e`), including
`StreetPoolsStopShortOfWhiteAndFollowTheBrowsersLevel`; the six CI steps (node tests 34 of 34).

Left: the 3080 Ti walk's frames over 20 ms (item 5): the dispatcher's 18-20 ms after each tile activation wants the tile's
renderers to come in over a few frames (the baked tile scenes load whole, U1's importer), and the target wants the 3080 Ti
measured with no other lane's editor running; on LOW and MINIMAL the police station's interior stays darker than the
browser's (floor 141,143,140 and 138,131,114 against 99,108,114 and 95,96,87: the browser draws no shadows there, so its
sunlight reaches the floor through the glass); MINIMAL's bus-stop-2 ground reads darker than the browser's (47,46,42
against 56,57,55: its MINIMAL night ambient is brighter); the glass door across the street from the police station reads
near black (6,11,19 against 62,65,65: by day a site pane keeps no sky term, `_OC_Tune3.y` 0, and nothing lit stands
behind it; follow-up 3's warm glass hid it); the look smoke draws no player or cars (the browser's frames do).
