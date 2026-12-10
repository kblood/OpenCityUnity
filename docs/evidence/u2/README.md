# U2 evidence: URP look and building kit (U2a + U2b on the look stub)

Player: Mono, built from `lane/u2` at `a43bee7` (`Builds/look-a43bee7803.zip`, unity-run job `u2build5`). Smokes: `--smoke look`
on the RTX 3080 Ti through OpenCity `scripts/gpu-run.mjs` (one 4-step job per run: HIGH, MEDIUM, LOW, MINIMAL), 2560x1440
windowed, D3D12, 300 warm-up + 1200 timed frames, static chase camera at each anchor.

Scene: the look stub (`Assets/OpenCity/Look/Resources/OpenCityLook/Stub/ledger-heights.stub.bytes` (gzipped JSON), schema
`opencity-unity.look-stub.v1`), dumped by `tools/look/look-stub.mjs` from the browser's own generator at OpenCity `f40eb8d6`
(its `src/` is identical to U1's pinned export commit `6a3255b9`) over U1's 12 core tiles (`[-48, -48, 720, 528]`):
61 sites, 321 street lamps, 2159 marking decals. The U1 importer's tile scenes are not dressed yet (`docs/SLICE_PLAN.md` §6.4 lists what is left).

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

- Shop interiors at night: the browser lights a trading shop's stock through the glass (indoor fill per lit cell, light
  groups by kind and business hours); Unity's interiors are dark at night and the garage-ledger stair door reads too bright.
- The bus-shelter and pavement ad panels are blank (dark) in Unity; the browser draws a poster.
- The browser's forecourt light pools (additive floor decals) are not drawn; Unity relies on the lamp spot lights.
