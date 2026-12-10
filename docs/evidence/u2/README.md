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
