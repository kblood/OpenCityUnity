# OpenCityUnity

The OpenCity desktop client in Unity 6.3 LTS (6000.3.27f1) with URP 17.3 (Forward+, Render Graph, GPU Resident
Drawer). The browser build ([kblood/OpenCity](https://github.com/kblood/OpenCity)) stays the concept lab and the only
city generator: the city is exported from its JS generator, never ported. The first goal is parity with what works in
the browser build. The plan is [docs/SLICE_PLAN.md](docs/SLICE_PLAN.md).

MIT licence. Engine-free C# kits live in [GameSystems](https://github.com/kblood/GameSystems) under `unity/`.

## Layout

```
Assets/OpenCity/
  Runtime/            OpenCity.Runtime asmdef: Smoke/ (the --smoke harness), Tiers/ (quality tiers)
  Editor/             OpenCity.Editor asmdef: Ci/ (batchmode entry points, ProjectSetup)
  Tests/EditMode/     OpenCity.Tests.EditMode
  Tests/PlayMode/     OpenCity.Tests.PlayMode
  Scenes/TestScene    bootstrap scene: ground, sun with shadows, procedural sky, blocks, camera, global Volume
  Settings/Tiers/     MINIMAL / LOW / MEDIUM / HIGH: URP Pipeline Asset + Universal Renderer + Volume profile each
  Art/Bootstrap/      materials for the test scene
Assets/AssetStore/    the owner's Asset Store packages, local only, gitignored (ASSET_STORE.md)
tools/
  unity-run.mjs       run an editor job (tests, build, Ci.*) headless in a warm slot (C:/UnitySlots/s1..s2)
  check-asset-store.mjs  pre-commit + CI: no Asset Store content or references, no file over 5 MB
  hooks/pre-commit
  tests/              node --test tools/tests/*.test.mjs
docs/SLICE_PLAN.md    the vertical-slice plan
```

## Git setup (once per clone)

```sh
git config core.hooksPath tools/hooks
# Unity's smart merge for scenes, prefabs and assets (.gitattributes names the driver; the path is per machine):
git config merge.unityyamlmerge.name "Unity SmartMerge"
git config merge.unityyamlmerge.driver "'C:/Program Files/Unity/Hub/Editor/6000.3.27f1/Editor/Data/Tools/UnityYAMLMerge.exe' merge -p %O %B %A %A"
git config merge.unityyamlmerge.recursive binary
```

The driver lives in each clone's local git config, never in the repo.

## Project settings

Force Text serialization, Visible Meta Files, Enter Play Mode without a domain reload (tests reset their own statics),
Input System only, Linear colour, IL2CPP for Standalone (when the MSVC C++ build tools are installed), D3D12 then
D3D11 on Windows, Vulkan on Linux, frame timing stats on, run in background, static batching off, BatchRendererGroup
variants kept (GPU Resident Drawer). Four Quality levels, MINIMAL, LOW, MEDIUM (default) and HIGH, each with its own URP
asset ([docs/SLICE_PLAN.md](docs/SLICE_PLAN.md) 3.1). `OpenCity.EditorTools.ProjectSetup` writes all of this, so a
setting changes in code, not by hand: `node tools/unity-run.mjs -- -executeMethod OpenCity.EditorTools.Ci.SetupProject`
(tier assets that exist are kept; `-- --reset-tiers` rebuilds them).

## Headless jobs

Agents never start `Unity.exe` themselves.

```sh
# EditMode tests (results under test-results/unity-run/<job>/results.xml)
node tools/unity-run.mjs -- -runTests -testPlatform EditMode
# Windows player build; zipped into Builds/win64-<sha10>.zip in this checkout
node tools/unity-run.mjs -- -executeMethod OpenCity.EditorTools.Ci.BuildWindows -buildTarget StandaloneWindows64 -- --out Builds/win64 [--dev]
```

`unity-run` snapshots the checkout (uncommitted work included) to a local ref, takes one of 2 slots
(`C:/UnitySlots/s1..s2`, FIFO), checks the snapshot out there with `Library/` kept warm, runs the editor, and copies
`test-results/` back. It refuses to start with less than 50 GB free on the slot disk. See the header of
`tools/unity-run.mjs`.

## Player smoke

The player has a smoke harness that is off unless `--smoke` is on the command line. Players render, so every run goes
through the GPU lock or farm (OpenCity's `scripts/gpu-run.mjs`, job kind `unity-player`; see OpenCity
`docs/GPU_FARM.md`):

```sh
cd <this checkout>
node C:/Devstuff/GameDev/OpenCity/scripts/gpu-run.mjs --lane=u0 --artifact=Builds/win64-<sha10>.zip -- \
  OpenCity.exe -screen-fullscreen 0 -screen-width 2560 -screen-height 1440 -force-d3d12 \
  -logFile test-results/smoke/high/player.log -- --smoke --tier=HIGH --warmup 300 --frames 1200 \
  --out test-results/smoke/high --shot high
```

It sets the tier, warms up, records FrameTimingManager (CPU main, render thread, GPU) p50/p95/p99/max and hitches,
ProfilerRecorder memory (System Used, GC Reserved, Gfx Used) and render counters (draw calls, batches, SetPass,
triangles; development builds give the full set), writes `results.json` and a PNG, and quits: 0 pass, 2 bad arguments,
3 black screenshot, 4 too few frames, 5 timeout, 6 nothing drawn (window hidden or minimized), 7 no GPU frame time. Never pass `-batchmode` to a smoke, and never start the player with a hidden window (SW_HIDE): nothing renders there.

## Unity Asset Store content

The owner's Asset Store packages are imported locally only, under `Assets/AssetStore/<Publisher>/<Package>/`, which is
gitignored. The public game must run on CC0 fallbacks; Asset Store content may only be an optional local override.
The pre-commit hook and CI (`tools/check-asset-store.mjs`) fail on any tracked Asset Store file and on any committed
reference to an Asset Store GUID. Builds that include it are never published. Details and the licence notes are in
[ASSET_STORE.md](ASSET_STORE.md).

## Licences

Code: MIT. Committed assets: CC0, MIT, Apache or CC-BY with credit only (never NC or ND); new assets are CC0. Unity
packages are pulled by `Packages/manifest.json` under the Unity Companion Licence and are never vendored.
