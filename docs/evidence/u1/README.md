# U1 evidence: city export, importer, floating origin (2026-12-10)

These are the records behind the U1 acceptance record in [`docs/SLICE_PLAN.md`](../../SLICE_PLAN.md) §6.2. They were copied
from `test-results/` after each job, with user-profile paths replaced. Player and editor logs are left out because they
name the user. The full-size PNGs stay outside the repo; the `*.thumb.png` files are reduced copies.

- **Export:** OpenCity `tools/city-export.mjs` at `6a3255b9` (branch `lane/u1-city-export`), seed 1704, `?world=real`.
  It is pinned in `opencity.lock.json`. `exportSha256` is `347183d5fa80988d99114989328681c1762424209e7b65408e8e50cee7acb2de`.
- **Kits:** GameSystems `com.gamesystems.core/v0.2.0` (`8a647a9`), pinned in `kits.lock.json`.
- **Player:** Unity 6000.3.27f1, URP, IL2CPP release player, D3D12, 1920x1080 windowed, vsync off. Built from this
  branch (`u1build3`) and run by farm jobs on the RTX 3080 Ti (DESKTOP-4CE4B1R). All 12 jobs ran on the same machine.

## What the import builds

`Ci.ImportCity` (or `CityImporter.EnsureImported`, which the tests and `Ci.BuildWindows` call) produces:

- 12 core tiles of Ledger Heights (tiles 0..3 × 0..2, 4 cells) plus 11 context tiles with streets only (ring 1).
- 53,279 boxes, 1.30 M vertices and 648 k triangles, imported in 16.4 s ([editmode-u1-lines.txt](editor/editmode-u1-lines.txt)).
- One additive scene per 192 m tile, at `Assets/OpenCity/Generated/Scenes/cell_<ci>_<cj>/tile_<i>_<j>.unity`. The folder is
  gitignored and rebuilt when its stamp (export sha, importer version, district, ring) no longer matches.

Each tile scene has a root `TileRoot` at the tile centre. Under it are:

- the visual mesh;
- one `MeshCollider` per surface kind (Ground, Road, Sidewalk, Median, Building), each tagged with `SurfaceTag`;
- the anchors (`CityAnchorMarker`);
- the streetlight sites (`StreetlightSite`, the lamp id plus the bulb point);
- the building sites (`BuildingSite`, with archetype, height, storeys and footprint).

A `CityManifest` in Resources lists the tiles. A `CityBoot` scene holds `FloatingOrigin` and `CityStreamer`.

## Acceptance items

| # | Item | Result | Evidence |
|---|---|---|---|
| 1 | Export hash is stable across 2 runs | **PASS.** Two runs of `city-export.mjs --out` gave byte-identical trees (112 files, `diff -r` empty) and the same `exportSha256`, `347183d5…2de`. `--hash` printed the same value. That value equals `opencity.lock.json` and every smoke's `city.json` | [city.lock.json](city.lock.json), `smoke/*.city.json` |
| 2 | Anchor round-trip golden (≤ 1 mm, yaw ≤ 0.01°) | **PASS.** 57 anchors in the imported scenes: worst position 0.018 mm, worst yaw 0.000000°. The engine-free reader alone (dotnet, 72 anchors) gives 0.0036 mm | [anchors-in-scenes.csv](editor/anchors-in-scenes.csv), `tools/golden/city-anchors.json` |
| 3 | A top-down screenshot overlays the browser minimap within 0.5 m | **PASS on all 4 tiers.** 111 of 111 kerb-edge runs lie within 0.5 m, covering 100% of the edge length. The median signed offset is 0.000 m in x and 0.000 m in z, and the median error is 0.000 m. Per pixel, 95.3–96.2% of edge pixels are within 0.5 m; the rest are paint the minimap does not draw (see below) | [minimap/](minimap/) |
| 4 | Road widths and storey heights match the export within 2% | **PASS.** Raycasts on the imported colliders give road widths of worst 0.054% (608 samples: arterial 21.3 m, downtown 11.5 m, local 8.2 m). Storeys come out 3.900 m against 3.900 m, worst 0.000%, on all 8 towers (21 of 25 storeys each are visible above the podium). Roofs are 107.2 m against 106.9 m, which is 0.28%, the parapet cap | [road-widths.csv](editor/road-widths.csv), [storeys.csv](editor/storeys.csv) |
| 5 | Crossing a 768 m rebase leaves no position jump > 1 mm on the player or on Rigidbodies | **PASS.** See the PlayMode and player figures below | [playmode-rebase.txt](editor/playmode-rebase.txt), `smoke/rebase-*.city.json`, [rebase-high.trace.csv](smoke/rebase-high.trace.csv) |

Item 5 in detail:

- **PlayMode test:** a 40 m/s interpolated body has a worst step error of 0.012 mm. The transform-driven player has 0.015 mm. The resting and kinematic bodies have 0.
- **Player smoke on 4 tiers:** a walker is driven by Input System keyboard events (W held) at 24 m/s and crosses the line once (origin x −768).
  - Worst walker step error: 0.011 mm on MINIMAL, MEDIUM and HIGH, and 0.111 mm on LOW.
  - Resting Rigidbody drift: 0 on every tier.
  - The interpolated transform stays inside its one-step lag window: 0 mm outside it on every tier.

### Top-down overlay (item 3)

The tools are:

- `node tools/minimap-compare.mjs` in this repo, which has unit tests in `tools/tests/minimap-compare.test.mjs`;
- OpenCity `tools/city-minimap.mjs --rect=-48,-48,720,528 --ppm 4`, which runs the game's own `drawRealBase` point-sampled at 4 px/m.

The route `city-topdown` renders an orthographic, north-down capture of the same rect at the same scale, so a given pixel is the same ground in both images.

The compare tool works like this:

1. It calibrates Unity's road and pavement colours on the minimap's road mask.
2. It matches every clean minimap road edge (on rows and on columns) to the nearest Unity edge of the same polarity, within 3 m.
3. It groups the edges into runs, where one run is one straight kerb line.

The resolution is one pixel, 0.25 m.

| Tier | Edge pixels | Unmatched | p50 / p95 / p99 (m) | Pixels ≤ 0.5 m | Runs ≤ 0.5 m | Median offset x / z (m) | Record |
|---|---|---|---|---|---|---|---|
| MINIMAL | 44,723 | 57 | 0.00 / 0.50 / 1.75 | 95.31% | 111/111 | 0.000 / 0.000 | [compare-minimal.json](minimap/compare-minimal.json) |
| LOW | 44,723 | 41 | 0.00 / 0.25 / 1.50 | 96.21% | 111/111 | 0.000 / 0.000 | [compare-low.json](minimap/compare-low.json) |
| MEDIUM | 44,723 | 41 | 0.00 / 0.25 / 1.50 | 96.21% | 111/111 | 0.000 / 0.000 | [compare-medium.json](minimap/compare-medium.json) |
| HIGH | 44,723 | 40 | 0.00 / 0.25 / 1.75 | 96.12% | 111/111 | 0.000 / 0.000 | [compare-high.json](minimap/compare-high.json) |

The pixels beyond 0.5 m are pale driveway aprons and painted bays that sit on the road at the kerb, plus crosswalk bars that touch a kerb at junction mouths. Unity draws these flats from the export, but the minimap's base layer leaves them out. They shift single pixels of a kerb line, not the line itself.

- [overlay-high-crop-arterial.png](minimap/overlay-high-crop-arterial.png) and [overlay-high-crop-downtown.png](minimap/overlay-high-crop-downtown.png) show the minimap's road edges drawn over the Unity capture. Green means within 0.5 m and magenta means beyond it.
- [minimap.thumb.png](minimap/minimap.thumb.png) and `topdown-*.thumb.png` are the two sources.

## Player smokes (12 jobs, RTX 3080 Ti, build `u1build3`)

The routes are:

- `city-street`: the JS player spawn at eye height.
- `city-topdown`: the overlay capture.
- `city-rebase`: the chase camera behind the keyboard-driven walker across the rebase.

GPU and CPU figures are in ms. Memory is the maximum over the measured frames, in MB. "Load all" is `CityStreamer.LoadAll` of all 23 tile scenes, in seconds.

| Route-tier | Frames | GPU p50 / p95 | CPU main p50 | Frame max | > 33 ms | System MB | Gfx MB | Draw calls p50 | Load all (s) |
|---|---|---|---|---|---|---|---|---|---|
| street-minimal | 300 | 0.35 / 0.38 | 2.06 | 11.39 | 0 | 632.3 | 413.2 | 611 | 0.67 |
| street-low | 300 | 0.46 / 0.49 | 1.88 | 13.01 | 0 | 627.6 | 440.8 | 673 | 0.56 |
| street-medium | 300 | 0.84 / 1.28 | 2.89 | 18.89 | 0 | 688.7 | 611.1 | 1248 | 0.68 |
| street-high | 300 | 1.29 / 1.55 | 2.82 | 48.64 | 1 | 660.7 | 740.8 | 1412 | 0.38 |
| topdown-minimal | 120 | 0.34 / 0.37 | 2.04 | 6.56 | 0 | 624.5 | 412.9 | 570 | 0.56 |
| topdown-low | 120 | 0.43 / 0.45 | 2.01 | 8.59 | 0 | 618.6 | 440.5 | 570 | 0.49 |
| topdown-medium | 120 | 0.79 / 0.84 | 3.00 | 13.91 | 0 | 659.7 | 611.0 | 1118 | 0.74 |
| topdown-high | 120 | 1.26 / 1.32 | 2.50 | 12.32 | 0 | 665.4 | 740.9 | 2262 | 0.54 |
| rebase-minimal | 900 | 0.37 / 0.57 | 1.76 | 10.12 | 0 | 611.1 | 412.9 | 603 | 0.79 |
| rebase-low | 900 | 0.47 / 0.66 | 2.07 | 201.27 | 1 | 635.0 | 440.5 | 665 | 0.54 |
| rebase-medium | 900 | 1.12 / 1.27 | 2.67 | 23.05 | 0 | 699.7 | 611.2 | 1163 | 0.49 |
| rebase-high | 900 | 1.19 / 1.30 | 2.46 | 20.70 | 0 | 666.2 | 740.9 | 1215 | 0.51 |

Every screenshot was read.

- The street shots show the spawn on a downtown block, facing a gap between two podium towers with open parking decks.
- The rebase shots show the walker, a blue capsule, on the downtown street, with the resting boxes on the far lane, the facade boxes and the road markings.
- The look is untextured massing under the U0 test-scene sun. The look belongs to U2 and U3.

`rebase-low` has one 201 ms frame. In that route `CityStreamer` streams in `Update`, so this is the first sign of a load or unload hitch. It is not an acceptance item, but it is noted for streaming (milestone 0.4).

## Build Settings scenes or Addressable scenes (§3)

The decision is **Build Settings scenes**, by measurement:

- **Load times.** All 23 tile scenes load with `SceneManager.LoadSceneAsync` in 0.38–0.79 s, which is 16–34 ms per tile. A single tile's queue step is at most 206 ms. The `tileLoadMs` field of each `smoke/*.city.json` has the full numbers.
- **No hitches during the bulk load.** None of the static routes has a frame over 33 ms apart from one 48 ms frame on street-high. The import is not on the frame path.
- **Size.** A core tile scene is up to about 14 MB of YAML (tile 0_0 is 13.7 MB), and the player is 157.7 MB with all 23 scenes.

Addressable scenes would add a catalogue, bundle builds and a second content path for no measured gain at this size. They would also need `com.unity.addressables` in `Packages/manifest.json`, which is a §4.4 change. Revisit when any of these holds:

- the city passes about 100 tiles or the player passes 1 GB;
- content has to ship apart from the player;
- APV disk streaming is turned on (§9), since it rules out scenes in bundles.

## Problems found and fixed in this lane

- **Shift rigidbody poses from their own poses.** The floating origin first synced rigidbodies from their moved transforms. An interpolated body's transform trails its physics pose by up to one fixed step, so the sync pulled the body back. A 40 m/s body jumped 654 mm ([playmode-rebase-before-fix.txt](editor/playmode-rebase-before-fix.txt)). The shift now runs in `FixedUpdate`, just before a physics step, and moves each body's physics pose from its own pose.
- **One MonoBehaviour per file.** Unity binds a MonoBehaviour to its script only when the file name matches the class. Five components in one `CityComponents.cs` were saved into the tile scenes as broken references. Each now has its own file.
- **Place an interpolated body before adding its Rigidbody.** A walker given its Rigidbody first and its position second was written back to the origin by interpolation on frames without a physics step. That happened on MINIMAL and HIGH (`rebase-*` in the first run). The walker is now placed before the Rigidbody exists.
- **Runtime primitives need a URP material.** Primitives created at runtime use the built-in default material, which URP players draw magenta. The route now gives them a URP Lit material.
